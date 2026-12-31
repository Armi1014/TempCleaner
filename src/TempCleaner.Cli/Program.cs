using System.Text.Json;
using TempCleaner;

const string Help = """
    TempCleaner.Cli --analyze [--system] [--targets ID,ID] [--json]
    TempCleaner.Cli --clean --yes [--system] [--targets ID,ID] [--json]
    TempCleaner.Cli --list [--system]

    By default analysis uses the basic user targets. System cleaning requires
    an elevated console and explicit target IDs. Ctrl+C cancels the operation.
    Exit codes: 0 success, 1 failure, 2 partial result, 3 canceled.
    """;

if (args.Length == 0 || args.SequenceEqual(["--help"]))
{
    Console.WriteLine(Help);
    return 0;
}

try
{
    var switches = new HashSet<string>(StringComparer.Ordinal);
    string[]? ids = null;
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--targets" && ids is null && i + 1 < args.Length)
            ids = args[++i].Split(',', StringSplitOptions.TrimEntries);
        else if (args[i] is not ("--analyze" or "--clean" or "--yes" or "--system" or "--json" or "--list")
                 || !switches.Add(args[i]))
            throw new ArgumentException($"Unknown or repeated argument: {args[i]}");
    }

    bool system = switches.Contains("--system");
    bool clean = switches.Contains("--clean");
    bool analyze = switches.Contains("--analyze");
    bool list = switches.Contains("--list");
    bool json = switches.Contains("--json");
    if ((clean ? 1 : 0) + (analyze ? 1 : 0) + (list ? 1 : 0) != 1 ||
        clean != switches.Contains("--yes") || (list && ids is not null))
        throw new ArgumentException("Choose one operation. Cleaning requires explicit --yes.");

    var catalog = CleanupCatalog.GetTargets(system);
    if (list)
    {
        if (json)
            Console.WriteLine(JsonSerializer.Serialize(catalog));
        else
            foreach (CleanupTarget target in catalog)
                Console.WriteLine($"{target.Id,-20} {target.English}");
        return 0;
    }

    if (system && (!CleanupCatalog.IsAdministrator() || ids is null))
        throw new ArgumentException("System targets need an elevated console and explicit --targets.");

    var selected = ids is null
        ? catalog.Where(target => target.SelectedByDefault).ToArray()
        : ids.Distinct(StringComparer.OrdinalIgnoreCase).Select(id =>
            catalog.FirstOrDefault(target => target.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown target: {id}")).ToArray();

    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    Console.CancelKeyPress += onCancel;
    try
    {
        var engine = new CleanupEngine();
        CleanupPlan plan = engine.Analyze(selected, cancellation.Token);
        var protections = ProtectionPolicy.Load(ProtectionPolicy.FilePath);
        plan = plan.ExcludingFiles(plan.ProtectedEntries(protections, DateTime.UtcNow));
        CleanupResult result = clean ? engine.Clean(plan, cancellation.Token) : plan.Preview;
        if (json)
            Console.WriteLine(JsonSerializer.Serialize(result));
        else
            foreach (TargetResult target in result.Targets)
            {
                Console.WriteLine($"{target.Id}: {target.Files} files, {target.Bytes:N0} bytes estimated, " +
                    $"{target.DeletedFiles} files and {target.DeletedBytes:N0} bytes removed, " +
                    $"{target.Warnings} warnings{(target.Missing ? " (folder absent)" : "")}");
                foreach (var issue in target.Issues.Where(issue => issue.Kind == CleanupIssueKind.OverlappingRoot))
                    Console.Error.WriteLine($"{target.Id}: {issue.Detail}");
            }

        try
        {
            string log = CleanupLog.Save(result, dryRun: !clean);
            Console.Error.WriteLine($"Log: {log}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not write the log: {error.Message}");
        }
        return result.ExitCode;
    }
    finally
    {
        Console.CancelKeyPress -= onCancel;
    }
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Analysis canceled.");
    return 3;
}
catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
