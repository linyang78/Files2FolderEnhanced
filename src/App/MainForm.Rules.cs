namespace Files2Folder;

internal sealed partial class MainForm
{
    private async Task EditRules()
    {
        if (pending != null || undoBatch != null) return;
        try
        {
            var library = new RuleLibrary(user);
            library.Load();
            using var dialog = new RulesDialog(this, library);
            if (dialog.ShowDialog(this) == DialogResult.OK) await ApplyRules(dialog.Result);
        }
        catch (Exception ex) when (HistoryFailure(ex)) { Warn(ex.Message); }
    }

    private async Task ApplyRules(RuleSet? value)
    {
        if (pending != null || undoBatch != null) return;
        ruleSet = value;
        if (value == null)
        {
            changing = true;
            naming.SelectedIndex = 0;
            ruleText.Clear();
            changing = false;
        }
        EditFolder();
        if (selection.Length > 0 && preferences.AutoPreview) await RunBatch(selection);
    }

    internal sealed class RulesDialog : Form
    {
        private readonly RuleLibrary library;
        private readonly RuleSet[] presets = RuleSet.Presets(Chinese);
        private readonly RuleSet initial;
        private readonly ListBox catalog = List(T("预设和已保存的规则", "Presets and saved rules"));
        private readonly TextBox name = Field(T("规则名称", "Rule name"), 64);
        private readonly Button forget = ActionButton(T("删除", "Delete"));
        private readonly Button saveAs = ActionButton(T("另存", "Save copy"));
        private readonly List<NamingStep> steps = [];
        private readonly ListBox sequence = List(T("命名步骤", "Naming steps"));
        private readonly ComboBox operation = Choice(170);
        private readonly TextBox value = Field(T("步骤参数", "Step text"), 255);
        private readonly Label help = Caption(Muted);
        private readonly Button add = ActionButton(T("添加步骤", "Add step"));
        private readonly Button up = ActionButton(T("上移", "Move up"));
        private readonly Button down = ActionButton(T("下移", "Move down"));
        private readonly Button remove = ActionButton(T("移除", "Remove"));
        private readonly TextBox extensions = Field(T("包含扩展名", "Allow extensions"));
        private readonly TextBox exceptExtensions = Field(T("排除扩展名", "Block extensions"));
        private readonly TextBox keywords = Field(T("包含关键词", "Include keywords"));
        private readonly TextBox exceptKeywords = Field(T("排除关键词", "Exclude keywords"));
        private readonly TextBox pattern = Field(T("包含正则", "Include regex"), 255);
        private readonly TextBox exceptPattern = Field(T("排除正则", "Exclude regex"), 255);
        private readonly TextBox min = Field(T("最小大小", "Minimum size"), 24);
        private readonly TextBox max = Field(T("最大大小", "Maximum size"), 24);
        private readonly ComboBox minUnit = Choice(74);
        private readonly ComboBox maxUnit = Choice(74);
        private readonly DateTimePicker from = Calendar(T("修改起始日期", "Modified from"));
        private readonly DateTimePicker through = Calendar(T("修改截止日期", "Modified through"));
        private readonly RadioButton stepTab = ModeChoice(T("命名步骤", "Naming steps"), 155);
        private readonly RadioButton filterTab = ModeChoice(T("文件筛选", "File filters"), 150);
        private int savedIndex = -1;
        private int current;
        private bool loading;
        private bool dirty;
        internal RuleSet? Result { get; private set; }

