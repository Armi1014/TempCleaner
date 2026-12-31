using System.ComponentModel;
using System.IO;

namespace TempCleaner;

internal sealed class ReviewCategory(
    TargetRow row, CleanupPlan scan, int fileCount, HashSet<string> excluded, bool hungarian, Action changed,
    HashSet<string>? locked = null, string language = "en")
    : INotifyPropertyChanged
{
    private FileChoice[]? all;
    private FileChoice[] matches = [];
    private string query = "";
    private bool expanded;

    public TargetRow Row => row;
    public bool CanExpand => fileCount > 0;
    private string T(string hu, string en) => Words.Get(hungarian ? "hu" : language, hu, en);
    public string SearchLabel => T("Keresés · név, mappa, .log", "Search name, folder or .log");
    public string EmptyLabel => T("Nincs találat", "No matching files");
    public string ToggleLabel => matches.All(f => !f.Editable || f.Selected)
        ? query.Length == 0 ? T("Kijelölés törlése", "Deselect all") : T("Találatok kihagyása", "Deselect matches")
        : query.Length == 0 ? T("Mind kijelölése", "Select all") : T("Találatok kijelölése", "Select matches");
    public string MatchLabel => $"{matches.Length:N0} / {fileCount:N0}";
    public bool CanToggle => matches.Any(f => f.Editable);
    public int Sort { get; set; }
    public string SortLabel => Sort switch
    {
        1 => T("Név A–Z", "Name A–Z"),
        2 => T("Legújabb elöl", "Newest first"),
        _ => T("Legnagyobb elöl", "Largest first")
    };
    public void NextSort()
    {
        Sort = (Sort + 1) % 3;
        Notify(nameof(SortLabel));
        Filter();
    }

    public bool HasMatches => matches.Length > 0;
    public IReadOnlyList<FileChoice> Matches => matches;
    public string Query
    {
        get => query;
        set
        {
            query = value;
            Filter();
        }
    }

    public bool Expanded
    {
        get => expanded;
        set
        {
            if (expanded == value || !CanExpand) return;
            expanded = value;
            if (expanded && all == null)
            {
                all = scan.FilesFor(row.Target.Id)
                    .Select(entry => new FileChoice(this, entry)).ToArray();
                Filter();
            }
            Notify(nameof(Expanded));
        }
    }

    private void Filter()
    {
        string term = query.Trim();
        IEnumerable<FileChoice> files = all ?? [];
        if (term.Length > 0)
            files = files.Where(file => term.StartsWith('.') && term.Length > 1
                ? file.Name.EndsWith(term, StringComparison.OrdinalIgnoreCase)
                : file.FullPath.Contains(term, StringComparison.OrdinalIgnoreCase));
        matches = (Sort switch
        {
            1 => files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase),
            2 => files.OrderByDescending(f => f.Written),
            _ => files.OrderByDescending(f => f.Bytes)
        }).ThenBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase).ToArray();
        Notify(nameof(Matches));
        Notify(nameof(CanToggle));
        Notify(nameof(MatchLabel));
        Notify(nameof(HasMatches));
        Notify(nameof(ToggleLabel));
    }

    public void ToggleMatches()
    {
        bool select = matches.Any(file => file.Editable && !file.Selected);
        foreach (var file in matches)
            file.SetSelected(select);
        SelectionChanged();
    }

    private void SelectionChanged()
    {
        Notify(nameof(ToggleLabel));
        changed();
    }

    private bool IsEditable(string path) => locked?.Contains(path) != true;
    private bool IsSelected(string path) => IsEditable(path) && !excluded.Contains(path);
    private bool SetSelected(string path, bool value) => value ? excluded.Remove(path) : excluded.Add(path);
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify(string name) => PropertyChanged?.Invoke(this, new(name));

    internal sealed class FileChoice(ReviewCategory category, PreviewFile entry) : INotifyPropertyChanged
    {
        public string FullPath => entry.Path;
        public bool Editable => category.IsEditable(FullPath);
        public string Actions => category.T("Fájlműveletek", "File actions");
        public long Written => entry.WrittenFileTime;
        public long Bytes => entry.Bytes;
        public string Info => FullPath + Environment.NewLine +
            (Written is > 0 and < 2650467743999999999 ? DateTime.FromFileTimeUtc(Written).ToLocalTime().ToString("g") : "");
        public string Name => Path.GetFileName(FullPath);
        public string Location
        {
            get
            {
                string folder = Path.GetDirectoryName(FullPath)!;
                string relative = Path.GetRelativePath(category.Row.Target.Path, folder);
                return !Editable ? category.T("Védett", "Protected") + " · " + relative :
                    relative == "." ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) : relative;
            }
        }
        public string Size => MainWindow.FormatBytes(entry.Bytes);
        public bool Selected
        {
            get => category.IsSelected(FullPath);
            set
            {
                if (SetSelected(value)) category.SelectionChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        internal bool SetSelected(bool value)
        {
            if (!Editable || !category.SetSelected(FullPath, value)) return false;
            PropertyChanged?.Invoke(this, new(nameof(Selected)));
            return true;
        }
    }
}
