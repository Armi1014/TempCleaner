#nullable enable
using System.Security.Principal;

namespace TempCleaner;

public sealed record CleanupTarget(string Id, string English, string Hungarian, string Path,
    bool SelectedByDefault = false, string? Pattern = null)
{
    internal IReadOnlyList<string> ReservedRoots { get; init; } = [];
}

public static class CleanupCatalog
{
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static IReadOnlyList<CleanupTarget> GetTargets(bool system)
    {
        string windows = KnownFolder(Environment.SpecialFolder.Windows);
        string local = KnownFolder(Environment.SpecialFolder.LocalApplicationData);
        string common = KnownFolder(Environment.SpecialFolder.CommonApplicationData);
        CleanupTarget[] systemTargets =
        [
            new("system-temp", "Windows temporary files", "Windows ideiglenes fájlok", Path.Combine(windows, "Temp")),
            new("update-cache", "Windows Update downloads", "Windows Update letöltések", Path.Combine(windows, @"SoftwareDistribution\Download")),
            new("minidumps", "Windows crash dumps", "Windows összeomlási mentések", Path.Combine(windows, "Minidump")),
            new("delivery-cache", "Delivery Optimization cache", "Kézbesítésoptimalizálási gyorsítótár", Path.Combine(common, @"Microsoft\Windows\DeliveryOptimization\Cache")),
            new("system-wer-queue", "System error report queue", "Rendszerhibajelentések várólistája", Path.Combine(common, @"Microsoft\Windows\WER\ReportQueue")),
            new("system-wer-archive", "Archived system error reports", "Archivált rendszerhibajelentések", Path.Combine(common, @"Microsoft\Windows\WER\ReportArchive"))
        ];
        if (system)
            return systemTargets;

        CleanupTarget[] caches =
        [
            new("internet-cache", "Windows internet cache", "Windows internetes gyorsítótár", Path.Combine(local, @"Microsoft\Windows\INetCache"), true),
            new("thumbnails", "Explorer thumbnail cache", "Intéző bélyegkép-gyorsítótára", Path.Combine(local, @"Microsoft\Windows\Explorer"), Pattern: "thumbcache*.db"),
            new("shader-cache", "DirectX shader cache", "DirectX shader-gyorsítótár", Path.Combine(local, "D3DSCache")),
            new("user-wer-queue", "User error report queue", "Felhasználói hibajelentések várólistája", Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue")),
            new("user-wer-archive", "Archived user error reports", "Archivált felhasználói hibajelentések", Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"))
        ];

        var apps = ApplicationCaches(local, KnownFolder(Environment.SpecialFolder.ApplicationData));

        // TEMP/TMP is configurable. Even unselected targets must retain their own rules.
        var temp = new CleanupTarget("user-temp", "Temporary files", "Ideiglenes fájlok", Path.GetTempPath(), true)
        {
            ReservedRoots = caches.Concat(systemTargets).Concat(apps).Select(target => target.Path)
                .Append(CleanupLog.DirectoryPath).Append(Path.GetDirectoryName(CleanupLog.DirectoryPath)!).ToArray()
        };
        return [temp, .. caches, .. apps.Where(app => Directory.Exists(app.Path))];
    }

    // Only the flat HTTP cache. Never descend into profiles, storage or session folders.
    internal static CleanupTarget[] ApplicationCaches(string local, string roaming)
    {
        static CleanupTarget Cache(string id, string name, string root, string profile) =>
            new("app-" + id, name, name, Path.Combine(root, profile, "Cache", "Cache_Data"), Pattern: "*");
        return
        [
            Cache("chrome", "Google Chrome", local, @"Google\Chrome\User Data\Default"),
            Cache("edge", "Microsoft Edge", local, @"Microsoft\Edge\User Data\Default"),
            Cache("brave", "Brave", local, @"BraveSoftware\Brave-Browser\User Data\Default"),
            Cache("discord", "Discord", roaming, "discord"),
            Cache("vscode", "Visual Studio Code", roaming, "Code"),
            Cache("slack", "Slack", roaming, "Slack")
        ];
    }

    internal static string KnownFolder(Environment.SpecialFolder folder)
    {
        string path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        return string.IsNullOrWhiteSpace(path)
            ? throw new IOException($"Windows did not provide the {folder} folder.")
            : path;
    }
}
