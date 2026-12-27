# 方案与交接

基线为仅有 AGENTS.md 的 Windows 11 x64 空目录。按以下顺序验收。进度和未通过项见 ACCEPTANCE.md。

1. C# / .NET 8 核心只接受显式绝对路径。预览记录文件身份，执行逐级固定目录、拒绝重解析点，以文件句柄作同卷不覆盖改名。临时树比对路径清单和 SHA-256。
2. WinForms 离线界面提供文件选择、确认、进度、停止和逐项报告。C++ x64 IExplorerCommand 读取 IShellItemArray，通过匿名管道将一次选区交给一个进程。先在独立测试宿主验证 COM 和 50、100、500 项传递。
3. 现代菜单使用 MSIX 包身份、COM Surrogate 和 windows.fileExplorerContextMenus。经典入口为 HKCU ExplorerCommandHandler。分别验证打包、注册与注销，不改变系统安全策略。可行性以实测为准。
4. 0.3.0 支持分别归类和合并到一个新文件夹。两种模式共用预览、确认、网盘限速和取消。提取、撤销和更多设置仍待后续开发。
5. 回归，打包独立 win-x64 应用，记录构建条件、哈希和下一步。

依据 [微软 Shell 扩展说明](https://learn.microsoft.com/windows/apps/desktop/modernize/desktop-to-uwp-extensions)、[IExplorerCommand](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nn-shobjidl_core-iexplorercommand)、[FILE_RENAME_INFO](https://learn.microsoft.com/windows/win32/api/winbase/ns-winbase-file_rename_info)。
