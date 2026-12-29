using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace Files2Folder;

internal enum MoveKind { Move, Separate, Merge, Extract }

internal sealed record HistoryEntry(Guid Id, DateTimeOffset SavedAt, MoveKind Kind, int Pending,
    int Restored, bool Interrupted, bool Legacy, string Example);

internal sealed record UndoBatch(Guid Id, DateTimeOffset SavedAt, MoveRecord[] Records)
{
    public bool Interrupted { get; init; }
    public MoveKind Kind { get; init; }
    public MoveRecord[] Restored { get; init; } = [];
    internal bool Legacy { get; init; }
    internal HistoryEntry Entry => new(Id, SavedAt, Kind, Records.Length, Restored.Length, Interrupted,
        Legacy, Path.GetFileName((Records.Length > 0 ? Records[0] : Restored[0]).Original));

    internal IEnumerable<(MoveRecord File, bool Done)> Rows(string text)
    {
        bool all = text.Length == 0 || SavedAt.ToLocalTime().ToString("yyyy-MM-dd").Contains(text);
        foreach (var group in new[] { Records, Restored })
            foreach (var record in group)
                if (all || record.Original.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                    record.Current.Contains(text, StringComparison.OrdinalIgnoreCase))
                    yield return (record, group == Restored);
    }

    internal MoveRecord[] Selected(string[] paths)
    {
        if (paths.Length == Records.Length && paths.SequenceEqual(Records.Select(r => r.Current))) return Records;
        var wanted = paths.ToHashSet(StringComparer.Ordinal);
        var selected = Records.Where(r => wanted.Contains(r.Current)).ToArray();
        if (selected.Length != paths.Length) throw new InvalidDataException("Invalid restore selection / 恢复选区无效");
        return selected;
    }
}

internal sealed class History(string directory)
{
    internal const int Capacity = 20;
    private const int MaxBytes = 128 * 1024 * 1024;
    private static ReadOnlySpan<byte> Header => "Files2Folder undo v1\n"u8;
    private static ReadOnlySpan<byte> Journal => "Files2Folder undo v2\n"u8;
    private readonly string legacy = Path.Combine(directory, "last-move.dat");
    private string FileFor(Guid id, bool done = false) => Path.Combine(directory, $"move-{id:N}." + (done ? "done" : "dat"));
    private string FileFor(HistoryEntry entry) => entry.Legacy ? legacy : FileFor(entry.Id, entry.Pending == 0);

    private IEnumerable<string> Files(bool includeDone)
    {
        if (!Directory.Exists(directory)) yield break;
        CheckStorage(directory);
        if (File.Exists(legacy)) yield return legacy;
        foreach (var path in Directory.EnumerateFiles(directory, "move-*"))
        {
            string ext = Path.GetExtension(path);
            string stem = Path.GetFileNameWithoutExtension(path);
            if ((ext == ".dat" || includeDone && ext == ".done") &&
                stem.Length == 37 && Guid.TryParseExact(stem.AsSpan(5), "N", out var id) && path == FileFor(id, ext == ".done"))
                yield return path;
        }
    }

    internal bool Exists
    {
        get
        {
            try { return Files(false).Any(); }
            catch (Exception ex) when (Unreadable(ex)) { return false; }
        }
    }

    internal UndoBatch? Load()
    {
        UndoBatch? latest = null;
        LocalData.WithLock("History", () => latest = Files(false).Select(Read).MaxBy(b => b.SavedAt));
        return latest;
    }

    internal (HistoryEntry[] Entries, int Unreadable) Search(string query)
    {
        var entries = new List<HistoryEntry>();
        int errors = 0;
        query = query.Trim();
        LocalData.WithLock("History", () =>
        {
            foreach (var file in Files(true))
            {
                try
                {
                    var batch = Read(file);
                    if (batch.Rows(query).Any())
                        entries.Add(batch.Entry);
                }
                catch (Exception ex) when (Unreadable(ex)) { errors++; }
            }
        });
        return (entries.OrderByDescending(e => e.SavedAt).ToArray(), errors);
    }

    private static bool Unreadable(Exception ex) => ex is IOException or UnauthorizedAccessException or
        System.Security.SecurityException or InvalidDataException or CryptographicException or JsonException or ArgumentException;

