using System.ComponentModel;
using System.IO;

namespace TempCleaner;

internal sealed class ReviewCategory(
    TargetRow row, CleanupPlan scan, int fileCount, HashSet<string> excluded, bool hungarian, Action changed)
    : INotifyPropertyChanged
{
    private FileChoice[]? all;
    private FileChoice[] matches = [];
    private string query = "";
    private bool expanded;

    public TargetRow Row => row;
    public bool CanExpand => fileCount > 0;
    public string SearchLabel => hungarian ? "Keresés név vagy útvonal alapján" : "Find a file or folder";
    public string EmptyLabel => hungarian ? "Nincs találat" : "No matching files";
    public string ToggleLabel
    {
        get
        {
            bool clear = matches.All(f => f.Selected);
            if (!string.IsNullOrWhiteSpace(query))
                return clear ? hungarian ? "Találatok kihagyása" : "Deselect matches"
                    : hungarian ? "Találatok kijelölése" : "Select matches";
            return clear ? hungarian ? "Kijelölés törlése" : "Deselect all"
                : hungarian ? "Mind kijelölése" : "Select all";
        }
    }
    public string MatchLabel => hungarian ? $"{matches.Length:N0} találat" : $"{matches.Length:N0} shown";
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
                all = scan.FilesFor(row.Target.Id).OrderByDescending(entry => entry.Bytes)
                    .ThenBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase)
                    .Select(entry => new FileChoice(this, entry)).ToArray();
                Filter();
            }
            Notify(nameof(Expanded));
        }
    }

    private void Filter()
    {
        string term = query.Trim();
        matches = term == "" ? all ?? [] :
            all?.Where(file => file.FullPath.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
        Notify(nameof(Matches));
        Notify(nameof(MatchLabel));
        Notify(nameof(HasMatches));
        Notify(nameof(ToggleLabel));
    }

    public void ToggleMatches()
    {
        bool select = matches.Any(file => !file.Selected);
        foreach (var file in matches)
            file.SetSelected(select);
        SelectionChanged();
    }

    private void SelectionChanged()
    {
        Notify(nameof(ToggleLabel));
        changed();
    }

    private bool IsSelected(string path) => !excluded.Contains(path);
    private bool SetSelected(string path, bool value) => value ? excluded.Remove(path) : excluded.Add(path);
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify(string name) => PropertyChanged?.Invoke(this, new(name));

    internal sealed class FileChoice(ReviewCategory category, PreviewFile entry) : INotifyPropertyChanged
    {
        public string FullPath => entry.Path;
        public string Name => Path.GetFileName(FullPath);
        public string Location
        {
            get
            {
                string folder = Path.GetDirectoryName(FullPath)!;
                string relative = Path.GetRelativePath(category.Row.Target.Path, folder);
                return relative == "." ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) : relative;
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
            if (!category.SetSelected(FullPath, value)) return false;
            PropertyChanged?.Invoke(this, new(nameof(Selected)));
            return true;
        }
    }
}
