#nullable enable
using System.Text.Json;

namespace TempCleaner;

public static class CleanupLog
{
    public static string DirectoryPath =>
        Path.Combine(CleanupCatalog.KnownFolder(Environment.SpecialFolder.LocalApplicationData), "TempCleaner", "Logs");

    public static string Save(CleanupResult result, bool dryRun)
    {
        Directory.CreateDirectory(DirectoryPath);
        var timestamp = DateTimeOffset.UtcNow;
        string path = Path.Combine(DirectoryPath, $"cleanup_{timestamp:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid():N}.json");
        using var stream = new FileStream(path, FileMode.CreateNew);
        JsonSerializer.Serialize(stream, new { timestamp, dryRun, result },
            new JsonSerializerOptions { WriteIndented = true });
        return path;
    }
}
