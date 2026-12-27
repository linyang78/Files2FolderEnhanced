# Files2Folder Enhanced

**Windows 11 x64 · 便携预览版 0.3.0 · [MIT](LICENSE)**

[下载 Windows x64 便携包](https://github.com/linyang78/Files2FolderEnhanced/releases/download/v0.3.0/Files2FolderEnhanced-0.3.0-win-x64.zip) · [发布说明和 SHA-256](https://github.com/linyang78/Files2FolderEnhanced/releases/tag/v0.3.0) · [English quick start](#english-quick-start)

在资源管理器中选中文件，一次完成归类。可以为每个文件分别建文件夹，也可以把所选文件移入一个新文件夹。程序只处理选区，先预览、再确认，不覆盖已有文件。自带 .NET 8 运行时，支持中文和英文，无需管理员权限、账户或常驻进程。

| 归类方式 | 选择的文件 | 移动后的位置 |
|---|---|---|
| 分别归类（默认） | `A.mp4`、`A.srt`、`B.v2.txt` | `A\A.mp4`、`A\A.srt`、`B.v2\B.v2.txt` |
| 合并归入新文件夹 | `A.mp4`、`A.srt`、`B.v2.txt` | 输入“合集”后得到 `合集\A.mp4`、`合集\A.srt`、`合集\B.v2.txt` |

![合并预览示例，6 个文件将移入新建的“海边旅行”文件夹](preview.png)

## 快速使用

1. 从可信来源取得 `Files2FolderEnhanced-0.3.0-win-x64.zip`，完整解压到当前用户独占、可长期保留的本地目录。保留所有文件和子目录。此包未签名，可用 `Get-FileHash .\Files2FolderEnhanced-0.3.0-win-x64.zip -Algorithm SHA256` 与 `SHA256SUMS.txt` 核对。
2. 双击 **Files2Folder.exe**。首次询问是否添加右键菜单时，点 **是** 即可注册，无需输入命令。选 **否** 后不再自动询问，仍可在主窗口点击 **右键菜单…** 更改。
3. 在资源管理器里选中文件，右键 → **显示更多选项** → **分别归入同名文件夹**。也可以直接在程序中选择或拖入文件。
4. 默认按文件名分别归类。如要归入同一个文件夹，切换到 **合并归入新文件夹**，输入新名称，点击 **预览** 或按回车。修改名称后需重新预览。
5. 核对源文件名、所在目录、目标路径和跳过原因。悬停可查看完整路径，选中清单行按 Ctrl+C 可复制明细。确认按钮上的数字是本批待移动的数量。
6. 点击 **确认移动**。可在预览、限速等待或移动时取消。正在进行的文件系统调用需要先返回，已完成的移动会保留。结束后核对成功、跳过、失败及取消的项目。

也可以从 PowerShell 传入一个或多个完整路径，程序仍会要求确认。大批量选区建议使用资源管理器菜单，避免命令行长度限制。

```powershell
& .\Files2Folder.exe 'D:\Demo\A.mp4' 'D:\Demo\A.srt'
```

## 如何合并到同一个文件夹

- 请选择同一父目录下的文件，输入单个未占用的文件夹名，如 `2026 年旅行`。可以先选模式和名称再拖入文件，也可以在右键打开的默认预览中切换模式。原有右键菜单名称保持不变。
- 文件夹在确认后才创建。合并操作不复用已有目录，若名称被占用或选区来自不同父目录，整批不会执行。路径分隔符、保留名和空名称不可用。
- 文件名及扩展名保持原样，无扩展名文件也能合并。移动期间若新目录被替换或驱动不能提供可靠的目录标识，程序会跳过无法安全确认的项目。已完成的移动不会自动撤销。

## CloudDrive2 和网络盘

窗口左下角的 **网盘限速** 同时控制预览检查和确认后的移动。首次使用默认为 **自动**，间隔 **1.0 秒**。可以直接输入 0.1 到 60.0 秒。设置仅在当前用户下保存，独立启动和右键启动共用。

| 选项 | 效果 |
|---|---|
| 自动 | 仅查询选区所在的盘符。遇到 Windows 网络驱动器，或卷标、文件系统名包含 `CloudDrive` 或 `Cloud Drive` 时，整批限速。普通本地盘不加延迟。 |
| 始终 | 无论检测结果如何，所有选区都按设置间隔处理。挂载盘显示为普通本地磁盘、使用自定义卷标或无法读取卷信息时，建议选此项。 |
| 不限速 | 不加额外延迟，仍按顺序处理。 |

**担心挂载盘无法识别时，先单独打开 EXE，选“始终”并设置间隔，再选择文件或使用右键菜单。** 右键启动会立即预览。在预览完成后更改选项，只影响接下来的移动和以后的任务。

每个阶段的首项立即开始，后续文件在上一项处理完后等待。重复或格式非法的输入无需访问文件系统，执行时已标记跳过的项目也不额外等待。举例来说，10 个可移动文件、每项 1 秒，预览和执行分别增加约 9 秒等待。单个文件涉及多次查询、建目录和改名，程序不能限制挂载驱动内部的请求数，也不能保证避免服务商限流。请遵守服务商规则，用少量可丢弃的样本先验证，避免同时开启多个任务。

模式和间隔保存在 `HKCU\Software\Files2FolderEnhanced.Portable` 下的 `PaceMode`、`IntervalMs`，不记录文件路径。无法保存时窗口会提示。卸载菜单保留个人设置。

## 可选的资源管理器经典菜单

右键菜单仅针对当前 Windows 用户。注册成功后请保留程序所在目录。右键或带文件参数启动会直接预览文件。若未出现首次提示，可点主窗口的“右键菜单…”查看或操作。程序将已作选择的标记保存在 `HKCU\Software\Files2FolderEnhanced.Portable\MenuPromptSeen`，注销菜单后保留此标记。

如检测到另一套同名工具，建议选“否”，直接使用本版 EXE，以免出现两个同名菜单。程序不会覆盖其他目录的注册。需要兼容旧版脚本时，可选用普通权限的 **64 位 PowerShell** 在解压目录运行以下命令。

```powershell
.\Classic.ps1 Install
.\Classic.ps1 Status
```

确认 Server 指向当前目录的 Shell.dll，Handler 为 `{89431C81-7C4E-4160-9533-F81560C06392}`。Ctrl 或 Shift 选择文件，右键 → 显示更多选项 → **分别归入同名文件夹**。英文菜单为 **Move Each File to Its Own Folder**。选区应在一个预览窗口内完整显示，数量或路径不符时取消。

### 卸载或更换版本

在原目录启动程序，点击 **右键菜单…**，确认移除后再关闭应用并移动或删除程序目录。若旧版为 0.1.0，请先在旧目录执行下方命令，确认 Server 和 Handler 均已清空，再从新目录注册。Explorer 仍占用 DLL 时可等待下次正常注销 Windows。注销不移动或删除用户文件，也不会撤销已完成的归类。

```powershell
.\Classic.ps1 Uninstall
.\Classic.ps1 Status
```

## 行为与限制

- “分别归类”按最后一个扩展名前的主名分组。同主名文件可共用普通目录，来自不同父目录的文件各自在原目录整理。无扩展名文件占用自身的目标目录名，安全跳过。空主名、保留名称、目录、重复项及不安全的重解析点也会跳过。
- 当前接受带盘符的完整路径。未支持 UNC、设备路径和相对路径。较长路径通过文件核心测试，选择对话框和驱动仍可能有限制。
- 执行前复核源文件身份、大小和时间等元数据，逐级检查目录，以 Windows 文件句柄执行禁止覆盖的同卷改名。目标已存在时保留两份文件。移动失败可能留下空目录。无复制后删除的回退逻辑。
- 操作结果保留在当前窗口。此版尚未提供撤销或提取功能。处理重要资料前请先备份。
- 0.1.0 曾在 Windows 11 x64 实测三文件经典菜单流程，测试命令使用独立标题和 CLSID。0.3.0 的 50、100、500 项通过文件核心和独立 Shell 宿主测试。资源管理器大批量、权限不足、CloudDrive2、断连及现代一级菜单尚未通过实机验收。挂载盘行为取决于驱动，请先使用可丢弃样本。
- 程序不连接网盘 API、不上传路径、不读取 Cookie。MSIX 实验文件仅随源码提供。请勿为此降低系统安全设置。

## 从源码构建与测试

在 Windows 11 x64 安装 PowerShell 7.4 以上、.NET SDK 9.0.318、Visual Studio 2022 的 C++ 桌面开发工具及 Windows SDK。验证环境使用 MSVC 14.44.35207、Windows SDK 10.0.26100.0。目标框架为 .NET 8，发布运行包固定为 8.0.31。首次还原需要相应的 NuGet 包或本地缓存。

在干净的源码根目录执行以下命令。构建脚本不会注册菜单。

```powershell
pwsh -NoProfile -File .\Release.ps1
```

脚本在 `artifacts\build-*` 下暂存本次源文件，编译原生 DLL 和独立应用，解压 ZIP 并对包中的 Core.dll 和 Shell.dll 运行临时文件及选区测试。结果为 `artifacts\release\0.3.0` 内的两个 ZIP、SHA-256 清单及两份测试日志。重复构建请用新的源码目录，防止覆盖原发布物。

单独执行 `dotnet run --project tests -c Release` 可运行文件核心和布局回归。目录联接测试需要支持创建联接的本地文件系统。在源码目录中，将 `$app` 设置为解压后的应用目录后执行

```powershell
$work = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))
.\tests\Junction.ps1 -Core (Join-Path $app 'Core.dll') -Work $work.FullName
```

核心位于 `src/Core`，WinForms 界面位于 `src/App`，原生 IExplorerCommand 位于 `shell`，注册脚本和实验性包清单位于 `package`。详见 [验收记录](ACCEPTANCE.md) 和 [变更日志](CHANGELOG.md)。项目源代码采用 [MIT 许可](LICENSE)，随包的 .NET 组件许可与第三方声明位于 `licenses`。

## English quick start

Extract the entire win-x64 ZIP and run **Files2Folder.exe**. Select or drop files, review the destinations, then choose **Confirm move**. Existing files are never overwritten. Cancel stops pending moves. Completed moves remain in place. There is no undo in this preview.

**Separate folders** is the default. To group several files from the same directory, choose **One new folder**, enter an unused folder name and click **Preview**. Review the destination paths, then click **Confirm move**. Editing the name invalidates the previous preview. Existing directories are never reused in this mode.

**Pacing** defaults to **Auto** with a 1.0 s interval. A mapped network drive or a volume label or file system name containing “CloudDrive” or “Cloud Drive” activates pacing for the whole batch. If your mount looks like a local disk, open the app and choose **Always** before using the Explorer menu. **Off** adds no delay. You can enter 0.1–60.0 s between files. This applies to both preview and execution. Preferences are saved for the current user. Actual provider requests depend on the driver. Test with disposable samples first.

On first launch, click **Yes** to register the classic menu for your Windows account. Use **Show more options → Move Each File to Its Own Folder**. Choose **No** to skip setup. Use **Explorer menu…** in the main window to register later or remove the entry before relocating the app. If another app already provides the same menu title, use the standalone EXE to avoid ambiguity.
