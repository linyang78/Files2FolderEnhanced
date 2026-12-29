using System.Buffers;
using System.ComponentModel;

namespace Files2Folder;

public record Identity(uint Volume, ulong Index, ulong Created, ulong Written, ulong Size)
{
    internal FolderId Folder => new(Volume, Index, Created);
}
public readonly record struct FolderId(uint Volume, ulong Index, ulong Created);
public sealed record MoveRecord(string Original, string Current, Identity File, long Changed,
    FolderId OriginalFolder, FolderId CurrentFolder)
{
    public bool PathBasedId { get; init; }
    public bool CanVerify() => !PathBasedId && File is { Index: > 0, Created: > 0, Volume: > 0 } && Changed > 0 &&
        CurrentFolder is { Index: > 0, Created: > 0 } && OriginalFolder is { Index: > 0, Created: > 0 } &&
        File.Volume == OriginalFolder.Volume && File.Volume == CurrentFolder.Volume;
}
public enum State { Ready, Moved, Skipped, Failed, Cancelled }
public enum LocationCheck { NotChecked, Matches, Review }
public sealed record Item
{
    internal Item(string source) => Source = source;
    public string Source { get; }
    public string Destination { get; internal init; } = "";
    public State State { get; internal init; }
    public string Reason { get; internal init; } = "";
    public Identity? FileId { get; internal init; }
    public bool Excluded { get; internal init; }
    public bool FilteredOut { get; internal init; }
    public bool PathBasedId { get; internal init; }
    public LocationCheck Location { get; internal init; }
    public MoveRecord? Receipt { get; internal init; }
    internal MoveRecord? UndoOf { get; init; }
    internal FolderId? SourceFolder { get; init; }
    internal FolderId? DestinationFolder { get; init; }
    internal bool RequiresNewFolder { get; init; }
    internal int ErrorCode { get; init; }
    internal long ObservedChange { get; init; }
}

internal sealed class Skip(string reason) : Exception(reason);

