using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Files2Folder;

internal sealed partial class MainForm : Form
{
    private static AppLanguage language;
    private static bool Chinese =>
        language == AppLanguage.Chinese || language == AppLanguage.System &&
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    private static string T(string zh, string en) => Chinese ? zh : en;

    private readonly RegistryKey user;
    private readonly History history;
    private string[] selection = [];
    private IReadOnlyList<Item> plan = [];
    private CancellationTokenSource? pending;
    private BatchControl? operation;
    private UndoBatch? undoBatch;
    private bool readingHistory;
    private bool restored;
    private bool finished;
    private bool changing;
    private RuleSet? ruleSet;
    private NamingRule Rule => ruleSet == null && separate.Checked && undoBatch == null && naming.SelectedIndex > 0
        ? (NamingRule)naming.SelectedIndex : NamingRule.FileStem;
    private bool NeedsText => Rule is NamingRule.Prefix or NamingRule.RemoveText or NamingRule.Match;

    internal MainForm(string[] paths) : this(paths, Registry.CurrentUser, new History(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Files2FolderEnhanced.Portable"))) { }

    internal MainForm(string[] paths, RegistryKey user, History history)
    {
        this.user = user;
        this.history = history;
        BuildLayout();
        LoadPreferences();
        Display();
        choose.Click += ChooseFiles;
        pick.Click += ChooseFiles;
        foreach (var mode in new[] { separate, merge, extract })
            mode.CheckedChanged += async (_, _) =>
            {
                if (!mode.Checked || changing || pending != null || undoBatch != null) return;
                if (selection.Length > 0 && separate.Checked && preferences.AutoPreview) await RunBatch(selection);
                else EditFolder();
                if (merge.Checked) folderName.Focus();
            };
        folderName.TextChanged += (_, _) => EditFolder();
        naming.SelectedIndexChanged += (_, _) =>
        {
            if (changing) return;
            ruleText.Clear();
            EditFolder();
            if (NeedsText) ruleText.Focus();
        };
        ruleText.TextChanged += (_, _) => EditFolder();
        folderName.KeyDown += PreviewOnEnter;
        ruleText.KeyDown += PreviewOnEnter;
        void PreviewOnEnter(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            if (recheck.Visible && recheck.Enabled) recheck.PerformClick();
        }
        recheck.Click += async (_, _) => await RunBatch(selection);
        verify.Click += async (_, _) => await RunBatch(null, verifyOnly: true);
        run.Click += async (_, _) => await RunBatch(null);
        cancel.Click += (_, _) => { if (pending == null) Close(); else Stop(); };
        pause.Click += (_, _) =>
        {
            if (operation == null) return;
            if (operation.Reason == PauseReason.None) operation.Pause();
            else operation.Resume();
            UpdatePauseButton();
        };
        options.Click += (_, _) => EditSettings();
        editRules.Click += async (_, _) => await EditRules();
        resetRules.Click += async (_, _) => await ApplyRules(null);
        undo.Click += async (_, _) => await OpenUndo();
        browseHistory.Click += async (_, _) => await BrowseHistory();
        Activated += (_, _) => UpdateUndoButton();
        CancelButton = cancel;
        FormClosing += (_, e) => { if (pending != null) { Stop(); e.Cancel = true; } };
        AllowDrop = true;
        DragEnter += (_, e) =>
        {
            e.Effect = pending == null && e.Data?.GetDataPresent(DataFormats.FileDrop, false) == true
                ? DragDropEffects.Copy : DragDropEffects.None;
            if (e.Effect != DragDropEffects.None) empty.BackColor = Highlight;
        };
        DragLeave += (_, _) => empty.BackColor = Surface;
        DragDrop += async (_, e) =>
        {
            empty.BackColor = Surface;
            if (pending == null && e.Data is ITypedDataObject data &&
                data.TryGetData(DataFormats.FileDrop, false, out string[]? files) && files is { Length: > 0 })
                await SelectPaths(files);
        };
        Shown += async (_, _) =>
        {
            if (paths.Length > 0) await SelectPaths(paths);
            else ConfigureMenu(firstLaunch: true);
        };
    }

    internal void StartExtraction() => extract.Checked = true;

    private async void ChooseFiles(object? sender, EventArgs e)
    {
        if (extract.Checked && undoBatch == null)
        {
            using var folders = new FolderBrowserDialog
            {
                Description = T("选择要提取的文件夹，可多选", "Choose one or more folders to extract"),
                Multiselect = true, UseDescriptionForTitle = true, ShowNewFolderButton = false
            };
            if (folders.ShowDialog(this) == DialogResult.OK) await SelectPaths(folders.SelectedPaths);
            return;
        }
        using var dialog = new OpenFileDialog { Multiselect = true, DereferenceLinks = false };
        if (dialog.ShowDialog(this) == DialogResult.OK) await SelectPaths(dialog.FileNames);
    }

    private void ResetSelection(string[] files, UndoBatch? undoPlan = null, bool keepExclusions = false)
    {
        grid.RowCount = 0;
        plan = [];
        selection = files;
        undoBatch = undoPlan;
        finished = restored = false;
        ResetFilter(keepExclusions);
        drives = Pacing.Drives(files);
        SetProfile();
    }

    private async Task SelectPaths(string[] files)
    {
        if (pending != null) return;
        if (undoBatch != null) separate.Checked = true;
        ResetSelection(files);
        if (preferences.AutoPreview) await RunBatch(files);
        else Display();
    }

    private void EditFolder()
    {
        if (changing || pending != null || undoBatch != null) return;
        if (selection.Length > 0)
        {
            plan = [];
            ResetFilter(keepExclusions: true);
        }
        Display();
    }

    private void Warn(string text) => MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private static bool HistoryFailure(Exception ex) => PreferenceFailure(ex) ||
        ex is System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or
            InvalidDataException or InvalidOperationException or ArgumentException or WaitHandleCannotBeOpenedException;

    private void UpdateUndoButton()
    {
        undo.Enabled = pending == null && !readingHistory && (undoBatch != null || preferences.KeepHistory && history.Exists);
        browseHistory.Enabled = pending == null && !readingHistory && preferences.KeepHistory;
        undo.Text = undoBatch != null ? T("返回", "Back") : T("撤销上次…", "Undo last…");
    }

    private async Task OpenUndo(UndoBatch? chosen = null, string[]? subset = null)
    {
        if (pending != null || readingHistory || !preferences.KeepHistory) return;
        if (undoBatch != null && chosen == null)
        {
            ResetSelection([]);
            Display();
            return;
        }
        try
        {
            readingHistory = true;
            undo.Enabled = browseHistory.Enabled = false;
            var priorPlan = plan;
            var priorSelection = selection;
            var previous = chosen ?? await Task.Run(history.Load);
            if (IsDisposed || pending != null || !preferences.KeepHistory || plan != priorPlan || selection != priorSelection) return;
            if (previous == null) { Warn(T("暂无可撤销的操作。", "No saved moves.")); return; }
            ResetSelection(subset ?? previous.Records.Select(r => r.Current).ToArray(), previous);
            await RunBatch(selection);
        }
        catch (Exception ex) when (HistoryFailure(ex))
        {
            Warn(T("无法读取撤销记录。", "Could not open the undo record.") + "\n" + ex.Message);
        }
        finally
        {
            readingHistory = false;
            if (!IsDisposed) UpdateUndoButton();
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    private void ConfigureMenu(bool firstLaunch, IWin32Window? owner = null, bool folders = false)
    {
        if (ClassicMenu.Packaged) return;
        var registration = new ClassicMenu(user, AppContext.BaseDirectory, folders);
        try
        {
            if (firstLaunch && !registration.ShouldPrompt) return;
            bool installed = registration.IsRegistered();
            if (firstLaunch && installed) return;
            var question = installed
                ? T("要移除当前用户的“分别归入同名文件夹”右键菜单吗？", "Remove this copy's Explorer menu for the current user?")
                : T("要在文件右键菜单中添加“分别归入同名文件夹”吗？\n\n仅对当前用户生效。请保留程序所在目录。\n以后可在“设置 → 文件菜单…”中更改。",
                    "Add “Move Each File to Its Own Folder” to Explorer?\n\nFor this user only. Keep this folder in place.\nYou can change this later under “Settings → File menu…”.");
            if (folders)
                question = installed ? T("要移除“提取文件至上一级目录”文件夹菜单吗？", "Remove the “Move Files to Parent Folder” command?")
                    : T("要为当前用户添加“提取文件至上一级目录”文件夹菜单吗？\n保留原目录和嵌套文件。请保留程序所在目录。",
                        "Add “Move Files to Parent Folder” for this user?\nFolders and nested files stay in place. Keep the app folder in place.");
            if (!folders && !installed && registration.OtherHandlerPresent)
                question += T("\n\n检测到另一套同名工具，继续可能出现两个同名菜单。",
                    "\n\nAnother Files2Folder handler was detected. This may add a duplicate entry.");
            var choice = MessageBox.Show(owner ?? this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (choice == DialogResult.Yes)
            {
                registration.SetEnabled(!installed);
                SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED
                MessageBox.Show(owner ?? this, installed
                    ? T("已移除本程序的右键菜单。", "Explorer menu removed.")
                    : folders ? T("已注册。右键点击文件夹 → 显示更多选项 → 提取文件至上一级目录。",
                        "Registered. Right-click folders → Show more options → Move Files to Parent Folder.")
                    : T("已注册。选中文件，右键 → 显示更多选项 → 分别归入同名文件夹。",
                        "Registered. Select files, right-click → Show more options → Move Each File to Its Own Folder."), Text);
            }
            if (!folders && (firstLaunch || choice == DialogResult.Yes)) registration.RememberChoice();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or InvalidOperationException or ArgumentException)
        {
            MessageBox.Show(owner ?? this, ex.Message, T("右键菜单", "Explorer menu"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void Stop()
    {
        pending!.Cancel();
        cancel.Enabled = pause.Enabled = false;
        summary.Text = T("正在取消，当前操作完成后停止…", "Stopping after the current operation…");
    }

    private void UpdatePauseButton()
    {
        pause.Text = operation?.Reason == PauseReason.None ? T("暂停", "Pause") : T("继续", "Resume");
    }

    private async Task RunBatch(string[]? files, bool verifyOnly = false)
    {
        if (pending != null || verifyOnly && (!finished || files != null || filter.SelectedIndex > 0 ||
            !plan.Any(i => i.State == State.Moved)) ||
            files == null && !verifyOnly && (!run.Enabled || finished || filter.SelectedIndex > 0)) return;
        bool preview = files != null;
        var restore = undoBatch;
        bool pulling = restore == null && extract.Checked;
        string? folder = restore == null && merge.Checked ? folderName.Text : null;
        var rule = Rule;
        var active = restore == null ? ruleSet : null;
        string pattern = ruleText.Text;
        if (files != null)
        {
            ResetSelection(files, restore, keepExclusions: files == selection);
            if (files.Length == 0 || folder != null && string.IsNullOrWhiteSpace(folder) || NeedsText && pattern.Length == 0)
            {
                Display();
                if (folder != null) folderName.Focus();
                if (NeedsText) ruleText.Focus();
                return;
            }
        }
        using var job = new CancellationTokenSource();
        pending = job;
        var token = job.Token;
        var control = new BatchControl
        {
            RestEvery = preferences.RestEvery, RestMs = preferences.RestSeconds * 1000,
            FailureLimit = preferences.FailureLimit, PauseOnDisconnect = preferences.StopOnDisconnect,
            RecordUndo = preferences.KeepHistory,
            Filter = preview && active != null ? active.Filter : FileFilter.All
        };
        operation = control;
        choose.Enabled = pick.Enabled = options.Enabled = undo.Enabled = browseHistory.Enabled = grouping.Enabled = run.Enabled = false;
        ruleTools.Enabled = false;
        run.Visible = listTools.Visible = false;
        pause.Enabled = pause.Visible = true;
        UpdatePauseButton();
        cancel.Text = T("取消", "Cancel");
        bar.Value = 0;
        bar.Visible = true;
        var heading = verifyOnly ? T("正在核对位置", "Checking locations") : preview ? T("正在检查文件", "Checking files")
            : restore != null ? T("正在恢复文件", "Restoring files") : T("正在移动文件", "Moving files");
        title.Text = heading;
        summary.Text = T("准备中…", "Preparing…");
        if (preview)
        {
            grid.Visible = choose.Visible = pick.Visible = false;
            empty.Visible = true;
            intro.Text = pulling ? T("正在读取所选文件夹…", "Reading selected folders…") : T("正在生成预览…", "Preparing your preview…");
            example.Text = T("确认后才会移动文件", "Files only move after you confirm.");
        }
        ShowPacing();
        int total = files?.Length ?? plan.Count;
        bool Active(Item item) => verifyOnly ? item.State == State.Moved : item.State == State.Ready && !excluded.Contains(item.Source);
        int eligible = preview ? total : plan.Count(Active);
        int completed = 0, waiting = 0, delay = -1;
        string? warning = null;
        using var timer = new System.Windows.Forms.Timer { Interval = 150 };
        timer.Tick += (_, _) =>
        {
            if (token.IsCancellationRequested) return;
            UpdatePauseButton();
            var queued = Volatile.Read(ref waiting);
            int n = Volatile.Read(ref completed);
            if (pulling && preview && control.DiscoveredItems > 0) total = eligible = control.DiscoveredItems;
            bar.Maximum = total;
            bar.Value = Math.Min(n, total);
            if (!preview) grid.InvalidateColumn(StatusColumn);
            var reason = control.Reason;
            title.Text = reason == PauseReason.None ? heading : T("任务已暂停", "Paused");
            int activeTotal = preview ? control.Attempts + total - n : eligible;
            var eta = control.EstimateRemaining(activeTotal, Math.Max(0, Volatile.Read(ref delay)));
            var time = eta is { } span ? T("    预计剩余 ", "    Remaining ") + FormatTime(span) : "";
            summary.Text = $"{n} / {total}    {n * 100L / total}%{time}";
            var remaining = control.RemainingDelay.TotalSeconds;
            hint.Text = reason switch
            {
                PauseReason.Failures => T("连续失败，检查权限或磁盘后再继续。", "Repeated failures. Check the drive or permissions."),
                PauseReason.Disconnected => T("检测到断连错误，请检查挂载状态。", "Disconnect detected. Check the mount before resuming."),
                PauseReason.Manual => T("当前操作结束后暂停，继续时保留进度。", "Paused between items. Resume to continue."),
                _ when queued > 0 => T($"正在等待 {(char)queued}: 盘的其他任务…", $"Waiting for another task on {(char)queued}: …"),
                _ when remaining > 0 => T($"距下一项 {remaining:0.0} 秒", $"Next item in {remaining:0.0} s"),
                _ => (delay > 0 ? T($"间隔 {delay / 1000.0:0.0} 秒   ", $"{delay / 1000.0:0.0} s   ") : "") + control.CurrentFile
            };
        };
        timer.Start();
        try
        {
            plan = await Task.Run(() =>
            {
                var activeDrives = preview ? drives : Pacing.Drives(plan.Where(Active).Select(i => i.Source));
                using var lease = new DriveLease();
                lease.Acquire(activeDrives, token, c => Volatile.Write(ref waiting, c));
                Volatile.Write(ref waiting, 0);
                token.ThrowIfCancellationRequested();
                Volatile.Write(ref delay, preferences.ResolveDelay(activeDrives, preview || verifyOnly, token));
                History.Checkpoints? checkpoints = null;
                bool saving = true;
                var kind = pulling ? MoveKind.Extract : folder != null ? MoveKind.Merge : MoveKind.Separate;
                void Report(int n)
                {
                    Volatile.Write(ref completed, n);
                    if (!saving || checkpoints == null || n == total || control.ResultAt(n - 1)?.Receipt is not { } receipt) return;
                    try { checkpoints.Add(receipt); }
                    catch (Exception ex) when (HistoryFailure(ex))
                    {
                        // Keep the actual move results, and still try the final atomic snapshot.
                        saving = false;
                    }
                }
                if (verifyOnly) return Moves.VerifyLocations(plan, token, Report, delay, control);
                if (files != null)
                {
                    if (restore != null)
                    {
                        history.CheckCurrent(restore);
                        return Moves.PreviewUndo(restore.Selected(files), token, Report, delay, control);
                    }
                    if (pulling) return Moves.PreviewExtract(files, token, Report, delay, control);
                    if (folder == null && active != null) return Moves.PreviewSteps(files, active.Steps, token, Report, delay, control);
                    return folder == null ? Moves.PreviewRule(files, rule, pattern, token, Report, delay, control)
                        : Moves.PreviewMerge(files, folder, token, Report, delay, control);
                }
                if (restore != null) history.CheckCurrent(restore);
                else if (control.RecordUndo && eligible > 1) checkpoints = new History.Checkpoints(history, user, delay > 0, kind);
                var results = Moves.Execute(plan, token, Report, delay, control, excluded);
                if (preferences.KeepHistory)
                {
                    try { history.SaveResults(results, restore, user, checkpoints, kind); }
                    catch (Exception ex) when (HistoryFailure(ex)) { warning = ex.Message; }
                }
                return results;
            });
            resolvedDelay = delay;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            plan = preview ? [] : verifyOnly ? Moves.VerifyLocations(plan, token) : Moves.Execute(plan, token, excluded: excluded);
        }
        catch (Exception ex) when (HistoryFailure(ex))
        {
            Warn(ex.Message);
            if (!verifyOnly) ResetSelection([]);
            return;
        }
        finally
        {
            timer.Stop();
            operation = null;
            pending = null;
            bar.Visible = pause.Visible = false;
            choose.Enabled = pick.Enabled = options.Enabled = grouping.Enabled = ruleTools.Enabled = cancel.Enabled = true;
            if (plan.Count == 0 || verifyOnly) Display();
        }
        if (verifyOnly)
        {
            if (token.IsCancellationRequested) listHint.Text = T("已停止核对，没有移动文件。", "Check stopped. No files moved.");
            return;
        }
        finished = !preview;
        if (finished)
        {
            restored = undoBatch != null;
            selection = [];
            undoBatch = null;
            changing = true;
            folderName.Clear();
            changing = false;
            ResetFilter();
        }
        Display();
        if (preview && token.IsCancellationRequested)
            summary.Text = T("已取消预览，没有移动文件。", "Preview cancelled. No files moved.");
        if (warning != null) Warn(T("移动结果已保留，但未能更新撤销记录。请核对清单。", "Moves are complete but undo history could not be updated. Review the results.") + "\n" + warning);
    }

    private static string FormatTime(TimeSpan span) =>
        (span.Days > 0 ? $"{span.Days}d " : "") + span.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
}
