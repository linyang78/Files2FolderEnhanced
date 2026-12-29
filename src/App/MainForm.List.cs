namespace Files2Folder;

internal sealed partial class MainForm
{
    private readonly HashSet<string> excluded = new(StringComparer.Ordinal);
    private int[]? filtered;
    private int PlanIndex(int row) => filtered == null ? row : filtered[row];
    private static bool NeedsReview(Item item) => item.State == State.Moved &&
        (item.Location == LocationCheck.Review || item.PathBasedId && item.Location == LocationCheck.NotChecked);

    private void ApplyLanguage()
    {
        language = preferences.Language;
        options.Text = T("设置…", "Settings…");
        browseHistory.Text = T("操作历史…", "History…");
        resetRules.Text = T("重置规则", "Reset rules");
        separate.Text = T("分别归类", "Separate");
        merge.Text = T("合并归入新文件夹", "One new folder");
        extract.Text = T("提取到上一级", "Extract files");
        folderName.PlaceholderText = T("输入新文件夹名", "New folder name");
        folderName.AccessibleName = T("新文件夹名", "New folder name");
        naming.AccessibleName = T("文件夹命名规则", "Folder naming rule");
        grouping.AccessibleName = T("归类方式", "Grouping");
        recheck.Text = T("预览", "Preview");
        modes[0].Text = T("自动", "Auto");
        modes[1].Text = T("始终", "Always");
        modes[2].Text = T("不限速", "Off");
        settings.AccessibleName = T("网盘限速", "Drive pacing");
        foreach (var mode in modes) mode.AccessibleName = settings.AccessibleName + " · " + mode.Text;
        previewLabel.Text = T("预览 (秒)", "Check (s)");
        moveLabel.Text = T("移动 (秒)", "Move (s)");
        previewSeconds.AccessibleName = T("预览间隔秒数", "Preview delay in seconds");
        seconds.AccessibleName = T("移动间隔秒数", "Move delay in seconds");
        grid.AccessibleName = T("文件移动清单", "File move list");
        grid.Columns[0].HeaderText = T("选", "✓");
        grid.Columns[1].HeaderText = T("源文件", "Source file");
        grid.Columns[2].HeaderText = T("目标路径", "Destination");
        grid.Columns[StatusColumn].HeaderText = T("状态与原因", "Status and reason");
        filter.AccessibleName = T("筛选清单", "Filter files");
        showAll.Text = T("返回全部", "Show all");
        verify.Text = T("核对位置", "Check locations");
        changing = true;
        int rule = Math.Max(0, naming.SelectedIndex);
        naming.Items.Clear();
        naming.Items.AddRange([T("文件主名", "File stem"), T("关联字幕等", "Sidecars"),
            T("分隔符前缀", "Prefix"), T("移除文字", "Remove text"), T("正则匹配", "Regex match")]);
        naming.SelectedIndex = rule;
        filter.Items.Clear();
        filter.Items.AddRange([T("全部", "All items"), T("可处理 / 成功", "Ready / Done"), T("跳过", "Skipped"),
            T("失败", "Failed"), T("未选 / 取消", "Excluded / Cancelled"), T("待核查", "Needs review"),
            T("筛选排除", "Filtered out")]);
        filter.SelectedIndex = 0;
        changing = false;
    }

    private void ResetFilter(bool keepExclusions = false)
    {
        changing = true;
        filter.SelectedIndex = 0;
        if (!keepExclusions) excluded.Clear();
        filtered = null;
        changing = false;
    }

    private void ToggleItems(IEnumerable<int> indices)
    {
        if (finished || pending != null || plan.Count == 0) return;
        var ready = indices.Where(i => plan[i].State == State.Ready).Select(i => plan[i].Source).ToArray();
        if (ready.All(excluded.Contains)) excluded.ExceptWith(ready);
        else excluded.UnionWith(ready);
        RefreshList();
    }

