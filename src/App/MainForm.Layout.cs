using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Files2Folder;

internal sealed partial class MainForm
{
    private static readonly bool Contrast = SystemInformation.HighContrast;
    private static bool dark;
    private static Color Surface => Contrast ? SystemColors.Window : dark ? Color.FromArgb(30, 39, 54) : Color.White;
    private static Color Ink => Contrast ? SystemColors.WindowText : dark ? Color.FromArgb(238, 243, 251) : Color.FromArgb(25, 42, 65);
    private static Color Muted => Contrast ? Ink : dark ? Color.FromArgb(178, 193, 214) : Color.FromArgb(79, 99, 122);
    private static Color Accent => Contrast ? Ink : dark ? Color.FromArgb(140, 191, 255) : Color.FromArgb(24, 89, 200);
    private static Color Highlight => Contrast ? Surface : dark ? Color.FromArgb(42, 68, 102) : Color.FromArgb(228, 240, 255);
    private static Color Edge => Contrast ? Ink : dark ? Color.FromArgb(62, 78, 100) : Color.FromArgb(203, 214, 228);

    private readonly Label title = Caption(Ink);
    private readonly Label summary = Caption(Muted);
    private readonly Label hint = Caption(Muted);
    private readonly Label intro = Caption(Ink);
    private readonly Label example = Caption(Muted);
    private readonly Button options = ActionButton("");
    private readonly Button choose = ActionButton("");
    private readonly Button undo = ActionButton("");
    private readonly Button browseHistory = ActionButton("");
    private readonly FlowLayoutPanel ruleTools = Row();
    private readonly Button editRules = ActionButton("");
    private readonly Button resetRules = ActionButton("");
    private readonly Label ruleTitle = new()
    {
        Width = 190, Height = 31, Margin = new Padding(10, 0, 0, 0),
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false
    };
    private readonly Button pick = ActionButton("", true);
    private readonly Button run = ActionButton("", true);
    private readonly Button cancel = ActionButton("");
    private readonly Button pause = ActionButton("");
    private readonly FlowLayoutPanel grouping = Row();
    private readonly RadioButton separate = ModeChoice("", 114);
    private readonly RadioButton merge = ModeChoice("", 142);
    private readonly RadioButton extract = ModeChoice("", 132);
    private readonly Label undoNote = new() { AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 6, 0, 0) };
    private readonly ComboBox naming = Choice(120);
    private readonly TextBox ruleText = new() { Visible = false, Width = 120, Margin = new Padding(6, 3, 0, 0) };
    private readonly TextBox folderName = new()
    {
        Visible = false, Width = 180, Margin = new Padding(10, 3, 0, 0)
    };
    private readonly Button recheck = ActionButton("");
    private readonly ProgressBar bar = new() { Dock = DockStyle.Fill, Visible = false, Margin = Padding.Empty };
    private readonly TableLayoutPanel empty = new()
    {
        Dock = DockStyle.Fill, BackColor = Surface, ColumnCount = 1, RowCount = 6, Padding = new Padding(16)
    };
    private readonly FileGrid grid = new()
    {
        Dock = DockStyle.Fill, VirtualMode = true, ReadOnly = true, RowHeadersVisible = false,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Surface, GridColor = Edge,
        BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
    };
    private const int StatusColumn = 3;
    private sealed class FileGrid : DataGridView
    {
        internal event Action? ToggleSelection;

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Space) { base.OnKeyDown(e); return; }
            e.SuppressKeyPress = true;
            if (Columns[0].Visible) ToggleSelection?.Invoke();
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            // A checkbox would otherwise toggle the focused row again on key release.
            if (e.KeyCode != Keys.Space) base.OnKeyUp(e);
        }
    }
    private readonly FlowLayoutPanel listTools = Row();
    private readonly ComboBox filter = Choice(166);
    private readonly Button toggle = ActionButton("");
    private readonly Button showAll = ActionButton("");
    private readonly Button verify = ActionButton("");
    private readonly Label listHint = new() { AutoSize = true, ForeColor = Muted, Margin = new Padding(12, 6, 0, 0) };
    private readonly FlowLayoutPanel settings = Row();
    private readonly RadioButton[] modes = [ModeChoice("", 54), ModeChoice("", 64), ModeChoice("", 72)];
    private readonly NumericUpDown seconds = IntervalInput();
    private readonly NumericUpDown previewSeconds = IntervalInput();
    private readonly Label previewLabel = new() { AutoSize = true, Margin = new Padding(9, 6, 0, 0) };
    private readonly Label moveLabel = new() { AutoSize = true, Margin = new Padding(9, 6, 0, 0) };

    private static NumericUpDown IntervalInput() => new()
    {
        Width = 65, DecimalPlaces = 1, Increment = 0.1m, Minimum = 0.1m, Maximum = 60, Value = 1,
        TextAlign = HorizontalAlignment.Center, Margin = new Padding(3, 3, 0, 0)
    };

    private static Label Caption(Color color) => new()
    {
        Dock = DockStyle.Fill, Margin = Padding.Empty, ForeColor = color, AutoEllipsis = true,
        UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft
    };

    private static FlowLayoutPanel Row() => new()
    {
        Anchor = AnchorStyles.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = Padding.Empty, WrapContents = false
    };

    private static RadioButton ModeChoice(string text, int width = 62)
    {
        var option = new RadioButton
        {
            Text = text,
            Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(width, 31), Margin = Padding.Empty, BackColor = Surface,
            FlatStyle = Contrast ? FlatStyle.System : FlatStyle.Flat
        };
        PaintOption(option);
        option.CheckedChanged += (_, _) => PaintOption(option);
        return option;
    }

    private static void PaintOption(RadioButton option)
    {
        option.BackColor = Surface;
        option.ForeColor = option.Checked ? Accent : Ink;
        option.FlatAppearance.CheckedBackColor = option.FlatAppearance.MouseOverBackColor = Highlight;
        option.FlatAppearance.BorderColor = option.Checked ? Accent : Edge;
    }

    private static Button ActionButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(primary ? 134 : 90, 38), Padding = new Padding(12, 3, 12, 3),
            Margin = new Padding(8, 0, 0, 0), FlatStyle = Contrast ? FlatStyle.System : FlatStyle.Flat
        };
        PaintButton(button, primary);
        button.Paint += (_, e) =>
        {
            if (!dark || button.Enabled) return;
            e.Graphics.Clear(Surface);
            ControlPaint.DrawBorder(e.Graphics, button.ClientRectangle, Edge, ButtonBorderStyle.Solid);
            TextRenderer.DrawText(e.Graphics, button.Text, button.Font, button.ClientRectangle, Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        };
        return button;
    }

    private static void PaintButton(Button button, bool primary)
    {
        button.BackColor = primary ? Accent : Surface;
        button.ForeColor = primary ? Surface : Ink;
        button.FlatAppearance.BorderColor = primary ? Accent : Edge;
        button.FlatAppearance.MouseOverBackColor = !primary ? Highlight :
            dark ? Color.FromArgb(174, 211, 255) : Color.FromArgb(12, 73, 172);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private static void ThemeFrame(Form form)
    {
        if (!form.IsHandleCreated || Contrast || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        int enabled = dark ? 1 : 0;
        DwmSetWindowAttribute(form.Handle, 20, ref enabled, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    private static ComboBox Choice(int width)
    {
        var box = new ComboBox { Width = width, DropDownStyle = ComboBoxStyle.DropDownList };
        box.DrawItem += (_, e) =>
        {
            bool selected = e.State.HasFlag(DrawItemState.Selected);
            using var brush = new SolidBrush(selected ? Highlight : Surface);
            e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Index < 0 ? box.Text : box.GetItemText(box.Items[e.Index]),
                box.Font, e.Bounds, selected ? Accent : Ink, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
            e.DrawFocusRectangle();
        };
        return box;
    }

    private static void ThemeInput(Control input)
    {
        input.BackColor = Surface;
        input.ForeColor = Ink;
        if (input is ComboBox box)
        {
            box.FlatStyle = dark ? FlatStyle.Flat : FlatStyle.Standard;
            box.DrawMode = dark ? DrawMode.OwnerDrawFixed : DrawMode.Normal;
            if (dark) box.ItemHeight = box.Font.Height + box.LogicalToDeviceUnits(3);
        }
    }

    private void ApplyTheme()
    {
        dark = !Contrast && preferences.Theme == AppTheme.Dark;
        if (!Contrast && preferences.Theme == AppTheme.System)
        {
            try
            {
                using var key = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                dark = key?.GetValue("AppsUseLightTheme") is 0;
            }
            catch (Exception ex) when (PreferenceFailure(ex)) { dark = false; }
        }
        BackColor = Contrast ? Surface : dark ? Color.FromArgb(18, 25, 37) : Color.FromArgb(244, 247, 251);
        ForeColor = title.ForeColor = intro.ForeColor = Ink;
        summary.ForeColor = hint.ForeColor = listHint.ForeColor = example.ForeColor = undoNote.ForeColor = Muted;
        empty.BackColor = listTools.BackColor = grid.BackgroundColor = Surface;
        grid.GridColor = Edge;
        grid.DefaultCellStyle.BackColor = Surface;
        grid.DefaultCellStyle.ForeColor = Ink;
        grid.DefaultCellStyle.SelectionBackColor = Contrast ? SystemColors.Highlight : Highlight;
        grid.DefaultCellStyle.SelectionForeColor = Contrast ? SystemColors.HighlightText : Ink;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Contrast ? Surface :
            dark ? Color.FromArgb(39, 52, 71) : Color.FromArgb(233, 239, 247);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
        ruleTitle.ForeColor = Accent;
        foreach (var button in new[] { options, choose, undo, browseHistory, resetRules, pick, run, cancel, pause, toggle, showAll, verify, recheck })
            PaintButton(button, button == pick || button == run);
        foreach (var option in modes.Concat([separate, merge, extract])) PaintOption(option);
        foreach (var input in new Control[] { folderName, naming, ruleText, filter, seconds, previewSeconds }) ThemeInput(input);
        ThemeFrame(this);
        Invalidate(true);
    }

    private void BuildLayout()
    {
        SuspendLayout();
        Text = "Files2Folder Enhanced";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font(T("Microsoft YaHei UI", "Segoe UI"), 10);
        ClientSize = new Size(1020, 620);
        MinimumSize = new Size(820, 530);
        StartPosition = FormStartPosition.CenterScreen;
        HandleCreated += (_, _) => ThemeFrame(this);
        title.Font = new Font(Font.FontFamily, 18, FontStyle.Bold);
        hint.Font = new Font(Font.FontFamily, 9);
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 7, Dock = DockStyle.Fill, Padding = new Padding(24, 16, 24, 16)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (int h in new[] { 39, 42, 42, 5, 0, 38, 25 })
            layout.RowStyles.Add(h == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, h));
        var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        layout.Controls.Add(header, 0, 0);
        layout.SetColumnSpan(header, 2);
        var overview = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        ruleTools.Dock = DockStyle.Right;
        ruleTools.Padding = new Padding(0, 6, 0, 0);
        editRules.MinimumSize = resetRules.MinimumSize = new Size(72, 30);
        editRules.Padding = resetRules.Padding = new Padding(9, 0, 9, 0);
        ruleTools.Controls.AddRange([resetRules, editRules]);
        overview.Controls.AddRange([summary, ruleTools]);
        layout.Controls.Add(overview, 0, 1);
        layout.SetColumnSpan(overview, 2);
        var tools = Row();
        tools.Dock = DockStyle.Right;
        tools.Controls.AddRange([undo, browseHistory, choose, options]);
        header.Controls.AddRange([title, tools]);
        separate.Checked = true;
        grouping.Anchor = AnchorStyles.Left;
        recheck.MinimumSize = new Size(90, 31);
        recheck.Padding = new Padding(10, 0, 10, 0);
        naming.Margin = new Padding(9, 2, 0, 0);
        naming.DropDownWidth = 188;
        grouping.Controls.AddRange([separate, merge, extract, undoNote, folderName, naming, ruleText, ruleTitle, recheck]);
        layout.Controls.Add(grouping, 0, 2);
        layout.SetColumnSpan(grouping, 2);
        layout.Controls.Add(bar, 0, 3);
        layout.SetColumnSpan(bar, 2);

        var body = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 16), Padding = new Padding(1) };
        body.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, body.ClientRectangle, Edge, ButtonBorderStyle.Solid);
        BuildDropArea();
        BuildGrid();
        listTools.Dock = DockStyle.Top;
        listTools.Padding = new Padding(7, 4, 7, 4);
        listTools.BackColor = Surface;
        verify.MinimumSize = showAll.MinimumSize = toggle.MinimumSize = new Size(100, 30);
        verify.Padding = showAll.Padding = toggle.Padding = new Padding(8, 0, 8, 0);
        listTools.Controls.AddRange([filter, toggle, showAll, verify, listHint]);
        filter.SelectedIndexChanged += (_, _) => { if (!changing && plan.Count > 0) RefreshList(); };
        showAll.Click += (_, _) => filter.SelectedIndex = 0;
        toggle.Click += (_, _) => ToggleItems(Enumerable.Range(0, grid.RowCount).Select(PlanIndex));
        body.Controls.AddRange([empty, grid, listTools]);
        layout.Controls.Add(body, 0, 4);
        layout.SetColumnSpan(body, 2);

        modes[(int)PaceMode.Auto].Checked = true;
        settings.AccessibleName = T("网盘限速", "Drive pacing");
        settings.Anchor = AnchorStyles.Left;
        settings.Controls.AddRange([.. modes, previewLabel, previewSeconds, moveLabel, seconds]);
        layout.Controls.Add(settings, 0, 5);
        layout.Controls.Add(hint, 0, 6);
        var actions = Row();
        pause.Margin = new Padding(0, 0, 8, 0);
        cancel.MinimumSize = new Size(78, 38);
        cancel.Margin = Padding.Empty;
        run.Padding = new Padding(10, 3, 10, 3);
        pause.Visible = false;
        actions.Controls.AddRange([pause, cancel, run]);
        layout.Controls.Add(actions, 1, 5);
        layout.SetRowSpan(actions, 2);
        Controls.Add(layout);
        ResumeLayout(true);
    }

    private void BuildDropArea()
    {
        empty.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int h in new[] { 0, 74, 34, 32, 46, 0 })
            empty.RowStyles.Add(h == 0 ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.Absolute, h));
        var image = new PictureBox { Size = new Size(68, 68), Anchor = AnchorStyles.None };
        var icon = Icon.ExtractIcon(Application.ExecutablePath, 0, 128);
        if (icon != null)
        {
            Icon = icon;
            image.Paint += (_, e) => e.Graphics.DrawIcon(icon, image.ClientRectangle);
            Disposed += (_, _) => icon.Dispose();
        }
        intro.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        intro.TextAlign = example.TextAlign = ContentAlignment.MiddleCenter;
        pick.Anchor = AnchorStyles.None;
        pick.Margin = Padding.Empty;
        empty.Controls.Add(image, 0, 1);
        empty.Controls.Add(intro, 0, 2);
        empty.Controls.Add(example, 0, 3);
        empty.Controls.Add(pick, 0, 4);
        empty.Paint += (_, e) =>
        {
            int pad = LogicalToDeviceUnits(12);
            using var pen = new Pen(empty.BackColor == Surface ? Edge : Accent, LogicalToDeviceUnits(1))
                { DashStyle = DashStyle.Dash, DashPattern = [5, 4] };
            e.Graphics.DrawRectangle(pen, pad, pad, empty.Width - 2 * pad, empty.Height - 2 * pad);
        };
    }

    private void BuildGrid()
    {
        grid.DefaultCellStyle.Padding = new Padding(10, 0, 6, 0);
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            Padding = grid.DefaultCellStyle.Padding, Alignment = DataGridViewContentAlignment.MiddleLeft
        };
        grid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = "Included", Width = LogicalToDeviceUnits(44), AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
            Resizable = DataGridViewTriState.False, SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter, Padding = Padding.Empty }
        });
        foreach (string name in new[] { "Source", "Destination", "Status" })
        {
            int index = grid.Columns.Add(name, name);
            grid.Columns[index].SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns[index].MinimumWidth = 80;
        }
        grid.Columns[2].FillWeight = 150;
        grid.Columns[StatusColumn].FillWeight = 100;
        void ScaleRows()
        {
            grid.ColumnHeadersHeight = grid.LogicalToDeviceUnits(38);
            grid.RowTemplate.Height = grid.LogicalToDeviceUnits(48);
            grid.Columns[0].Width = grid.LogicalToDeviceUnits(44);
        }
        grid.HandleCreated += (_, _) => ScaleRows();
        grid.DpiChangedAfterParent += (_, _) => ScaleRows();
        grid.CellValueNeeded += (_, e) =>
        {
            if (plan.Count == 0)
            {
                if (e.RowIndex >= selection.Length) return;
                e.Value = e.ColumnIndex switch { 0 => false, 1 => selection[e.RowIndex], 2 => "", _ => T("待预览", "Not previewed") };
                return;
            }
            int index = PlanIndex(e.RowIndex);
            var item = operation?.ResultAt(index) ?? plan[index];
            e.Value = e.ColumnIndex switch
            {
                0 => plan[index].State == State.Ready && !excluded.Contains(item.Source),
                1 => item.Source,
                2 => item.Destination,
                _ when item.State == State.Ready && excluded.Contains(item.Source) => T("未勾选", "Not selected"),
                _ when undoBatch != null && item.State == State.Ready => T("待恢复", "Ready to restore"),
                _ when (undoBatch != null || restored) && item.State == State.Moved && item.Location == LocationCheck.NotChecked => T("已恢复", "Restored"),
                _ => Status(item)
            };
        };
        grid.CellToolTipTextNeeded += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0)
                e.ToolTipText = grid[e.ColumnIndex, e.RowIndex].Value as string;
        };
        grid.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex != StatusColumn || Contrast || e.RowIndex < 0 || plan.Count == 0) return;
            int index = PlanIndex(e.RowIndex);
            var item = operation?.ResultAt(index) ?? plan[index];
            e.CellStyle!.ForeColor = e.CellStyle.SelectionForeColor = excluded.Contains(item.Source) ? Muted : item.State switch
            {
                _ when NeedsReview(item) => dark ? Color.FromArgb(255, 197, 114) : Color.FromArgb(151, 85, 0),
                State.Ready => Accent,
                State.Moved => dark ? Color.FromArgb(104, 224, 172) : Color.FromArgb(7, 115, 75),
                State.Skipped => dark ? Color.FromArgb(255, 197, 114) : Color.FromArgb(151, 85, 0),
                State.Failed => dark ? Color.FromArgb(255, 148, 155) : Color.FromArgb(182, 38, 50),
                _ => Muted
            };
        };
        grid.CellContentClick += (_, e) =>
        {
            if (e.ColumnIndex == 0 && e.RowIndex >= 0) ToggleItems([PlanIndex(e.RowIndex)]);
        };
        grid.ToggleSelection += () => ToggleItems(grid.SelectedRows.Cast<DataGridViewRow>().Select(r => PlanIndex(r.Index)));
        grid.CellPainting += PaintPath;
    }

    private void PaintPath(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.Graphics == null) return;
        if (e.ColumnIndex == 0 && (plan.Count == 0 || plan[PlanIndex(e.RowIndex)].State != State.Ready))
        {
            e.PaintBackground(e.ClipBounds, true);
            e.Handled = true;
            return;
        }
        if (e.ColumnIndex is not (1 or 2) || e.Value is not string path) return;
        e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.ContentForeground);
        var rect = Rectangle.Inflate(e.CellBounds, -LogicalToDeviceUnits(12), 0);
        bool selected = e.State.HasFlag(DataGridViewElementStates.Selected);
        Color color = selected ? e.CellStyle!.SelectionForeColor : Ink;
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        if (e.ColumnIndex == 1)
        {
            rect.Height /= 2;
            TextRenderer.DrawText(e.Graphics, Path.GetFileName(path), Font, rect, color, flags | TextFormatFlags.EndEllipsis);
            rect.Y += rect.Height;
            TextRenderer.DrawText(e.Graphics, Path.GetDirectoryName(path), hint.Font, rect,
                selected && Contrast ? color : Muted, flags | TextFormatFlags.PathEllipsis);
        }
        else
        {
            if (TextRenderer.MeasureText(e.Graphics, path, Font, Size.Empty, flags).Width > rect.Width &&
                Path.GetDirectoryName(path) is string folder)
                path = path[..3] + @"…\" + Path.GetFileName(folder) + @"\" + Path.GetFileName(path);
            TextRenderer.DrawText(e.Graphics, path, Font, rect, color, flags | TextFormatFlags.EndEllipsis);
        }
        e.Handled = true;
    }

    private static string Status(Item item)
    {
        string reason = item.Reason;
        int split = reason.IndexOf(" / ", StringComparison.Ordinal);
        if (split > 0) reason = T(reason[(split + 3)..], reason[..split]);
        return item.State switch
        {
            State.Moved when item.Location == LocationCheck.Matches => T("路径与大小一致", "Path and size match"),
            State.Moved when item.Location == LocationCheck.Review => T("需核查 · ", "Review · ") + reason,
            State.Moved when item.PathBasedId => T("驱动已提交 · 待核对", "Submitted · check location"),
            State.Ready when item.PathBasedId => T("待移动 · 无安全撤销", "Ready · no safe undo"),
            State.Ready => T("待移动", "Ready"),
            State.Moved => T("已移动", "Moved"),
            State.Failed => T("失败 · ", "Failed · ") + reason,
            State.Skipped => T("跳过 · ", "Skipped · ") + reason,
            _ => T("已取消", "Cancelled")
        };
    }
}
