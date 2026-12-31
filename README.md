<div align="center">

<img src="docs/images/logo.svg" width="72" alt="">

# TempCleaner

### Clean up Windows. Keep what matters.

Review temporary files and app caches one file at a time. See the total before you delete.

[![Download TempCleaner for Windows x64](docs/images/download.svg)](https://github.com/Armi1014/TempCleaner/releases/latest/download/TempCleaner-Setup-x64.exe)

[![Latest release](https://img.shields.io/github/v/release/Armi1014/TempCleaner?label=latest&color=b7aaff&labelColor=252438)](https://github.com/Armi1014/TempCleaner/releases/latest)
[![License](https://img.shields.io/badge/license-MIT-83f4cf?labelColor=252438)](LICENSE)

Windows 11 and [supported Windows 10 editions](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows) · Free · No ads · No account

Portable ZIP &nbsp; [x64](https://github.com/Armi1014/TempCleaner/releases/latest/download/TempCleaner-win-x64.zip) &nbsp; · &nbsp; [ARM64](https://github.com/Armi1014/TempCleaner/releases/latest/download/TempCleaner-win-arm64.zip) &nbsp; · &nbsp; [x86](https://github.com/Armi1014/TempCleaner/releases/latest/download/TempCleaner-win-x86.zip) &nbsp; · &nbsp; [Release notes and checksums](https://github.com/Armi1014/TempCleaner/releases/latest)

</div>

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/review.png">
  <img src="docs/images/preview.gif" width="100%" alt="TempCleaner scans a sample folder, keeps a 62 MB project autosave and removes 354.5 MB after confirmation.">
</picture>

<p align="center"><a href="https://github.com/Armi1014/TempCleaner/raw/refs/heads/main/docs/images/preview.mp4">Download the full-resolution demo (60 fps MP4)</a></p>

## That autosave can stay

A video editor leaves a large preview file next to a project backup. Uncheck the backup and watch the total change. In the demo above, **354.5 MB goes and the 62 MB autosave stays**.

| | |
| --- | --- |
| **Review every file**<br>Search by name, folder or extension. Sort by size, name or date. | **File protection**<br>Always keep specific files, whole folders or recent changes. |
| **Smart Cleanup**<br>Pick Gentle, Recommended, Deep or your own set of categories. | **App caches**<br>Find caches for Chrome, Edge, Brave, Discord, Slack and VS Code. |
| **System cleanup**<br>Review Windows files in the same window. Start with nothing selected. | **Cleanup history**<br>See actual removals, skipped items and a 30-day chart. |

## Safety and privacy

**Scanning never deletes files.** The final review shows the file count and total size. Confirmed deletions **bypass the Recycle Bin and cannot be undone**. Check for unsaved work before confirming.

Scans and cleanups run locally. No scan data is sent to GitHub. The optional update check runs at startup, at most once a day. You choose when to download. Releases are **unsigned**, so Windows may show an unknown publisher warning.

## Make it yours

![Nebula, Ocean, Aurora, Sunset and Obsidian themes](docs/images/themes.png)

Choose a theme and language in **Settings**. TempCleaner remembers your window size and selections. Animations respect your Windows preferences.

**English** · Magyar · Deutsch · Español

## Install in three steps

1. [Download the x64 installer](https://github.com/Armi1014/TempCleaner/releases/latest/download/TempCleaner-Setup-x64.exe) for your Intel or AMD PC.
2. Close any running copy of TempCleaner and open the downloaded file.
3. Click **Install**. TempCleaner opens and adds a Start menu shortcut for your account.

Prefer a portable copy? Extract the entire ZIP for your processor and run **TempCleaner.exe**. All packages include the .NET runtime and a command-line tool.

## Technical details

<details>
<summary><strong>Choosing categories, exclusions and system access</strong></summary>

Click the current mode below the categories to change presets. **Recommended** selects temporary files and the Windows web cache. **Gentle** limits cleanup to your temp folder and protects the last seven days of changes. **Deep** selects all available user categories, including detected app caches. **Custom** remembers manual choices, including the seven-day limit if you started in Gentle. **Reset** returns to Recommended and clears custom categories.

| Where | What you can review |
| --- | --- |
| Your account | Temporary files, Windows internet cache, Explorer thumbnails, DirectX shaders and Windows error reports |
| **Apps** | Detected HTTP caches for Chrome, Edge, Brave, Discord, Slack and VS Code |
| **System cleanup** | Windows temporary files, Windows Update downloads, crash dumps, Delivery Optimization cache and system error reports |

App cleanup targets direct files in the recognized `Cache/Cache_Data` folder, using the default browser profile only. Close any open app you plan to clean. **System cleanup** asks for administrator approval at scan time when needed. Use the same Windows account. The helper accepts selections from that scan only. An idle system review expires after 30 minutes.

Unchecked paths stay excluded through rescans until you close the window. Search limits bulk changes to matching files. For permanent exclusions, open **···** on a file or use **Settings · File protection**. You can also protect files modified in the last 24 hours or seven days. These rules apply immediately to both the app and CLI. Update protected paths if you move a file.

</details>

<details>
<summary><strong>Local storage, logs and history</strong></summary>

- The optional tray menu can start a scan, open Stats or Settings, or quit. It never starts deletion.
- **Stats** shows the last 30 days, up to 20 recent runs and totals for up to 1,000 desktop cleanups. Only actual removals count. Clearing history leaves diagnostic logs in place.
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

The CLI starts its own scan and respects saved file protection rules. It does not inherit temporary checkboxes or Smart Cleanup modes. Use the desktop app for individual file selection. The following command **permanently deletes** eligible files in the user temp folder.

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
