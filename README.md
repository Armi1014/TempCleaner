<div align="center">

# ✦ TempCleaner

### Clean up Windows. Keep the files that matter.

See what’s taking up space, uncheck anything you want to keep, and review the total before you delete.

**[↓ Download for Windows x64](https://github.com/Armi1014/TempCleaner/releases/download/v0.9.0/TempCleaner-0.9.0-win-x64.zip)** &nbsp; · &nbsp; [ARM64](https://github.com/Armi1014/TempCleaner/releases/download/v0.9.0/TempCleaner-0.9.0-win-arm64.zip) &nbsp; · &nbsp; [x86](https://github.com/Armi1014/TempCleaner/releases/download/v0.9.0/TempCleaner-0.9.0-win-x86.zip) &nbsp; · &nbsp; [Release notes](https://github.com/Armi1014/TempCleaner/releases/tag/v0.9.0)

Portable &nbsp; · &nbsp; Works offline &nbsp; · &nbsp; English & Magyar &nbsp; · &nbsp; MIT licensed

</div>

![TempCleaner file review showing a 62 MB project backup unchecked and 358.5 MB selected for cleanup](docs/images/review.png)

## That backup can stay

A video editor leaves a large preview file in your temp folder. Right next to it is an autosave you might still need. With TempCleaner, you can remove one and keep the other.

1. **Start scan** to see how much space each category uses. Scanning leaves the files in place.
2. **Expand a category** to see the largest files first. Search by name or folder, then hover over a file to see its full path.
3. **Uncheck what you want to keep.** The count and size update as you go. When you search, the selection button affects only matching files.
4. **Clean selected** opens a final review. Go back to make changes or confirm permanent deletion.

Unchecked paths stay excluded through rescans in the same window. Check a file again to include it. Closing the window clears these exclusions.

> [!IMPORTANT]
> Cleanup bypasses the Recycle Bin. Press **Esc** to dismiss the confirmation or stop a running operation. Files already removed cannot be restored by canceling.

## See exactly what changed

In this example, TempCleaner found 32 files totaling 420.5 MB. Keeping the 62 MB autosave left **31 files and 358.5 MB** to remove. The screenshots show the same run with sample files.

![TempCleaner reports 31 files and five folders removed, totaling 358.5 MB](docs/images/complete.png)

The final count includes only successful removals. Files that are locked, replaced or changed since the scan can be skipped. Newly created files stay out of the cleanup plan. The size of removed files can differ from the change in free disk space.

## Get started

Choose **x64** for most Intel and AMD PCs, **ARM64** for Windows on Arm, or **x86** for 32-bit Windows 10. Extract the entire ZIP and run **`TempCleaner.exe`**. Keep the extracted files together. The .NET runtime is included.

| Where | What you can review |
| --- | --- |
| Your account | Temporary files, Windows internet cache, Explorer thumbnails, DirectX shaders and Windows error reports |
| **System cleanup** | Windows temporary files, Windows Update downloads, crash dumps, Delivery Optimization cache and system error reports |

System cleanup opens a separate administrator window with its own selection. User cleanup starts with temporary files and the Windows internet cache selected.

<details>
<summary><strong>Preferences, privacy and logs</strong></summary>

- The desktop app starts in English. For Hungarian, choose **Settings → Language → Magyar → Save**.
- Turn off movement under **Settings → Animations**. TempCleaner also respects the Windows animation setting.
- **Show paths** reveals the folders behind the categories. **Reset** restores the starting categories.
- Preferences are stored in `%LOCALAPPDATA%\TempCleaner\preferences.json`. File exclusions stay in memory.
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

The CLI starts its own scan and does not inherit desktop exclusions. Use the desktop app for individual file selection. The following command **permanently deletes** eligible files in the user temp folder.

```powershell
.\TempCleaner.Cli.exe --clean --yes --targets user-temp
```

System scans and cleanup require an elevated console, `--system` and explicit `--targets`. JSON results go to standard output and the log path goes to standard error. Press **Ctrl+C** to cancel. Exit codes are `0` for success, `1` for failure, `2` for partial results and `3` for cancellation.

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

</details>

<div align="center">

[All releases](https://github.com/Armi1014/TempCleaner/releases) &nbsp; · &nbsp; [Report an issue](https://github.com/Armi1014/TempCleaner/issues) &nbsp; · &nbsp; [MIT license](LICENSE)

</div>
