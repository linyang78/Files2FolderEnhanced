using Microsoft.Win32;

namespace Files2Folder;

internal enum PaceMode { Auto, Always, Off }

internal readonly record struct Pacing(PaceMode Mode, int IntervalMs)
{
    internal static Pacing Default => new(PaceMode.Auto, 1000);

    internal int Delay(bool detected) =>
        Mode == PaceMode.Always || (Mode == PaceMode.Auto && detected) ? IntervalMs : 0;

    internal static Pacing Load(RegistryKey user)
    {
        using var key = user.OpenSubKey(ClassicMenu.Preferences);
        var mode = key?.GetValue("PaceMode") is int m && Enum.IsDefined((PaceMode)m) ? (PaceMode)m : Default.Mode;
        int interval = key?.GetValue("IntervalMs") is int ms and >= 100 and <= 60000 && ms % 100 == 0
            ? ms : Default.IntervalMs;
        return new(mode, interval);
    }

    internal void Save(RegistryKey user)
    {
        using var key = user.CreateSubKey(ClassicMenu.Preferences);
        key.SetValue("IntervalMs", IntervalMs);
        key.SetValue("PaceMode", (int)Mode);
    }

    internal static bool IsCloudDriveName(string name) =>
        name.Contains("CloudDrive", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Cloud Drive", StringComparison.OrdinalIgnoreCase);

    internal static bool Detect(IEnumerable<string> paths, CancellationToken stop)
    {
        var seen = new HashSet<char>();
        foreach (string path in paths)
        {
            stop.ThrowIfCancellationRequested();
            if (path.Length < 4 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
                !seen.Add(char.ToUpperInvariant(path[0]))) continue;
            try
            {
                var drive = new DriveInfo(path[..3]);
                if (drive.DriveType == DriveType.Network || IsCloudDriveName(drive.VolumeLabel) ||
                    IsCloudDriveName(drive.DriveFormat)) return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Unreadable volume metadata is inconclusive. Let the file checks report individual errors.
            }
        }
        return false;
    }
}
