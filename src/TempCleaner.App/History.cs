using System.IO;
using System.Text.Json;

namespace TempCleaner;

internal static class CleanupFeedback
{
    internal static OrbState State(CleanupResult result)
    {
        if (result.Canceled) return OrbState.Canceled;
        bool removed = result.Targets.Any(t => t.DeletedFiles > 0 || t.DeletedDirectories > 0);
        if (result.Targets.Any(t => t.Errors > 0))
            return removed ? OrbState.Partial : OrbState.Attention;
        return removed ? OrbState.Complete : OrbState.Preview;
    }
}

internal sealed record History(DateTimeOffset When, long Bytes, long Files, int ExitCode,
    long Skipped = 0, bool RoutineOnly = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool Successful => ExitCode == 0 || (RoutineOnly && ExitCode == 2);
    internal static History[] Load(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 1_000_000) throw new InvalidDataException();
            var entries = JsonSerializer.Deserialize<History[]>(stream);
            if (entries == null || entries.Length > 1000 ||
                entries.Any(h => h is null || h.Bytes < 0 || h.Files < 0 || h.Files > int.MaxValue * 32L))
                throw new InvalidDataException();
            return entries;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            throw new IOException("Cannot read cleanup history.", e);
        }
    }

    internal static bool Record(string path, CleanupResult result)
    {
        if (!result.Applied) return true;
        var run = new History(DateTimeOffset.UtcNow, result.Targets.Sum(t => t.DeletedBytes),
            result.Targets.Sum(t => (long)t.DeletedFiles), result.ExitCode, result.Targets.Sum(t => (long)t.Skipped),
            result.Targets.All(t => t.Errors == 0) && result.Targets.Any(t => t.Skipped > 0));
        return Save(path, run);
    }

    internal static bool Save(string path, History? run)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            History[] entries = run == null ? [] : [run, .. Load(path).Take(999)];
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew))
                    JsonSerializer.Serialize(stream, entries);
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
