<div align="center">

# ✦ TempCleaner

### Clean up Windows. Keep the files that matter.

See what’s taking up space, uncheck anything you want to keep, and review the total before you delete.

## [Install TempCleaner for Windows x64](https://github.com/Armi1014/TempCleaner/releases/download/v1.0.1/TempCleaner-1.0.1-Setup-x64.exe)

[Portable x64](https://github.com/Armi1014/TempCleaner/releases/download/v1.0.1/TempCleaner-1.0.1-win-x64.zip) &nbsp; · &nbsp; [ARM64](https://github.com/Armi1014/TempCleaner/releases/download/v1.0.1/TempCleaner-1.0.1-win-arm64.zip) &nbsp; · &nbsp; [x86](https://github.com/Armi1014/TempCleaner/releases/download/v1.0.1/TempCleaner-1.0.1-win-x86.zip) &nbsp; · &nbsp; [Release notes](https://github.com/Armi1014/TempCleaner/releases/tag/v1.0.1)

English &nbsp; · &nbsp; Magyar &nbsp; · &nbsp; Deutsch &nbsp; · &nbsp; Español

Free & open source &nbsp; · &nbsp; No ads &nbsp; · &nbsp; No account required

</div>

![TempCleaner file review showing a 62 MB project backup unchecked and 358.5 MB selected for cleanup](docs/images/review.png)

## One click to install

On an Intel or AMD x64 PC, run **[TempCleaner Setup](https://github.com/Armi1014/TempCleaner/releases/download/v1.0.1/TempCleaner-1.0.1-Setup-x64.exe)** and click **Install**. It installs for your account, adds a Start menu shortcut and opens the app. No administrator access is required for installation. Close any running copy before upgrading. The binaries are unsigned, so Windows may show an unknown publisher warning. Checksums are on the release page.

Prefer a portable copy? Extract the entire ZIP for your processor and run **TempCleaner.exe**. All packages include the .NET runtime and a CLI.

## That backup can stay

A video editor leaves a large preview file in your temp folder. Right next to it is an autosave you might still need. With TempCleaner, you can remove one and keep the other.

1. **Start scan** to see how much space each category uses. Scanning leaves the files in place.
2. **Expand a category** to see the largest files first. Search by name, folder or extension (try `.log`). Click **Largest first** to switch between size, name and date.
3. **Uncheck what you want to keep.** The count and size update as you go. When you search, the selection button affects only matching files.
4. **Clean selected** opens a final review. Go back to make changes or confirm permanent deletion.

An unchecked path stays excluded through rescans until you close the window. To keep it across sessions, open **···** and choose **Always keep this file** or protect its whole folder. **Protection** manages these paths and can also shield files modified in the last 24 hours or seven days. These rules also apply to the CLI. They follow paths, so update them if you move a file.

> [!IMPORTANT]
> Cleanup bypasses the Recycle Bin. Press **Esc** to dismiss the confirmation or stop a running operation. Files already removed cannot be restored by canceling.

## See exactly what changed

In this example, TempCleaner found 32 files totaling 420.5 MB. Keeping the 62 MB autosave left **31 files and 358.5 MB** to remove. The screenshots show the same run with sample files.

![TempCleaner reports 31 files and five folders removed, totaling 358.5 MB](docs/images/complete.png)

**Cleanup complete** shows a green check when something was removed and no errors occurred. The separate **skipped** count includes busy files, redirected entries, inaccessible items, files already gone and folders that are still in use or non-empty. Hover over a category to see counts by reason. A blocked cleanup root, a changed file or an unexpected error still raises a warning.

The final count includes only successful removals. Files that are locked, replaced or changed since the scan can be skipped. Newly created files stay out of the cleanup plan. The size of removed files can differ from the change in free disk space.

## Pick a starting point

| Smart Cleanup | What gets selected |
| --- | --- |
| **Gentle** | Your temporary folder, protecting the last seven days of changes |
| **Recommended** | Temporary files and the Windows web cache |
| **Deep** | All available user categories, including detected app caches |
| **Custom** | Your own selection, remembered for next time |

Every mode starts with a scan. Hover over a category for a short explanation. Editing Gentle keeps its seven-day limit in your custom selection. **Reset** returns to Recommended and clears your custom categories. Permanent protections stay in place.

| Where | What you can review |
| --- | --- |
| Your account | Temporary files, Windows internet cache, Explorer thumbnails, DirectX shaders and Windows error reports |
| **Apps** | Detected HTTP caches for Chrome, Edge, Brave, Discord, Slack and VS Code |
| **System cleanup** | Windows temporary files, Windows Update downloads, crash dumps, Delivery Optimization cache and system error reports |

Close the relevant app first. Only direct files in the recognized `Cache/Cache_Data` folder are targeted. Browser detection covers the default profile only. **System cleanup** opens a separate administrator window with no preselected categories.

**Stats** shows the last 30 days in a chart, the latest 20 runs and totals for up to 1,000 desktop cleanups. Only actual removals count. Clearing history leaves the separate diagnostic logs in place.

<details>
<summary><strong>Preferences, privacy and logs</strong></summary>

- English is the default. Choose a language and one of five themes in **Settings**. The app remembers window size and user categories. Administrator preferences are separate.
- Animations respect Windows settings. Minimize to the system tray is optional. Its menu can start a scan, open Stats or Settings, or quit. It never starts deletion.
- Scans and cleanup work offline. The app checks GitHub for new releases on startup once a day by default. You can turn this off or check manually in **Settings**. No scan data is sent. Downloads and installation remain manual.
- Preferences, protected paths and summary history stay in `%LOCALAPPDATA%\TempCleaner`. Settings and history files remain after uninstall.
- Scan and cleanup logs are saved in `%LOCALAPPDATA%\TempCleaner\Logs`. A scan log records the original candidates in aggregate. The cleanup log reflects your final selection. Check logs for private paths before sharing them.
- TempCleaner skips junctions and other reparse points. It blocks the user temp location if it matches or contains another built-in cleanup location or the app’s log folder.

</details>

<details>
<summary><strong>Command line</strong></summary>

The ZIP also includes `TempCleaner.Cli.exe`. Run these commands from the extracted folder.

```powershell
.\TempCleaner.Cli.exe --list
.\TempCleaner.Cli.exe --analyze --targets user-temp,thumbnails --json
.\TempCleaner.Cli.exe --list --system
```

The CLI starts its own scan and respects saved Protection rules. It does not inherit temporary checkboxes or Smart Cleanup modes. Use the desktop app for individual file selection. The following command **permanently deletes** eligible files in the user temp folder.

```powershell
.\TempCleaner.Cli.exe --clean --yes --targets user-temp
```

System scans and cleanup require an elevated console, `--system` and explicit `--targets`. JSON results go to standard output and the log path goes to standard error. Press **Ctrl+C** to cancel. Exit codes are `0` for success, `1` for failure, `2` for partial results and `3` for cancellation. CLI exit codes still include skips for compatibility. JSON results separate `Skipped` and `Errors` and include full counts by reason in `IssueCounts`, even when the path sample is capped at 20 per category.

</details>

<details>
<summary><strong>Build and test on Windows</strong></summary>

Use the .NET 10 SDK. The desktop app uses WPF. The packaging script produces self-contained ZIPs and requires an output folder without conflicting package names.

```powershell
dotnet build .\TempCleaner.slnx -c Release
dotnet run --project .\tests\TempCleaner.Core.Tests -c Release --no-build
dotnet run --project .\tests\TempCleaner.App.Tests -c Release --no-build
.\tools\New-PortablePackages.ps1 -OutputPath .\artifacts\packages
```

To build the x64 installer alongside the ZIPs, add `-InstallerCompiler 'C:\path\to\ISCC.exe'` to the packaging command. Tested with Inno Setup 6.7.3.

</details>

<div align="center">

[All releases](https://github.com/Armi1014/TempCleaner/releases) &nbsp; · &nbsp; [Report an issue](https://github.com/Armi1014/TempCleaner/issues) &nbsp; · &nbsp; [MIT license](LICENSE)

</div>
