using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Files2Folder;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public FileAttributes Attributes;
        public uint CreatedLow, CreatedHigh, AccessLow, AccessHigh, WrittenLow, WrittenHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Info info);

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out BasicInfo info, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateDirectoryW(string path, IntPtr attributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributesW(string path);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] info, uint size);

    internal static string Long(string path) => @"\\?\" + path;

    internal static bool Exists(string path)
    {
        if (GetFileAttributesW(Long(path)) != uint.MaxValue) return true;
        int error = Marshal.GetLastWin32Error();
        if (error is 2 or 3) return false;
        throw new Win32Exception(error);
    }

    internal static SafeFileHandle Open(string path, bool directory, bool move = false)
    {
        // FILE_TRAVERSE participates in share checks. READ_ATTRIBUTES alone permits directory renames.
        uint access = directory ? 0xA0u : move ? 0x10080u : 0x80u;
        // Windows opens the destination directory for FILE_ADD_FILE during rename. Never share DELETE on it.
        var share = (directory, move) switch
        {
            (true, true) => FileShare.ReadWrite,
            (false, false) => FileShare.ReadWrite | FileShare.Delete,
            _ => FileShare.Read
        };
        var handle = CreateFileW(Long(path), access, share, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        return handle;
    }

    internal static Identity Inspect(SafeFileHandle handle, bool directory)
    {
        if (!GetFileInformationByHandle(handle, out var info)) throw new Win32Exception();
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new Skip("Reparse point / 重解析点");
        if (info.Attributes.HasFlag(FileAttributes.Directory) != directory)
            throw new Skip(directory ? "Not a directory / 目录位置被文件占用" : "Not a file / 不是普通文件");
        static ulong Pair(uint high, uint low) => ((ulong)high << 32) | low;
        return new(info.Volume, Pair(info.IndexHigh, info.IndexLow), Pair(info.CreatedHigh, info.CreatedLow),
            Pair(info.WrittenHigh, info.WrittenLow), Pair(info.SizeHigh, info.SizeLow));
    }

    internal static bool Create(string path)
    {
        if (CreateDirectoryW(Long(path), IntPtr.Zero)) return true;
        int error = Marshal.GetLastWin32Error();
        if (error is 80 or 183) return false;
        throw new Win32Exception(error);
    }

    // Losing optional undo metadata after a successful rename must not turn a move into a failure.
    internal static long ChangeTime(SafeFileHandle file) =>
        GetFileInformationByHandleEx(file, 0, out var info, (uint)Marshal.SizeOf<BasicInfo>()) ? info.ChangeTime : 0;

    internal static void Rename(SafeFileHandle source, string destination)
    {
        // x64 FILE_RENAME_INFO: ReplaceIfExists = FALSE, RootDirectory = NULL.
        string name = Long(destination);
        int bytes = name.Length * sizeof(char);
        byte[] data = new byte[20 + bytes + 2];
        BitConverter.TryWriteBytes(data.AsSpan(16), bytes);
        Encoding.Unicode.GetBytes(name, data.AsSpan(20));
        if (!SetFileInformationByHandle(source, 3, data, (uint)data.Length))
            throw new Win32Exception();
    }
}

internal sealed class DirectoryLocks : IDisposable
{
    private readonly List<SafeFileHandle> handles = [];
    private string? pinned, writeParent;
    private FolderId identity;

    internal FolderId Hold(string path, string? targetParent = null)
    {
        // Upward moves need FILE_ADD_FILE on the pinned parent, just like downward moves.
        if (pinned == path && writeParent == targetParent) return identity;
        Release();
        for (int end = 3; ; )
        {
            string part = path[..end];
            var handle = Native.Open(part, true, move: part == targetParent);
            handles.Add(handle);
            identity = Native.Inspect(handle, true).Folder;
            if (end == path.Length) break;
            end = path.IndexOf('\\', end == 3 ? end : end + 1);
            if (end < 0) end = path.Length;
        }
        pinned = path;
        writeParent = targetParent;
        return identity;
    }

    internal void Release()
    {
        pinned = null;
        foreach (var handle in handles) handle.Dispose();
        handles.Clear();
    }

    public void Dispose() => Release();
}
