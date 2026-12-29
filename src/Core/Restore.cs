namespace Files2Folder;

public static partial class Moves
{
    private const string UnstableId = "Drive uses path-based IDs. Verify manually / 挂载盘文件标识随路径变化，请手动核对";

    public static IReadOnlyList<Item> PreviewUndo(IReadOnlyList<MoveRecord> records,
        CancellationToken stop = default, Action<int>? progress = null, int delayMs = 0, BatchControl? control = null)
    {
        using var batch = new Batch(delayMs, stop, control);
        var plan = new List<Item>(records.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            stop.ThrowIfCancellationRequested();
            var item = new Item(record.Current ?? "") { Destination = record.Original ?? "", UndoOf = record };
            try
            {
                CheckPath(item.Source);
                CheckPath(item.Destination);
                string source = Path.GetDirectoryName(item.Source)!;
                string target = Path.GetDirectoryName(item.Destination)!;
                if (Path.GetFileName(item.Source) != Path.GetFileName(item.Destination) ||
                    Path.GetDirectoryName(source) != target && Path.GetDirectoryName(target) != source ||
                    !seen.Add(item.Source))
                    throw new Skip("Invalid undo record / 撤销记录的路径无效");
                if (record.PathBasedId) throw new Skip(UnstableId);
                if (!record.CanVerify())
                    throw new Skip("File identity unavailable / 无法可靠核对文件身份");
                item = item with
                {
                    FileId = record.File, SourceFolder = record.CurrentFolder, DestinationFolder = record.OriginalFolder
                };
                plan.Add(batch.Process(item, false));
            }
            catch (Exception ex) when (Expected(ex)) { plan.Add(Error(item, ex)); }
            progress?.Invoke(plan.Count);
        }
        return plan;
    }

    public static IReadOnlyList<Item> PreviewExtract(IReadOnlyList<string> folders,
        CancellationToken stop = default, Action<int>? progress = null, int delayMs = 0, BatchControl? control = null)
    {
        control ??= new BatchControl();
        using var batch = new Batch(delayMs, stop, control);
        var plan = new List<Item>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, RecurseSubdirectories = false };
        foreach (var path in folders)
        {
            stop.ThrowIfCancellationRequested();
            int first = plan.Count;
            try
            {
                CheckPath(path);
                if (!seen.Add(path)) throw new Skip("Duplicate / 重复选择");
                if (!control.Wait(control.Delay(delayMs, seen.Count - 1), stop))
                    stop.ThrowIfCancellationRequested();
                using var locks = new DirectoryLocks();
                var id = locks.Hold(path);
                var parent = Path.GetDirectoryName(path)!;
                foreach (var file in Directory.EnumerateFiles(path, "*", options))
                {
                    stop.ThrowIfCancellationRequested();
                    plan.Add(new Item(file)
                    {
                        Destination = Path.Combine(parent, Path.GetFileName(file)), SourceFolder = id
                    });
                }
                if (plan.Count == first) throw new Skip("No direct files / 没有可提取的直接下级文件");
            }
            catch (Exception ex) when (Expected(ex))
            {
                // Never act on an incomplete directory listing.
                plan.RemoveRange(first, plan.Count - first);
                plan.Add(Error(new Item(path), ex));
            }
            control.Complete(null, plan[first]);
        }
        control.DiscoveredItems = plan.Count;
        seen.Clear();
        for (int i = 0; i < plan.Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            var item = plan[i];
            if (item.State == State.Ready)
            {
                try
                {
                    CheckPath(item.Source);
                    if (batch.FilterByName(item.Source) is { } filtered) plan[i] = filtered;
                    else if (seen.Contains(item.Destination))
                        throw new Skip("Another file has this destination / 选区内有同名目标");
                    else plan[i] = batch.Process(item, false);
                    if (plan[i].State == State.Ready) seen.Add(item.Destination);
                }
                catch (Exception ex) when (Expected(ex)) { plan[i] = Error(item, ex); }
            }
            progress?.Invoke(i + 1);
        }
        return plan;
    }
}
