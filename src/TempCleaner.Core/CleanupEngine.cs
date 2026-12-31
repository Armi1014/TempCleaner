#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Enumeration;

namespace TempCleaner;

public enum CleanupIssueKind { Missing, ReparsePoint, Busy, Changed, Error, OverlappingRoot, AccessDenied, NotEmpty }

public sealed record CleanupIssue(CleanupIssueKind Kind, string Path, string Detail);
public sealed record CleanupProgress(string TargetId, int TargetIndex, int TargetCount, long Entries);
public readonly record struct PreviewFile(string Path, long Bytes, long WrittenFileTime);
public sealed record TargetResult(string Id, int Files, long Bytes, int DeletedFiles, long DeletedBytes,
    int DeletedDirectories, int Warnings, bool Missing, IReadOnlyList<CleanupIssue> Issues)
{
    // Warnings retains the original total for CLI and log consumers.
    public int Skipped { get; init; }
    public int Errors => Warnings - Skipped;
    public IReadOnlyDictionary<CleanupIssueKind, int> IssueCounts { get; init; } =
        new Dictionary<CleanupIssueKind, int>();
}

public sealed record CleanupResult(IReadOnlyList<TargetResult> Targets, bool Canceled = false, bool Applied = false)
{
    // The CLI still signals incomplete deletion. The desktop can distinguish routine skips.
    public int ExitCode => Canceled ? 3 :
        Targets.All(target => target.Warnings == 0) ? 0 :
        Targets.Any(target => Applied
            ? target.DeletedFiles > 0 || target.DeletedDirectories > 0
            : target.Files > 0) ? 2 : 1;
}

public sealed class CleanupPlan
{
    internal CleanupPlan(IReadOnlyList<TargetPlan> targets, bool previewOnly = false)
    {
        Targets = targets;
        PreviewOnly = previewOnly;
    }

    internal bool PreviewOnly { get; }
    internal IEnumerable<CleanupEntry> Entries => Targets.SelectMany(t => t.Files.Concat(t.Folders));

    internal IReadOnlyList<TargetPlan> Targets { get; }
    public CleanupResult Preview => new(Targets.Select(target => target.Result()).ToArray());
    public long DirectoryCount => Targets.Sum(target => (long)target.Folders.Count);
    public bool CanClean => Targets.Any(target => target.Files.Count > 0 || target.Folders.Count > 0);

    public IEnumerable<PreviewFile> FilesFor(string targetId) =>
        Targets.Where(t => t.Target.Id == targetId).SelectMany(t => t.Files)
            .Select(entry => entry.Info);

    // Resolve protections against the same handle snapshots used to approve deletion.
    public HashSet<string> ProtectedEntries(ProtectionPolicy policy, DateTime utcNow)
    {
        var roots = policy.Paths.Select(Path.TrimEndingDirectorySeparator).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new HashSet<string>(StringComparer.Ordinal);
        long cutoff = policy.Days > 0 ? utcNow.AddDays(-policy.Days).ToFileTimeUtc() : long.MaxValue;
        foreach (var target in Targets)
        foreach (var entry in target.Files.Concat(target.Folders))
        {
            if (policy.Days > 0 && (entry.Info.WrittenFileTime >= cutoff || entry.Info.WrittenFileTime <= 0))
            {
                result.Add(entry.Path);
                continue;
            }
            if (roots.Count == 0) continue;
            for (string? path = entry.Path; path != null; path = Path.GetDirectoryName(path))
            {
                if (!roots.Contains(path)) continue;
                result.Add(entry.Path);
                break;
            }
        }
        return result;
    }

    // Filtering can only narrow a scan. Keep the original root and entry snapshots for deletion.
    public CleanupPlan ExcludingFiles(IReadOnlySet<string> excluded)
    {
        if (excluded.Count == 0) return this;
        var keptFolders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in Targets)
        {
            foreach (var file in target.Files.Concat(target.Folders))
            {
                if (!excluded.Contains(file.Path)) continue;
                string? parent = Path.GetDirectoryName(file.Path);
                while (parent != null && keptFolders.Add(parent))
                    parent = Path.GetDirectoryName(parent);
            }
        }

