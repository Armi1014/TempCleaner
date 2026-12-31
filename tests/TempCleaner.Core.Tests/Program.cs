using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TempCleaner;

var engine = new CleanupEngine();
if (args is ["--benchmark", var fixture])
{
    var target = Target(fixture);
    var samples = new List<double>();
    CleanupPlan plan = engine.Analyze([target]);
    for (int i = 0; i < 5; i++)
    {
        var time = Stopwatch.StartNew();
        plan = engine.Analyze([target]);
        samples.Add(time.Elapsed.TotalMilliseconds);
    }
    string[] names = plan.Targets[0].Files.Select(entry => Path.GetRelativePath(fixture, entry.Path))
        .Order(StringComparer.Ordinal).ToArray();
    string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", names))));
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        samples,
        medianMs = samples.Order().ElementAt(2),
        files = names.Length,
        bytes = plan.Preview.Targets[0].Bytes,
        hash,
        peakMiB = Math.Round(Process.GetCurrentProcess().PeakWorkingSet64 / (1024d * 1024d), 1)
    }));
    return;
}

using var fixtureRoot = new TestDirectory();
string root = Directory.CreateDirectory(Path.Combine(fixtureRoot.Path, "target")).FullName;
string child = Directory.CreateDirectory(Path.Combine(root, "subfolder")).FullName;
string expected = Path.Combine(child, "scanned.tmp");
string changed = Path.Combine(child, "changed.tmp");
string replaced = Path.Combine(child, "replaced.tmp");
string locked = Path.Combine(child, "locked.tmp");
string late = Path.Combine(child, "late.tmp");
string outside = Directory.CreateDirectory(Path.Combine(fixtureRoot.Path, "outside")).FullName;
string protectedFile = Path.Combine(outside, "keep.tmp");
File.WriteAllText(expected, "1234");
File.WriteAllText(changed, "123456");
File.WriteAllText(replaced, "123456");
File.WriteAllText(locked, "12345678");
File.WriteAllText(protectedFile, "preserve");
fixtureRoot.CreateJunction(Path.Combine(child, "junction"), outside);

