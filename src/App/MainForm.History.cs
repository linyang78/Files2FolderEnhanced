namespace Files2Folder;

internal sealed partial class MainForm
{
    private async Task BrowseHistory()
    {
        if (pending != null || readingHistory || !preferences.KeepHistory) return;
        using var dialog = new HistoryDialog(this);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Batch != null && dialog.Paths.Length > 0)
            await OpenUndo(dialog.Batch, dialog.Paths);
        else if (undoBatch != null && dialog.RemovedPreview)
        {
            ResetSelection([]);
            Display();
        }
        UpdateUndoButton();
    }

    private static void PrepareDialog(Form dialog, MainForm owner, string caption, Size size)
    {
        dialog.AutoScaleDimensions = new SizeF(96, 96);
        dialog.AutoScaleMode = AutoScaleMode.Dpi;
        dialog.StartPosition = FormStartPosition.CenterParent;
        dialog.Text = caption + " · Files2Folder Enhanced";
        dialog.Font = owner.Font;
        dialog.BackColor = owner.BackColor;
        dialog.ForeColor = Ink;
        dialog.ShowInTaskbar = dialog.MinimizeBox = false;
        dialog.HandleCreated += (_, _) => ThemeFrame(dialog);
        dialog.ClientSize = size;
    }

    private static DataGridView ReadOnlyGrid(string name, params (string Caption, int Weight)[] columns)
    {
        var list = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, RowHeadersVisible = false, AccessibleName = name,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Surface, GridColor = Edge,
            BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, ColumnHeadersHeight = 34,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            Margin = new Padding(0, 4, 0, 4)
        };
        list.RowTemplate.Height = 34;
        list.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Surface, ForeColor = Ink, SelectionBackColor = Contrast ? SystemColors.Highlight : Highlight,
            SelectionForeColor = Contrast ? SystemColors.HighlightText : Ink, Padding = new Padding(6, 0, 6, 0)
        };
        list.ColumnHeadersDefaultCellStyle.BackColor = Contrast ? Surface : Highlight;
        list.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
        foreach (var (caption, weight) in columns)
            list.Columns.Add(new DataGridViewTextBoxColumn
                { HeaderText = caption, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable });
        return list;
    }

    internal sealed class HistoryDialog : Form
    {
        private readonly MainForm owner;
        private readonly TextBox search = new() { Dock = DockStyle.Fill, MaxLength = 255, Margin = new Padding(0, 5, 0, 0) };
        private readonly Button find = ActionButton(T("查询", "Search"));
        private readonly Button reset = ActionButton(T("全部", "Show all"));
        private readonly Label note = Caption(Muted);
        private readonly Label count = Caption(Muted);
        private readonly DataGridView batches = ReadOnlyGrid(T("移动批次", "Move batches"),
            (T("时间", "Moved on"), 21), (T("操作", "Action"), 16), (T("示例文件", "Example"), 27),
            (T("待核对", "Pending"), 11), (T("已恢复", "Restored"), 11), (T("批次", "Batch"), 14));
        private readonly DataGridView files = ReadOnlyGrid(T("批次明细", "Batch details"),
            (T("原路径", "Original"), 40), (T("移动到", "Moved to"), 40), (T("状态", "Status"), 20));
        private readonly Button remove = ActionButton(T("移除本批记录", "Forget batch"));
        private readonly Button clear = ActionButton(T("清空历史", "Clear history"));
        private readonly Button preview = ActionButton("", true);
        private HistoryEntry[] entries = [];
        private (MoveRecord File, bool Done)[] rows = [];
        private string query = "";
        private bool busy;
        internal bool RemovedPreview { get; private set; }
        internal UndoBatch? Batch { get; private set; }
        internal string[] Paths { get; private set; } = [];

        internal HistoryDialog(MainForm owner)
        {
            this.owner = owner;
            SuspendLayout();
            PrepareDialog(this, owner, T("操作历史", "Move history"), new Size(920, 640));
            MinimumSize = new Size(760, 510);
            var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 7, Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 16) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in new[] { 44, 30, -44, 33, -56, 32, 42 })
                layout.RowStyles.Add(h < 0 ? new RowStyle(SizeType.Percent, -h) : new RowStyle(SizeType.Absolute, h));
            search.PlaceholderText = search.AccessibleName = T("文件名、路径或日期（YYYY-MM-DD）", "File name, path or date (YYYY-MM-DD)");
            ThemeInput(search);
            var top = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 3, RowCount = 1 };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(search, 0, 0);
            top.Controls.Add(find, 1, 0);
            top.Controls.Add(reset, 2, 0);
            layout.Controls.Add(top, 0, 0);
            layout.Controls.Add(count, 0, 1);
            layout.Controls.Add(batches, 0, 2);
            var instructions = Caption(Ink);
            instructions.Text = T("下方可用 Ctrl / Shift 选行。未选行时预览列出的全部可核对文件。", "Use Ctrl / Shift to select rows below. With no selection, preview all eligible files shown.");
            layout.Controls.Add(instructions, 0, 3);
            layout.Controls.Add(files, 0, 4);
            layout.Controls.Add(note, 0, 5);
            var actions = Row();
            var close = ActionButton(T("关闭", "Close"));
            close.DialogResult = DialogResult.Cancel;
            actions.Controls.AddRange([clear, remove, close, preview]);
            layout.Controls.Add(actions, 0, 6);
            Controls.Add(layout);
            CancelButton = close;
            batches.MultiSelect = false;
            files.VirtualMode = true;
            files.CellValueNeeded += (_, e) =>
            {
                if ((uint)e.RowIndex >= (uint)rows.Length) return;
                var (record, done) = rows[e.RowIndex];
                e.Value = e.ColumnIndex switch
                {
                    0 => record.Original, 1 => record.Current,
                    _ when done => T("已恢复", "Restored"),
                    _ when !record.CanVerify() => T("需手动核对", "Manual review"),
                    _ => T("需预览", "Check first")
                };
            };
            Shown += async (_, _) => await Reload();
            find.Click += async (_, _) => await Reload();
            reset.Click += async (_, _) => { search.Clear(); await Reload(); };
            search.TextChanged += (_, _) => UpdateSelection();
            search.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; find.PerformClick(); } };
            batches.SelectionChanged += async (_, _) =>
            {
                if (!busy && batches.SelectedRows.Count == 1)
                    await Run(() => ShowBatch(batches.SelectedRows[0].Index));
            };
            files.SelectionChanged += (_, _) => UpdateSelection();
            preview.Click += (_, _) =>
            {
                Paths = Candidates().Select(i => rows[i].File.Current).ToArray();
                if (Paths.Length > 0) DialogResult = DialogResult.OK;
            };
            remove.Click += async (_, _) => await Forget(false);
            clear.Click += async (_, _) => await Forget(true);
            FormClosing += (_, e) => e.Cancel = busy;
            UpdateSelection();
            ResumeLayout(true);
        }

        private IEnumerable<int> Candidates()
        {
            var selected = files.SelectedRows;
            var indices = selected.Count == 0 ? Enumerable.Range(0, rows.Length) :
                selected.Cast<DataGridViewRow>().Select(r => r.Index).Order();
            return indices.Where(i => (uint)i < (uint)rows.Length && !rows[i].Done && rows[i].File.CanVerify());
        }

        private void UpdateSelection()
        {
            if (busy) return;
            bool fresh = query == search.Text.Trim();
            int n = Candidates().Count();
            preview.Text = T($"预览撤销 ({n})", $"Preview undo ({n})");
            preview.Enabled = fresh && n > 0;
            remove.Enabled = fresh && Batch != null;
            note.Text = !fresh ? T("查询条件已变化，请按回车更新。", "Press Enter to refresh your search.")
                : Batch?.Interrupted == true ? T("此批记录不完整，请手动检查未记录的文件。", "Incomplete batch. Check unrecorded moves manually.")
                : T($"显示 {rows.Length} 项。只会预览，核对后仍需确认。", $"{rows.Length} shown. Review the preview before confirming.");
        }

        private async Task Run(Func<Task> action)
        {
            if (busy) return;
            busy = true;
            UseWaitCursor = true;
            find.Enabled = reset.Enabled = batches.Enabled = files.Enabled = remove.Enabled = clear.Enabled = preview.Enabled = false;
            try { await action(); }
            catch (Exception ex) when (HistoryFailure(ex))
            {
                Batch = null;
                files.RowCount = 0;
                rows = [];
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                busy = false;
                UseWaitCursor = false;
                find.Enabled = reset.Enabled = batches.Enabled = files.Enabled = clear.Enabled = true;
                UpdateSelection();
            }
        }

        private Task Reload() => Run(LoadBatches);

        private async Task LoadBatches()
        {
            query = search.Text.Trim();
            count.Text = T("正在读取加密记录…", "Reading encrypted history…");
            batches.Rows.Clear();
            files.RowCount = 0;
            rows = [];
            Batch = null;
            var result = await Task.Run(() => owner.history.Search(query));
            entries = result.Entries;
            count.Text = T($"共 {entries.Length} 批 · 保留最近 20 批，未完成记录单独保留", $"{entries.Length} batches · Latest 20 plus incomplete records") +
                (result.Unreadable == 0 ? "" : T($" · {result.Unreadable} 条无法读取", $" · {result.Unreadable} unreadable"));
            foreach (var e in entries)
            {
                string kind = e.Kind switch
                {
                    MoveKind.Separate => T("分别归类", "Separate"), MoveKind.Merge => T("合并", "Merge"),
                    MoveKind.Extract => T("提取", "Extract"), _ => T("移动", "Move")
                };
                string status = e.Pending == 0 ? T("已恢复", "Restored") : e.Interrupted ? T("未完成", "Interrupted")
                    : e.Restored > 0 ? T("部分恢复", "Partial") : T("已记录", "Saved");
                batches.Rows.Add(e.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), kind, e.Example, e.Pending, e.Restored, status);
            }
            if (entries.Length > 0)
            {
                batches.Rows[0].Selected = true;
                await ShowBatch(0);
            }
        }

        private async Task ShowBatch(int index)
        {
            files.RowCount = 0;
            Batch = await Task.Run(() => owner.history.Open(entries[index]));
            rows = Batch.Rows(query).ToArray();
            files.RowCount = rows.Length;
            files.ClearSelection();
        }

        private async Task Forget(bool all)
        {
            var entry = Batch?.Entry;
            if (!all && entry == null) return;
            string question = all ? T("清空全部历史，包括搜索结果之外的批次？", "Clear all history, including batches outside this search?")
                : T("移除这一整批的记录，包括当前未显示的文件？", "Forget this entire batch, including files outside the search?");
            if (MessageBox.Show(this, question + "\n\n" + T("文件保持原位，之后将无法用该记录撤销。", "Files stay in place. You will lose these undo records."),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            await Run(async () =>
            {
                await Task.Run(() => { if (all) owner.history.Clear(); else owner.history.Remove(entry!); });
                if (all || owner.undoBatch?.Id == entry?.Id) RemovedPreview = true;
                await LoadBatches();
            });
        }
    }
}
