using System.Drawing.Drawing2D;

namespace Files2Folder;

internal sealed partial class MainForm
{
    private static readonly bool Contrast = SystemInformation.HighContrast;
    private static readonly Color Surface = Contrast ? SystemColors.Window : Color.White;
    private static readonly Color Ink = Contrast ? SystemColors.WindowText : Color.FromArgb(25, 42, 65);
    private static readonly Color Muted = Contrast ? Ink : Color.FromArgb(79, 99, 122);
    private static readonly Color Accent = Contrast ? Ink : Color.FromArgb(24, 89, 200);
    private static readonly Color Highlight = Contrast ? Surface : Color.FromArgb(228, 240, 255);
    private static readonly Color Edge = Contrast ? Ink : Color.FromArgb(203, 214, 228);

    private readonly Label title = Caption(Ink);
    private readonly Label summary = Caption(Muted);
    private readonly Label hint = Caption(Muted);
    private readonly Label intro = Caption(Ink);
    private readonly Label example = Caption(Muted);
    private readonly Button menu = ActionButton(T("右键菜单…", "Explorer menu…"));
    private readonly Button choose = ActionButton(T("重新选择…", "Choose files…"));
    private readonly Button pick = ActionButton(T("选择文件…", "Choose files…"), true);
    private readonly Button run = ActionButton(T("确认移动", "Confirm move"), true);
    private readonly Button cancel = ActionButton(T("关闭", "Close"));
    private readonly FlowLayoutPanel grouping = Row();
    private readonly RadioButton separate = ModeChoice(T("分别归类", "Separate folders"), 138);
    private readonly RadioButton merge = ModeChoice(T("合并归入新文件夹", "One new folder"), 162);
    private readonly TextBox folderName = new()
    {
        Visible = false, Width = 236, Margin = new Padding(12, 3, 0, 0),
        PlaceholderText = T("输入新文件夹名", "New folder name"),
        AccessibleName = T("新文件夹名", "New folder name")
    };
    private readonly Button recheck = ActionButton(T("预览", "Preview"));
    private readonly ProgressBar bar = new() { Dock = DockStyle.Fill, Visible = false, Margin = Padding.Empty };
    private readonly TableLayoutPanel empty = new()
    {
        Dock = DockStyle.Fill, BackColor = Surface, ColumnCount = 1, RowCount = 6, Padding = new Padding(16)
    };
    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, VirtualMode = true, ReadOnly = true, RowHeadersVisible = false,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Surface, GridColor = Edge,
        BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        AccessibleName = T("文件移动清单", "File move list")
    };
    private readonly FlowLayoutPanel settings = Row();
    private readonly RadioButton[] modes = [ModeChoice(T("自动", "Auto")), ModeChoice(T("始终", "Always")),
        ModeChoice(T("不限速", "Off"))];
    private readonly NumericUpDown seconds = new()
    {
        Width = 74, DecimalPlaces = 1, Increment = 0.5m, Minimum = 0.1m, Maximum = 60, Value = 1,
        TextAlign = HorizontalAlignment.Center, AccessibleName = T("间隔秒数", "Interval in seconds"),
        Margin = new Padding(10, 3, 0, 0)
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
        option.FlatAppearance.BorderColor = Edge;
        option.FlatAppearance.CheckedBackColor = Highlight;
        option.CheckedChanged += (_, _) =>
        {
            option.ForeColor = option.Checked ? Accent : Ink;
            option.FlatAppearance.BorderColor = option.Checked ? Accent : Edge;
        };
        return option;
    }

    private static Button ActionButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(primary ? 134 : 90, 38), Padding = new Padding(12, 3, 12, 3),
            Margin = new Padding(8, 0, 0, 0), FlatStyle = Contrast ? FlatStyle.System : FlatStyle.Flat,
            BackColor = primary ? Accent : Surface, ForeColor = primary ? Surface : Ink
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Edge;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(12, 73, 172) : Highlight;
        return button;
    }

    private void BuildLayout()
    {
        SuspendLayout();
        Text = "Files2Folder Enhanced";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font(T("Microsoft YaHei UI", "Segoe UI"), 10);
        ClientSize = new Size(960, 604);
        MinimumSize = new Size(770, 524);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Contrast ? Surface : Color.FromArgb(244, 247, 251);
        ForeColor = Ink;
        title.Font = new Font(Font.FontFamily, 18, FontStyle.Bold);
        hint.Font = new Font(Font.FontFamily, 9);
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2, RowCount = 7, Dock = DockStyle.Fill, Padding = new Padding(24, 16, 24, 16)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (int h in new[] { 39, 32, 46, 5, 0, 38, 25 })
            layout.RowStyles.Add(h == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, h));
        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(summary, 0, 1);
        var tools = Row();
        tools.Controls.AddRange([choose, menu]);
        layout.Controls.Add(tools, 1, 0);
        layout.SetRowSpan(tools, 2);
        separate.Checked = true;
        grouping.AccessibleName = T("归类方式", "Grouping");
        grouping.Anchor = AnchorStyles.Left;
        recheck.MinimumSize = new Size(90, 31);
        recheck.Padding = new Padding(10, 0, 10, 0);
        grouping.Controls.AddRange([separate, merge, folderName, recheck]);
        layout.Controls.Add(grouping, 0, 2);
        layout.SetColumnSpan(grouping, 2);
        layout.Controls.Add(bar, 0, 3);
        layout.SetColumnSpan(bar, 2);

        var body = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 16), Padding = new Padding(1) };
        body.Paint += (_, e) => ControlPaint.DrawBorder(e.Graphics, body.ClientRectangle, Edge, ButtonBorderStyle.Solid);
        BuildDropArea();
        BuildGrid();
        body.Controls.AddRange([empty, grid]);
        layout.Controls.Add(body, 0, 4);
        layout.SetColumnSpan(body, 2);

        modes[(int)PaceMode.Auto].Checked = true;
        foreach (var mode in modes) mode.AccessibleName = T("网盘限速 · ", "Drive pacing · ") + mode.Text;
        settings.Anchor = AnchorStyles.Left;
        settings.Controls.AddRange([
            new Label { AutoSize = true, Text = T("网盘限速", "Pacing"), Margin = new Padding(0, 6, 8, 0) },
            .. modes, seconds,
            new Label { AutoSize = true, Text = T("秒 / 项", "s / item"), Margin = new Padding(4, 6, 0, 0) }
        ]);
        layout.Controls.Add(settings, 0, 5);
        layout.Controls.Add(hint, 0, 6);
        var actions = Row();
        actions.Controls.AddRange([cancel, run]);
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
        grid.DefaultCellStyle.BackColor = Surface;
        grid.DefaultCellStyle.ForeColor = Ink;
        grid.DefaultCellStyle.Padding = new Padding(10, 0, 6, 0);
        grid.DefaultCellStyle.SelectionBackColor = Contrast ? SystemColors.Highlight : Highlight;
        grid.DefaultCellStyle.SelectionForeColor = Contrast ? SystemColors.HighlightText : Ink;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Contrast ? Surface : Color.FromArgb(233, 239, 247),
            ForeColor = Muted, Padding = grid.DefaultCellStyle.Padding, Alignment = DataGridViewContentAlignment.MiddleLeft
        };
        foreach (string name in new[] { T("源文件", "Source file"), T("目标路径", "Destination"), T("状态与原因", "Status and reason") })
        {
            int index = grid.Columns.Add(name, name);
            grid.Columns[index].SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns[index].MinimumWidth = 80;
        }
        grid.Columns[1].FillWeight = 150;
        grid.Columns[2].FillWeight = 90;
        void ScaleRows()
        {
            grid.ColumnHeadersHeight = grid.LogicalToDeviceUnits(38);
            grid.RowTemplate.Height = grid.LogicalToDeviceUnits(54);
        }
        grid.HandleCreated += (_, _) => ScaleRows();
        grid.DpiChangedAfterParent += (_, _) => ScaleRows();
        grid.CellValueNeeded += (_, e) =>
        {
            if (plan.Count == 0)
            {
                e.Value = e.ColumnIndex switch { 0 => selection[e.RowIndex], 1 => "", _ => T("待预览", "Not previewed") };
                return;
            }
            var item = plan[e.RowIndex];
            e.Value = e.ColumnIndex switch
            {
                0 => item.Source,
                1 => item.Destination,
                _ when pending != null && e.RowIndex < bar.Value && item.State == State.Ready => T("已处理", "Processed"),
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
            if (e.ColumnIndex != 2 || Contrast || e.RowIndex < 0 || plan.Count == 0) return;
            e.CellStyle!.ForeColor = e.CellStyle.SelectionForeColor = plan[e.RowIndex].State switch
            {
                State.Ready => Accent,
                State.Moved => Color.FromArgb(7, 115, 75),
                State.Skipped => Color.FromArgb(151, 85, 0),
                State.Failed => Color.FromArgb(182, 38, 50),
                _ => Muted
            };
        };
        grid.CellPainting += PaintPath;
    }

    private void PaintPath(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex is not (0 or 1) || e.Value is not string path || e.Graphics == null) return;
        e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.ContentForeground);
        var rect = Rectangle.Inflate(e.CellBounds, -LogicalToDeviceUnits(12), 0);
        bool selected = e.State.HasFlag(DataGridViewElementStates.Selected);
        Color color = selected ? e.CellStyle!.SelectionForeColor : Ink;
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
        if (e.ColumnIndex == 0)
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
            State.Ready => T("待移动", "Ready"),
            State.Moved => T("已移动", "Moved"),
            State.Failed => T("失败 · ", "Failed · ") + reason,
            State.Skipped => T("跳过 · ", "Skipped · ") + reason,
            _ => T("已取消", "Cancelled")
        };
    }
}
