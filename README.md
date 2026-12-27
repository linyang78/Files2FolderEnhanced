# Files2Folder Enhanced

**English** | [简体中文](README.zh-CN.md)

**Windows 11 x64 · Portable preview 0.3.0 · [MIT License](LICENSE)**

[Download for Windows x64](https://github.com/linyang78/Files2FolderEnhanced/releases/download/v0.3.0/Files2FolderEnhanced-0.3.0-win-x64.zip) · [Release notes and SHA-256 checksums](https://github.com/linyang78/Files2FolderEnhanced/releases/tag/v0.3.0)

Organize selected files in File Explorer. Give each file its own folder or move the whole selection into one new folder. Preview every destination before you confirm. Files2Folder Enhanced keeps the original filenames, leaves unselected files alone, and never overwrites an existing file.

| Selected file | Separate folders (default) | One new folder named `Coastal trip` |
|---|---|---|
| `Beach.mp4` | `Beach\Beach.mp4` | `Coastal trip\Beach.mp4` |
| `Beach.srt` | `Beach\Beach.srt` | `Coastal trip\Beach.srt` |
| `Notes.v2.txt` | `Notes.v2\Notes.v2.txt` | `Coastal trip\Notes.v2.txt` |

![English preview showing six selected files ready to move into a new folder named Coastal trip](preview-en.png)

<a name="english-quick-start"></a>

## Quick start

The portable app includes the .NET 8 runtime. It displays Simplified Chinese when your Windows display language is Chinese and English otherwise. You don't need administrator privileges, an account, or a background service.

1. Download `Files2FolderEnhanced-0.3.0-win-x64.zip` from the release above. The package is unsigned. To verify it in PowerShell, compare the output of `Get-FileHash .\Files2FolderEnhanced-0.3.0-win-x64.zip -Algorithm SHA256` with the matching entry in `SHA256SUMS.txt`.
2. Extract the entire ZIP to a local folder that only you can modify. Keep all files and subfolders together. Open **Files2Folder.exe**.
3. On first launch, choose **Yes** to add the optional Explorer command for your Windows account. Choose **No** to skip setup. You can change this later under **Explorer menu…**.
4. Drag files into the window or click **Choose files…**. If you enabled the Explorer command, select files with Ctrl or Shift, right-click, then choose **Show more options → Move Each File to Its Own Folder**.
5. Keep **Separate folders** or choose **One new folder**, enter an unused folder name, and click **Preview** or press Enter. Editing the folder name clears the previous preview.
6. Review the paths, file count, and reasons for skipped items. Hover over a cell to see its full value or select rows and press Ctrl+C to copy their details. Click **Confirm move** when the count and destinations are correct.

**Cancel** stops pending work during preview, a delay, or a move. An active file system operation may need to finish first. Completed moves stay in place. Check the results before closing the window. This preview has no undo feature.

You can also pass full file paths from PowerShell. The app still asks for confirmation. For large selections, use the Explorer command to avoid command-line length limits.

```powershell
& .\Files2Folder.exe 'D:\Demo\A.mp4' 'D:\Demo\A.srt'
```

## Choose how to group files

In **Separate folders** mode, the app removes only the final extension to determine the folder name. Files with the same base name in the same directory share a folder, as in the video and subtitle example above. Files from different directories stay under their respective parents. The app can reuse an existing ordinary folder. It skips an extensionless file because that file already occupies the proposed folder name.

**One new folder** takes files from a single parent directory, including files without extensions. Enter one folder name, such as `Coastal trip`. You can choose this mode before dropping files or switch to it from the Explorer preview. The Explorer command keeps its original name in both modes.

The app creates the folder only after confirmation. It rejects the entire group if the files come from different parent directories or the folder name is already in use. Empty names, path separators, and reserved Windows names are invalid. If the new folder gets replaced or the drive cannot identify it reliably, the app skips any moves it cannot verify.

## CloudDrive2 and network drives

**Pacing** controls the delay between files during both preview and execution. The default setting is **Auto**, with **1.0 second** between files. You can enter a value from **0.1 to 60.0 seconds**.

| Setting | Behavior |
|---|---|
| **Auto** | Checks only the drives in your selection. If any is a mapped network drive or has a volume label or file system name containing `CloudDrive` or `Cloud Drive`, the delay applies to the entire batch. Other local drives get no added delay when selected on their own. |
| **Always** | Applies the delay on every drive. Use this if the mount looks like a local disk, has a custom label, or does not expose its volume information. |
| **Off** | Processes files sequentially without adding a delay. |

**If your mount may go undetected, open the app and choose Always before using the Explorer command.** Explorer starts the preview immediately. A change made after preview applies to the upcoming move and future batches.

The first file in each phase starts immediately. With 10 eligible files and one second between them, preview and execution each add about 9 seconds of waiting. Items already marked as skipped add no delay during execution.

A single move can involve several file system calls. The mount driver controls the requests sent to the provider, so pacing cannot guarantee that you will avoid service limits. Start with a few disposable files and avoid running multiple batches at once.

The app saves `PaceMode` and `IntervalMs` under `HKCU\Software\Files2FolderEnhanced.Portable`. Both launch methods share these settings. The app warns you if it cannot save them. These values contain no file paths.

## Optional Explorer integration

The command appears in the classic **Show more options** menu for the current Windows user. Keep the extracted folder in place while the command is registered. Opening files through Explorer or passing paths directly skips the setup prompt. The app remembers your first-launch choice in `MenuPromptSeen` under the same registry key as the pacing settings.

If another tool already provides the same menu title, choose **No** and use the standalone app to avoid duplicate entries. The app refuses to overwrite a registration owned by another copy.

To register the command from a script, run these commands in a regular **64-bit PowerShell** session from the extracted folder.

```powershell
.\Classic.ps1 Install
.\Classic.ps1 Status
```

Check that `Server` points to this copy of `Shell.dll` and `Handler` is `{89431C81-7C4E-4160-9533-F81560C06392}`. The full selection should appear in one preview window. Cancel if any files are missing or unexpected.

### Remove the command or upgrade

Open the app in its original folder, click **Explorer menu…**, and confirm removal. Close the app before moving or deleting its folder. If you have version 0.1.0, use the following commands from the old folder. Check that both `Server` and `Handler` are empty before registering the new copy.

```powershell
.\Classic.ps1 Uninstall
.\Classic.ps1 Status
```

If Explorer still holds the DLL open, wait until your next Windows sign-out. Removing the command preserves your files, completed moves, and preferences.

## Safety and limitations

- Use absolute paths with a drive letter. UNC, device, and relative paths are unsupported. The file core handles long paths, though file pickers and drivers may impose their own limits.
- The app skips duplicate inputs, directories, invalid names, and unsafe reparse points. It rechecks source identity, size, timestamps, and directories before moving a file. If the destination file already exists, both files stay in place.
- Moves use a native Windows rename on the same volume with overwrite disabled. If the driver rejects it, the app reports the error. It never falls back to copying and deleting the source. A failed move may leave an empty folder.
- Results are available in the current window. Back up important files before organizing them. This version does not support undo or extracting files from subfolders.
- Version 0.3.0 passed file-core and isolated Shell tests with 50, 100, and 500 files. A three-file Explorer test used a dedicated test command in 0.1.0. Large selections in Explorer, insufficient permissions, real CloudDrive2 mounts, disconnects, and the modern Windows 11 top-level menu still need hands-on verification.
- The app does not call cloud storage APIs, upload paths, or read cookies. The experimental MSIX files ship only with the source code. Keep Windows security settings enabled.

## Build and test

On Windows 11 x64, install PowerShell 7.4 or later, .NET SDK 9.0.318, Visual Studio 2022 with **Desktop development with C++**, and the Windows SDK. The tested toolchain used MSVC 14.44.35207 and Windows SDK 10.0.26100.0. The app targets .NET 8 and bundles runtime 8.0.31. The first restore needs access to the required NuGet packages or a local cache.

Run the release script from a clean source directory.

```powershell
pwsh -NoProfile -File .\Release.ps1
```

The script stages a source snapshot under `artifacts\build-*`, builds the native DLL and self-contained app, extracts the portable ZIP, and tests the packaged `Core.dll` and `Shell.dll`. It does not register the Explorer menu. The two ZIPs, SHA-256 manifest, and two test logs appear in `artifacts\release\0.3.0`. Use a fresh source directory for a repeat build to avoid overwriting a previous release.

Run `dotnet run --project tests -c Release` for the core and layout checks. To test directory junctions, use a local file system that supports them. Set `$app` to the extracted application folder, then run these commands from the source root.

```powershell
$work = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))
.\tests\Junction.ps1 -Core (Join-Path $app 'Core.dll') -Work $work.FullName
```

The file core is in `src/Core`, the WinForms interface in `src/App`, the native `IExplorerCommand` in `shell`, and the registration scripts and experimental package manifest in `package`. See the [test report](ACCEPTANCE.md) and [changelog](CHANGELOG.md) in Chinese.

## License

The project source is available under the [MIT License](LICENSE). The portable package includes .NET licenses and third-party notices in `licenses`.
