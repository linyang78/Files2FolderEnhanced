using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace Files2Folder;

internal sealed record UndoBatch(Guid Id, DateTimeOffset SavedAt, MoveRecord[] Records)
{
    public bool Interrupted { get; init; }
}

internal sealed class History(string directory)
{
    private const int MaxBytes = 128 * 1024 * 1024;
    private static ReadOnlySpan<byte> Header => "Files2Folder undo v1\n"u8;
    private static ReadOnlySpan<byte> Journal => "Files2Folder undo v2\n"u8;
    private readonly string path = Path.Combine(directory, "last-move.dat");
    internal bool Exists => File.Exists(path);

    internal UndoBatch? Load()
    {
        UndoBatch? batch = null;
        WithLock(() => batch = Read());
        return batch;
    }

    private UndoBatch? Read()
    {
        if (!Exists) return null;
        CheckStorage();
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length <= Header.Length || input.Length > MaxBytes) throw new InvalidDataException("Invalid undo data / 撤销数据无效");
        if (CheckHeader(input)) return ReadJournal(input);
        var bytes = new byte[input.Length - Header.Length];
        input.ReadExactly(bytes);
        return Decode(bytes, null);
    }

    private static UndoBatch Decode(byte[] bytes, byte[]? context)
    {
        var json = ProtectedData.Unprotect(bytes, context, DataProtectionScope.CurrentUser);
        var batch = JsonSerializer.Deserialize<UndoBatch>(json);
        if (batch?.Records is not { Length: > 0 } || batch.Id == Guid.Empty ||
            batch.Records.Any(r => r == null || r.Original == null || r.Current == null))
            throw new InvalidDataException("Invalid undo records / 撤销记录无效");
        return batch;
    }

    private static bool CheckHeader(Stream input)
    {
        Span<byte> header = stackalloc byte[Header.Length];
        input.ReadExactly(header);
        if (header.SequenceEqual(Journal)) return true;
        if (!header.SequenceEqual(Header)) throw new InvalidDataException("Unknown history format / 无法识别撤销文件");
        return false;
    }

    private static byte[] PageContext(Guid id, long position)
    {
        byte[] context = new byte[24];
        id.TryWriteBytes(context);
        BitConverter.TryWriteBytes(context.AsSpan(16), position);
        return context;
    }

    private static UndoBatch ReadJournal(Stream input)
    {
        using var reader = new BinaryReader(input);
        var id = new Guid(reader.ReadBytes(16));
        var records = new List<MoveRecord>();
        DateTimeOffset saved = default;
        while (input.Length - input.Position >= sizeof(int))
        {
            var position = input.Position;
            int size = reader.ReadInt32();
            if (size <= 0 || size > MaxBytes) throw new InvalidDataException("Invalid checkpoint length");
            // A process stop can leave an incomplete final page. Only authenticated, complete pages are usable.
            if (size > input.Length - input.Position) break;
            var page = Decode(reader.ReadBytes(size), PageContext(id, position));
            if (page.Id != id) throw new InvalidDataException("Mismatched undo checkpoint");
            saved = page.SavedAt;
            records.AddRange(page.Records);
        }
        if (records.Count == 0) throw new InvalidDataException("Incomplete undo record / 撤销记录不完整");
        return new UndoBatch(id, saved, records.ToArray()) { Interrupted = true };
    }

    internal sealed class Checkpoints(History history, RegistryKey user, bool paced)
    {
        private readonly List<MoveRecord> pending = [];
        private long lastWrite;
        internal Guid Id { get; } = Guid.NewGuid();
        internal long Offset { get; set; }

        internal void Add(MoveRecord record)
        {
            pending.Add(record);
            if (!paced && Offset > 0 && pending.Count < 32 && Environment.TickCount64 - lastWrite < 1000) return;
            history.Store(pending.ToArray(), null, user, this);
            pending.Clear();
            lastWrite = Environment.TickCount64;
        }

        internal void Append(Stream output, MoveRecord[] records)
        {
            if (Offset == 0)
            {
                output.Write(Journal);
                output.Write(Id.ToByteArray());
            }
            else
            {
                using var reader = new BinaryReader(output, System.Text.Encoding.UTF8, leaveOpen: true);
                if (output.Length != Offset || !CheckHeader(output) || new Guid(reader.ReadBytes(16)) != Id)
                    throw new InvalidOperationException("Another batch owns the undo checkpoints.");
                output.Position = Offset;
            }
            var batch = new UndoBatch(Id, DateTimeOffset.Now, records);
            var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(batch),
                PageContext(Id, output.Position), DataProtectionScope.CurrentUser);
            if (output.Position + sizeof(int) + bytes.Length > MaxBytes) throw new IOException("Undo history too large");
            output.Write(BitConverter.GetBytes(bytes.Length));
            output.Write(bytes);
            Offset = output.Position;
        }
    }

    private void CheckStorage()
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
            Exists && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Unsafe undo storage / 撤销记录位置不安全");
    }

    internal void CheckCurrent(UndoBatch expected)
    {
        var current = Load();
        if (current?.Id != expected.Id || current.Records.Length != expected.Records.Length)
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

    private static void WithLock(Action action)
    {
        using var mutex = new Mutex(false, @"Local\Files2FolderEnhanced.History");
        try
        {
            if (!mutex.WaitOne(5000)) throw new IOException("Undo history busy / 撤销记录正被占用");
        }
        catch (AbandonedMutexException) { }
        try { action(); }
        finally { mutex.ReleaseMutex(); }
    }

    private void Store(MoveRecord[] records, UndoBatch? expected, RegistryKey? user, Checkpoints? checkpoint = null) =>
        WithLock(() =>
        {
            // Another window may have turned off history while this batch was running.
            using var prefs = user?.OpenSubKey(ClassicMenu.Preferences);
            if (prefs?.GetValue("KeepHistory") is 0)
                throw new InvalidOperationException("Undo history was disabled. / 其他窗口已关闭撤销记录。");
            if (expected != null) CheckCurrent(expected);
            if (records.Length == 0 && !Exists) return;
            Directory.CreateDirectory(directory);
            CheckStorage();
            if (checkpoint is { Offset: > 0 })
            {
                using var log = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                checkpoint.Append(log, records);
                log.Flush(true);
                return;
            }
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
            string temp = Path.Combine(directory, Path.GetRandomFileName());
            using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                if (checkpoint != null) checkpoint.Append(output, records);
                else
                {
                    // Keep the completed snapshot readable by the previous portable release.
                    var batch = new UndoBatch(Guid.NewGuid(), expected?.SavedAt ?? DateTimeOffset.Now, records)
                        { Interrupted = expected?.Interrupted ?? false };
                    var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(batch), null, DataProtectionScope.CurrentUser);
                    if (bytes.Length > MaxBytes - Header.Length) throw new IOException("Undo history too large / 撤销记录过大");
                    output.Write(Header);
                    output.Write(bytes);
                }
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
        });
}
