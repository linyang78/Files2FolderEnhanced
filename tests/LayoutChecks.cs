using System.Globalization;
using Files2Folder;

static class LayoutChecks
{
    public static void Test()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string locale in new[] { "zh-CN", "en-US" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                using var form = new MainForm([]);
                var table = form.Controls.OfType<TableLayoutPanel>().Single();
                var progress = table.Controls.OfType<ProgressBar>().Single();
                var rows = table.Controls.OfType<FlowLayoutPanel>().ToArray();
                var settings = rows.Single(row => row.Controls.OfType<NumericUpDown>().Any());
                var grouping = rows.Single(row => row.Controls.OfType<TextBox>().Any());
                var footer = rows.Single(row => table.GetRow(row) == 5 && table.GetColumn(row) == 1);
                var grid = table.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<DataGridView>()).Single();
                var choices = grouping.Controls.OfType<RadioButton>().ToArray();
                if (choices.Length != 2 || !choices[0].Checked) throw new Exception("Expected separate by default");
                choices[1].Checked = true;
                grouping.Controls.OfType<TextBox>().Single().Text = "New collection";
                if (!grid.VirtualMode || settings.Controls.OfType<RadioButton>().Count() != 3 ||
                    settings.Controls.OfType<NumericUpDown>().Single().Value != 1 || footer.Controls.Count != 2)
                    throw new Exception("Incomplete batch controls");

                // Lay out the longest action and all tools without showing the form or writing preferences.
                foreach (var row in rows)
                    foreach (Control control in row.Controls) control.Visible = true;
                footer.Controls[1].Text = locale == "zh-CN" ? "确认移动 100000 项" : "Confirm move (100000)";
                foreach (var size in new[] { form.Size, form.MinimumSize })
                {
                    form.Size = size;
                    foreach (bool busy in new[] { false, true, false })
                    {
                        progress.Visible = busy;
                        form.PerformLayout();
                        table.PerformLayout();
                        foreach (var row in rows)
                        {
                            row.PerformLayout();
                            if (!table.ClientRectangle.Contains(row.Bounds) ||
                                row.Controls.Cast<Control>().Any(c => !row.ClientRectangle.Contains(c.Bounds)))
                                throw new Exception($"Clipped controls: {locale} busy={busy} {size} {row.Bounds}");
                        }
                        if (settings.Bounds.IntersectsWith(footer.Bounds))
                            throw new Exception($"Overlapping footer: {locale} {size} {settings.Bounds} {footer.Bounds}");
                    }
                }
            }
        }
        finally { CultureInfo.CurrentUICulture = previous; }
        Console.WriteLine("PASS Chinese and English layout, grouping, pacing and actions at default/minimum sizes");
    }
}
