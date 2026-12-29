namespace Files2Folder;

public static partial class Moves
{
    // This is a read-only observation of the mount, never proof of remote sync or authority to undo.
    public static IReadOnlyList<Item> VerifyLocations(IReadOnlyList<Item> results, CancellationToken stop = default,
        Action<int>? progress = null, int delayMs = 0, BatchControl? control = null)
    {
        if (delayMs is < 0 or > 60000) throw new ArgumentOutOfRangeException(nameof(delayMs));
        control ??= new BatchControl();
        control.Validate();
        // An interrupted recheck must not leave old matches looking current. Keep unresolved warnings.
        var checks = results.Select(item => item.Location == LocationCheck.Matches
            ? item with { Location = LocationCheck.NotChecked } : item).ToArray();
        control.Track(checks);
        using var parents = new DirectoryLocks();
        for (int i = 0; i < results.Count; i++)
        {
            var item = results[i];
            if (item.State == State.Moved)
            {
                if (!control.Wait(control.Delay(delayMs), stop, parents)) break;
                long start = control.Begin(item.Destination);
                Item status;
                try
                {
                    CheckPath(item.Source);
                    CheckPath(item.Destination);
                    var source = parents.Hold(Path.GetDirectoryName(item.Source.AsSpan()));
                    if (source != item.SourceFolder) throw new Skip("Source folder changed / 源文件夹已改变");
                    if (Native.Exists(item.Source)) throw new Skip("Source path occupied / 原路径仍有文件");
                    using var directory = Native.Open(Path.GetDirectoryName(item.Destination)!, true);
                    if (Native.Inspect(directory, true).Folder != item.DestinationFolder)
                        throw new Skip("Destination folder changed / 目标文件夹已改变");
                    using var file = Native.Open(item.Destination, false);
                    var id = Native.Inspect(file, false);
                    if (id.Size != item.FileId?.Size) throw new Skip("Size changed / 文件大小已改变");
                    if (!item.PathBasedId && (id != item.FileId ||
                        item.Receipt is { Changed: > 0 } record && Native.ChangeTime(file) != record.Changed))
                        throw new Skip("File changed / 文件已改变");
                    status = item with { Location = LocationCheck.Matches, Reason = "", ErrorCode = 0 };
                }
                catch (Exception ex) when (Expected(ex))
                {
                    status = Error(item, ex) with { Location = LocationCheck.Review };
                }
                control.Complete(start, status);
                if (delayMs != 0 || control.Reason != PauseReason.None) parents.Release();
                Volatile.Write(ref checks[i], status with { State = State.Moved });
            }
            progress?.Invoke(i + 1);
        }
        return checks;
    }
}
