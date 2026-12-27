namespace Files2Folder;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var (paths, extract) = Selection.Parse(args);
            using var form = new MainForm(paths);
            if (extract) form.StartExtraction();
            Application.Run(form);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Files2Folder", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