        internal RulesDialog(MainForm owner, RuleLibrary rules)
        {
            library = rules;
            initial = owner.ruleSet ?? new RuleSet("", [new(owner.Rule, owner.NeedsText ? owner.ruleText.Text : "")], FileFilter.All);
            SuspendLayout();
            PrepareDialog(this, owner, T("规则与筛选", "Rules and filters"), new Size(946, 606));
            MinimumSize = new Size(874, 574);
            var layout = new TableLayoutPanel
            {
                ColumnCount = 2, RowCount = 3, Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 16)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            var sidebar = Column(35, 0, 41, 41);
            sidebar.Margin = new Padding(0, 0, 18, 0);
            sidebar.Controls.Add(Note(T("规则库", "Rule library"), true), 0, 0);
            sidebar.Controls.Add(catalog, 0, 1);
            var create = ActionButton(T("新建", "New"));
            var import = ActionButton(T("导入…", "Import…"));
            var export = ActionButton(T("导出…", "Export…"));
            foreach (var b in new[] { create, forget, import, export })
            {
                b.MinimumSize = new Size(98, 34);
                b.Padding = new Padding(5, 0, 5, 0);
                b.Margin = new Padding(0, 4, 6, 0);
            }
            sidebar.Controls.Add(Line(create, forget), 0, 2);
            sidebar.Controls.Add(Line(import, export), 0, 3);
            layout.Controls.Add(sidebar, 0, 0);

            var editor = Column(42, 40, 0);
            name.PlaceholderText = T("保存前请命名", "Name before saving");
            editor.Controls.Add(Pair(Note(T("规则名称", "Rule name"), true), name, 120), 0, 0);
            editor.Controls.Add(Line(stepTab, filterTab), 0, 1);
            var pages = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            var stepPage = StepsPage();
            var filters = FiltersPage();
            pages.Controls.AddRange([stepPage, filters]);
            editor.Controls.Add(pages, 0, 2);
            layout.Controls.Add(editor, 1, 0);
            stepTab.CheckedChanged += (_, _) =>
            {
                stepPage.Visible = stepTab.Checked;
                filters.Visible = !stepTab.Checked;
            };
            stepTab.Checked = true;
            if (!owner.separate.Checked) filterTab.Checked = true;

            var summary = Note(owner.separate.Checked
                ? T("应用只影响当前窗口。保存和导入会立即更新本机规则库。", "Apply affects this window. Save and Import update your local library immediately.")
                : T("合并和提取只应用文件筛选。命名步骤仅用于分别归类。", "Merge and extract use file filters only. Naming steps apply to Separate."));
            layout.Controls.Add(summary, 0, 1);
            layout.SetColumnSpan(summary, 2);
            var save = ActionButton(T("保存规则", "Save rule"));
            var close = ActionButton(T("取消", "Cancel"));
            close.DialogResult = DialogResult.Cancel;
            var apply = ActionButton(T("应用到本窗口", "Apply to window"), true);
            var actions = Row();
            actions.Controls.AddRange([save, saveAs, close, apply]);
            layout.Controls.Add(actions, 0, 2);
            layout.SetColumnSpan(actions, 2);
            Controls.Add(layout);
            CancelButton = close;
            create.Click += (_, _) => { if (CanDiscard()) Edit(new("", [new(NamingRule.FileStem)], FileFilter.All), -1); };
            forget.Click += (_, _) => Attempt(DeleteRule);
            save.Click += (_, _) => Attempt(() => SaveRule(savedIndex));
            saveAs.Click += (_, _) => Attempt(() => SaveRule(-1));
            import.Click += (_, _) => Attempt(Import);
            export.Click += (_, _) => Attempt(Export);
            apply.Click += (_, _) => Attempt(() => { Result = Build(false); DialogResult = DialogResult.OK; });
            catalog.SelectedIndexChanged += (_, _) =>
            {
                if (loading || catalog.SelectedIndex < 0 || catalog.SelectedIndex == current) return;
                if (!CanDiscard())
                {
                    loading = true;
                    catalog.SelectedIndex = current;
                    loading = false;
                    return;
                }
                Choose(catalog.SelectedIndex);
            };
            foreach (var box in new[] { name, extensions, exceptExtensions, keywords, exceptKeywords, pattern, exceptPattern, min, max })
                box.TextChanged += (_, _) => MarkEdited();
            foreach (var date in new[] { from, through }) date.ValueChanged += (_, _) => MarkEdited();
            foreach (var box in new[] { minUnit, maxUnit }) box.SelectedIndexChanged += (_, _) => MarkEdited();
            int match = Array.FindIndex(library.Saved, r => r.Name == initial.Name &&
                r.Filter == initial.Filter && r.Steps.SequenceEqual(initial.Steps));
            RebuildCatalog(match < 0 ? 0 : 1 + presets.Length + match);
            ResumeLayout(true);
        }