        var filtered = new List<TargetPlan>(Targets.Count);
        foreach (var target in Targets)
        {
            var copy = new TargetPlan(target.Target) { Root = target.Root, Missing = target.Missing };
            copy.Diagnostics = new(target.Diagnostics);
            foreach (var file in target.Files)
            {
                if (excluded.Contains(file.Path)) continue;
                copy.Files.Add(file);
                copy.Bytes += file.Info.Bytes;
            }
            // Clearing every file in a category also opts out of its empty folders.
            if (target.Files.Count == 0 || copy.Files.Count != 0)
                copy.Folders.AddRange(target.Folders.Where(folder => !keptFolders.Contains(folder.Path) && !excluded.Contains(folder.Path)));
            filtered.Add(copy);
        }
        if (filtered.All(target => target.Files.Count == 0) && Targets.Any(target => target.Files.Count > 0))
            foreach (var target in filtered) target.Folders.Clear();
        return new(filtered, PreviewOnly);
    }
}

internal sealed record CleanupEntry(PreviewFile Info, SafeCleanupFile.Snapshot? Identity)
{
    internal CleanupEntry(string path, SafeCleanupFile.Snapshot identity)
        : this(new PreviewFile(path, identity.Length, identity.WrittenFileTime), identity) { }

    internal string Path => Info.Path;
}

// Keep full counts even when the path sample is capped. An inaccessible or redirected
// cleanup root always needs attention, unlike an individual entry inside that root.
internal sealed class CleanupDiagnostics
{
    internal Dictionary<CleanupIssueKind, int> Counts { get; }
    internal List<CleanupIssue> Sample { get; }
    internal int Skipped { get; private set; }

    internal CleanupDiagnostics(TargetResult source)
    {
        Counts = new(source.IssueCounts);
        Sample = new(source.Issues);
        Skipped = source.Skipped;
    }

    internal CleanupDiagnostics(CleanupDiagnostics? source = null)
    {
        Counts = source == null ? [] : new(source.Counts);
        Sample = source == null ? [] : new(source.Sample);
        Skipped = source?.Skipped ?? 0;
    }

    internal void Add(CleanupIssue issue, bool root = false)
    {
        Counts[issue.Kind] = Counts.GetValueOrDefault(issue.Kind) + 1;
        if (!root && issue.Kind is CleanupIssueKind.Missing or CleanupIssueKind.Busy or
            CleanupIssueKind.ReparsePoint or CleanupIssueKind.NotEmpty or CleanupIssueKind.AccessDenied)
            Skipped++;
        if (Sample.Count < 20) Sample.Add(issue);
    }
}

internal sealed class TargetPlan(CleanupTarget target)
{
    public CleanupTarget Target { get; } = target;
    public SafeCleanupFile.Snapshot? Root { get; set; }
    public List<CleanupEntry> Files { get; } = [];
    public List<CleanupEntry> Folders { get; } = [];
    public CleanupDiagnostics Diagnostics { get; set; } = new();
    public bool Missing { get; set; }
    public long Bytes { get; set; }

    public TargetResult Result(int deletedFiles = 0, long deletedBytes = 0, int deletedDirectories = 0,
        CleanupDiagnostics? run = null)
    {
        var summary = run ?? Diagnostics;
        return new(Target.Id, Files.Count, Bytes, deletedFiles, deletedBytes, deletedDirectories,
            summary.Counts.Values.Sum(), Missing, summary.Sample.AsReadOnly())
        {
            Skipped = summary.Skipped,
            IssueCounts = summary.Counts.AsReadOnly()
        };
    }
}

