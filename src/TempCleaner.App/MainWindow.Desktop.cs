using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Forms = System.Windows.Forms;

namespace TempCleaner;

public partial class MainWindow
{
    private Forms.NotifyIcon? tray;
    private bool closing;
    private const string Releases = "https://github.com/Armi1014/TempCleaner/releases/latest";
    private static readonly Version Current = typeof(MainWindow).Assembly.GetName().Version!;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 512 * 1024
    };

    internal static string? NewVersion(string? tag)
    {
        if (tag is null || tag.Length > 40 || !tag.StartsWith('v') ||
            !Version.TryParse(tag[1..], out var version) || version.Build < 0 || version.Revision >= 0 ||
            tag != $"v{version}") return null;
        return version > Current ? tag : null;
    }

    private async void CheckUpdates(object sender, RoutedEventArgs e) => await CheckVersion();

    private async Task CheckVersion()
    {
        if (!CheckButton.IsEnabled || systemLaunch) return;
        CheckButton.IsEnabled = false;
        VersionLabel.Text = T("Keresés…", "Checking…");
        prefs = prefs with { LastCheck = DateTime.UtcNow };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                "https://api.github.com/repos/Armi1014/TempCleaner/releases/latest");
            request.Headers.UserAgent.ParseAdd($"TempCleaner/{Current.ToString(3)}");
            using var response = await Client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
            if (!data.RootElement.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String)
                throw new JsonException();
            if (closing) return;
            prefs = prefs with { Available = NewVersion(tag.GetString()) };
            UpdateVersionLabel();
            VersionLabel.Text += prefs.Available == null ? T(" · Naprakész", " · Up to date") : "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            VersionLabel.Text = T("A GitHub nem érhető el.", "Could not check GitHub.");
        }
        finally { CheckButton.IsEnabled = true; }
    }

    private void UpdateVersionLabel()
    {
        VersionLabel.Text = $"TempCleaner  {Current.ToString(3)}";
        var newer = NewVersion(prefs.Available);
        ReleaseButton.Visibility = UpdateButton.Visibility = VisibleIf(!systemLaunch && newer != null);
        ReleaseButton.Content = F("{0} megtekintése a GitHubon", "View {0} on GitHub", newer ?? "");
    }

    private void OpenRelease(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Releases) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception error) { MessageBox.Show(this, error.Message, Title); }
    }

    private void ConfigureTray()
    {
        tray?.Dispose();
        tray = null;
        if (!prefs.Tray) return;
        var menu = new Forms.ContextMenuStrip();
        void Restore()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }
        void Item(string text, Action action) =>
            menu.Items.Add(text, null, (_, _) => Dispatcher.InvokeAsync(() =>
            {
                if (closing) return;
                Restore();
                if (Workspace.IsEnabled && active == null) action();
            }));
        menu.Items.Add("TempCleaner", null, (_, _) => Dispatcher.InvokeAsync(Restore));
        Item(T("Elemzés indítása", "Start scan"), () =>
        {
            if (AnalyzeButton.IsEnabled || RefreshButton.IsVisible) Analyze(this, new());
        });
        Item(StatsLabel.Text, () => OpenStats(this, new()));
        Item(SettingsLabel.Text, () => OpenSettings(this, new()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(T("Kilépés", "Exit"), null, (_, _) => Dispatcher.InvokeAsync(() => { Restore(); Close(); }));
        var icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray = new Forms.NotifyIcon { Icon = icon, Text = "TempCleaner", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => Dispatcher.InvokeAsync(Restore);
        tray.Disposed += (_, _) => { menu.Dispose(); icon?.Dispose(); };
    }
}
