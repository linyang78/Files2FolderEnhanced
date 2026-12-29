using Microsoft.Win32;

namespace Files2Folder;

internal sealed partial class MainForm
{
    private Preferences preferences = new();
    private char[] drives = [];
    private char? Profile => drives.Length == 1 && preferences.Profiles.ContainsKey(drives[0]) ? drives[0] : null;
    private bool changingProfile;
    private bool preferenceError;
    private int? resolvedDelay;

    private static bool PreferenceFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private void LoadPreferences()
    {
        try { preferences = Preferences.Load(user); }
        catch (Exception ex) when (PreferenceFailure(ex)) { preferenceError = true; }
        ApplyTheme();
        ApplyLanguage();
        SetProfile();
        foreach (var button in modes) button.CheckedChanged += SavePacing;
        seconds.ValueChanged += SavePacing;
        previewSeconds.ValueChanged += SavePacing;
    }

    private void SetProfile()
    {
        changingProfile = true;
        var profile = preferences.For(Profile);
        modes[(int)profile.Mode].Checked = true;
        previewSeconds.Value = profile.PreviewMs / 1000m;
        seconds.Value = profile.IntervalMs / 1000m;
        changingProfile = false;
        resolvedDelay = null;
        ShowPacing();
    }

    private void SavePacing(object? sender, EventArgs e)
    {
        if (changingProfile || sender is RadioButton { Checked: false }) return;
        var pace = new Pacing((PaceMode)Array.FindIndex(modes, b => b.Checked), Milliseconds(seconds), Milliseconds(previewSeconds));
        var drive = Profile;
        if (drive.HasValue) preferences.Profiles[drive.Value] = pace;
        else preferences.Default = pace;
        try { pace.Save(user, drive); preferenceError = false; }
        catch (Exception ex) when (PreferenceFailure(ex)) { preferenceError = true; }
        resolvedDelay = null;
        ShowPacing();
    }

    private static int Milliseconds(NumericUpDown input) => (int)(decimal.Round(input.Value, 1) * 1000);

    private void ShowPacing()
    {
        var pace = preferences.For(Profile);
        bool mixed = drives.Length > 1 && drives.Any(preferences.Profiles.ContainsKey);
        settings.Enabled = !mixed && pending == null;
        previewSeconds.Enabled = seconds.Enabled = pace.Mode != PaceMode.Off;
        hint.ForeColor = preferenceError ? Ink : Muted;
        if (preferenceError)
        {
            hint.Text = T("无法保存设置，当前选择仅本次有效。", "Settings unavailable. Changes apply to this session only.");
            return;
        }
        if (mixed)
        {
            hint.Text = T("多盘混选，整批使用已启用的最长间隔。", "Mixed drives use the longest enabled interval.");
            if (resolvedDelay is int ms)
                hint.Text = finished ? T($"本次移动间隔 {ms / 1000.0:0.0} 秒，按勾选项所在盘计算。", $"Move delay {ms / 1000.0:0.0} s for the selected drives.")
                    : T($"预览间隔 {ms / 1000.0:0.0} 秒，移动按勾选项所在盘计算。", $"Preview delay {ms / 1000.0:0.0} s. Moves use checked drives only.");
            return;
        }
        var prefix = Profile is char letter ? $"{letter}:  ·  " : "";
        hint.Text = prefix + (pace.Mode switch
        {
            PaceMode.Off => T("不限速，文件仍按顺序处理。", "No added delay. Files are processed in order."),
            PaceMode.Always => T("始终限速，预览与移动间隔分别生效。", "Delays apply to previews and moves."),
            _ when resolvedDelay > 0 => T("已识别网络盘或 CloudDrive，整批限速。", "Network drive or CloudDrive detected. Pacing is on."),
            _ when resolvedDelay == 0 => T("本批不限速。挂载盘未识别时可选“始终”。", "No delay. Use Always for undetected mounts."),
            _ => T("自动识别 CloudDrive 和网络盘，间隔单位为秒。", "Automatic pacing for CloudDrive and network drives.")
        });
    }

    private void EditSettings()
    {
        using var dialog = new SettingsDialog(this);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ApplyPreferences(dialog.Edited);
    }

    private void ApplyPreferences(Preferences updated)
    {
        try
        {
            updated.Save(user, preferences);
            preferenceError = false;
        }
        catch (Exception ex) when (PreferenceFailure(ex)) { preferenceError = true; }
        bool clear = preferences.KeepHistory && !updated.KeepHistory;
        preferences = updated;
        if (clear)
        {
            try { history.Clear(); }
            catch (Exception ex) when (HistoryFailure(ex)) { Warn(ex.Message); }
            if (undoBatch != null) ResetSelection([]);
        }
        ApplyTheme();
        ApplyLanguage();
        SetProfile();
        Display();
    }

