using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Files2Folder;

static class MenuChecks
{
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegLoadAppKeyW(string path, out SafeRegistryHandle key, int access, int options, int reserved);

    public static void Test()
    {
        var root = Directory.CreateTempSubdirectory("F2F-Menu-");
        try
        {
            // A private hive exercises the real registry API without registering anything in Explorer.
            int error = RegLoadAppKeyW(Path.Combine(root.FullName, "test.hiv"), out var handle, 0xF003F, 1, 0);
            if (error != 0) throw new Win32Exception(error);
            using var user = RegistryKey.FromHandle(handle);
            var menu = new ClassicMenu(user, root.FullName);
            if (Pacing.Load(user) != Pacing.Default || Pacing.Default.Delay(false) != 0 ||
                Pacing.Default.Delay(true) != 1000 || new Pacing(PaceMode.Off, 1000).Delay(true) != 0 ||
                !Pacing.IsCloudDriveName("115 - cloudDRIVE2") || !Pacing.IsCloudDriveName("Cloud Drive") ||
                Pacing.IsCloudDriveName("NTFS") || Pacing.IsCloudDriveName("115"))
                throw new Exception("Automatic pacing decision");
            var manual = new Pacing(PaceMode.Always, 2500);
            manual.Save(user);
            if (Pacing.Load(user) != manual || manual.Delay(false) != 2500)
                throw new Exception("Manual pacing not remembered");
            using (var prefs = user.CreateSubKey(ClassicMenu.Preferences))
            {
                prefs.SetValue("IntervalMs", -1);
                prefs.SetValue("PaceMode", 99);
                if (Pacing.Load(user) != Pacing.Default) throw new Exception("Invalid pacing preferences");
            }
            Console.WriteLine("PASS CloudDrive names, automatic/manual/off pacing and private preferences");
            if (!menu.ShouldPrompt || menu.IsRegistered()) throw new Exception("Expected first launch");
            menu.RememberChoice();
            if (new ClassicMenu(user, root.FullName).ShouldPrompt) throw new Exception("Prompt was repeated");
            try { menu.SetEnabled(true); throw new Exception("Accepted an incomplete package"); }
            catch (FileNotFoundException) { }

            const string other = @"Software\Classes\*\shellex\ContextMenuHandlers\Files2FolderEnhanced";
            using var existing = user.CreateSubKey(other);
            existing.SetValue("", "unchanged");
            File.WriteAllText(Path.Combine(root.FullName, "Files2Folder.exe"), "");
            string dll = Path.Combine(root.FullName, "Shell.dll");
            File.WriteAllText(dll, "");
            menu.SetEnabled(true);
            menu.SetEnabled(true);
            const string cls = @"Software\Classes\CLSID\{89431C81-7C4E-4160-9533-F81560C06392}";
            const string verb = @"Software\Classes\*\shell\Files2FolderEnhanced";
            using (var server = user.OpenSubKey(cls + @"\InprocServer32"))
            using (var command = user.OpenSubKey(verb))
            {
                if (!menu.IsRegistered() || !menu.OtherHandlerPresent || server?.GetValue("") as string != dll ||
                    command?.GetValue("ExplorerCommandHandler") as string != "{89431C81-7C4E-4160-9533-F81560C06392}")
                    throw new Exception("Incorrect menu registration");
            }
            var foreign = new ClassicMenu(user, Path.Combine(root.FullName, "elsewhere"));
            foreach (var enabled in new[] { true, false })
            {
                try { foreign.SetEnabled(enabled); throw new Exception("Modified a foreign registration"); }
                catch (InvalidOperationException) { }
            }
            menu.SetEnabled(false);
            menu.SetEnabled(false);
            if (user.OpenSubKey(cls) != null || user.OpenSubKey(verb) != null || menu.ShouldPrompt ||
                existing.GetValue("") as string != "unchanged") throw new Exception("Menu cleanup failed");
            Console.WriteLine("PASS first launch, decline, missing files, register, conflict and unregister in private hive");
        }
        finally { root.Delete(true); }
    }
}