    private void RefreshList()
    {
        if (filtered != null || filter.SelectedIndex > 0) grid.RowCount = 0;
        filtered = filter.SelectedIndex <= 0 ? null :
            Enumerable.Range(0, plan.Count).Where(i => filter.SelectedIndex switch
            {
                1 => plan[i].State is State.Ready or State.Moved && !NeedsReview(plan[i]) && !excluded.Contains(plan[i].Source),
                2 => plan[i].State == State.Skipped,
                3 => plan[i].State == State.Failed,
                5 => NeedsReview(plan[i]),
                6 => plan[i].FilteredOut,
                _ => plan[i].State == State.Ready && excluded.Contains(plan[i].Source) || plan[i].Excluded || plan[i].State == State.Cancelled
            }).ToArray();
        grid.RowCount = filtered?.Length ?? plan.Count;
        grid.Invalidate();
        int ready = 0, moved = 0, skipped = 0, failed = 0, cancelled = 0, unselected = 0, review = 0;
        foreach (var item in plan)
        {
            switch (item.State)
            {
                case State.Ready:
                    if (excluded.Contains(item.Source)) unselected++;
                    else ready++;
                    break;
                case State.Moved:
                    if (NeedsReview(item)) review++;
                    else moved++;
                    break;
                case State.Skipped: skipped++; break;
                case State.Failed: failed++; break;
                case State.Cancelled: cancelled++; break;
            }
        }
        bool restoring = undoBatch != null;
        summary.Text = T($"共 {plan.Count} 项    ", $"{plan.Count} items    ") +
            (finished ? T($"完成 {moved}    待核查 {review}    取消 {cancelled}", $"Done {moved}    Review {review}    Cancelled {cancelled}")
                : T($"已选 {ready}    未选 {unselected}", $"Selected {ready}    Excluded {unselected}")) +
            T($"    跳过 {skipped}    失败 {failed}", $"    Skipped {skipped}    Failed {failed}");
        if (!finished && ready == 0 && unselected == 0 && plan.All(i => i.Reason == plan[0].Reason))
            summary.Text = T($"共 {plan.Count} 项    ", $"{plan.Count} items    ") + Status(plan[0]);
        listHint.Text = filtered != null
            ? T($"显示 {grid.RowCount} / {plan.Count} 项。筛选不改变勾选。", $"Showing {grid.RowCount} / {plan.Count}. Filtering keeps selections.")
            : finished ? T("已完成的移动会保留。", "Completed moves stay in place.")
            : T("勾选要处理的文件，按空格可批量切换。", "Press Space to toggle selected rows.");
        if (filtered == null && plan.Any(i => i.PathBasedId))
            listHint.Text = finished
                ? T("请在同步后核对位置。挂载盘标识不稳定，不自动撤销。", "Check after sync. Unstable drive IDs prevent undo.")
                : T("挂载盘文件标识可能变化，不支持安全撤销。", "Drive IDs can change. Safe undo is unavailable.");
        else if (finished && filtered == null)
        {
            int unverifiable = plan.Count(i => i.Receipt?.CanVerify() == false);
            if (unverifiable > 0)
                listHint.Text = T($"{unverifiable} 项缺少可靠标识，无法自动撤销。", $"{unverifiable} items lack reliable IDs for undo.");
            else if (restored && moved < plan.Count && history.Exists)
                listHint.Text = T("未恢复项保留在记录中，可重新预览。", "Unrestored items remain available for review.");
            else if (moved > 0 && !restored && !preferences.KeepHistory)
                listHint.Text = T("撤销记录已关闭，本次移动无法自动恢复。", "Undo history is off for this move.");
        }
        toggle.Visible = !finished;
        verify.Visible = finished && filtered == null && moved + review > 0;
        toggle.Enabled = ready + unselected > 0 && (filtered == null || filtered.Any(i => plan[i].State == State.Ready));
        toggle.Text = (filtered == null ? ready == 0 : !filtered.Any(i => plan[i].State == State.Ready && !excluded.Contains(plan[i].Source)))
            ? T("勾选全部", "Select all") : T("取消勾选", "Deselect all");
        showAll.Visible = filtered != null;
        run.Enabled = run.Visible = !finished && ready > 0 && filtered == null;
        run.Text = restoring
            ? T($"确认恢复 {ready} 项", $"Restore ({ready})")
            : T($"确认移动 {ready} 项", $"Confirm move ({ready})");
        cancel.Text = !finished && ready > 0 ? T("取消", "Cancel") : T("关闭", "Close");
    }