    internal sealed class SettingsDialog : Form
    {
        internal readonly Preferences Edited;
        private readonly ComboBox language = Choice(182);
        private readonly ComboBox theme = Choice(125);
        private readonly ComboBox drive = Choice(182);
        private readonly CheckBox custom = new() { AutoSize = true };
        private readonly RadioButton[] speed = [ModeChoice(T("自动", "Auto"), 94),
            ModeChoice(T("始终限速", "Always"), 100), ModeChoice(T("不限速", "Off"), 94)];
        private readonly NumericUpDown checkDelay = IntervalInput();
        private readonly NumericUpDown moveDelay = IntervalInput();
        private readonly NumericUpDown every = new() { Minimum = 0, Maximum = 100000, Width = 88 };
        private readonly NumericUpDown rest = new() { Minimum = 1, Maximum = 3600, Width = 76 };
        private readonly NumericUpDown failures = new() { Minimum = 0, Maximum = 1000, Width = 88 };
        private readonly CheckBox disconnect = new() { AutoSize = true };
        private readonly CheckBox automatic = new() { AutoSize = true };
        private readonly CheckBox remember = new() { AutoSize = true };
        private char? editing;
        private bool loading;

        internal SettingsDialog(MainForm owner)
        {
            var initial = owner.preferences;
            Edited = new Preferences { Default = initial.Default, Profiles = new(initial.Profiles) };
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = T("设置", "Settings") + " · Files2Folder Enhanced";
            StartPosition = FormStartPosition.CenterParent;
            Font = owner.Font;
            BackColor = owner.BackColor;
            ForeColor = Ink;
            ShowInTaskbar = MaximizeBox = MinimizeBox = false;
            HandleCreated += (_, _) => ThemeFrame(this);
            ClientSize = new Size(580, 576);
            MinimumSize = new Size(590, 450);
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var fields = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(22, 6, 18, 6) };
            scroll.Controls.Add(fields);
            void Section(string text)
            {
                fields.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = Accent,
                    Font = new Font(Font.FontFamily, 11, FontStyle.Bold), Margin = new Padding(0, 11, 0, 4) });
            }
            void Add(string caption, params Control[] controls)
            {
                var row = Row();
                row.Anchor = AnchorStyles.Left;
                row.Margin = new Padding(0, 3, 0, 3);
                if (caption.Length > 0)
                {
                    row.Controls.Add(new Label { Width = 126, Height = 30, TextAlign = ContentAlignment.MiddleLeft,
                        Margin = Padding.Empty, Text = caption });
                    controls[0].AccessibleName = caption;
                }
                foreach (var c in controls) c.Anchor = AnchorStyles.Left;
                row.Controls.AddRange(controls);
                fields.Controls.Add(row);
            }
            static Label Note(string text) => new() { Text = text, AutoSize = true, ForeColor = Muted };
            Section(T("常规", "General"));
            language.Items.AddRange([T("跟随系统", "Windows default"), "简体中文", "English"]);
            language.SelectedIndex = (int)initial.Language;
            theme.Items.AddRange([T("跟随系统", "System"), T("浅色", "Light"), T("深色", "Dark")]);
            theme.SelectedIndex = (int)initial.Theme;
            theme.AccessibleName = T("主题", "Theme");
            Add(T("界面语言", "Language"), language, Note(T("主题", "Theme")), theme);
            if (ClassicMenu.Packaged)
                Add(T("资源管理器", "Explorer"), Note(T("右键菜单由 MSIX 包管理。", "Menus are managed by the MSIX package.")));
            else
            {
                var menu = ActionButton(T("文件菜单…", "File menu…"));
                menu.Click += (_, _) => owner.ConfigureMenu(false, this);
                var folders = ActionButton(T("文件夹菜单…", "Folder menu…"));
                folders.Click += (_, _) => owner.ConfigureMenu(false, this, folders: true);
                Add(T("资源管理器", "Explorer"), menu, folders);
            }
            automatic.Text = T("选择文件后自动预览，移动前仍需确认", "Preview selections automatically. Moves still require confirmation.");
            automatic.Checked = initial.AutoPreview;
            Add("", automatic);
            remember.Text = T("加密保留最近 20 批以便撤销，取消勾选会清除全部历史", "Keep 20 batches for undo. Unchecking clears all encrypted history.");
            remember.Checked = initial.KeepHistory;
            Add("", remember);

            Section(T("网盘限速", "Drive pacing"));
            drive.Items.Add(T("默认设置", "Default settings"));
            for (char c = 'A'; c <= 'Z'; c++) drive.Items.Add($"{c}:" + (initial.Profiles.ContainsKey(c) ? "  *" : ""));
            custom.Text = T("使用此盘专属设置", "Override defaults");
            custom.CheckedChanged += (_, _) =>
            {
                if (loading) return;
                if (!custom.Checked) ShowValues(Edited.Default);
                EnableValues();
            };
            drive.SelectedIndexChanged += (_, _) =>
            {
                StoreProfile();
                LoadProfile();
            };
            foreach (var button in speed) button.CheckedChanged += (_, _) => EnableValues();
            Add(T("应用范围", "Apply to"), drive, custom);
            Add(T("限速模式", "Mode"), speed);
            moveDelay.AccessibleName = T("移动间隔秒数", "Move delay in seconds");
            Add(T("预览间隔", "Preview delay"), checkDelay, Note(T("秒      移动间隔", "s     Move delay")), moveDelay, Note(T("秒", "s")));
            every.Value = initial.RestEvery;
            rest.Value = initial.RestSeconds;
            rest.AccessibleName = T("休息秒数", "Rest time in seconds");
            Add(T("限速时每", "Rest every"), every, Note(T("项，休息", "files for")), rest, Note(T("秒，0 项关闭", "s (0 files = off)")));
            Add("", Note(T("星号标记专属设置。批次休息和异常处理适用于所有盘。", "* marks a drive override. Rest and error settings apply to all drives.")));

            Section(T("异常处理", "When a task fails"));
            failures.Value = initial.FailureLimit;
            Add(T("连续失败", "Pause after"), failures, Note(T("项后暂停，0 项关闭", "consecutive failures (0 = off)")));
            disconnect.Text = T("检测到断连错误后暂停，不自动重试失败项", "Pause on a disconnect error. Failed items are not retried.");
            disconnect.Checked = initial.StopOnDisconnect;
            Add("", disconnect);
            var save = ActionButton(T("保存", "Save"), true);
            var dismiss = ActionButton(T("取消", "Cancel"));
            dismiss.DialogResult = DialogResult.Cancel;
            save.Click += (_, _) =>
            {
                StoreProfile();
                Edited.Language = (AppLanguage)language.SelectedIndex;
                Edited.Theme = (AppTheme)theme.SelectedIndex;
                Edited.AutoPreview = automatic.Checked;
                Edited.KeepHistory = remember.Checked;
                Edited.RestEvery = (int)every.Value;
                Edited.RestSeconds = (int)rest.Value;
                Edited.FailureLimit = (int)failures.Value;
                Edited.StopOnDisconnect = disconnect.Checked;
                DialogResult = DialogResult.OK;
            };
            var actions = Row();
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.Dock = DockStyle.Bottom;
            actions.Padding = new Padding(12, 8, 22, 16);
            actions.Controls.AddRange([save, dismiss]);
            Controls.AddRange([scroll, actions]);
            AcceptButton = save;
            CancelButton = dismiss;
            ShowValues(initial.Default);
            drive.SelectedIndex = owner.Profile is char letter ? letter - 'A' + 1 : 0;
            foreach (var input in new Control[] { language, theme, drive, moveDelay, checkDelay, rest, every, failures })
                ThemeInput(input);
            ResumeLayout(true);
        }

        private void EnableValues()
        {
            bool editable = editing == null || custom.Checked;
            foreach (var button in speed) button.Enabled = editable;
            checkDelay.Enabled = moveDelay.Enabled = editable && !speed[(int)PaceMode.Off].Checked;
        }

        private void ShowValues(Pacing value)
        {
            speed[(int)value.Mode].Checked = true;
            moveDelay.Value = value.IntervalMs / 1000m;
            checkDelay.Value = value.PreviewMs / 1000m;
        }

        private void LoadProfile()
        {
            editing = drive.SelectedIndex == 0 ? null : (char)('A' + drive.SelectedIndex - 1);
            loading = true;
            custom.Visible = editing != null;
            custom.Checked = editing is char c && Edited.Profiles.ContainsKey(c);
            ShowValues(Edited.For(editing));
            EnableValues();
            loading = false;
        }

        private void StoreProfile()
        {
            var value = new Pacing((PaceMode)Array.FindIndex(speed, b => b.Checked), Milliseconds(moveDelay), Milliseconds(checkDelay));
            if (editing is not char c) Edited.Default = value;
            else if (custom.Checked) Edited.Profiles[c] = value;
            else Edited.Profiles.Remove(c);
        }
    }
}