    private static InvalidOperationException Stale() =>
        new("History changed. Preview again. / 操作历史已更新，请重新预览。");

    private UndoBatch Current(HistoryEntry entry)
    {
        var path = FileFor(entry);
        if (!File.Exists(path)) throw Stale();
        var current = Read(path);
        return current.Entry == entry ? current : throw Stale();
    }

    internal UndoBatch Open(HistoryEntry entry)
    {
        UndoBatch? batch = null;
        LocalData.WithLock("History", () => batch = Current(entry));
        return batch!;
    }

    internal void CheckCurrent(UndoBatch expected)
    {
        if (expected.Records.Length == 0 || !Open(expected.Entry).Records.SequenceEqual(expected.Records)) throw Stale();
    }

    private static void CheckStorage(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Unsafe undo storage / 撤销记录位置不安全");
    }

    private UndoBatch Read(string path)
    {
        CheckStorage(directory);
        CheckStorage(path);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length <= Header.Length || input.Length > MaxBytes) throw new InvalidDataException("Invalid undo data / 撤销数据无效");
        UndoBatch batch;
        if (CheckHeader(input)) batch = ReadJournal(input);
        else
        {
            var bytes = new byte[input.Length - Header.Length];
            input.ReadExactly(bytes);
            batch = Decode(bytes, null);
        }
        if (path == legacy) return batch with { Legacy = true };
        bool done = Path.GetExtension(path) == ".done";
        if (path != FileFor(batch.Id, done)) throw new InvalidDataException("Wrong batch ID / 批次标识不匹配");
        return done ? batch with { Restored = [..batch.Restored, ..batch.Records], Records = [] } : batch;
    }

    private static UndoBatch Decode(byte[] bytes, byte[]? context)
    {
        var json = ProtectedData.Unprotect(bytes, context, DataProtectionScope.CurrentUser);
        var batch = JsonSerializer.Deserialize<UndoBatch>(json);
        if (batch?.Records is not { Length: > 0 } || batch.Id == Guid.Empty ||
            batch.Restored == null || batch.Records.Concat(batch.Restored).Any(r => r == null || r.Original == null || r.Current == null))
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
        MoveKind kind = MoveKind.Move;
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
            kind = page.Kind;
            records.AddRange(page.Records);
        }
        if (records.Count == 0) throw new InvalidDataException("Incomplete undo record / 撤销记录不完整");
        return new UndoBatch(id, saved, records.ToArray()) { Interrupted = true, Kind = kind };
    }

    internal sealed class Checkpoints(History history, RegistryKey user, bool paced, MoveKind kind = MoveKind.Move)
    {
        private readonly List<MoveRecord> pending = [];
        private long lastWrite;
        internal Guid Id { get; } = Guid.NewGuid();
        internal DateTimeOffset Started { get; } = DateTimeOffset.Now;
        internal MoveKind Kind { get; } = kind;
        internal long Offset { get; private set; }

        internal void Add(MoveRecord record)
        {
            pending.Add(record);
            if (!paced && Offset > 0 && pending.Count < 32 && Environment.TickCount64 - lastWrite < 1000) return;
            LocalData.WithLock("History", () =>
            {
                CheckPreference(user);
                string file = history.FileFor(Id);
                if (Offset == 0) history.Write(file, false, Append);
                else
                {
                    CheckStorage(history.Root);
                    CheckStorage(file);
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                    CheckOwner(stream);
                    stream.Position = Offset;
                    Append(stream);
                    stream.Flush(true);
                }
            });
            pending.Clear();
            lastWrite = Environment.TickCount64;
        }

        internal void CheckOwner(Stream input)
        {
            using var reader = new BinaryReader(input, System.Text.Encoding.UTF8, true);
            if (input.Length != Offset || !CheckHeader(input) || new Guid(reader.ReadBytes(16)) != Id)
                throw Stale();
        }

        private void Append(Stream output)
        {
            if (Offset == 0)
            {
                output.Write(Journal);
                output.Write(Id.ToByteArray());
            }
            var batch = new UndoBatch(Id, Started, pending.ToArray()) { Kind = Kind };
            var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(batch),
                PageContext(Id, output.Position), DataProtectionScope.CurrentUser);
            if (output.Position + sizeof(int) + bytes.Length > MaxBytes) throw new IOException("Undo history too large");
            output.Write(BitConverter.GetBytes(bytes.Length));
            output.Write(bytes);
            Offset = output.Position;
        }
    }

    private string Root => directory;

    private static void CheckPreference(RegistryKey? user)
    {
        using var prefs = user?.OpenSubKey(ClassicMenu.Preferences);
        if (prefs?.GetValue("KeepHistory") is 0)
            throw new InvalidOperationException("History was disabled in another window. / 其他窗口已关闭操作历史。");
    }

    internal void SaveResults(IReadOnlyList<Item> results, UndoBatch? undo, RegistryKey? user = null,
        Checkpoints? checkpoints = null, MoveKind kind = MoveKind.Move)
    {
        if (!results.Any(i => i.State == State.Moved)) return;
        if (undo == null)
        {
            var records = results.Where(i => i.State == State.Moved && i.Receipt != null).Select(i => i.Receipt!).ToArray();
            if (records.Length == 0) return;
            var batch = new UndoBatch(checkpoints?.Id ?? Guid.NewGuid(), checkpoints?.Started ?? DateTimeOffset.Now, records)
                { Kind = checkpoints?.Kind ?? kind };
            LocalData.WithLock("History", () =>
            {
                CheckPreference(user);
                bool replace = checkpoints is { Offset: > 0 };
                string path = FileFor(batch.Id);
                if (replace)
                {
                    CheckStorage(directory);
                    CheckStorage(path);
                    using var input = File.OpenRead(path);
                    checkpoints!.CheckOwner(input);
                }
                Write(path, replace, output => Snapshot(output, batch));
                Prune();
            });
            return;
        }

        var moved = results.Where(i => i.State == State.Moved).ToDictionary(i => i.Source, i => i.Destination, StringComparer.Ordinal);
        var pending = new List<MoveRecord>();
        var restored = new List<MoveRecord>(undo.Restored);
        foreach (var record in undo.Records)
        {
            if (!moved.Remove(record.Current, out var destination)) pending.Add(record);
            else
            {
                if (destination != record.Original)
                    throw new InvalidDataException("Undo path mismatch");
                restored.Add(record);
            }
        }
        if (moved.Count > 0) throw new InvalidDataException("Unknown undo source / 恢复结果不属于当前批次");
        LocalData.WithLock("History", () =>
        {
            CheckPreference(user);
            CheckCurrent(undo);
            string path = FileFor(undo.Entry);
            // Renaming the encrypted record marks every remaining item restored in one atomic operation.
            if (pending.Count == 0) File.Move(path, FileFor(undo.Id, done: true));
            else Write(path, true, output => Snapshot(output, undo with
                { Records = pending.ToArray(), Restored = restored.ToArray() }));
        });
    }

    private static void Snapshot(Stream output, UndoBatch batch)
    {
        var bytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(batch), null, DataProtectionScope.CurrentUser);
        if (bytes.Length > MaxBytes - Header.Length) throw new IOException("Undo history too large / 撤销记录过大");
        output.Write(Header);
        output.Write(bytes);
    }

    private void Write(string path, bool replace, Action<Stream> write)
    {
        Directory.CreateDirectory(directory);
        CheckStorage(directory);
        string temp = Path.Combine(directory, Path.GetRandomFileName());
        using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            write(output);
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

    private void Prune()
    {
        if (!Files(true).Skip(Capacity).Any()) return;
        // An unfinished journal may belong to a live window on a different drive.
        foreach (var entry in Search("").Entries.Where(e => !e.Interrupted || e.Pending == 0).Skip(Capacity))
            Remove(entry);
    }

    internal void Remove(HistoryEntry entry) => LocalData.WithLock("History", () =>
    {
        Current(entry);
        File.Delete(FileFor(entry));
    });

    internal void Clear() => LocalData.WithLock("History", () =>
    {
        string[] files = Files(true).ToArray();
        foreach (var path in files)
        {
            CheckStorage(path);
            using var input = File.OpenRead(path);
            CheckHeader(input);
        }
        foreach (var path in files) File.Delete(path);
    });
}
