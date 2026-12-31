#nullable enable
using System.Text.Json;

namespace TempCleaner;

public sealed record ProtectionPolicy(int Days, string[] Paths)
{
    public static string FilePath => Path.Combine(Path.GetDirectoryName(CleanupLog.DirectoryPath)!, "protection.json");

    public static ProtectionPolicy Load(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 4_194_304) throw new InvalidDataException();
            var value = JsonSerializer.Deserialize<ProtectionPolicy>(stream);
            if (value is not { Days: 0 or 1 or 7, Paths: not null } ||
                value.Paths.Any(p => string.IsNullOrWhiteSpace(p) || !Path.IsPathFullyQualified(p) ||
                    p.StartsWith(@"\\?\") || p.StartsWith(@"\\.\") || p != Path.GetFullPath(p)))
                throw new InvalidDataException();
            return value;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(0, []);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            throw new IOException("Cannot read file protection settings. Check protection.json before cleaning.", e);
        }
    }

    // Check for concurrent edits under a short lock. Never discard newer exclusions.
    public void Save(string path, ProtectionPolicy expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var current = Load(path);
        if (current.Days != expected.Days || !current.Paths.SequenceEqual(expected.Paths))
            throw new IOException("Protection settings changed in another window. Reopen settings.");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew))
                JsonSerializer.Serialize(stream, this);
            _ = Load(temp);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
