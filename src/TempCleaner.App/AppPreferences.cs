using System.IO;
using System.Text.Json;

namespace TempCleaner;

internal sealed record AppPreferences(string Language = "en", bool Animations = true)
{
    public string Theme { get; init; } = "Nebula";
    public bool GentleAge { get; init; }
    public bool Tray { get; init; }
    public bool Updates { get; init; } = true;
    public bool ShowPaths { get; init; }
    public string Mode { get; init; } = "Recommended";
    public string[]? Selected { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public bool Maximized { get; init; }
    public DateTime LastCheck { get; init; }
    public string? Available { get; init; }

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "TempCleaner", "preferences.json");

    internal static AppPreferences Load(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length <= 4096 && JsonSerializer.Deserialize<AppPreferences>(file) is { Language: "hu" or "en" or "es" or "de" } prefs)
                return prefs with
                {
                    Theme = prefs.Theme is "Ocean" or "Aurora" or "Sunset" or "Obsidian" ? prefs.Theme : "Nebula",
                    Mode = prefs.Mode is "Gentle" or "Deep" or "Custom" ? prefs.Mode : "Recommended"
                };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // Missing, unreadable or damaged preferences must not block startup.
        }
        return new();
    }

    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                JsonSerializer.Serialize(file, this);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
