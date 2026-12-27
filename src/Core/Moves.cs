using System.ComponentModel;

namespace Files2Folder;

public record Identity(uint Volume, ulong Index, ulong Created, ulong Written, ulong Size);
public enum State { Ready, Moved, Skipped, Failed, Cancelled }
public sealed record Item
{
    internal Item(string source) => Source = source;
    public string Source { get; }
    public string Destination { get; internal init; } = "";
    public State State { get; internal init; }
    public string Reason { get; internal init; } = "";
    public Identity? FileId { get; internal init; }
    internal bool RequiresNewFolder { get; init; }
}

internal sealed class Skip(string reason) : Exception(reason);

public static class Moves
{
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    internal static void CheckName(string name)
    {
        int dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd().ToUpperInvariant();
        if (name.Length is 0 or > 255 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.IndexOfAny(InvalidNameChars) >= 0 ||
            stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3])))
            throw new Skip("Invalid or reserved name / 名称为空、非法或保留");
    }

    internal static void CheckPath(string path)
    {
        if (path.Length is < 4 or > 32760 || !char.IsAsciiLetter(path[0]) || path[1..3] != @":\" ||
            path != Path.GetFullPath(path) || path.Any(char.IsSurrogate) && !ValidUnicode(path))
            throw new Skip("Unsupported path / 路径格式不受支持");
        foreach (var name in path[3..].Split('\\')) CheckName(name);
    }

    private static bool ValidUnicode(string path) =>
        string.Concat(path.EnumerateRunes().Select(r => r.ToString())) == path;

    public static IReadOnlyList<Item> Preview(IEnumerable<string> paths, CancellationToken stop = default,
        Action<int>? progress = null, int delayMs = 0) => BuildPlan(paths, null, stop, progress, delayMs);

    private const string Occupied = "Choose an unused folder name / 名称已被占用，请换一个新文件夹名";

    public static IReadOnlyList<Item> PreviewMerge(IReadOnlyList<string> paths, string folderName,
        CancellationToken stop = default, Action<int>? progress = null, int delayMs = 0)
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
            using var locks = new DirectoryLocks();
            locks.Hold(parent!);
            if (Native.Exists(target)) throw new Skip(Occupied);
        }
        catch (Exception ex) when (Expected(ex))
        {
            return paths.Select(path => Error(new Item(path), ex)).ToArray();
        }
        return BuildPlan(paths, folderName, stop, progress, delayMs);
    }

    private static IReadOnlyList<Item> BuildPlan(IEnumerable<string> paths, string? mergeFolder,
        CancellationToken stop, Action<int>? progress, int delayMs)
    {
        using var batch = new Batch(delayMs, stop);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var plan = new List<Item>();
        foreach (var path in paths)
        {
            stop.ThrowIfCancellationRequested();
            var item = new Item(path);
            try
            {
                CheckPath(path);
                if (!seen.Add(path)) throw new Skip("Duplicate / 重复选择");
                var name = Path.GetFileName(path);
                var folder = mergeFolder ?? Path.GetFileNameWithoutExtension(name);
                CheckName(folder);
                item = item with
                {
                    Destination = Path.Combine(Path.GetDirectoryName(path)!, folder, name),
                    RequiresNewFolder = mergeFolder != null
                };
                plan.Add(batch.Process(item, false));
            }
            catch (Exception ex) when (Expected(ex)) { plan.Add(Error(item, ex)); }
            progress?.Invoke(plan.Count);
        }
        return plan;
    }

    private static bool Expected(Exception ex) =>
        ex is Skip or Win32Exception or IOException or UnauthorizedAccessException or ArgumentException;

    private static Item Error(Item item, Exception ex)
    {
        var skipped = ex is Skip or Win32Exception { NativeErrorCode: 2 or 3 or 80 or 183 };
        return item with { State = skipped ? State.Skipped : State.Failed, Reason = ex.Message };
    }

    private sealed class Batch(int delayMs, CancellationToken stop) : IDisposable
    {
        private readonly DirectoryLocks parents = new();
        private readonly int interval = delayMs is >= 0 and <= 60000 ? delayMs
            : throw new ArgumentOutOfRangeException(nameof(delayMs));
        private bool started;
        private (string Path, uint Volume, ulong Index, ulong Created)? mergeDirectory;
        private string? mergeBlocked;

        internal Item Process(Item item, bool execute)
        {
            if (item.RequiresNewFolder && mergeBlocked != null && !stop.IsCancellationRequested)
                throw new Skip(mergeBlocked);
            if (started && interval > 0 && !stop.IsCancellationRequested) stop.WaitHandle.WaitOne(interval);
            if (stop.IsCancellationRequested)
            {
                if (!execute) stop.ThrowIfCancellationRequested();
                return item with { State = State.Cancelled, Reason = "Cancelled / 已取消" };
            }
            started = true;
            try
            {
                CheckPath(item.Destination);
                parents.Hold(Path.GetDirectoryName(item.Source)!);
                using var file = Native.Open(item.Source, false, execute);
                var id = Native.Inspect(file, false);
                if (execute && item.FileId != id) throw new Skip("Source changed / 源文件已改变");

                string target = Path.GetDirectoryName(item.Destination)!;
                if (execute && (!item.RequiresNewFolder || mergeDirectory == null))
                {
                    bool created = Native.Create(target);
                    if (item.RequiresNewFolder && !created) throw new Skip(mergeBlocked = Occupied);
                }
                if (execute || !item.RequiresNewFolder && Native.Exists(target))
                {
                    using var directory = Native.Open(target, directory: true, move: execute);
                    var info = Native.Inspect(directory, true);
                    if (item.RequiresNewFolder)
                    {
                        // Adding files changes the directory's last-write time. Its file ID must stay stable.
                        var identity = (target, info.Volume, info.Index, info.Created);
                        if (info.Index == 0 || mergeDirectory != null && mergeDirectory != identity)
                            throw new Skip(mergeBlocked = "Cannot verify the new folder / 无法确认目标仍为本次新建的文件夹");
                        mergeDirectory = identity;
                    }
                    if (Native.Exists(item.Destination)) throw new Skip("Destination exists / 目标文件已存在");
                    if (execute) Native.Rename(file, item.Destination);
                }
                return item with { FileId = id, State = execute ? State.Moved : State.Ready };
            }
            finally
            {
                if (interval > 0) parents.Release();
            }
        }

        public void Dispose() => parents.Dispose();
    }

    public static IReadOnlyList<Item> Execute(IReadOnlyList<Item> plan, CancellationToken stop = default,
        Action<int>? progress = null, int delayMs = 0)
    {
        using var batch = new Batch(delayMs, stop);
        var results = new List<Item>(plan.Count);
        foreach (var item in plan)
        {
            if (item.State != State.Ready) results.Add(item);
            else
            {
                try { results.Add(batch.Process(item, true)); }
                catch (Exception ex) when (Expected(ex)) { results.Add(Error(item, ex)); }
            }
            progress?.Invoke(results.Count);
        }
        return results;
    }
}

