using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Files2Folder;

static class MenuChecks
{
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegLoadAppKeyW(string path, out SafeRegistryHandle key, int access, int options, int reserved);

    internal static RegistryKey OpenPrivate(string directory)
    {
        int error = RegLoadAppKeyW(Path.Combine(directory, "test.hiv"), out var handle, 0xF003F, 1, 0);
        if (error != 0) throw new Win32Exception(error);
        return RegistryKey.FromHandle(handle);
    }

    public static void Test()
    {
        var root = Directory.CreateTempSubdirectory("F2F-Menu-");
        try
        {
            // A private hive exercises the real registry API without registering anything in Explorer.
            using var user = OpenPrivate(root.FullName);
            var menu = new ClassicMenu(user, root.FullName);
            if (ClassicMenu.Packaged) throw new Exception("Expected an unpackaged portable test host");
            if (Pacing.Load(user) != Pacing.Default || Pacing.Default.Delay(false) != 0 ||
                Pacing.Default.Delay(true) != 1000 || new Pacing(PaceMode.Off, 1000).Delay(true) != 0 ||
                !Pacing.IsCloudDriveName("115 - cloudDRIVE2") || !Pacing.IsCloudDriveName("Cloud Drive") ||
                !Pacing.IsCloudDriveName("CloudFS") || !Pacing.IsCloudDriveName("cloudfs") ||
                Pacing.IsCloudDriveName("NTFS") || Pacing.IsCloudDriveName("115"))
                throw new Exception("Automatic pacing decision");
            var manual = new Pacing(PaceMode.Always, 2500);
            manual.Save(user);
            if (Pacing.Load(user) != manual || manual.Delay(false) != 2500)
                throw new Exception("Manual pacing not remembered");
            using (var prefs = user.CreateSubKey(ClassicMenu.Preferences))
            {
                prefs.SetValue("IntervalMs", -1);
                prefs.SetValue("PreviewMs", 65000);
                prefs.SetValue("PaceMode", 99);
                if (Pacing.Load(user) != Pacing.Default) throw new Exception("Invalid pacing preferences");
                prefs.DeleteValue("PreviewMs");
                prefs.SetValue("IntervalMs", 2000);
                if (Pacing.Load(user).PreviewMs != 2000) throw new Exception("Legacy pacing migration");
            }
            Console.WriteLine("PASS CloudDrive names, automatic/manual/off pacing and private preferences");
            var defaults = Preferences.Load(user);
            var options = new Preferences
            {
                Language = AppLanguage.English, AutoPreview = false, KeepHistory = false, RestEvery = 30,
                FailureLimit = 5, StopOnDisconnect = false, Default = new(PaceMode.Off, 1000, 200)
            };
            options.Profiles.Add('X', new(PaceMode.Always, 2500, 300));
            options.Profiles.Add('Y', new(PaceMode.Always, 1600, 500));
            options.Save(user, defaults);
            var saved = Preferences.Load(user);
            var drives = Pacing.Drives([@"y:\a.txt", @"Y:\b.txt", @"X:\f\a.txt", @"\\server\share", "Z:relative"]);
            if (saved.Language != AppLanguage.English || saved.AutoPreview || saved.KeepHistory || saved.RestEvery != 30 ||
                saved.FailureLimit != 5 || saved.StopOnDisconnect || !drives.SequenceEqual(['X', 'Y']) ||
                saved.ResolveDelay(drives, false, default) != 2500 || saved.ResolveDelay(drives, true, default) != 500 ||
                saved.ResolveDelay(['Z'], true, default) != 0) throw new Exception("Drive overrides or settings");
            defaults.Save(user, saved);
            if (Preferences.Load(user).Profiles.Count != 0) throw new Exception("Drive overrides not removed");
            Console.WriteLine("PASS delay migration, independent preview/move intervals, drive settings, mixed drives and reset");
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
            var folders = new ClassicMenu(user, root.FullName, folders: true);
            const string folderKey = @"Software\Classes\Directory\shell\Files2FolderEnhanced.Extract";
            const string folderId = "{629FFEF1-021E-44EE-8D4E-11165829A870}";
            if (folders.IsRegistered()) throw new Exception("Unexpected folder menu");
            folders.SetEnabled(true);
            using (var command = user.OpenSubKey(folderKey))
                if (command?.GetValue("ExplorerCommandHandler") as string != folderId || !folders.IsRegistered())
                    throw new Exception("Folder menu registration");
            var foreignFolder = new ClassicMenu(user, Path.Combine(root.FullName, "elsewhere"), folders: true);
            try { foreignFolder.SetEnabled(false); throw new Exception("Removed a foreign folder command"); }
            catch (InvalidOperationException) { }
            menu.SetEnabled(false);
            menu.SetEnabled(false);
            if (!folders.IsRegistered()) throw new Exception("File removal affected the folder command");
            folders.SetEnabled(false);
            if (folders.IsRegistered() || user.OpenSubKey(folderKey) != null ||
                user.OpenSubKey(@"Software\Classes\CLSID\" + folderId) != null) throw new Exception("Folder menu cleanup");
            Console.WriteLine("PASS independent file and folder commands, foreign copy refusal and removal");
            if (user.OpenSubKey(cls) != null || user.OpenSubKey(verb) != null || menu.ShouldPrompt ||
                existing.GetValue("") as string != "unchanged") throw new Exception("Menu cleanup failed");
            Console.WriteLine("PASS first launch, decline, missing files, register, conflict and unregister in private hive");
        }
        finally { root.Delete(true); }
    }
}