        private static TableLayoutPanel Column(params int[] heights)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = heights.Length, Margin = Padding.Empty };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in heights)
                panel.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
            return panel;
        }

        private static FlowLayoutPanel Line(params Control[] controls)
        {
            var line = Row();
            line.Anchor = AnchorStyles.Left;
            line.Controls.AddRange(controls);
            return line;
        }

        private static TableLayoutPanel Pair(Control left, Control right, int width)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            panel.ColumnStyles.Add(new ColumnStyle(width > 0 ? SizeType.Absolute : SizeType.Percent, width > 0 ? width : 100));
            panel.ColumnStyles.Add(new ColumnStyle(width > 0 ? SizeType.Percent : SizeType.Absolute, width > 0 ? 100 : -width));
            panel.Controls.Add(left, 0, 0);
            panel.Controls.Add(right, 1, 0);
            return panel;
        }

        private static Label Note(string text, bool heading = false)
        {
            var label = Caption(heading ? Accent : Muted);
            label.Text = text;
            return label;
        }

        private static ListBox List(string caption) => new()
        {
            Dock = DockStyle.Fill, BackColor = Surface, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false, HorizontalScrollbar = true, AccessibleName = caption
        };

        private static TextBox Field(string caption, int limit = 512)
        {
            var box = new TextBox { Dock = DockStyle.Fill, MaxLength = limit, AccessibleName = caption, Margin = new Padding(4, 6, 4, 0) };
            ThemeInput(box);
            return box;
        }

        private static DateTimePicker Calendar(string caption) => new()
        {
            Dock = DockStyle.Fill, AccessibleName = caption, ShowCheckBox = true, Checked = false,
            Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Margin = new Padding(4, 6, 4, 0)
        };

        private Control StepsPage()
        {
            var page = Column(43, 0, 44, 46, 58);
            page.Controls.Add(Note(T("按顺序处理文件主名，只改变目标文件夹名。选中步骤后在下方编辑。",
                "Steps run in order on the file stem. Select a step to edit it. Filenames stay intact.")), 0, 0);
            page.Controls.Add(sequence, 0, 1);
            foreach (var button in new[] { add, up, down, remove })
            {
                button.MinimumSize = new Size(92, 32);
                button.Padding = new Padding(9, 0, 9, 0);
                button.Margin = new Padding(0, 0, 6, 0);
            }
            page.Controls.Add(Line(add, up, down, remove), 0, 2);
            operation.Items.AddRange([T("文件主名", "File stem"), T("关联字幕等", "Sidecars"),
                T("分隔符前缀", "Before delimiter"), T("移除文字", "Remove text"), T("正则匹配", "Regex match"),
                T("添加前缀", "Add prefix"), T("添加后缀", "Add suffix"), T("固定文件夹名", "Fixed folder name")]);
            operation.AccessibleName = T("步骤类型", "Step type");
            operation.Dock = DockStyle.Fill;
            operation.Margin = new Padding(0, 6, 4, 0);
            ThemeInput(operation);
            page.Controls.Add(Pair(operation, value, 198), 0, 3);
            page.Controls.Add(help, 0, 4);
            sequence.SelectedIndexChanged += (_, _) => { if (!loading) ShowStep(); };
            operation.SelectedIndexChanged += (_, _) =>
            {
                if (loading || operation.SelectedIndex < 0) return;
                if (operation.SelectedIndex <= 1) value.Clear();
                UpdateStep();
                StepHint();
                if (value.Enabled) value.Focus();
            };
            value.TextChanged += (_, _) => UpdateStep();
            add.Click += (_, _) =>
            {
                if (steps.Count >= 12) return;
                steps.Add(new(NamingRule.RemoveText));
                UpdateSequence(steps.Count - 1);
                MarkEdited();
                operation.Focus();
            };
            remove.Click += (_, _) =>
            {
                int i = sequence.SelectedIndex;
                if (i < 0) return;
                steps.RemoveAt(i);
                UpdateSequence(Math.Min(i, steps.Count - 1));
                MarkEdited();
            };
            up.Click += (_, _) => MoveStep(-1);
            down.Click += (_, _) => MoveStep(1);
            return page;
        }

        private void MoveStep(int delta)
        {
            int i = sequence.SelectedIndex, target = i + delta;
            if (i < 0 || (uint)target >= (uint)steps.Count) return;
            (steps[i], steps[target]) = (steps[target], steps[i]);
            UpdateSequence(target);
            MarkEdited();
        }

        private string StepName(int i) => $"  {i + 1}.   {operation.Items[(int)steps[i].Rule]}    {steps[i].Text}";

        private void UpdateSequence(int index)
        {
            loading = true;
            sequence.BeginUpdate();
            sequence.Items.Clear();
            for (int i = 0; i < steps.Count; i++) sequence.Items.Add(StepName(i));
            sequence.SelectedIndex = steps.Count == 0 ? -1 : index;
            sequence.EndUpdate();
            ShowStep();
        }

        private void ShowStep()
        {
            loading = true;
            int i = sequence.SelectedIndex;
            add.Enabled = steps.Count < 12;
            up.Enabled = i > 0;
            down.Enabled = i >= 0 && i < steps.Count - 1;
            remove.Enabled = operation.Enabled = i >= 0;
            operation.SelectedIndex = i < 0 ? -1 : (int)steps[i].Rule;
            value.Text = i < 0 ? "" : steps[i].Text;
            StepHint();
            loading = false;
        }

        private void UpdateStep()
        {
            int i = sequence.SelectedIndex;
            if (loading || i < 0 || operation.SelectedIndex < 0) return;
            loading = true;
            steps[i] = new((NamingRule)operation.SelectedIndex, value.Text);
            sequence.Items[i] = StepName(i);
            sequence.SelectedIndex = i;
            loading = false;
            MarkEdited();
        }

        private void StepHint()
        {
            value.Enabled = operation.SelectedIndex > 1;
            value.PlaceholderText = value.Enabled ? T("必填参数", "Required text") : "";
            help.Text = (NamingRule)operation.SelectedIndex switch
            {
                NamingRule.Sidecars => T("仅第一步。按同目录已选视频的最长主名关联字幕和图片。",
                    "First step only. Group sidecars by the longest matching selected video stem."),
                NamingRule.Prefix => T("输入分隔符，如 _ 。旅行_01 变为 旅行。未匹配的文件跳过。",
                    "Enter a delimiter such as _ to turn Trip_01 into Trip. Unmatched files are skipped."),
                NamingRule.RemoveText => T("输入要移除的文字，如 [4K]。未匹配的文件跳过。",
                    "Enter literal text such as [4K]. Files without that text are skipped."),
                NamingRule.Match => T(@"提取首个匹配结果，例如 ^[A-Z]+-\d+ 。未匹配的文件跳过。",
                    @"Keep the first match, for example ^[A-Z]+-\d+. Unmatched files are skipped."),
                NamingRule.FixedName => T("仅第一步。每个父目录下可复用这个名称的普通文件夹。",
                    "First step only. Reuse an ordinary folder of this name under each parent."),
                NamingRule.Append or NamingRule.Prepend => T("只添加文字，不支持路径分隔符。", "Use literal text without path separators."),
                _ => T("默认从文件主名开始，只去掉最后一个扩展名。", "Start with the filename minus its final extension.")
            };
        }

        private Control FiltersPage()
        {
            var page = Column(50, 0, 52);
            page.Controls.Add(Note(T("留空表示不限。多项用逗号或分号分隔，同栏任一匹配即可，排除优先。",
                "Blank means any. Separate alternatives with commas or semicolons. Exclusions win.")), 0, 0);
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 7, ColumnCount = 3, Margin = Padding.Empty };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            void Fields(int row, string label, Control left, Control right)
            {
                table.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 7));
                table.Controls.Add(Note(label), 0, row);
                table.Controls.Add(left, 1, row);
                table.Controls.Add(right, 2, row);
            }
            extensions.PlaceholderText = "mp4, srt, jpg";
            exceptExtensions.PlaceholderText = "tmp, bak";
            keywords.PlaceholderText = T("旅行, 照片", "Trip, Photo");
            exceptKeywords.PlaceholderText = T("样片, 预告", "Sample, Trailer");
            pattern.PlaceholderText = @"^[A-Z]+-\d+";
            exceptPattern.PlaceholderText = @"(?i)draft|preview";
            Fields(0, "", Note(T("包含", "Include"), true), Note(T("排除", "Exclude"), true));
            Fields(1, T("扩展名", "Extension"), extensions, exceptExtensions);
            Fields(2, T("文件名关键词", "Keywords"), keywords, exceptKeywords);
            Fields(3, T("文件名正则", "Name regex"), pattern, exceptPattern);
            Fields(4, "", Note(T("最小 / 从", "Minimum / From"), true), Note(T("最大 / 至", "Maximum / Through"), true));
            foreach (var unit in new[] { minUnit, maxUnit })
            {
                unit.Items.AddRange(["B", "KiB", "MiB", "GiB"]);
                unit.AccessibleName = unit == minUnit ? T("最小大小单位", "Minimum size unit") : T("最大大小单位", "Maximum size unit");
                unit.Dock = DockStyle.Fill;
                unit.Margin = new Padding(0, 6, 4, 0);
                ThemeInput(unit);
            }
            Fields(5, T("文件大小", "Size"), Pair(min, minUnit, -80), Pair(max, maxUnit, -80));
            Fields(6, T("修改日期", "Modified"), from, through);
            page.Controls.Add(table, 0, 1);
            page.Controls.Add(Note(T("无扩展名用 - 。关键词不区分大小写。正则针对完整文件名。日期按本地时间，含首尾两天。",
                "Use - for no extension. Keywords ignore case. Regex tests the full filename. Dates are local and inclusive.")), 0, 2);
            return page;
        }

        private static void ShowSize(TextBox box, ComboBox unit, long? bytes)
        {
            int index = bytes.HasValue ? 0 : 2;
            while (bytes > 0 && index < 3 && bytes % 1024 == 0) { bytes /= 1024; index++; }
            unit.SelectedIndex = index;
            box.Text = bytes?.ToString() ?? "";
        }

        private static void ShowDate(DateTimePicker picker, DateOnly? date)
        {
            if (date.HasValue) picker.Value = date.Value.ToDateTime(TimeOnly.MinValue);
            picker.Checked = date.HasValue;
        }

        private RuleSet Build(bool forLibrary)
        {
            string title = name.Text.Trim();
            if (!forLibrary && title.Length == 0) title = T("临时规则", "Temporary rule");
            var set = new RuleSet(title, steps.ToArray(), new FileFilter
            {
                Extensions = extensions.Text.Trim(), ExcludeExtensions = exceptExtensions.Text.Trim(),
                Keywords = keywords.Text.Trim(), ExcludeKeywords = exceptKeywords.Text.Trim(),
                Pattern = pattern.Text, ExcludePattern = exceptPattern.Text,
                MinBytes = RuleSet.Bytes(min.Text, minUnit.SelectedIndex), MaxBytes = RuleSet.Bytes(max.Text, maxUnit.SelectedIndex),
                ModifiedFrom = from.Checked ? DateOnly.FromDateTime(from.Value) : null,
                ModifiedThrough = through.Checked ? DateOnly.FromDateTime(through.Value) : null
            });
            set.Validate();
            return set;
        }

        private void RebuildCatalog(int index)
        {
            loading = true;
            catalog.BeginUpdate();
            catalog.Items.Clear();
            catalog.Items.Add(T("当前窗口", "Current window"));
            foreach (var preset in presets) catalog.Items.Add(T("预设 · ", "Preset · ") + preset.Name);
            foreach (var item in library.Saved) catalog.Items.Add(T("已保存 · ", "Saved · ") + item.Name);
            catalog.EndUpdate();
            Choose(index);
        }

        private void Choose(int index)
        {
            var item = index == 0 ? initial : index <= presets.Length ? presets[index - 1] : library.Saved[index - 1 - presets.Length];
            Edit(item, index);
        }

        private void Edit(RuleSet item, int index)
        {
            loading = true;
            current = index;
            catalog.SelectedIndex = index;
            savedIndex = index <= presets.Length ? -1 : index - presets.Length - 1;
            saveAs.Enabled = forget.Enabled = savedIndex >= 0;
            name.Text = item.Name;
            var filter = item.Filter;
            extensions.Text = filter.Extensions;
            exceptExtensions.Text = filter.ExcludeExtensions;
            keywords.Text = filter.Keywords;
            exceptKeywords.Text = filter.ExcludeKeywords;
            pattern.Text = filter.Pattern;
            exceptPattern.Text = filter.ExcludePattern;
            ShowSize(min, minUnit, filter.MinBytes);
            ShowSize(max, maxUnit, filter.MaxBytes);
            ShowDate(from, filter.ModifiedFrom);
            ShowDate(through, filter.ModifiedThrough);
            steps.Clear();
            steps.AddRange(item.Steps);
            UpdateSequence(0);
            dirty = false;
        }

        private void MarkEdited()
        {
            if (!loading) dirty = true;
        }

        private void Attempt(Action action)
        {
            try { action(); }
            catch (Exception ex) when (HistoryFailure(ex))
            {
                var text = ex.Message;
                int divider = text.IndexOf(" / ", StringComparison.Ordinal);
                if (divider > 0) text = T(text[(divider + 3)..], text[..divider]);
                MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private bool CanDiscard() => !dirty || MessageBox.Show(this,
            T("放弃当前未保存的编辑？", "Discard the current unsaved edits?"), Text,
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private void SaveRule(int index)
        {
            var set = Build(true);
            library.Save(set, index);
            RebuildCatalog(1 + presets.Length + (index == -1 ? library.Saved.Length - 1 : index));
        }

        private void DeleteRule()
        {
            if (savedIndex < 0 || MessageBox.Show(this,
                T($"删除已保存的规则“{library.Saved[savedIndex].Name}”？", $"Delete the saved rule “{library.Saved[savedIndex].Name}”?"),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            library.Remove(savedIndex);
            RebuildCatalog(0);
        }

        private void Import()
        {
            if (!CanDiscard()) return;
            using var dialog = new OpenFileDialog
            {
                Title = T("导入规则（同名时整批拒绝）", "Import rules (duplicates cancel the import)"),
                Filter = "JSON (*.json)|*.json", DereferenceLinks = false, RestoreDirectory = true
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            int first = library.Saved.Length;
            int added = library.Import(dialog.FileName);
            RebuildCatalog(1 + presets.Length + first);
            MessageBox.Show(this, T($"已导入 {added} 套规则，应用前请检查内容。", $"Imported {added} rules. Review before applying."), Text);
        }

        private void Export()
        {
            using var dialog = new SaveFileDialog
            {
                Title = T("导出为明文 JSON，请使用新文件名", "Export readable JSON to a new filename"),
                DefaultExt = "json", RestoreDirectory = true, OverwritePrompt = false, FileName = "Files2Folder-rules.json",
                Filter = T("当前规则 (*.json)|*.json|全部已保存规则 (*.json)|*.json",
                    "Current rule (*.json)|*.json|All saved rules (*.json)|*.json")
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                RuleLibrary.Export(dialog.FileName, dialog.FilterIndex == 2 ? library.Saved : [Build(true)]);
        }
    }
}
