using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Files2Folder;

internal sealed partial class MainForm : Form
{
    private static string T(string zh, string en) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? zh : en;

    private string[] selection = [];
    private IReadOnlyList<Item> plan = [];
    private CancellationTokenSource? pending;
    private bool? detected;
    private bool preferenceError;
    private Pacing Pace => new((PaceMode)Array.FindIndex(modes, button => button.Checked),
        (int)(decimal.Round(seconds.Value, 1) * 1000));

    internal MainForm(string[] paths)
    {
        BuildLayout();
        Display(false);
        choose.Click += ChooseFiles;
        pick.Click += ChooseFiles;
        merge.CheckedChanged += async (_, _) =>
        {
            folderName.Visible = merge.Checked;
            if (!merge.Checked && selection.Length > 0) await RunBatch(selection);
            else EditFolder();
            if (merge.Checked) folderName.Focus();
        };
        folderName.TextChanged += (_, _) => EditFolder();
        folderName.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            if (recheck.Visible && recheck.Enabled) recheck.PerformClick();
        };
        recheck.Click += async (_, _) => await RunBatch(selection);
        run.Click += async (_, _) => await RunBatch(null);
        cancel.Click += (_, _) => { if (pending == null) Close(); else Stop(); };
        CancelButton = cancel;
        FormClosing += (_, e) => { if (pending != null) { Stop(); e.Cancel = true; } };
        AllowDrop = true;
        DragEnter += (_, e) =>
        {
            e.Effect = pending == null && e.Data?.GetDataPresent(DataFormats.FileDrop) == true
                ? DragDropEffects.Copy : DragDropEffects.None;
            if (e.Effect != DragDropEffects.None) empty.BackColor = Highlight;
        };
        DragLeave += (_, _) => empty.BackColor = Surface;
        DragDrop += async (_, e) =>
        {
            empty.BackColor = Surface;
            if (pending == null && e.Data?.GetData(DataFormats.FileDrop) is string[] files) await RunBatch(files);
        };
        menu.Click += (_, _) => ConfigureMenu(firstLaunch: false);
        Shown += async (_, _) =>
        {
            LoadPacing();
            if (paths.Length > 0) await RunBatch(paths);
            else ConfigureMenu(firstLaunch: true);
        };
    }

    private async void ChooseFiles(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog { Multiselect = true, DereferenceLinks = false };
        if (dialog.ShowDialog(this) == DialogResult.OK) await RunBatch(dialog.FileNames);
    }

    private void EditFolder()
    {
        if (selection.Length > 0) plan = [];
        if (plan.Count == 0) Display(false);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    private void ConfigureMenu(bool firstLaunch)
    {
        var registration = new ClassicMenu(Registry.CurrentUser, AppContext.BaseDirectory);
        try
        {
            if (firstLaunch && !registration.ShouldPrompt) return;
            bool installed = registration.IsRegistered();
            if (firstLaunch && installed) return;
            var question = installed
                ? T("要移除当前用户的“分别归入同名文件夹”右键菜单吗？", "Remove this copy's Explorer menu for the current user?")
                : T("要在右键菜单中添加“分别归入同名文件夹”吗？\n\n仅对当前用户生效。请保留程序所在目录。\n以后可点“右键菜单…”更改。",
                    "Add “Move Each File to Its Own Folder” to Explorer?\n\nFor this user only. Keep this folder in place.\nYou can change this later under “Explorer menu…”.");
            if (!installed && registration.OtherHandlerPresent)
                question += T("\n\n检测到另一套同名工具，继续可能出现两个同名菜单。",
                    "\n\nAnother Files2Folder handler was detected. This may add a duplicate entry.");
            var choice = MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (choice == DialogResult.Yes)
            {
                registration.SetEnabled(!installed);
                SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED
                MessageBox.Show(this, installed
                    ? T("已移除本程序的右键菜单。", "Explorer menu removed.")
                    : T("已注册。选中文件，右键 → 显示更多选项 → 分别归入同名文件夹。",
                        "Registered. Select files, right-click → Show more options → Move Each File to Its Own Folder."), Text);
            }
            if (firstLaunch || choice == DialogResult.Yes) registration.RememberChoice();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or InvalidOperationException or ArgumentException)
        {
            MessageBox.Show(this, ex.Message, T("右键菜单", "Explorer menu"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static bool PreferenceFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private void LoadPacing()
    {
        try
        {
            var pace = Pacing.Load(Registry.CurrentUser);
            modes[(int)pace.Mode].Checked = true;
            seconds.Value = pace.IntervalMs / 1000m;
        }
        catch (Exception ex) when (PreferenceFailure(ex)) { preferenceError = true; }
        foreach (var button in modes) button.CheckedChanged += SavePacing;
        seconds.ValueChanged += SavePacing;
        ShowPacing();
    }

    private void SavePacing(object? sender, EventArgs e)
    {
        if (sender is RadioButton { Checked: false }) return;
        try { Pace.Save(Registry.CurrentUser); preferenceError = false; }
        catch (Exception ex) when (PreferenceFailure(ex)) { preferenceError = true; }
        ShowPacing();
    }

    private void ShowPacing()
    {
        var pace = Pace;
        seconds.Enabled = pace.Mode != PaceMode.Off;
        bool active = pace.Delay(detected == true) > 0;
        hint.ForeColor = active ? Accent : Muted;
        hint.Text = pace.Mode switch
        {
            PaceMode.Off => T("预览和移动均不等待。", "No delay between items."),
            _ when active && pending != null => T($"每项间隔 {seconds.Value:0.0} 秒，等待期间可随时取消。",
                $"{seconds.Value:0.0} s between items. Cancel at any time."),
            PaceMode.Always => T("所有盘均限速，预览和移动时逐项等待。", "Delay between items on all drives."),
            _ when detected == true => T("已识别 CloudDrive 或网络盘，整批限速。", "CloudDrive or network drive · entire batch paced."),
            _ when detected == false => T("本批不限速。挂载盘未识别时可选“始终”。", "No delay. For undetected mounts choose Always."),
            _ => T("自动识别 CloudDrive 和网络盘，预览与移动均限速。", "Pace previews and moves on CloudDrive and network drives.")
        };
        if (preferenceError) hint.Text += T("  设置仅本次有效。", "  Settings unavailable.");
    }

    private void Stop()
    {
        pending!.Cancel();
        cancel.Enabled = false;
        summary.Text = T("正在取消，当前操作完成后停止…", "Stopping after the current operation…");
    }

    private async Task RunBatch(string[]? files)
    {
        if (pending != null || files == null && !run.Enabled) return;
        bool preview = files != null;
        string? folder = merge.Checked ? folderName.Text : null;
        if (files != null)
        {
            grid.RowCount = 0;
            plan = [];
            selection = files;
            detected = null;
            if (folder != null && string.IsNullOrWhiteSpace(folder))
            {
                Display(false);
                folderName.Focus();
                return;
            }
        }
        int count = files?.Length ?? plan.Count;
        using var job = new CancellationTokenSource();
        pending = job;
        var token = job.Token;
        var pace = Pace;
        choose.Enabled = pick.Enabled = menu.Enabled = settings.Enabled = grouping.Enabled = run.Enabled = false;
        run.Visible = false;
        cancel.Text = T("取消", "Cancel");
        bar.Value = 0;
        bar.Maximum = count;
        bar.Visible = true;
        title.Text = preview ? T("正在检查文件", "Checking files") : T("正在移动文件", "Moving files");
        summary.Text = $"0 / {count}";
        if (preview)
        {
            grid.Visible = choose.Visible = pick.Visible = false;
            empty.Visible = true;
            intro.Text = T("正在生成预览…", "Preparing your preview…");
            example.Text = T("确认后才会移动文件", "Files only move after you confirm.");
        }
        ShowPacing();
        var clock = Stopwatch.StartNew();
        void Report(int n)
        {
            if (n != 1 && n != count && clock.ElapsedMilliseconds < 75) return;
            clock.Restart();
            BeginInvoke(() =>
            {
                if (pending != job || token.IsCancellationRequested) return;
                summary.Text = $"{n} / {count}    {n * 100L / count}%";
                bar.Value = n;
                if (!preview) grid.InvalidateColumn(2);
            });
        }
        try
        {
            if (pace.Mode == PaceMode.Auto && detected == null)
            {
                var sources = files ?? plan.Select(item => item.Source);
                detected = await Task.Run(() => Pacing.Detect(sources, token));
                ShowPacing();
            }
            int delay = pace.Delay(detected == true);
            plan = await Task.Run(() => files == null ? Moves.Execute(plan, token, Report, delay)
                : folder == null ? Moves.Preview(files, token, Report, delay)
                : Moves.PreviewMerge(files, folder, token, Report, delay));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            plan = preview ? [] : Moves.Execute(plan, token);
        }
        finally
        {
            pending = null;
            bar.Visible = false;
            choose.Enabled = pick.Enabled = menu.Enabled = settings.Enabled = grouping.Enabled = cancel.Enabled = true;
            ShowPacing();
        }
        Display(!preview);
        if (preview && token.IsCancellationRequested)
            summary.Text = T("已取消预览，没有移动文件。", "Preview cancelled. No files moved.");
    }

    private void Display(bool finished)
    {
        if (finished)
        {
            selection = [];
            folderName.Clear();
        }
        bool hasFiles = selection.Length > 0 || plan.Count > 0;
        empty.Visible = pick.Visible = !hasFiles;
        grid.Visible = choose.Visible = hasFiles;
        recheck.Visible = !finished && hasFiles && (merge.Checked || plan.Count == 0);
        recheck.Enabled = !merge.Checked || !string.IsNullOrWhiteSpace(folderName.Text);
        run.Enabled = run.Visible = false;
        cancel.Text = T("关闭", "Close");
        if (plan.Count == 0)
        {
            detected = null;
            title.Text = merge.Checked ? T("合并归入新文件夹", "Move to One New Folder")
                : T("分别归入同名文件夹", "Move Each File to Its Own Folder");
            summary.Text = merge.Checked
                ? T("选择同一目录中的文件，输入未使用的文件夹名后预览。", "Select files from one folder and enter an unused folder name.")
                : T("只移动选中的文件，已有文件不会被覆盖。", "Only selected files move. Existing files are never overwritten.");
            if (hasFiles)
            {
                grid.RowCount = selection.Length;
                grid.Invalidate();
                summary.Text = T($"已选 {selection.Length} 项，", $"{selection.Length} selected. ") +
                    (recheck.Enabled ? T("请预览新的目标路径。", "Preview the new destinations.")
                    : T("请输入新文件夹名后预览。", "Enter a folder name to preview."));
            }
            intro.Text = T("将文件拖到这里", "Drop files here");
            example.Text = merge.Checked ? T(@"A.mp4 + B.txt   →   合集\", @"A.mp4 + B.txt   →   Collection\")
                : @"A.v2.mp4   →   A.v2\A.v2.mp4";
            ShowPacing();
            return;
        }
        int ready = 0, moved = 0, skipped = 0, failed = 0, cancelled = 0;
        foreach (var item in plan)
        {
            switch (item.State)
            {
                case State.Ready: ready++; break;
                case State.Moved: moved++; break;
                case State.Skipped: skipped++; break;
                case State.Failed: failed++; break;
                case State.Cancelled: cancelled++; break;
            }
        }
        title.Text = finished ? T("操作结果", "Results") : merge.Checked
            ? T("合并预览", "Merge preview") : T("移动预览", "Preview");
        summary.Text = T($"共 {plan.Count} 项    ", $"{plan.Count} items    ") +
            (finished ? T($"成功 {moved}    取消 {cancelled}", $"Moved {moved}    Cancelled {cancelled}")
                : T($"待移动 {ready}", $"Ready {ready}")) +
            T($"    跳过 {skipped}    失败 {failed}", $"    Skipped {skipped}    Failed {failed}");
        if (!finished && merge.Checked && ready == 0 && plan.All(i => i.Reason == plan[0].Reason))
            summary.Text = T($"共 {plan.Count} 项    ", $"{plan.Count} items    ") + Status(plan[0]);
        grid.RowCount = plan.Count;
        grid.ClearSelection();
        grid.Invalidate();
        if (!finished && ready > 0)
        {
            run.Text = T($"确认移动 {ready} 项", $"Confirm move ({ready})");
            run.Enabled = run.Visible = true;
            cancel.Text = T("取消", "Cancel");
        }
    }
}
