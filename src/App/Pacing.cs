using Microsoft.Win32;

namespace Files2Folder;

internal enum PaceMode { Auto, Always, Off }
internal enum AppLanguage { System, Chinese, English }
internal enum AppTheme { System, Light, Dark }

internal readonly record struct Pacing(PaceMode Mode, int IntervalMs, int PreviewMs)
{
    internal Pacing(PaceMode mode, int intervalMs) : this(mode, intervalMs, intervalMs) { }
    internal static Pacing Default => new(PaceMode.Auto, 1000);

    internal int Delay(bool detected, bool preview = false) =>
        Mode == PaceMode.Always || Mode == PaceMode.Auto && detected ? preview ? PreviewMs : IntervalMs : 0;

    private static int ReadInterval(RegistryKey? key, string name, int fallback) =>
        key?.GetValue(name) is int ms and >= 100 and <= 60000 && ms % 100 == 0 ? ms : fallback;

    private static string Key(char? drive) => drive is >= 'A' and <= 'Z'
        ? ClassicMenu.Preferences + @"\Drives\" + drive : ClassicMenu.Preferences;

    internal static Pacing Load(RegistryKey user, char? drive = null)
    {
        using var key = user.OpenSubKey(Key(drive));
        var mode = key?.GetValue("PaceMode") is int m && Enum.IsDefined((PaceMode)m) ? (PaceMode)m : Default.Mode;
        var interval = ReadInterval(key, "IntervalMs", Default.IntervalMs);
        // Preserve the previous shared delay when upgrading an existing installation.
        return new(mode, interval, ReadInterval(key, "PreviewMs", interval));
    }

    internal void Save(RegistryKey user, char? drive = null)
    {
        using var key = user.CreateSubKey(Key(drive));
        key.SetValue("IntervalMs", IntervalMs);
        key.SetValue("PreviewMs", PreviewMs);
        key.SetValue("PaceMode", (int)Mode);
    }

    internal static bool IsCloudDriveName(string name) =>
        name.Contains("CloudDrive", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Cloud Drive", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("CloudFS", StringComparison.OrdinalIgnoreCase);

    internal static char[] Drives(IEnumerable<string> paths) =>
        paths.Where(p => p.Length >= 4 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\')
            .Select(p => char.ToUpperInvariant(p[0])).Distinct().Order().ToArray();

    internal static bool Detect(char letter)
    {
        try
        {
            var drive = new DriveInfo(letter + @":\");
            return drive.DriveType == DriveType.Network || IsCloudDriveName(drive.VolumeLabel) ||
                IsCloudDriveName(drive.DriveFormat);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }
}

internal sealed class Preferences
{
    internal Pacing Default { get; set; } = Pacing.Default;
    internal Dictionary<char, Pacing> Profiles { get; init; } = [];
    internal AppLanguage Language { get; set; }
    internal AppTheme Theme { get; set; }
    internal bool AutoPreview { get; set; } = true;
    internal bool KeepHistory { get; set; } = true;
    internal int RestEvery { get; set; }
    internal int RestSeconds { get; set; } = 15;
    internal int FailureLimit { get; set; } = 3;
    internal bool StopOnDisconnect { get; set; } = true;

    internal Pacing For(char? drive) => drive.HasValue && Profiles.TryGetValue(drive.Value, out var profile)
        ? profile : Default;

    internal static Preferences Load(RegistryKey user)
    {
        using var key = user.OpenSubKey(ClassicMenu.Preferences);
        int Read(string name, int fallback, int min, int max) =>
            key?.GetValue(name) is int i && i >= min && i <= max ? i : fallback;
        var preferences = new Preferences
        {
            Default = Pacing.Load(user),
            Language = (AppLanguage)Read("Language", 0, 0, 2),
            Theme = (AppTheme)Read("Theme", 0, 0, 2),
            AutoPreview = Read("AutoPreview", 1, 0, 1) == 1,
            KeepHistory = Read("KeepHistory", 1, 0, 1) == 1,
            RestEvery = Read("RestEvery", 0, 0, 100000),
            RestSeconds = Read("RestSeconds", 15, 1, 3600),
            FailureLimit = Read("FailureLimit", 3, 0, 1000),
            StopOnDisconnect = Read("StopOnDisconnect", 1, 0, 1) == 1
        };
        using var drives = key?.OpenSubKey("Drives");
        foreach (var name in drives?.GetSubKeyNames() ?? [])
            if (name.Length == 1 && name[0] is >= 'A' and <= 'Z')
                preferences.Profiles[name[0]] = Pacing.Load(user, name[0]);
        return preferences;
    }

    internal void Save(RegistryKey user, Preferences previous)
    {
        using var key = user.CreateSubKey(ClassicMenu.Preferences);
        key.SetValue("Language", (int)Language);
        key.SetValue("Theme", (int)Theme);
        key.SetValue("AutoPreview", AutoPreview ? 1 : 0);
        if (KeepHistory != previous.KeepHistory) key.SetValue("KeepHistory", KeepHistory ? 1 : 0);
        key.SetValue("RestEvery", RestEvery);
        key.SetValue("RestSeconds", RestSeconds);
        key.SetValue("FailureLimit", FailureLimit);
        key.SetValue("StopOnDisconnect", StopOnDisconnect ? 1 : 0);
        if (Default != previous.Default) Default.Save(user);
        foreach (var (letter, profile) in Profiles)
            if (letter is >= 'A' and <= 'Z' && (!previous.Profiles.TryGetValue(letter, out var prior) || prior != profile))
                profile.Save(user, letter);
        foreach (char letter in previous.Profiles.Keys.Except(Profiles.Keys))
            if (letter is >= 'A' and <= 'Z') key.DeleteSubKey(@"Drives\" + letter, false);
    }

    internal int ResolveDelay(char[] drives, bool preview, CancellationToken stop)
    {
        int delay = 0;
        foreach (char drive in drives)
        {
            stop.ThrowIfCancellationRequested();
            var profile = For(drive);
            bool detected = profile.Mode == PaceMode.Auto && Pacing.Detect(drive);
            delay = Math.Max(delay, profile.Delay(detected, preview));
        }
        return delay;
    }
}
