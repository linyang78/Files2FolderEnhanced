using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Files2Folder;

internal sealed class ClassicMenu(RegistryKey user, string directory, bool folders = false)
{
    [DllImport("kernel32.dll")]
    private static extern int GetCurrentPackageFullName(ref uint length, nint name);

    // Only an unpackaged process should offer an HKCU handler pointing at its own DLL.
    internal static bool Packaged
    {
        get
        {
            const int NoPackage = 15700; // APPMODEL_ERROR_NO_PACKAGE
            uint length = 0;
            return GetCurrentPackageFullName(ref length, 0) != NoPackage;
        }
    }

    private string Id => folders ? "{629FFEF1-021E-44EE-8D4E-11165829A870}" : "{89431C81-7C4E-4160-9533-F81560C06392}";
    private string Class => @"Software\Classes\CLSID\" + Id;
    private string Server => Class + @"\InprocServer32";
    private string Verb => folders ? @"Software\Classes\Directory\shell\Files2FolderEnhanced.Extract"
        : @"Software\Classes\*\shell\Files2FolderEnhanced";
    internal const string Preferences = @"Software\Files2FolderEnhanced.Portable";
    private readonly string dll = Path.Combine(directory, "Shell.dll");

    private object? Read(string path, string name)
    {
        using var key = user.OpenSubKey(path);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    internal bool ShouldPrompt => Read(Preferences, "MenuPromptSeen") is not 1 &&
        Read(Server, "") == null && Read(Verb, "ExplorerCommandHandler") == null;

    internal void RememberChoice()
    {
        using var key = user.CreateSubKey(Preferences);
        key.SetValue("MenuPromptSeen", 1);
    }

    internal bool OtherHandlerPresent =>
        Read(@"Software\Classes\*\shellex\ContextMenuHandlers\Files2FolderEnhanced", "") != null;

    internal bool IsRegistered()
    {
        using var server = user.OpenSubKey(Server);
        using var verb = user.OpenSubKey(Verb);
        if (server == null && verb == null) return false;
        if (Matches(server, "", dll) && Matches(verb, "ExplorerCommandHandler", Id) &&
            server?.GetValue("ThreadingModel") is "Apartment" && verb?.GetValue("MultiSelectModel") is "Player")
            return true;

        throw new InvalidOperationException("注册信息不完整或属于其他目录。请先在原目录注销菜单。\n" +
            "Incomplete registration or another copy is registered. Unregister from the original folder first.\n" +
            server?.GetValue(""));
    }

    internal void SetEnabled(bool enabled)
    {
        if (IsRegistered() == enabled) return;
        if (enabled)
        {
            if (!File.Exists(dll) || !File.Exists(Path.Combine(directory, "Files2Folder.exe")))
                throw new FileNotFoundException("请完整解压发布包，保留 Shell.dll 和 Files2Folder.exe。\n" +
                    "Extract the full ZIP including Shell.dll and Files2Folder.exe.");
            try
            {
                using var server = user.CreateSubKey(Server);
                server.SetValue("", dll);
                server.SetValue("ThreadingModel", "Apartment");
                using var verb = user.CreateSubKey(Verb);
                verb.SetValue("ExplorerCommandHandler", Id);
                verb.SetValue("MultiSelectModel", "Player");
            }
            catch
            {
                RemoveEntries();
                throw;
            }
        }
        else RemoveEntries();
        if (IsRegistered() != enabled) throw new IOException("菜单状态核验失败 / Menu verification failed");
    }

    private void RemoveEntries()
    {
        Remove(Verb, "ExplorerCommandHandler", Id, "MultiSelectModel", "Player");
        Remove(Server, "", dll, "ThreadingModel", "Apartment");
        using var cls = user.OpenSubKey(Class);
        if (cls is { ValueCount: 0, SubKeyCount: 0 }) user.DeleteSubKey(Class, false);
    }

    private static bool Matches(RegistryKey? key, string name, string expected) =>
        string.Equals(key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
            expected, StringComparison.OrdinalIgnoreCase);

    private void Remove(string path, string owner, string expected, string setting, string value)
    {
        using (var key = user.OpenSubKey(path, writable: true))
        {
            if (key == null || !Matches(key, owner, expected)) return;
            key.DeleteValue(owner, throwOnMissingValue: false);
            if (Matches(key, setting, value)) key.DeleteValue(setting, throwOnMissingValue: false);
            if (key.ValueCount > 0 || key.SubKeyCount > 0) return;
        }
        user.DeleteSubKey(path, throwOnMissingSubKey: false);
    }
}
