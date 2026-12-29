namespace Files2Folder;

public enum PauseReason { None, Manual, Failures, Disconnected }

// One controller per preview or move, shared by the worker and the window.
public sealed class BatchControl
{
    private readonly object gate = new();
    private volatile PauseReason reason;
    private long pausedAt, pausedTotal, startedAt, workMs, waitingUntil, lastCompleted;
    private int attempts, failures;
    private volatile string currentFile = "";
    private volatile Item[]? results;

    public int RestEvery { get; init; }
    public int RestMs { get; init; }
    public int FailureLimit { get; init; }
    public bool PauseOnDisconnect { get; init; }
    public bool RecordUndo { get; init; } = true;
    public FileFilter Filter { get; init; } = FileFilter.All;
    public PauseReason Reason => reason;
    public string CurrentFile => Path.GetFileName(currentFile);
    public int Attempts => Volatile.Read(ref attempts);
    public int DiscoveredItems { get; internal set; }
    private long ActiveTime => (reason == PauseReason.None ? Environment.TickCount64 : pausedAt) - pausedTotal;
    public TimeSpan RemainingDelay
    {
        get { lock (gate) return TimeSpan.FromMilliseconds(Math.Max(0, waitingUntil - ActiveTime)); }
    }

    internal void Track(Item[] output) => results = output;

    public Item? ResultAt(int index)
    {
        var items = results;
        return items != null && (uint)index < (uint)items.Length ? Volatile.Read(ref items[index]) : null;
    }

    public void Pause() => Pause(PauseReason.Manual);

    private void Pause(PauseReason why)
    {
        lock (gate)
        {
            if (reason == PauseReason.None) pausedAt = Environment.TickCount64;
            if (reason == PauseReason.None || why != PauseReason.Manual) reason = why;
            Monitor.PulseAll(gate);
        }
    }

    public void Resume()
    {
        lock (gate)
        {
            if (reason == PauseReason.None) return;
            pausedTotal += Environment.TickCount64 - pausedAt;
            reason = PauseReason.None;
            failures = 0;
            Monitor.PulseAll(gate);
        }
    }

    internal void Validate()
    {
        if (RestEvery is < 0 or > 100000 || RestMs is < 0 or > 3600000 || FailureLimit is < 0 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(BatchControl));
    }

    internal bool Wait(int delayMs, CancellationToken stop, DirectoryLocks? locks = null)
    {
        if (stop.IsCancellationRequested) return false;
        if (delayMs == 0 && reason == PauseReason.None) return !stop.IsCancellationRequested;
        locks?.Release();
        using var registration = stop.Register(() => { lock (gate) Monitor.PulseAll(gate); });
        lock (gate)
        {
            waitingUntil = ActiveTime + delayMs;
            while (!stop.IsCancellationRequested)
            {
                var left = waitingUntil - ActiveTime;
                if (reason == PauseReason.None && left <= 0) return true;
                Monitor.Wait(gate, reason == PauseReason.None ? (int)left : Timeout.Infinite);
            }
            return false;
        }
    }

    internal int Delay(int interval) => Delay(interval, attempts);
    internal int Delay(int interval, int processed) => processed == 0 || interval == 0 ? 0 :
        interval + (RestEvery > 0 && processed % RestEvery == 0 ? RestMs : 0);

    internal long Begin(string path)
    {
        currentFile = path;
        lock (gate)
        {
            long now = ActiveTime;
            if (attempts == 0) startedAt = now;
            return now;
        }
    }

    internal void Complete(long? start, Item result)
    {
        bool disconnected = PauseOnDisconnect && IsDisconnected(result);
        lock (gate)
        {
            // Folder discovery has its own pacing and must not inflate the file progress estimate.
            if (start.HasValue)
            {
                attempts++;
                lastCompleted = ActiveTime;
                workMs += Math.Max(0, lastCompleted - start.Value);
            }
            failures = result.State == State.Failed ? failures + 1 : 0;
            if (disconnected)
                Pause(PauseReason.Disconnected);
            else if (FailureLimit > 0 && failures >= FailureLimit)
                Pause(PauseReason.Failures);
        }
    }

    private static bool IsDisconnected(Item result)
    {
        if (result.ErrorCode is 21 or 53 or 55 or 59 or 64 or 67 or 1167 or 1201 or 1231 or 2250) return true;
        if (result.ErrorCode is not (2 or 3)) return false;
        // A missing file on an otherwise mounted drive is an ordinary skip.
        try { return new DriveInfo(result.Source[..3]).DriveType == DriveType.NoRootDirectory; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public TimeSpan? EstimateRemaining(int total, int interval)
    {
        lock (gate)
        {
            if (attempts == 0) return null;
            if (attempts >= total) return TimeSpan.Zero;
            long Waits(long gaps) => gaps * interval + (interval > 0 && RestEvery > 0 ? gaps / RestEvery * RestMs : 0);
            long paid = Waits(attempts - 1);
            long remaining = total - attempts;
            long overhead = Math.Max(0, lastCompleted - startedAt - workMs - paid);
            long budget = Waits(total - 1) - paid + workMs * remaining / attempts +
                overhead * remaining / Math.Max(1, attempts - 1);
            return TimeSpan.FromMilliseconds(Math.Max(0, budget - (ActiveTime - lastCompleted)));
        }
    }
}
