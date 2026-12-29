# Files2Folder Enhanced

**English** | [简体中文](README.zh-CN.md)

**Windows 11 x64 · 1.1.0 · [MIT License](LICENSE)**

Organize selected files in File Explorer. Move each file into its own folder, collect a batch in one new folder, or move files up one level. Preview the exact destinations, uncheck anything you want to leave behind, and confirm once. Existing files are never overwritten.

[Download the portable ZIP](https://github.com/linyang78/Files2FolderEnhanced/releases/download/v1.1.0/Files2FolderEnhanced-1.1.0-win-x64.zip) · [Download the Lite ZIP](https://github.com/linyang78/Files2FolderEnhanced/releases/download/v1.1.0/Files2FolderEnhanced-1.1.0-win-x64-lite.zip) · [Release notes and SHA-256 checksums](https://github.com/linyang78/Files2FolderEnhanced/releases/tag/v1.1.0)

| Package | Choose it if… |
|---|---|
| **Portable** | You want to extract and run the app. It includes the x64 .NET 10.0.16 runtime. |
| **Lite** | You already have the x64 .NET 10 Desktop Runtime 10.0.16 or a later 10.0 patch. The features are the same. |

**Upgrading?** Unregister the old copy’s menus before moving its directory. The previous undo record remains readable. See the [upgrade steps](#explorer-command-line-and-removal).

![Earlier preview of six files selected for a move into one new folder named Coastal trip](preview-en.png)

<a name="english-quick-start"></a>

## Quick start

1. Download a ZIP above. The packages are unsigned. In PowerShell, compare `Get-FileHash .\Files2FolderEnhanced-1.1.0-win-x64.zip -Algorithm SHA256` with the matching entry in `SHA256SUMS.txt`. Use the Lite filename if you chose Lite.
2. Extract the **entire ZIP** into a local folder that only you can modify. Run **Files2Folder.exe**. No administrator privileges, account, or background service are required.
3. On first launch, choose **Yes** to add the classic Explorer command for files or **No** to skip it. Both commands are available under **Settings → Explorer**. You can also drag items into the app.
4. Choose a mode. Check the paths, status, and number of selected files. Hover for a full path or press Ctrl+C to copy the selected rows. Press Space to toggle multiple highlighted rows.
5. Click **Confirm move**. You can pause, resume, or cancel between items. The current file system call may need to return first. Completed moves stay in place.

The **status filter** above the grid changes the view only. File filters in **Rules & filters** determine which files can move. Click **Show all** to return to the complete list before confirming. Editing a rule or folder name invalidates the previous preview. Exclusions stay with the same selection.

## Choose a mode

| Mode | Input | Result |
|---|---|---|
| **Separate** (default) | `Beach.mp4`, `Beach.srt`, `Notes.v2.txt` | `Beach\Beach.mp4`, `Beach\Beach.srt`, `Notes.v2\Notes.v2.txt` |
| **One new folder** | Select those files in one directory and enter `Coastal trip` | All three move into `Coastal trip\` with their original filenames. |
| **Extract files** | Select `Beach` containing `Beach.mp4` and `Extras\map.jpg` | `Beach.mp4` moves to the parent. The folder and `Extras\map.jpg` stay in place. |

**Separate** works within each file’s original parent. Files with the same stem can share an existing ordinary directory. **One new folder** requires one parent and an unused folder name. Paths, reserved names, and empty names are rejected. Type the name and click **Preview** or press Enter. The app creates the folder only after confirmation.

In **Extract files**, use **Choose folders…** to select one or more folders, drop folders into the window, or use the folder command in Explorer. Review all direct files, including hidden files. Extraction never recurses or deletes folders. If multiple files would go to the same path, review which item is marked ready.

### Folder naming rules

In **Separate**, the rule applies only to the folder name. The original file and extension stay unchanged.

| Rule | Example |
|---|---|
| **File stem** | Remove only the final extension. `Notes.v2.txt` goes into `Notes.v2\`. |
| **Sidecars** | Select `Film.v2.mp4` with `Film.v2.zh.srt` or `Film.v2.cover.jpg` to put them in `Film.v2\`. The longest matching selected video stem in the same folder wins. Other files use their own stem. |
| **Prefix** | Enter `_` to group `Trip_01.jpg` and `Trip_02.jpg` under `Trip\`. |
| **Remove text** | Enter `[4K]` to put `Film [4K].mp4` into `Film\`. |
| **Regex match** | Enter `^[A-Z]+-\d+` to put `ABC-123 trailer.mp4` into `ABC-123\`. The first match supplies the folder name. |

Prefix, literal removal, and regex rules skip unmatched files. Rule text is limited to 255 UTF-16 code units. Regex uses the .NET non-backtracking engine with a timeout. Invalid results are skipped. The app never searches for unselected sidecars.

## Rules and file filters

Open **Rules & filters…** in the main window. Choose **Films and sidecars**, **Subtitles**, **Pictures** or **Documents**, or start with **New**. Click **Apply to window** to review the destinations. With automatic preview disabled, click **Preview**. A move always requires a separate confirmation.

- **Separate** runs up to 12 naming steps in order. Start from the file stem, a selected video’s stem (**Sidecars**), or a **Fixed folder name**. Then take text before a delimiter, remove literal text, extract a regex match, or add a prefix or suffix. An unmatched step skips the file. Move steps up or down to change the order.
- **One new folder** and **Extract files** use only the file filters. Their destinations still follow the selected mode.
- **Reset rules** returns to quick naming and removes the active file filters. A saved rule stays in the library. The next window starts with the standard settings.

### Choose which files move

| Field | How it works |
|---|---|
| Extension | Enter final extensions such as `mp4, .mkv, *.srt`. Use `-` for a file with no extension. |
| Keywords | Search the full filename, including the extension. Extension and keyword matching ignore case. |
| Name regex | Match the full filename with a .NET non-backtracking regex. Use `(?i)` for case-insensitive matching. |
| Size | Optional minimum and maximum in B, KiB, MiB or GiB. Fractional values round to the nearest byte. |
| Modified | Check either or both date boxes. The range includes both days in local time. |

Leave fields blank for no restriction. Separate extensions and keywords with commas or semicolons. Within each list, any term can match. All active inclusion fields must match, and exclusions win. **Filtered out** shows skipped rows and their reasons. Filename filters run before file metadata checks. Size and date filters reuse the metadata the preview already reads.

### Save and share rules

**Save rule** stores the current steps and filters. Select an existing saved rule to edit it, or change the name and use **Save copy**. Saving, deleting and importing change the local library immediately. Windows protects up to 64 saved rules for the current user in the `SavedRules` registry value under the app’s settings key.

**Import…** accepts a version 1 JSON file. A duplicate name or invalid rule rejects the entire import. Importing never moves files. **Export…** writes readable JSON to a new file. Choose the current rule or all saved rules in the file type list. The file and library limit is 512 KiB each. Exports contain rule names, steps and filters. Review any personal text in them before sharing.

Try [example-rules.json](example-rules.json) from either download. In **Separate**, the three examples give these results.

| Rule | Selected input | Result |
|---|---|---|
| Film ID | `AB-123.v2.mp4`, `AB-123.v2.zh.srt`, `AB-123 trailer.mp4` | The first two go to `Film AB-123`. The trailer stays put. |
| Photo albums | `Trip_01.jpg`, `Trip_thumb.jpg` | Only the nonempty main photo goes to `Trip Album`. |
| Reports | `Annual Report.pdf`, `Report draft.docx` | A matching report up to 100 MiB goes to `Reports`. Drafts stay put. |

## Check a completed move

After a move, click **Check locations** in the unfiltered results. The app checks that each source path is vacant, the destination folder still matches, and a regular file of the expected size is present. It also checks file identity on drives with stable IDs. The check reads metadata, moves nothing, and preserves undo history.

**On CloudFS, wait for sync before checking.** The driver can accept a move and later change the file ID or the visible paths. Submitted moves appear under **Needs review**. A match describes what Windows sees at that moment. Only the provider can confirm server-side sync. If an item still needs review, inspect both paths before taking further action. Automatic undo is disabled for these files.

## History and selective undo

Open **History…** and search by filename, original or destination path, or a local date such as `2026-12-29`. Press Enter to refresh. Select a batch, then use Ctrl or Shift to highlight the files you want to restore. With no detail rows selected, **Preview undo** includes all eligible rows shown for that batch. Review the count and paths, uncheck anything you want to leave in place, then click **Restore**. **Undo last…** opens the newest batch with outstanding moves.

- The app records successful moves. It retains the latest 20 completed batches, including restored batches. Incomplete records are kept separately. An in-progress batch saves encrypted checkpoints. After an unexpected exit, check for moves that did not reach the last checkpoint.
- Restore requires a vacant original path, matching file and folder identities, and unchanged metadata including the change time. Unverifiable items need manual review. Partial restores keep the remaining entries. Empty folders stay in place.
- **Forget batch** removes the entire selected batch even with a search active. **Clear history** and disabling history in Settings clear all saved batches. These actions leave your files and saved rules intact.
- Windows encrypts the records for the current user under `%LOCALAPPDATA%\Files2FolderEnhanced.Portable`. Version 1.1 can read the legacy `last-move.dat` including interrupted 1.0 batches. Earlier versions cannot browse the new per-batch records. Back up important files first.

## CloudDrive2 and network drives

Set **Check (s)** and **Move (s)** separately from **0.1 to 60.0 seconds**. Both default to 1.0 second. Location checks use the preview interval. Upgrading from 0.3.0 preserves the previous interval for both phases.

| Setting | Behavior |
|---|---|
| **Auto** | Apply pacing to mapped network drives and volumes identified by `CloudDrive`, `Cloud Drive`, or `CloudFS`. |
| **Always** | Apply the delay even if a mount looks like a local disk or its volume information is unavailable. |
| **Off** | Process files sequentially with no added delay. |

**If your mount may go undetected, set Always before selecting files.** In **Settings → Drive pacing**, select a drive letter and enable **Override defaults**. Overrides follow the letter, so check them after remapping a drive. Mixed selections use the longest enabled interval per phase. Windows of this app queue tasks that share a drive letter within a Windows session.

The first item starts immediately. With 10 eligible files and one second between them, each phase adds about 9 seconds of waiting. You can also rest after a set number of items in paced batches. When extracting, folder discovery and file checks count their intervals separately. Set that number to 0 to disable rests. Time remaining is an estimate.

By default, the app pauses before the next item after three consecutive failures or a recognized disconnect error. Check the drive before resuming. Failed items are not retried automatically. Disable automatic preview if you want to choose the mode before the first check in Explorer.

![Earlier dark settings window with separate preview and move delays for a drive](settings-en.png)

A single file may involve several calls. The mount driver controls the requests sent to the provider. Pacing cannot guarantee that you will avoid rate limits. Start with a few disposable samples. The app does not use cloud APIs, read cookies, or upload paths.

## Explorer, command line, and removal

Under **Settings**, choose the display language and a light, dark, or system theme. File and folder commands can be registered independently for the current Windows user.

- For files, use **Show more options → Move Each File to Its Own Folder**. Switch to **One new folder** in the preview to combine them.
- For folders, enable **Settings → Folder menu…**, then use **Show more options → Move Files to Parent Folder**.
- Keep the app folder in place while registered. If another copy owns an entry, unregister it from its original location first. If two tools have identical menu titles, use the standalone app until you identify the correct one.

PowerShell accepts full paths. Both commands still require confirmation. For large selections, use Explorer to avoid command-line length limits.

```powershell
& .\Files2Folder.exe 'D:\Demo\A.mp4' 'D:\Demo\A.srt'
& .\Files2Folder.exe --extract 'D:\Demo\A' 'D:\Demo\B'
```

Alternatively, run the menu script from the extracted folder in regular 64-bit PowerShell.

```powershell
.\Classic.ps1 Install
.\Classic.ps1 Status
.\Classic.ps1 Install -Folders
.\Classic.ps1 Status -Folders
```

Check that `Server` points to the local `Shell.dll`. The file handler is `{89431C81-7C4E-4160-9533-F81560C06392}`. The folder handler is `{629FFEF1-021E-44EE-8D4E-11165829A870}`.

To uninstall or upgrade, remove the enabled entries under **Settings → File menu…** and **Folder menu…** in the original copy. You can also use the commands below. Versions before 0.4.0 have only the file command.

```powershell
.\Classic.ps1 Uninstall
.\Classic.ps1 Uninstall -Folders
.\Classic.ps1 Status
.\Classic.ps1 Status -Folders
```

Once the entries are empty, close the app and move or delete its folder. If Explorer holds the DLL open, wait until you next sign out of Windows. Removing menu entries leaves files, completed moves, local history, and preferences intact. Settings live under `HKCU\Software\Files2FolderEnhanced.Portable`.

## Safety and limitations

- Use absolute paths with a drive letter. UNC, device, and relative paths are unsupported. File pickers and drivers may have their own path length limits.
- The app rejects unsafe reparse points and skips duplicate paths and conflicts. In the default mode, a file without an extension occupies its own proposed folder name and is skipped. It can still be grouped under **One new folder**.
- Moves use a native same-volume rename with overwrite disabled. If the driver rejects the move, the app reports it and leaves the source intact. No copy-and-delete fallback is used. An empty folder may remain.
- The Explorer extension sends the entire selection to one process. It rejects selections over 100,000 items, paths over 32,767 UTF-16 code units, or a total payload over 64 MiB. Split a large selection into smaller batches.
- Portable and Lite use **Show more options**. During 1.0 development, two temporary classic commands were tested in Explorer with three files and two folders. Large selections were checked in an isolated Shell host. Small moves were checked on a real CloudFS mount during 1.0 development. The new 1.1 interface, live mounts, disconnect recovery, and the modern top-level menu still need hands-on testing.

## Build and test

Use Windows 11 x64, 64-bit PowerShell 7.4 or later, .NET SDK 10.0.405, Visual Studio 2022 with **Desktop development with C++**, and the Windows SDK. The tested toolchain uses MSVC 14.44.35207 and Windows SDK 10.0.26100.0. The app targets .NET 10. The first restore needs NuGet access or the matching cached packages.

Run the release script from a clean source directory.

```powershell
pwsh -NoProfile -File .\Release.ps1
```

The script stages the source, builds the native extension and both apps, compares the packaged components, and runs regression checks without registering Explorer commands. It writes three ZIPs, a SHA-256 manifest, and logs to `artifacts\release\1.1.0`. Use a fresh source directory for repeat builds. For a build without window interaction or layout tests, add `-Headless` to the release command. The test log records this choice.

```powershell
dotnet run --project tests -c Release
# For build agents without window interaction or layout tests
dotnet run --project tests -c Release -- --headless
# Optional real-time pacing and undo test with 500 temporary files, about 20 minutes
dotnet run --project tests -c Release -- --paced
```

For the junction and access checks, use x64 PowerShell 7.6 or newer with .NET 10 and set `$app` to the extracted application folder. Use a local NTFS volume with permission to create junctions and set access rules on new test directories. The access test temporarily denies subfolder creation in its own test directory and restores the original permissions.

```powershell
$work = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))
.\tests\Junction.ps1 -Core (Join-Path $app 'Core.dll') -Work $work.FullName
.\tests\Access.ps1 -Core (Join-Path $app 'Core.dll') -Work $work.FullName
```

For offline testing of the experimental Windows 11 menu package, run `pwsh -NoProfile -File .\package\Pack.ps1 -Folder $app` against a fresh extraction of the full ZIP. It writes an unsigned `.msix` next to the folder. Deploying it requires a matching [trusted package signature](https://learn.microsoft.com/windows/msix/package/sign-msix-package-guide). Keep Windows security settings enabled. The portable downloads work independently of MSIX.

The file core lives in `src/Core`, the WinForms interface in `src/App`, the C++ Explorer extension in `shell`, and the registration and packaging scripts in `package`. See the [test report](ACCEPTANCE.md) and [changelog](CHANGELOG.md) in Chinese.

## License

The project uses the [MIT License](LICENSE). The `licenses` folder in both packages contains .NET licenses and third-party notices.