public static partial class Moves
{
    private static readonly SearchValues<char> InvalidNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());

    private static void CheckName(ReadOnlySpan<char> name)
    {
        int dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd();
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        bool reserved = stem.Length switch
        {
            3 => stem.Equals("CON", comparison) || stem.Equals("PRN", comparison) ||
                stem.Equals("AUX", comparison) || stem.Equals("NUL", comparison),
            4 => (stem[..3].Equals("COM", comparison) || stem[..3].Equals("LPT", comparison)) &&
                "0123456789¹²³".Contains(stem[3]),
            6 => stem.Equals("CONIN$", comparison),
            7 => stem.Equals("CONOUT$", comparison),
            _ => false
        };
        if (name.Length is 0 or > 255 || name[^1] is '.' or ' ' || name.ContainsAny(InvalidNameChars) || reserved)
            throw new Skip("Invalid or reserved name / 名称为空、非法或保留");
    }

    private static void CheckPath(string path)
    {
        if (path.Length is < 4 or > 32760 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path != Path.GetFullPath(path) || !ValidUnicode(path))
            throw new Skip("Unsupported path / 路径格式不受支持");
        var rest = path.AsSpan(3);
        int separator;
        while ((separator = rest.IndexOf('\\')) >= 0)
        {
            CheckName(rest[..separator]);
            rest = rest[(separator + 1)..];
        }
        CheckName(rest);
    }

    internal static bool ValidUnicode(string path)
    {
        for (int i = 0; i < path.Length; i++)
        {
            if (!char.IsSurrogate(path[i])) continue;
            if (!char.IsSurrogatePair(path, i)) return false;
            i++;
        }
        return true;
    }

    public static IReadOnlyList<Item> Preview(IEnumerable<string> paths, CancellationToken stop = default,
        Action<int>? progress = null, int delayMs = 0, BatchControl? control = null) =>
        BuildPlan(paths, null, stop, progress, delayMs, control);

    private const string Occupied = "Choose an unused folder name / 名称已被占用，请换一个新文件夹名";

    public static IReadOnlyList<Item> PreviewMerge(IReadOnlyList<string> paths, string folderName,
        CancellationToken stop = default, Action<int>? progress = null, int delayMs = 0, BatchControl? control = null)
    {
        if (paths.Count == 0) return [];
        try
        {
            stop.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(folderName)) throw new Skip("Enter a new folder name / 请输入新文件夹名");
            CheckName(folderName);
            string? parent = null;
            foreach (var path in paths)
            {
                stop.ThrowIfCancellationRequested();
                CheckPath(path);
                var current = Path.GetDirectoryName(path)!;
                parent ??= current;
                if (current != parent) throw new Skip("Select files from one folder / 合并时请选择同一目录下的文件");
            }
            string target = Path.Combine(parent!, folderName);
            CheckPath(target);
            if (control?.Wait(0, stop) == false) stop.ThrowIfCancellationRequested();
            using var locks = new DirectoryLocks();
            locks.Hold(parent!);
            if (Native.Exists(target)) throw new Skip(Occupied);
        }
        catch (Exception ex) when (Expected(ex))
        {
            return paths.Select(path => Error(new Item(path), ex)).ToArray();
        }
        return BuildPlan(paths, folderName, stop, progress, delayMs, control);
    }

    private static IReadOnlyList<Item> BuildPlan(IEnumerable<string> paths, string? mergeFolder,
        CancellationToken stop, Action<int>? progress, int delayMs, BatchControl? control, Func<string, string>? folderFor = null)
    {
        using var batch = new Batch(delayMs, stop, control);
        paths.TryGetNonEnumeratedCount(out int count);
        var seen = new HashSet<string>(count, StringComparer.Ordinal);
        var plan = new List<Item>(count);
        foreach (var path in paths)
        {
            stop.ThrowIfCancellationRequested();
            Item? item = null;
            try
            {
                CheckPath(path);
                if (!seen.Add(path)) throw new Skip("Duplicate / 重复选择");
                if (batch.FilterByName(path) is { } filtered) plan.Add(filtered);
                else
                {
                    var name = Path.GetFileName(path.AsSpan());
                    var chosen = mergeFolder ?? folderFor?.Invoke(path);
                    var folder = chosen == null ? Path.GetFileNameWithoutExtension(name) : chosen.AsSpan();
                    CheckName(folder);
                    item = new Item(path)
                    {
                        Destination = Path.Join(Path.GetDirectoryName(path.AsSpan()), folder, name),
                        RequiresNewFolder = mergeFolder != null
                    };
                    plan.Add(batch.Process(item, false));
                }
            }
            catch (Exception ex) when (Expected(ex)) { plan.Add(Error(item ?? new Item(path), ex)); }
            progress?.Invoke(plan.Count);
        }
        return plan;
    }

    private static bool Expected(Exception ex) =>
        ex is Skip or Win32Exception or IOException or UnauthorizedAccessException or ArgumentException;

    private static Item Error(Item item, Exception ex)
    {
        var skipped = ex is Skip or Win32Exception { NativeErrorCode: 2 or 3 or 80 or 183 };
        int code = ex is Win32Exception win ? win.NativeErrorCode : ex is IOException ? ex.HResult & 0xffff : 0;
        return item with { State = skipped ? State.Skipped : State.Failed, Reason = ex.Message, ErrorCode = code };
    }

    private sealed class Batch : IDisposable
    {
        private readonly DirectoryLocks parents = new();
        private byte[] renameBuffer = [];
        private readonly int interval;
        private readonly CancellationToken stop;
        private readonly BatchControl control;
        private readonly Func<string, string?>? rejectName;
        private (string Path, FolderId Id)? mergeDirectory;
        private string? mergeBlocked;
        private readonly Dictionary<char, bool> pathBasedIds = [];

        private bool PathBasedId(string path)
        {
            char letter = char.ToUpperInvariant(path[0]);
            if (pathBasedIds.TryGetValue(letter, out bool known)) return known;
            // CloudFS changes the file index after the rename handle closes, even for unchanged content.
            var drive = new DriveInfo(path[..3]);
            bool unstable;
            try { unstable = drive.DriveFormat.Equals("CloudFS", StringComparison.OrdinalIgnoreCase); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                unstable = drive.DriveType != DriveType.Fixed;
            }
            return pathBasedIds[letter] = unstable;
        }

        internal Batch(int delayMs, CancellationToken stop, BatchControl? control)
        {
            interval = delayMs is >= 0 and <= 60000 ? delayMs : throw new ArgumentOutOfRangeException(nameof(delayMs));
            this.stop = stop;
            this.control = control ?? new BatchControl();
            this.control.Validate();
            if (this.control.Filter != FileFilter.All) rejectName = this.control.Filter.Compile();
        }

        internal Item? FilterByName(string path) => rejectName?.Invoke(Path.GetFileName(path)) is string reason
            ? new Item(path) { FilteredOut = true, State = State.Skipped, Reason = reason } : null;

        internal Item Process(Item item, bool execute)
        {
            if (item.RequiresNewFolder && mergeBlocked != null && !stop.IsCancellationRequested)
                throw new Skip(mergeBlocked);
            if (!control.Wait(control.Delay(interval), stop, parents))
            {
                if (!execute) stop.ThrowIfCancellationRequested();
                return item with { State = State.Cancelled, Reason = "Cancelled / 已取消" };
            }
            var start = control.Begin(item.Source);
            Item result;
            try { result = ProcessFile(item, execute); }
            catch (Exception ex) when (Expected(ex)) { result = Error(item, ex); }
            control.Complete(start, result);
            if (interval > 0 || control.Reason != PauseReason.None) parents.Release();
            return result;
        }

        private Item ProcessFile(Item item, bool execute)
        {
            CheckPath(item.Destination);
            var source = Path.GetDirectoryName(item.Source.AsSpan());
            string target = Path.GetDirectoryName(item.Destination)!;
            bool upward = Path.GetDirectoryName(source).SequenceEqual(target);
            var parent = parents.Hold(source, upward && execute ? target : null);
            bool pathBased = item.PathBasedId || PathBasedId(item.Source);
            if (item.UndoOf != null && pathBased) throw new Skip(UnstableId);
            if (item.SourceFolder is { } expected && expected != parent)
                throw new Skip("Source folder changed / 源文件夹已改变");
            using var file = Native.Open(item.Source, false, execute);
            var id = Native.Inspect(file, false);
            if (!execute && item.UndoOf == null && rejectName != null && control.Filter.Rejection(id) is string reason)
                return item with { FilteredOut = true, State = State.Skipped, Reason = reason };
            long change = Native.ChangeTime(file);
            long expectedChange = item.UndoOf?.Changed ?? item.ObservedChange;
            if ((execute || item.UndoOf != null) && item.FileId != id ||
                expectedChange > 0 && change != expectedChange)
                throw new Skip("Source changed / 源文件已改变");

            bool existingOnly = upward || item.UndoOf != null || item.DestinationFolder != null;
            if (execute && !existingOnly && (!item.RequiresNewFolder || mergeDirectory == null))
            {
                bool created = Native.Create(target);
                if (item.RequiresNewFolder && !created) throw new Skip(mergeBlocked = Occupied);
            }
            if (!execute && !existingOnly && (item.RequiresNewFolder || !Native.Exists(target)))
                return item with { FileId = id, ObservedChange = change, SourceFolder = parent, PathBasedId = pathBased };

            using var directory = Native.Open(target, directory: true, move: execute);
            var folder = Native.Inspect(directory, true).Folder;
            if (item.DestinationFolder is { } destination && destination != folder)
                throw new Skip("Destination folder changed / 目标文件夹已改变");
            if (item.RequiresNewFolder)
            {
                if (folder.Index == 0 || mergeDirectory != null && mergeDirectory != (target, folder))
                    throw new Skip(mergeBlocked = "Cannot verify the new folder / 无法确认目标仍为本次新建的文件夹");
                mergeDirectory = (target, folder);
            }
            if (Native.Exists(item.Destination)) throw new Skip("Destination exists / 目标文件已存在");
            if (!execute)
                return item with { FileId = id, ObservedChange = change, SourceFolder = parent,
                    DestinationFolder = folder, PathBasedId = pathBased };
            Native.Rename(file, item.Destination, ref renameBuffer);
            var receipt = control.RecordUndo && item.UndoOf == null
                ? new MoveRecord(item.Source, item.Destination, id, pathBased ? 0 : Native.ChangeTime(file), parent, folder)
                    { PathBasedId = pathBased } : null;
            return item with { State = State.Moved, Receipt = receipt, PathBasedId = pathBased, DestinationFolder = folder };
        }

        public void Dispose() => parents.Dispose();
    }

    public static IReadOnlyList<Item> Execute(IReadOnlyList<Item> plan, CancellationToken stop = default,
        Action<int>? progress = null, int delayMs = 0, BatchControl? control = null, IReadOnlySet<string>? excluded = null)
    {
        using var batch = new Batch(delayMs, stop, control);
        var results = new Item[plan.Count];
        control?.Track(results);
        for (int i = 0; i < plan.Count; i++)
        {
            var item = plan[i];
            if (item.State == State.Ready)
            {
                if (excluded?.Contains(item.Source) == true)
                    item = item with { State = State.Skipped, Excluded = true, Reason = "Not selected / 未勾选" };
                else
                {
                    try { item = batch.Process(item, true); }
                    catch (Exception ex) when (Expected(ex)) { item = Error(item, ex); }
                }
            }
            Volatile.Write(ref results[i], item);
            progress?.Invoke(i + 1);
        }
        return results;
    }
}

