using System.IO;
using System.Text.Json;

namespace TempCleaner;

internal sealed record History(DateTimeOffset When, long Bytes, long Files, int ExitCode)
{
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
            result.Targets.Sum(t => (long)t.DeletedFiles), result.ExitCode);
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
