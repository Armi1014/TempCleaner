using System.ComponentModel;

namespace TempCleaner;

internal sealed class TargetRow : INotifyPropertyChanged
{
    private readonly Action changed;
    private readonly string description;
    private readonly string runningHint;
    private bool running;
    private bool selected;
    private string outcome = "";
    private string issues = "";
    private bool paths;

    public TargetRow(CleanupTarget target, bool hu, Action changed, bool? initialSelection = null, string language = "en")
    {
        Target = target;
        this.changed = changed;
        selected = initialSelection ?? target.SelectedByDefault;
        string T(string h, string e) => Words.Get(hu ? "hu" : language, h, e);
        runningHint = T("Webes gyorsítótár · Előbb zárd be az alkalmazást", "Web cache · Close the app first");
        (Name, description, Color, Symbol) = target.Id switch
        {
            "user-temp" or "system-temp" => (T(target.Hungarian, target.English),
                T("Alkalmazások átmeneti adatai", "Temporary data left by applications"),
                "#B39AFF", "M3,7 V5 Q3,3 5,3 H10 L13,6 H20 Q22,6 22,8 V18 Q22,20 20,20 H5 Q3,20 3,18 Z M3,10 H22"),
            "internet-cache" => (T("Internetes gyorsítótár", "Internet cache"),
                T("A Windows által tárolt webes tartalmak", "Web content cached by Windows"),
                "#78C6FF", "M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M2,12 H22 M12,2 C6,7 6,17 12,22 C18,17 18,7 12,2"),
            "thumbnails" => (T("Bélyegképek", "Thumbnails"),
                T("Az Intézőben megjelenő előnézetek", "File previews shown in Explorer"),
                "#F69ED8", "M5,3 H19 Q22,3 22,6 V18 Q22,21 19,21 H5 Q2,21 2,18 V6 Q2,3 5,3 Z M3,18 L9,12 13,16 17,11 22,16 M16,7 A1.5,1.5 0 1 0 16,10 A1.5,1.5 0 1 0 16,7"),
            "shader-cache" => (T("DirectX gyorsítótár", "DirectX shader cache"),
                T("Játékok és alkalmazások árnyalói", "Compiled shaders for games and apps"),
                "#6CDEC6", "M12,1 L22,6 V18 L12,23 2,18 V6 Z M2,6 L12,11 22,6 M12,11 V23"),
            "user-wer-queue" or "system-wer-queue" => (T("Függő hibajelentések", "Pending error reports"),
                T("Küldésre váró diagnosztikai adatok", "Diagnostics waiting to be sent"),
                "#FFBF89", "M12,2 Q13,2 14,4 L22,18 Q23,21 20,21 H4 Q1,21 2,18 L10,4 Q11,2 12,2 Z M12,9 V14 M12,17 V17.4"),
            "user-wer-archive" or "system-wer-archive" => (T("Archivált hibajelentések", "Archived error reports"),
                T("Korábbi hibák mentett adatai", "Saved diagnostics from earlier errors"),
                "#98A8FF", "M2,3 H22 V8 H2 Z M4,8 V21 H20 V8 M9,12 H15"),
            "update-cache" => (T(target.Hungarian, target.English),
                T("A frissítések letöltött fájljai", "Downloaded Windows update files"),
                "#78C6FF", "M12,2 V16 M6,10 L12,16 18,10 M3,16 V21 H21 V16"),
            "minidumps" => (T("Összeomlási mentések", "Crash dumps"),
                T("A Windows hibakeresési fájljai", "Windows debugging data"),
                "#F69ED8", "M4,2 H15 L20,7 V22 H4 Z M14,2 V8 H20 M8,13 H16 M8,17 H12"),
            "delivery-cache" => (T("Frissítések megosztása", "Delivery Optimization"),
                T("Más gépekkel megosztható frissítési adatok", "Update data cached for sharing"),
                "#6CDEC6", "M2,8 H21 L16,3 M22,16 H3 L8,21"),
            _ when target.Id.StartsWith("app-") => (target.English,
                T("Webes gyorsítótár", "Web cache"),
                target.Id switch
                {
                    "app-chrome" => "#FFBC6C", "app-edge" => "#64DACF", "app-vscode" => "#73BDFF",
                    "app-brave" => "#FF917B", "app-discord" => "#99A1FF", _ => "#ED9EC3"
                },
                "M4,3 H20 Q22,3 22,5 V19 Q22,21 20,21 H4 Q2,21 2,19 V5 Q2,3 4,3 Z M2,9 H22 M6,6 H7 M10,6 H11 M8,15 H16"),
            _ => (T(target.Hungarian, target.English), target.Path, "#B39AFF", "M2,2 H22 V22 H2 Z")
        };
        Help = target.Id switch
        {
            "shader-cache" => T("Az első játékindításkor akadozhat a kép.", "Games may stutter while shaders rebuild."),
            "thumbnails" => T("Az Intéző újra létrehozza az előnézeteket.", "Explorer will rebuild previews."),
            "user-temp" or "system-temp" => T("Zárd be a futó programokat. Ellenőrizd az automatikus mentéseket.", "Close open apps and check for autosaves."),
            "update-cache" or "delivery-cache" => T("Új letöltésre lehet szükség. Frissítés közben hagyd ki.", "May require another download. Skip while updating."),
            "internet-cache" => T("Az oldalak első betöltése lassabb lehet.", "Pages may load more slowly at first."),
            _ when target.Id.StartsWith("app-") => T("Csak webes gyorsítótár. A bejelentkezéseket nem érinti.", "Only cached web resources. Sign-ins are outside this folder."),
            _ => T("Hibakereséshez még szükség lehet rá.", "Keep if you are troubleshooting a crash.")
        };
    }

    public string Help { get; }

    public CleanupTarget Target { get; }
    public string Name { get; }
    public string Symbol { get; }
    public string Color { get; }
    public string Size { get; private set; } = "";
    public string Subtitle => paths ? Target.Path : outcome.Length > 0 ? outcome : running ? runningHint : description;
    internal void SetRunning(bool value)
    {
        if (running == value) return;
        running = value;
        PropertyChanged?.Invoke(this, new(nameof(Subtitle)));
    }
    public string Details => string.Join(Environment.NewLine, new[] { Help, Target.Path, outcome, issues }.Where(s => s.Length > 0));
    public bool HasWarnings { get; private set; }
    public bool Selected
    {
        get => selected;
        set
        {
            if (selected == value) return;
            selected = value;
            PropertyChanged?.Invoke(this, new(nameof(Selected)));
            changed();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public void ShowPaths(bool value)
    {
        paths = value;
        PropertyChanged?.Invoke(this, new(nameof(Subtitle)));
    }

    public void SetOutcome(string size = "", string note = "", string details = "", bool warning = false)
    {
        Size = size;
        outcome = note;
        issues = details;
        HasWarnings = warning;
        PropertyChanged?.Invoke(this, new(string.Empty));
    }
}
