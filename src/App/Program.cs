namespace Files2Folder;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var paths = args is ["--selection", var handle] ? Selection.Read(handle) : args;
            Application.Run(new MainForm(paths));
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Files2Folder", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