using (FileStream held = File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
{
    CleanupPlan plan = engine.Analyze([Target(root)]);
    Check(plan.Preview.Targets[0] is { Files: 4, Bytes: 24, Warnings: 1 } && plan.DirectoryCount == 1,
        "Preview counts candidate files and subfolders, excluding the root and junction.");
    Check(!plan.Preview.Applied && File.Exists(expected), "Preview never deletes entries.");

    File.WriteAllText(changed, "new content after analysis");
    File.Move(replaced, replaced + ".old");
    File.WriteAllText(replaced, "123456");
    File.WriteAllText(late, "created after analysis");
    CleanupResult report = engine.Clean(plan);
    Check(report.ExitCode == 2 && report.Targets[0] is { DeletedFiles: 1, DeletedBytes: 4 } &&
        report.Targets[0].Issues.Any(issue => issue.Kind == CleanupIssueKind.Busy), "Partial cleanup accounts only for successful removals.");
    Check(!File.Exists(expected) && File.Exists(late) && File.Exists(changed) && File.Exists(replaced)
        && File.Exists(locked) && File.Exists(protectedFile), "New, changed, replaced, locked and redirected files remain.");

    CleanupPlan lockedPlan = engine.Analyze([Target(child) with { Pattern = "locked.tmp" }]);
    Check(engine.Clean(lockedPlan).ExitCode == 1, "A complete deletion failure exits with 1.");
    Check(report.Targets[0].Errors >= 2 && report.Targets[0].Skipped >= 2,
        "Changed files need attention alongside locked files and redirects.");
    string available = Path.Combine(child, "available.tmp");
    File.WriteAllText(available, "ok");
    var mixed = engine.Analyze([Target(child) with { Pattern = "*.tmp" }]);
    var skipOthers = mixed.FilesFor("fixture").Where(f => f.Path != locked && f.Path != available)
        .Select(f => f.Path).ToHashSet();
    var run = engine.Clean(mixed.ExcludingFiles(skipOthers));
    Check(run.ExitCode == 2 && run.Targets[0] is { DeletedFiles: 1, Errors: 0, Skipped: 2 }
        && run.Targets[0].IssueCounts[CleanupIssueKind.Busy] == 1 &&
        run.Targets[0].IssueCounts[CleanupIssueKind.ReparsePoint] == 1 && File.Exists(locked),
        "Routine skips are counted separately without changing CLI exit codes or locked files.");
    Check(mixed.Preview.Targets[0] is { Skipped: 1, Errors: 0 }, "Applying a plan does not mutate scan counts.");
}

var tally = new CleanupDiagnostics();
for (int i = 0; i < 38; i++) tally.Add(new(CleanupIssueKind.Busy, "locked", ""));
tally.Add(new(CleanupIssueKind.AccessDenied, "protected", ""));
tally.Add(new(CleanupIssueKind.Error, "read error", ""));
var counts = new TargetPlan(Target(child)).Result(run: tally);
Check(counts is { Warnings: 40, Skipped: 39, Errors: 1, Issues.Count: 20 }
    && counts.IssueCounts[CleanupIssueKind.Error] == 1, "Errors after the path sample limit remain visible.");
tally.Add(new(CleanupIssueKind.AccessDenied, "root", ""), root: true);
Check(tally.Skipped == 39, "A denied root is never a routine skip.");

string thumbnails = Directory.CreateDirectory(Path.Combine(fixtureRoot.Path, "thumbnails")).FullName;
string thumbnail = Path.Combine(thumbnails, "thumbcache_1.db");
string other = Path.Combine(thumbnails, "other.db");
File.WriteAllText(thumbnail, "thumbnail");
File.WriteAllText(other, "unrelated");
var userTargets = CleanupCatalog.GetTargets(system: false);
var temp = userTargets.Single(target => target.Id == "user-temp");
Check(userTargets.Where(target => target != temp).Concat(CleanupCatalog.GetTargets(system: true))
        .All(target => temp.ReservedRoots.Contains(target.Path)) && temp.ReservedRoots.Contains(CleanupLog.DirectoryPath),
    "User temp reserves all other targets and logs, including unselected targets.");
var conflicting = temp with { Path = thumbnails + "\\", ReservedRoots = [thumbnails.ToUpperInvariant()] };
var blocked = engine.Analyze([conflicting]);
Check(!blocked.CanClean && blocked.Preview.ExitCode == 1 &&
    blocked.Preview.Targets[0].Issues.Single().Kind == CleanupIssueKind.OverlappingRoot,
    "A temp root matching an unselected cache is blocked regardless of casing and trailing separator.");
Check(!engine.Analyze([conflicting with { Path = fixtureRoot.Path }]).CanClean,
    "A temp root containing a reserved target is blocked.");
Check(engine.Analyze([conflicting with { ReservedRoots = [thumbnails + "-old"] }]).Preview.Targets[0].Files == 2,
    "A shared name prefix is not a folder overlap.");
var filtered = userTargets.Single(target => target.Id == "thumbnails") with { Path = thumbnails };
var combined = engine.Analyze([conflicting, filtered]);
Check(combined.Preview.ExitCode == 2 && combined.Preview.Targets[0].Files == 0 &&
    combined.Preview.Targets[1].Files == 1, "A blocked temp target cannot bypass the thumbnail filter.");
CleanupPlan thumbs = engine.Analyze([Target(thumbnails) with { Pattern = "thumbcache*.db" }]);
Check(thumbs.Preview.Targets[0].Files == 1, "Only the selected thumbnail filename pattern is included.");
using (var canceled = new CancellationTokenSource())
{
    canceled.Cancel();
    Check(engine.Clean(thumbs, canceled.Token).ExitCode == 3 && File.Exists(thumbnail), "Cancellation preserves pending files.");
    try
    {
        engine.Analyze([Target(thumbnails)], canceled.Token);
        throw new InvalidOperationException("Analysis ignored cancellation.");
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("PASS  Analysis observes cancellation.");
    }
}
Check(engine.Clean(thumbs).ExitCode == 0 && !File.Exists(thumbnail) && File.Exists(other),
    "Thumbnail cleanup preserves unrelated files.");
File.WriteAllText(thumbnail, "thumbnail");
Check(engine.Clean(engine.Analyze([filtered, conflicting])).ExitCode == 2 && !File.Exists(thumbnail) && File.Exists(other),
    "Explicit thumbnail cleanup preserves unrelated files with overlapping temp selected last.");

string missing = Path.Combine(fixtureRoot.Path, "absent");
Check(engine.Analyze([Target(missing)]).Preview.Targets[0].Missing, "Absent optional targets are reported.");
Check(engine.Analyze([Target(Path.GetPathRoot(fixtureRoot.Path)!)]).Preview.ExitCode == 1,
    "Drive roots fail closed.");
Check(engine.Analyze([Target(Path.Combine(child, "junction"))]).Preview.ExitCode == 1,
    "Junction targets fail closed.");
string overlap = Directory.CreateDirectory(Path.Combine(thumbnails, "subfolder")).FullName;
File.WriteAllText(Path.Combine(overlap, "fixture.txt"), "overlap");
CleanupPlan overlapping = engine.Analyze([Target(thumbnails), Target(overlap) with { Id = "nested" }]);
Check(overlapping.Preview.Targets.Sum(result => result.Files) == 2 &&
    engine.Clean(overlapping).ExitCode == 0 && Directory.Exists(overlap),
    "Overlapping targets count each path once and preserve selected roots.");
var emptyFolder = Directory.CreateDirectory(Path.Combine(overlap, "empty")).FullName;
var foldersOnly = engine.Analyze([Target(overlap)]);
Check(foldersOnly.CanClean && foldersOnly.DirectoryCount == 1 && foldersOnly.Preview.Targets.Single().Files == 0
    && engine.Clean(foldersOnly).Targets.Single().DeletedDirectories == 1 && !Directory.Exists(emptyFolder),
    "An empty subfolder is visible in the preview even when there are no files.");

string reviewRoot = Directory.CreateDirectory(Path.Combine(fixtureRoot.Path, "review")).FullName;
string keepDir = Directory.CreateDirectory(Path.Combine(reviewRoot, "nested", "recovery")).FullName;
string removeDir = Directory.CreateDirectory(Path.Combine(reviewRoot, "cache")).FullName;
string keep = Path.Combine(keepDir, "same.tmp");
string remove = Path.Combine(removeDir, "same.tmp");
File.WriteAllText(keep, "keep");
File.WriteAllText(remove, "delete");
var original = engine.Analyze([Target(reviewRoot)]);
Check(original.FilesFor("fixture").OrderBy(file => file.Bytes).SequenceEqual(
    new[] { new PreviewFile(keep, 4, File.GetLastWriteTimeUtc(keep).ToFileTimeUtc()),
        new PreviewFile(remove, 6, File.GetLastWriteTimeUtc(remove).ToFileTimeUtc()) }), "Review distinguishes identical names by full path.");
var none = original.ExcludingFiles(new HashSet<string> { keep, remove });
Check(!none.CanClean && none.DirectoryCount == 0 && none.Preview.Targets[0] is { Files: 0, Bytes: 0 },
    "Deselecting every file prevents folder cleanup.");
var selection = original.ExcludingFiles(new HashSet<string> { keep });
Check(original.Preview.Targets[0].Files == 2 && original.DirectoryCount == 3 && selection.DirectoryCount == 1
    && selection.Preview.Targets[0] is { Files: 1, Bytes: 6 }, "Exclusions adjust totals without mutating the scan.");
var chosen = engine.Clean(selection);
Check(chosen.ExitCode == 0 && chosen.Targets[0] is { DeletedFiles: 1, DeletedBytes: 6, DeletedDirectories: 1 }
    && File.Exists(keep) && !Directory.Exists(removeDir), "An excluded file protects its ancestors without false warnings.");
string edited = Path.Combine(reviewRoot, "edited.tmp");
File.WriteAllText(edited, "initial");
var stale = engine.Analyze([Target(reviewRoot)]);
File.WriteAllText(edited, "changed after analysis");
File.WriteAllText(Path.Combine(reviewRoot, "new.tmp"), "new");
var guarded = engine.Clean(stale.ExcludingFiles(new HashSet<string> { keep }));
Check(guarded.ExitCode == 1 && File.Exists(edited) && File.Exists(keep) && File.Exists(Path.Combine(reviewRoot, "new.tmp")),
    "Editing a selection never refreshes snapshots or includes later arrivals.");

string policyFile = Path.Combine(fixtureRoot.Path, "protection.json");
var policy = new ProtectionPolicy(1, [keepDir.ToUpperInvariant()]);
policy.Save(policyFile, ProtectionPolicy.Load(policyFile));
File.SetLastWriteTimeUtc(edited, DateTime.UtcNow.AddDays(-3));
File.SetLastWriteTimeUtc(keep, DateTime.UtcNow.AddDays(-5));
var withPolicy = engine.Analyze([Target(reviewRoot)]);
var protectedSet = withPolicy.ProtectedEntries(ProtectionPolicy.Load(policyFile), DateTime.UtcNow);
var effective = withPolicy.ExcludingFiles(protectedSet);
Check(effective.FilesFor("fixture").Single().Path == edited && engine.Clean(effective).ExitCode == 0 &&
    File.Exists(keep) && File.Exists(Path.Combine(reviewRoot, "new.tmp")), "Protected subtrees and recent files survive cleanup.");
bool rejected = false;
try { policy.Save(policyFile, new(0, [])); }
catch (IOException) { rejected = true; }
Check(rejected, "A stale editor cannot overwrite newer protections.");
File.WriteAllText(policyFile, "{}");
rejected = false;
try { ProtectionPolicy.Load(policyFile); }
catch (IOException) { rejected = true; }
Check(rejected, "Unreadable protection settings fail closed.");
foreach (var app in CleanupCatalog.ApplicationCaches(fixtureRoot.Path, fixtureRoot.Path))
{
    Directory.CreateDirectory(app.Path);
    string cookie = Path.GetFullPath(Path.Combine(app.Path, "..", "..", "Cookies"));
    string nested = Path.Combine(Directory.CreateDirectory(Path.Combine(app.Path, "nested")).FullName, "session");
    File.WriteAllText(cookie, "cookie");
    File.WriteAllText(nested, "session");
    File.WriteAllText(Path.Combine(app.Path, "cache"), "data");
    var cache = engine.Analyze([app]);
    Check(!app.SelectedByDefault && cache.DirectoryCount == 0 && cache.FilesFor(app.Id).Count() == 1 &&
        engine.Clean(cache).Targets[0].DeletedFiles == 1 && File.Exists(cookie) && File.Exists(nested),
        $"{app.Id} touches only direct cache files.");
}

static CleanupTarget Target(string path) => new("fixture", "Fixture", "Próba", path);

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
    Console.WriteLine($"PASS  {scenario}");
}

sealed class TestDirectory : IDisposable
{
    private readonly List<string> junctions = [];
    public string Path { get; } =
        Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tc_core_{Guid.NewGuid():N}")).FullName;

    public void CreateJunction(string junction, string target)
    {
        using Process process = Process.Start(new ProcessStartInfo(
            System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/d /c mklink /J \"{junction}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }) ?? throw new InvalidOperationException("Junction creation did not start.");
        string errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Could not create fixture junction: {errors}");
        junctions.Add(junction);
    }

    public void Dispose()
    {
        foreach (string junction in junctions)
            Directory.Delete(junction);
        Directory.Delete(Path, recursive: true);
    }
}
