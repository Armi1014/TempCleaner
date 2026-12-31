# TempCleaner

[![Pester](https://github.com/Armi1014/TempCleaner/actions/workflows/pester.yml/badge.svg)](https://github.com/Armi1014/TempCleaner/actions/workflows/pester.yml)

An offline Windows utility for reviewing and removing temporary files and caches.

**Custom temporary folders.** The desktop app, CLI and PowerShell script skip the user temp target and report an error if its path matches or contains another built-in cleanup location or the desktop log folder. This applies even when the other target is unselected. For example, if the temp path points to Explorer's cache, only the separately selected thumbnail target can remove its matching files. Set TEMP and TMP to a dedicated temporary folder and restart TempCleaner to resolve a conflict.

## Portable desktop app 0.8.1

1. Extract the ZIP for your Windows architecture to a folder such as Documents.
2. Open **TempCleaner.exe**. Keep the executable and the other extracted files together.
3. Select categories, choose **Start scan**, then review file counts, estimated sizes and skips. Use **Clean selected** and confirm permanent deletion only after reviewing the preview.

**Show paths** reveals the folders behind the categories. Hover over a row to inspect the full path and any reported issues. **Reset** restores the starting selection. Changing the selection clears the preview. Press **Esc** to back out of confirmation or cancel an operation. Cancellation cannot restore files already removed.

The animated summary counts the size of files actually deleted, which can differ from the change in free disk space. Partial results show an amber warning and the skipped items or errors. Animations respect the Windows animation setting.

The desktop app starts in English regardless of the Windows display language. Choose **Settings → Language → Magyar → Save** to switch to Hungarian. You can turn off the floating orb, pointer effects and transitions under **Settings → Animations**. Changes apply immediately after saving and persist in `%LOCALAPPDATA%\TempCleaner\preferences.json`. Changing preferences keeps the current selection and preview.

The packages include the .NET runtime. Choose **x64** for 64-bit Intel or AMD PCs, **ARM64** for Windows on ARM, or **x86** for 32-bit Windows 10.

The app starts with user targets and standard privileges. **System cleanup** opens a separate administrator window with its own selection and preview. Cache files that are in use are reported and skipped. Preview and cleanup logs are stored under `%LOCALAPPDATA%\TempCleaner\Logs`.

The same package includes `TempCleaner.Cli.exe` for automation:

```powershell
.\TempCleaner.Cli.exe --analyze --targets user-temp,thumbnails --json
.\TempCleaner.Cli.exe --clean --yes --targets user-temp
.\TempCleaner.Cli.exe --list --system
```

Actual system analysis or cleanup requires an elevated console, `--system`, and explicit `--targets`. JSON results go to standard output and the log path goes to standard error. Use Ctrl+C to cancel. Exit codes are `0` for success, `1` for failure, `2` for a partial result, and `3` for cancellation.

## Legacy PowerShell 0.6.1

Extract the PowerShell ZIP and open `Run-TempCleaner.bat`. Keep `SafeCleanupFile.cs` next to `TempCleaner.ps1`. Existing PowerShell automation can continue to use the script or launcher.

- 🧠 **Presets**: `Basic`, `Full`, or `Custom`
- 📦 **Cleans**: user + system temp, Windows Update cache, minidumps, optional Explorer `thumbcache*.db`
- 🧰 **Optional targets**: DirectX shader cache, Delivery Optimization cache, and Windows Error Reporting queues/archives via the Settings menu
- 🧾 **Per-run logs**: timestamped logs in `logs/` + estimated space freed
- 📊 **UI**: interactive menu, progress bars, color-coded summary, desktop notification on finish
- 🛡️ **Safety-first**: allowlisted cleanup roots only, root paths blocked, and non-admin runs automatically fall back to user-only cleanup
- 🔐 **Safe by design**: no root paths, dry-run option in Custom mode, fully offline (optional update check only)

### ⚡ Quick start

1. Download and extract the ZIP.
2. Double-click `Run-TempCleaner.bat` (it launches `TempCleaner.ps1` with PowerShell 7 if installed, otherwise Windows PowerShell).
3. Pick **Basic / Full / Custom** and confirm cleanup. If elevation is available, system targets are included; otherwise TempCleaner still cleans user targets and clearly skips system targets.
4. Open **Settings** from the main menu if you want to persist optional cleanup targets for future **Full** or **Custom** runs.

### Terminal preview

```text
============================================================
 TempCleaner v0.6.1
 Safe temp/cache cleanup for Windows
 Session: 2026-04-18 15:51:56
 Safety: Allowlisted targets only, roots blocked
============================================================

Choose a mode:
  1. Basic
  2. Full
  3. Custom
  4. Settings
  5. Exit

Run type: Dry run (simulation only)
Preset: Full
Targets: User Temp Files, Edge/IE Cache, DirectX Shader Cache
System targets: skipped - user-only mode
```

### Configuration

- TempCleaner reads `TempCleaner.config.json` from the app folder by default.
- Use `-ConfigPath <path>` to load a different config file.
- Explicit CLI switches override the preset and configuration. An effective dry-run request survives preset selection and elevation.
- Update checks are disabled by default. To opt in, set `"SkipUpdateCheck": false` in the config file.
- Optional cleanup targets are stored in config and are disabled by default:
  - `IncludeDirectXShaderCache`
  - `IncludeDeliveryOptimizationCache`
  - `IncludeWindowsErrorReporting`
- Log retention is configurable with `LogRetentionCount` and `LogRetentionDays`. Dry runs still write a new log and skip log rotation.

### Automation

- Interactive mode still opens by default, even if you pass CLI flags or set config values.
- Use `-Silent` for scheduler/automation scenarios.
- `Basic` ignores optional targets even if they are enabled in settings.
- `Full` includes any optional targets enabled in settings.
- Thumbnail cleanup is included in the preview when selected. Explorer stays open and locked files are reported.
- Exit codes are `0` for success or a clean dry run, `1` for setup failure or unsuccessful cleanup, `2` for a partial result, and `3` for a canceled confirmation.
- `Custom` asks about optional targets one by one, defaulting to the saved settings values for that run.
- Supported user-facing script parameters:
  - `-Preset Basic|Full|Custom`
  - `-WhatIf`
  - `-DetailedLog`
  - `-DetailedLogLimit <int>`
  - `-IncludeThumbnails`
  - `-SkipThumbnails`
  - `-Silent`
  - `-DisableNotifications`
  - `-SkipUpdateCheck`
  - `-UserOnly`
  - `-IncludeDirectXShaderCache`
  - `-IncludeDeliveryOptimizationCache`
  - `-IncludeWindowsErrorReporting`
  - `-LogRetentionCount <int>`
  - `-LogRetentionDays <int>`
  - `-ConfigPath <path>`

## Build and verification

Use the .NET 10 SDK on Windows. The native verification program operates on temporary fixtures.

```powershell
dotnet build .\TempCleaner.slnx -c Release
dotnet run --project .\tests\TempCleaner.Core.Tests -c Release --no-build
dotnet run --project .\tests\TempCleaner.App.Tests -c Release --no-build
.\tools\New-PortablePackages.ps1 -OutputPath .\artifacts\packages
```

The PowerShell suite uses Pester 3.4.0 and can be run on Windows PowerShell 5.1 and PowerShell 7.
