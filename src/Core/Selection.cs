using Microsoft.Win32.SafeHandles;
using System.Globalization;
using System.Text;

namespace Files2Folder;

public static class Selection
{
    public static (string[] Paths, bool Extract) Parse(string[] args) => args switch
    {
        ["--selection", var handle] => (Read(handle), false),
        ["--folder-selection", var handle] => (Read(handle), true),
        ["--extract", .. var folders] => (folders, true),
        _ => (args, false)
    };

    public static string[] Read(string value)
    {
        using var handle = new SafeFileHandle((nint)long.Parse(value, CultureInfo.InvariantCulture), true);
        using var stream = new FileStream(handle, FileAccess.Read);
        using var input = new BinaryReader(stream);
        int count = input.ReadInt32();
        if (count is < 1 or > 100000) throw new InvalidDataException("Invalid selection size");
        var paths = new string[count];
        var utf16 = new UnicodeEncoding(false, false, true);
        byte[] buffer = [];
        int remaining = 64 * 1024 * 1024 - sizeof(int);
        for (int i = 0; i < count; i++)
        {
            int length = input.ReadInt32();
            if (length is < 1 or > 32767) throw new InvalidDataException("Invalid path length");
            int bytes = length * sizeof(char);
            remaining -= sizeof(int) + bytes;
            if (remaining < 0) throw new InvalidDataException("Selection exceeds 64 MiB / 选区路径过长，请分批选择");
            if (buffer.Length < bytes) buffer = new byte[bytes];
            stream.ReadExactly(buffer.AsSpan(0, bytes));
            paths[i] = utf16.GetString(buffer, 0, bytes);
            if (paths[i].Contains('\0')) throw new InvalidDataException("Invalid selection path");
        }
        return paths;
    }
}