public sealed class CleanupEngine
{
    private static readonly EnumerationOptions Enumeration = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false
    };

    public CleanupPlan Analyze(IEnumerable<CleanupTarget> targets, CancellationToken cancellation = default,
        IProgress<CleanupProgress>? progress = null)
    {
        var selected = targets.ToArray();
        if (selected.Length == 0)
            throw new ArgumentException("Select at least one cleanup target.", nameof(targets));

        var plans = new List<TargetPlan>(selected.Length);
        // Temp paths can overlap optional caches. Claim every entry only once per plan.
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        foreach (CleanupTarget target in selected)
        {
            if (TryNormalizeTarget(target.Path, out string root))
                claimed.Add(root);
        }
        for (int index = 0; index < selected.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var target = new TargetPlan(selected[index]);
            int targetIndex = index + 1;
            progress?.Report(new(target.Target.Id, targetIndex, selected.Length, 0));
            AnalyzeTarget(target, claimed, cancellation, entries =>
                progress?.Report(new(target.Target.Id, targetIndex, selected.Length, entries)));
            plans.Add(target);
        }
        return new(plans);
    }

    private static void AnalyzeTarget(TargetPlan target, HashSet<string> claimed, CancellationToken cancellation,
        Action<long> report)
    {
        string path = target.Target.Path;
        if (!TryNormalizeTarget(path, out string root))
        {
            target.Diagnostics.Add(new(CleanupIssueKind.Error, path, "The cleanup root is invalid or too broad."));
            return;
        }

        if (target.Target.ReservedRoots.Any(reserved => IsSameOrParent(root, reserved)))
        {
            target.Diagnostics.Add(new(CleanupIssueKind.OverlappingRoot, path,
                "The temporary folder contains or matches a reserved cleanup or log folder."));
            return;
        }

        var next = new Stack<(string Path, SafeCleanupFile.Snapshot? Expected)>();
        next.Push((root, null));
        var timer = Stopwatch.StartNew();
        long entries = 0;
        while (next.TryPop(out var folder))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                using var guard = SafeCleanupFile.GuardDirectory(folder.Path, root, target.Root);
                if (folder.Expected is null)
                    target.Root = guard.Snapshot;
                else if (!folder.Expected.Matches(guard.Snapshot))
                {
                    target.Diagnostics.Add(new(CleanupIssueKind.Changed, folder.Path, "Directory changed during analysis."));
                    continue;
                }

                foreach (FileSystemInfo item in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos("*", Enumeration))
                {
                    cancellation.ThrowIfCancellationRequested();
                    entries++;
                    if (timer.ElapsedMilliseconds >= 125)
                    {
                        report(entries);
                        timer.Restart();
                    }

                    try
                    {
                        FileAttributes attributes = item.Attributes;
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            target.Diagnostics.Add(new(CleanupIssueKind.ReparsePoint, item.FullName, "Directory or file redirects elsewhere."));
                            continue;
                        }

                        bool isDirectory = (attributes & FileAttributes.Directory) != 0;
                        if (target.Target.Pattern is { } pattern &&
                            (isDirectory || !FileSystemName.MatchesSimpleExpression(pattern, item.Name)))
                            continue;

                        var snapshot = SafeCleanupFile.ReadEntry(item.FullName);
                        if (snapshot.IsDirectory != isDirectory)
                        {
                            target.Diagnostics.Add(new(CleanupIssueKind.Changed, item.FullName, "Entry type changed during analysis."));
                            continue;
                        }

                        if (isDirectory)
                        {
                            next.Push((item.FullName, snapshot));
                            if (claimed.Add(item.FullName))
                                target.Folders.Add(new(item.FullName, snapshot));
                        }
                        else if (claimed.Add(item.FullName))
                        {
                            target.Files.Add(new(item.FullName, snapshot));
                            target.Bytes += snapshot.Length;
                        }
                    }
                    catch (Exception error) when (IsFileError(error))
                    {
                        target.Diagnostics.Add(DescribeError(item.FullName, error));
                    }
                }
            }
            catch (Win32Exception error) when (folder.Expected is null && error.NativeErrorCode is 2 or 3)
            {
                target.Missing = true;
            }
            catch (Exception error) when (IsFileError(error))
            {
                target.Diagnostics.Add(DescribeError(folder.Path, error), root: folder.Expected is null);
            }
        }
        report(entries);
    }

    public CleanupResult Clean(CleanupPlan plan, CancellationToken cancellation = default,
        IProgress<CleanupProgress>? progress = null)
    {
        if (plan.PreviewOnly) throw new InvalidOperationException("A remote preview cannot authorize local deletion.");
        var results = new List<TargetResult>(plan.Targets.Count);
        for (int index = 0; index < plan.Targets.Count; index++)
        {
            if (cancellation.IsCancellationRequested)
                break;

            TargetPlan target = plan.Targets[index];
            var diagnostics = new CleanupDiagnostics(target.Diagnostics);
            int files = 0, directories = 0;
            long bytes = 0, processed = 0;
            var timer = Stopwatch.StartNew();
            progress?.Report(new(target.Target.Id, index + 1, plan.Targets.Count, processed));
            foreach (CleanupEntry entry in target.Files.Concat(Enumerable.Reverse(target.Folders)))
            {
                if (cancellation.IsCancellationRequested)
                    break;
                try
                {
                    var snapshot = entry.Identity ?? throw new InvalidOperationException("Missing local file identity.");
                    bytes += SafeCleanupFile.DeleteEntry(entry.Path, snapshot, target.Target.Path, target.Root);
                    if (snapshot.IsDirectory)
                        directories++;
                    else
                        files++;
                }
                catch (Exception error) when (IsFileError(error))
                {
                    diagnostics.Add(DescribeError(entry.Path, error));
                }

                processed++;
                if (timer.ElapsedMilliseconds >= 125)
                {
                    progress?.Report(new(target.Target.Id, index + 1, plan.Targets.Count, processed));
                    timer.Restart();
                }
            }
            results.Add(target.Result(files, bytes, directories, diagnostics));
        }
        return new(results.AsReadOnly(), cancellation.IsCancellationRequested, Applied: true);
    }

    private static bool TryNormalizeTarget(string path, out string root)
    {
        root = string.Empty;
        if (!Path.IsPathFullyQualified(path) || path.Length < 3 || path[1] != ':' || path.IndexOf(':', 2) >= 0)
            return false;
        try
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (root == Path.GetPathRoot(root) || IsSameOrParent(root, AppContext.BaseDirectory))
                return false;

            string[] protectedFolders =
            [
                CleanupCatalog.KnownFolder(Environment.SpecialFolder.Windows),
                CleanupCatalog.KnownFolder(Environment.SpecialFolder.ProgramFiles),
                CleanupCatalog.KnownFolder(Environment.SpecialFolder.ApplicationData),
                CleanupCatalog.KnownFolder(Environment.SpecialFolder.UserProfile),
                CleanupCatalog.KnownFolder(Environment.SpecialFolder.LocalApplicationData),
                CleanupCatalog.KnownFolder(Environment.SpecialFolder.CommonApplicationData),
                CleanupCatalog.KnownFolder(Environment.SpecialFolder.DesktopDirectory),
                CleanupCatalog.KnownFolder(Environment.SpecialFolder.MyDocuments)
            ];
            foreach (string protectedFolder in protectedFolders)
            {
                if (IsSameOrParent(root, protectedFolder))
                    return false;
            }
            // ProgramFilesX86 can be unavailable on 32-bit Windows.
            string x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolderOption.DoNotVerify);
            return string.IsNullOrEmpty(x86) || !IsSameOrParent(root, x86);
        }
        catch (Exception error) when (IsFileError(error) || error is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool IsSameOrParent(string parent, string path) =>
        string.Equals(path.TrimEnd('\\'), parent, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);

    private static bool IsFileError(Exception error) =>
        error is IOException or UnauthorizedAccessException or Win32Exception;

    private static CleanupIssue DescribeError(string path, Exception error)
    {
        CleanupIssueKind kind = error is Win32Exception native ? native.NativeErrorCode switch
        {
            2 or 3 => CleanupIssueKind.Missing,
            5 => CleanupIssueKind.AccessDenied,
            32 or 33 => CleanupIssueKind.Busy,
            145 => CleanupIssueKind.NotEmpty,
            _ => CleanupIssueKind.Error
        } : error is UnauthorizedAccessException ? CleanupIssueKind.AccessDenied
            : error.Message.Contains("reparse point", StringComparison.OrdinalIgnoreCase)
            ? CleanupIssueKind.ReparsePoint
            : error.Message.Contains("changed", StringComparison.OrdinalIgnoreCase)
                ? CleanupIssueKind.Changed
                : CleanupIssueKind.Error;
        return new(kind, path, error.Message);
    }
}
