using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace Files2Folder;

internal sealed record UndoBatch(Guid Id, DateTimeOffset SavedAt, MoveRecord[] Records);

internal sealed class History(string directory)
{
    private const int MaxBytes = 128 * 1024 * 1024;
    private static ReadOnlySpan<byte> Header => "Files2Folder undo v1\n"u8;
    private readonly string path = Path.Combine(directory, "last-move.dat");
    internal bool Exists => File.Exists(path);

    internal UndoBatch? Load()
    {
        if (!Exists) return null;
        CheckStorage();
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length <= Header.Length || input.Length > MaxBytes) throw new InvalidDataException("Invalid undo data / 撤销数据无效");
        CheckHeader(input);
        var bytes = new byte[input.Length - Header.Length];
        input.ReadExactly(bytes);
        var json = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
        var batch = JsonSerializer.Deserialize<UndoBatch>(json);
        if (batch?.Records is not { Length: > 0 } || batch.Id == Guid.Empty ||
            batch.Records.Any(r => r == null || r.Original == null || r.Current == null))
            throw new InvalidDataException("Invalid undo records / 撤销记录无效");
        return batch;
    }

    private static void CheckHeader(Stream input)
    {
        Span<byte> header = stackalloc byte[Header.Length];
        input.ReadExactly(header);
        if (!header.SequenceEqual(Header)) throw new InvalidDataException("Unknown history format / 无法识别撤销文件");
    }

    private void CheckStorage()
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
            Exists && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Unsafe undo storage / 撤销记录位置不安全");
    }

    internal void CheckCurrent(UndoBatch expected)
    {
        if (Load()?.Id != expected.Id)
            throw new InvalidOperationException("Undo history changed. Preview again. / 撤销记录已更新，请重新预览。");
    }

    internal void SaveResults(IReadOnlyList<Item> results, UndoBatch? undo, RegistryKey? user = null)
    {
        if (!results.Any(i => i.State == State.Moved)) return;
        MoveRecord[] records;
        if (undo == null)
            records = results.Where(i => i.Receipt != null).Select(i => i.Receipt!).ToArray();
        else
        {
            if (results.Count != undo.Records.Length) throw new InvalidDataException("Undo result mismatch");
            records = undo.Records.Where((_, i) => results[i].State != State.Moved).ToArray();
        }
        if (undo == null && records.Length == 0) return;
        Store(records, undo, user);
    }

    internal void Clear() => Store([], null, null);

    private void Store(MoveRecord[] records, UndoBatch? expected, RegistryKey? user)
    {
        using var mutex = new Mutex(false, @"Local\Files2FolderEnhanced.History");
        try
        {
            if (!mutex.WaitOne(5000)) throw new IOException("Undo history busy / 撤销记录正被占用");
        }
        catch (AbandonedMutexException) { }
        try
        {
            // Another window may have turned off history while this batch was running.
            using var prefs = user?.OpenSubKey(ClassicMenu.Preferences);
            if (prefs?.GetValue("KeepHistory") is 0)
                throw new InvalidOperationException("Undo history was disabled. / 其他窗口已关闭撤销记录。");
            if (expected != null) CheckCurrent(expected);
            if (records.Length == 0 && !Exists) return;
            Directory.CreateDirectory(directory);
            CheckStorage();
            bool replace = Exists;
            if (replace)
            {
                using var input = File.OpenRead(path);
                CheckHeader(input);
            }
            if (records.Length == 0)
            {
                File.Delete(path);
                return;
            }
            var batch = new UndoBatch(Guid.NewGuid(), expected?.SavedAt ?? DateTimeOffset.Now, records);
            var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(batch), null, DataProtectionScope.CurrentUser);
            if (bytes.Length > MaxBytes - Header.Length) throw new IOException("Undo history too large / 撤销记录过大");
            string temp = Path.Combine(directory, Path.GetRandomFileName());
            using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                output.Write(Header);
                output.Write(bytes);
                output.Flush(true);
                output.Close();
                if (replace) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch
            {
                output.Dispose();
                File.Delete(temp);
                throw;
            }
        }
        finally { mutex.ReleaseMutex(); }
    }
}
