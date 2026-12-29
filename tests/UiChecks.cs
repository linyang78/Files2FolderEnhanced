using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Files2Folder;

internal sealed partial class MainForm
{
    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, uint message, nint wp, nint lp);

    internal static void CheckInteraction()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var root = Directory.CreateTempSubdirectory("F2F-Window-");
            try
            {
                Control.CheckForIllegalCrossThreadCalls = true;
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, true);
                using var user = MenuChecks.OpenPrivate(root.FullName);
                new ClassicMenu(user, root.FullName).RememberChoice();
                using var form = new MainForm([], user, new History(Path.Combine(root.FullName, "state")))
                {
                    ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-16000, -16000)
                };
                form.Shown += async (_, _) =>
                {
                    try { await form.CheckWorkflow(Path.Combine(root.FullName, "files")); }
                    catch (Exception ex) { error = ex; }
                    finally { form.Close(); }
                };
                Application.Run(form);
            }
            catch (Exception ex) { error = ex; }
            finally { language = AppLanguage.System; root.Delete(true); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(30000)) throw new TimeoutException("Window workflow stalled");
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    private async Task CheckWorkflow(string directory)
    {
        static void Expect(bool ok, string reason)
        {
            if (!ok) throw new Exception(reason);
        }
        static async Task Until(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready())
            {
                if (watch.ElapsedMilliseconds > 6000) throw new TimeoutException("No UI progress");
                await Task.Delay(15);
            }
        }
        Directory.CreateDirectory(directory);
        string At(string name) => Path.GetFullPath(name, directory);
        var files = new[] { At("A.txt"), At("B.txt"), At("C.txt") };
        foreach (var path in files) File.WriteAllText(path, Guid.NewGuid().ToString());
        static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        var original = files.Select(Hash).ToArray();
        var textOnly = new DragEventArgs(new DataObject(DataFormats.Text, files[0]), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
        OnDragEnter(textOnly);
        Expect(textOnly.Effect == DragDropEffects.None, "Plain text accepted as files");
        var drop = new DragEventArgs(new DataObject(DataFormats.FileDrop, files), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
        OnDragEnter(drop);
        Expect(drop.Effect == DragDropEffects.Copy, "File drop refused");
        OnDragDrop(drop);
        await Until(() => pending == null);
        Expect(run.Enabled && grid.RowCount == 3 && grid[1, 0].Value as string == files[0], "Initial file preview");
        grid.Rows[0].Selected = true;
        string? details = null;
        grid.GetClipboardContent()?.TryGetData(DataFormats.UnicodeText, false, out details);
        Expect(details != null && details.Contains(files[0]) && details.Contains(At("A/A.txt")), "Copied paths were truncated");
        Console.WriteLine("PASS file-drop only and full paths in clipboard data without changing the clipboard");
        naming.SelectedIndex = (int)NamingRule.Match;
        Expect(!run.Enabled && !recheck.Enabled && ruleText.Visible, "Rule change did not clear preview");
        ruleText.Text = "[AB]";
        recheck.PerformClick();
        await Until(() => pending == null);
        Expect(plan.Count(i => i.State == State.Ready) == 2 && !Directory.Exists(At("A")), "Rule preview");
        ruleText.Text = "[C]";
        Expect(!run.Enabled && plan.Count == 0, "Edited rule left stale plan");
        naming.SelectedIndex = (int)NamingRule.FileStem;
        Console.WriteLine("PASS rule switch, pattern editing and stale preview invalidation");
        merge.PerformClick();
        folderName.Text = "draft";
        recheck.PerformClick();
        await Until(() => pending == null);
        folderName.Text = "Album";
        Expect(!run.Enabled && plan.Count == 0 && !Directory.Exists(At("draft")), "Stale name remained executable");
        recheck.PerformClick();
        await Until(() => pending == null);
        void ClickCheckbox(int row)
        {
            var rect = grid.GetCellDisplayRectangle(0, row, true);
            int point = ((rect.Y + rect.Height / 2) << 16) | (rect.X + rect.Width / 2);
            SendMessageW(grid.Handle, 0x200, 0, point);
            SendMessageW(grid.Handle, 0x201, 1, point);
            SendMessageW(grid.Handle, 0x202, 0, point);
        }
        void Space()
        {
            SendMessageW(grid.Handle, 0x100, (int)Keys.Space, 1);
            SendMessageW(grid.Handle, 0x101, (int)Keys.Space, unchecked((int)0xc0000001));
        }
        grid.CurrentCell = grid[0, 2];
        grid.ClearSelection();
        grid.Rows[1].Selected = grid.Rows[2].Selected = true;
        Space();
        Expect(excluded.SetEquals(files[1..]), "Focused checkbox toggled twice");
        Space();
        Expect(excluded.Count == 0, "Space did not restore all selected rows");
        ClickCheckbox(1);
        filter.SelectedIndex = 4;
        ClickCheckbox(0);
        Expect(excluded.Count == 0 && grid.RowCount == 0, "Last filtered checkbox did not disappear");
        filter.SelectedIndex = 0;
        ClickCheckbox(1);
        Console.WriteLine("PASS mouse checkbox, filtered last row and Space on multiple selected rows");
        folderName.Text = "draft 2";
        folderName.Text = "Album";
        recheck.PerformClick();
        await Until(() => pending == null);
        Expect((bool?)grid[0, 1].Value == false && excluded.Contains(files[1]), "Exclusions lost after renaming");
        filter.SelectedIndex = 4;
        Expect(grid.RowCount == 1 && grid[1, 0].Value as string == files[1], "Filtered row mapping");
        run.PerformClick();
        Expect(!run.Visible && !Directory.Exists(At("Album")), "Filtered view allowed a move");
        showAll.PerformClick();
        showAll.PerformClick();
        Expect(filter.SelectedIndex == 0 && run.Enabled && !Directory.Exists(At("Album")), "Filter caused an unreviewed move");
        run.PerformClick();
        await Until(() => pending == null);
        Expect(plan.Select(i => i.State).SequenceEqual([State.Moved, State.Skipped, State.Moved]) &&
            File.Exists(files[1]) && history.Load()?.Records.Length == 2, "Unselected files moved or logged");
        var savedId = history.Load()!.Id;
        verify.PerformClick();
        await Until(() => pending == null);
        Expect(!run.Enabled && plan.Where(i => i.State == State.Moved).All(i => i.Location == LocationCheck.Matches)
            && history.Load()?.Id == savedId, "Location check changed the undo record or movement state");
        await OpenUndo();
        Expect(plan.Count == 2 && run.Enabled && undoBatch != null, "Undo preview");
        await SelectPaths([files[1]]);
        Expect(pending == null && undoBatch == null && separate.Checked && run.Enabled &&
            plan.Count == 1 && plan[0].Source == files[1] && plan[0].Destination == At("B/B.txt") &&
            history.Load()?.Id == savedId, "New selection ran the old undo preview");
        await OpenUndo();
        Expect(undoBatch?.Id == savedId && run.Enabled, "Undo record lost after changing selection");
        Console.WriteLine("PASS replacing a merge undo preview with a new selection");
        run.PerformClick();
        await Until(() => pending == null);
        Expect(original.SequenceEqual(files.Select(Hash)) && !history.Exists, "Undo contents");
        Console.WriteLine("PASS window merge, preview invalidation, filtering, exclusions and undo");

        extract.PerformClick();
        File.Move(files[0], At("Album/A.txt"));
        await SelectPaths([At("Album")]);
        Expect(plan.Count == 1 && plan[0].Destination == files[0], "Extraction preview");
        await RunBatch(null);
        Expect(original.SequenceEqual(files.Select(Hash)) && Directory.Exists(At("Album")), "Extraction");
        separate.PerformClick();
        modes[1].Checked = true;
        previewSeconds.Value = 1m;
        seconds.Value = 2m;
        var check = SelectPaths(files);
        await Until(() => bar.Value == 1 && pause.Visible);
        pause.PerformClick();
        var frozen = operation!.RemainingDelay;
        using (var other = new MainForm([], user, history)
        {
            Opacity = 0, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-16000, -16000)
        })
        {
            other.Show();
            var queued = other.SelectPaths(files);
            await Task.Delay(1100);
            Expect(!queued.IsCompleted && other.bar.Value == 0 && other.operation!.CurrentFile.Length == 0,
                "Queued selection started despite the active drive lease");
            other.cancel.PerformClick();
            await queued;
            other.Close();
        }
        Expect(operation.RemainingDelay == frozen && frozen > TimeSpan.Zero, "Pause consumed the remaining interval");
        Console.WriteLine("PASS two windows, queue cancellation and frozen delay");
        Expect(!check.IsCompleted && bar.Value == 1 && !settings.Enabled, "Paused preview advanced");
        pause.PerformClick();
        await Until(() => bar.Value == 2);
        cancel.PerformClick();
        await check;
        Expect(Preferences.Load(user).Default == new Pacing(PaceMode.Always, 2000, 1000) &&
            !run.Enabled && selection.Length == 3 && original.SequenceEqual(files.Select(Hash)), "Preview cancellation");
        Console.WriteLine("PASS window extraction, pause, resume, cancellation and independent delays");

        static IEnumerable<Control> Children(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
                foreach (var sub in Children(child)) yield return sub;
            }
        }
        using var dialog = new SettingsDialog(this)
        {
            Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new Point(-16000, -16000)
        };
        dialog.Show(this);
        var controls = Children(dialog).ToArray();
        var choices = controls.OfType<ComboBox>().ToArray();
        choices.Single(c => c.Items.Contains("English")).SelectedIndex = (int)AppLanguage.English;
        choices.Single(c => c.Items.Count == 3 && !c.Items.Contains("English")).SelectedIndex = (int)AppTheme.Dark;
        var boxes = controls.OfType<CheckBox>().ToArray();
        boxes.Single(c => c.Text.Contains("自动预览") || c.Text.Contains("automatically")).Checked = false;
        boxes.Single(c => c.Text.Contains("撤销") || c.Text.Contains("undo")).Checked = false;
        var picker = choices.Single(c => c.Items.Count == 27);
        char letter = char.ToUpperInvariant(files[0][0]);
        picker.SelectedIndex = letter - 'A' + 1;
        boxes.Single(c => c.Text.Contains("专属设置") || c.Text.Contains("Override")).Checked = true;
        var delays = controls.OfType<NumericUpDown>().Where(c => c.DecimalPlaces == 1).ToArray();
        delays[0].Value = 0.2m;
        delays[1].Value = 0.4m;
        picker.SelectedIndex = 0;
        picker.SelectedIndex = letter - 'A' + 1;
        Expect(delays[0].Value == 0.2m && delays[1].Value == 0.4m, "Edited profile lost switching drives");
        dialog.AcceptButton!.PerformClick();
        dialog.Close();
        ApplyPreferences(dialog.Edited);
        var prefs = Preferences.Load(user);
        Expect(prefs.Language == AppLanguage.English && options.Text == "Settings…" &&
            prefs.Theme == AppTheme.Dark && (Contrast || dark) && !prefs.KeepHistory &&
            !history.Exists && !prefs.AutoPreview && prefs.For(letter) == new Pacing(PaceMode.Always, 400, 200),
            "Live language, history deletion or drive override");
        await SelectPaths(files);
        Expect(plan.Count == 0 && recheck.Visible && !run.Enabled && seconds.Value == 0.4m &&
            previewSeconds.Value == 0.2m, "Manual preview preference");
        recheck.PerformClick();
        await Until(() => pending == null);
        Expect(run.Enabled && original.SequenceEqual(files.Select(Hash)), "Manual preview");
        Size = MinimumSize;
        run.Text = "Confirm move (100000)";
        PerformLayout();
        Expect(settings.ClientRectangle.Contains(seconds.Bounds) &&
            !settings.Bounds.IntersectsWith(run.Parent!.Bounds), "Clipped minimum-size footer");
        await RunBatch(null);
        Expect(!history.Exists && plan.All(i => i.State == State.Moved && i.Receipt == null), "Undo metadata collected after opt-out");
        Console.WriteLine("PASS settings dialog, language switch, clearing history, per-drive override and manual preview");
    }
}