    private void Display()
    {
        bool hasFiles = selection.Length > 0 || plan.Count > 0;
        bool restoring = undoBatch != null;
        bool pulling = extract.Checked && !restoring;
        bool together = merge.Checked && !restoring;
        empty.Visible = pick.Visible = !hasFiles;
        grid.Visible = choose.Visible = hasFiles;
        listTools.Visible = plan.Count > 0;
        grid.Columns[0].Visible = !finished && plan.Count > 0;
        separate.Visible = merge.Visible = extract.Visible = !restoring;
        undoNote.Visible = restoring;
        if (restoring) undoNote.Text = undoBatch!.Interrupted
            ? T("检测到未完成的记录。请核对已保存的项目，未记录的移动需手动检查。",
                "Incomplete batch. Review saved entries and check unsaved moves manually.")
            : T($"移动于 {undoBatch.SavedAt.ToLocalTime():g}，仅恢复确认未改变的文件。", $"Moved {undoBatch.SavedAt.ToLocalTime():g}. Only unchanged files can be restored.");
        folderName.Visible = together;
        ruleTools.Visible = !restoring;
        resetRules.Visible = ruleSet != null;
        bool activeFilter = ruleSet != null && ruleSet.Filter != FileFilter.All;
        editRules.Text = activeFilter ? T("筛选已启用…", "Filters on…") :
            ruleSet != null && separate.Checked ? T("组合规则…", "Edit rules…") : T("规则与筛选…", "Rules && filters…");
        PaintButton(editRules, activeFilter || ruleSet != null && separate.Checked);
        ruleTitle.Visible = ruleSet != null && separate.Checked && !restoring;
        ruleTitle.Text = ruleSet?.Name ?? "";
        naming.Visible = ruleSet == null && separate.Checked && !restoring;
        ruleText.Visible = NeedsText;
        ruleText.PlaceholderText = ruleText.AccessibleName = Rule switch
        {
            NamingRule.Prefix => T("分隔符", "Delimiter"),
            NamingRule.RemoveText => T("要移除的文字", "Text to remove"),
            _ => T("正则表达式", "Pattern")
        };
        pick.Text = pulling ? T("选择文件夹…", "Choose folders…") : T("选择文件…", "Choose files…");
        choose.Text = pulling ? T("重选文件夹…", "Choose folders…") : T("重新选择…", "Choose files…");
        recheck.Visible = !finished && hasFiles && (together || ruleSet != null || Rule != NamingRule.FileStem || plan.Count == 0);
        recheck.Enabled = (!together || !string.IsNullOrWhiteSpace(folderName.Text)) && (!NeedsText || ruleText.TextLength > 0);
        UpdateUndoButton();
        ShowPacing();
        if (plan.Count > 0)
        {
            title.Text = restored ? T("撤销结果", "Undo results") : finished ? T("操作结果", "Results") : restoring ? T("撤销预览", "Undo preview")
                : together ? T("合并预览", "Merge preview") : pulling ? T("提取预览", "Extract preview") : T("移动预览", "Preview");
            RefreshList();
            grid.ClearSelection();
            return;
        }
        run.Enabled = run.Visible = false;
        cancel.Text = T("关闭", "Close");
        title.Text = restoring ? T("撤销上次移动", "Undo last move") : together ? T("合并归入新文件夹", "Move to One New Folder")
            : pulling ? T("提取文件到上一级", "Extract to Parent Folder") : T("分别归入同名文件夹", "Move Each File to Its Own Folder");
        summary.Text = together ? T("选择同一目录中的文件，输入未使用的文件夹名后预览。", "Select files from one folder and enter an unused folder name.")
            : pulling ? T("仅提取所选文件夹直接包含的文件，保留原目录和子目录。", "Move direct files up one level. Keep all folders and nested files.")
            : T("只移动选中的文件，已有文件不会被覆盖。", "Only selected files move. Existing files are never overwritten.");
        if (hasFiles)
        {
            grid.RowCount = selection.Length;
            grid.Invalidate();
            summary.Text = T($"已选 {selection.Length} 项，", $"{selection.Length} selected. ") +
                (recheck.Enabled ? T("请预览新的目标路径。", "Preview the new destinations.")
                : T("请输入新文件夹名后预览。", "Enter a folder name to preview."));
        }
        intro.Text = pulling ? T("拖入一个或多个文件夹", "Drop one or more folders here") : T("将文件拖到这里", "Drop files here");
        example.Text = together ? T(@"A.mp4 + B.txt   →   合集\", @"A.mp4 + B.txt   →   Collection\")
            : pulling ? @"A\A.mp4   →   A.mp4" : @"A.v2.mp4   →   A.v2\A.v2.mp4";
        if (!restoring && ruleSet != null)
        {
            var prefix = hasFiles ? T($"已选 {selection.Length} 项    ", $"{selection.Length} selected    ") : "";
            summary.Text = prefix + (separate.Checked
                ? T($"应用组合规则 · {ruleSet.Name}", $"Using rules · {ruleSet.Name}")
                : T("此模式只应用筛选条件，目标由当前模式决定。", "Only file filters apply in this mode."));
            if (separate.Checked) example.Text = T("点击“重置规则”恢复快捷命名。", "Reset rules to use quick naming.");
        }
        else if (Rule != NamingRule.FileStem)
        {
            string description = Rule switch
            {
                NamingRule.Sidecars => T("按同目录已选视频的主名匹配字幕和图片。", "Match subtitles and images to selected videos in the same folder."),
                NamingRule.Prefix => T("取第一个分隔符之前的文字，未匹配项跳过。", "Use the text before the first delimiter. Skip unmatched files."),
                NamingRule.RemoveText => T("仅从目标目录名移除文字，原文件名不变。", "Remove text from the folder name only. Skip unmatched files."),
                _ => T("取文件主名中第一段正则匹配，未匹配项跳过。", "Use the first regex match in the file stem. Skip unmatched files.")
            };
            summary.Text = (hasFiles ? T($"已选 {selection.Length} 项    ", $"{selection.Length} selected    ") : "") + description;
            example.Text = Rule switch
            {
                NamingRule.Sidecars => @"Film.v2.mp4 + Film.v2.zh.srt   →   Film.v2\",
                NamingRule.Prefix => @"Trip_01.jpg    (_)    →   Trip\",
                NamingRule.RemoveText => @"Trip [4K].mp4    ([4K])    →   Trip\",
                _ => @"ABC-123 preview.jpg    (^[A-Z]+-\d+)    →   ABC-123\"
            };
        }
    }
}
