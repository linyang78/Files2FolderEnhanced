namespace Files2Folder;

// Acquire and release on the same background thread. A sorted drive order avoids circular waits.
internal sealed class DriveLease : IDisposable
{
    private readonly List<Mutex> held = [];

    internal void Acquire(char[] drives, CancellationToken stop, Action<char> waiting)
    {
        foreach (var drive in drives.Order())
        {
            stop.ThrowIfCancellationRequested();
            var mutex = new Mutex(false, @"Local\Files2FolderEnhanced.Drive." + drive);
            try
            {
                if (!mutex.WaitOne(0))
                {
                    waiting(drive);
                    if (WaitHandle.WaitAny([stop.WaitHandle, mutex]) == 0) stop.ThrowIfCancellationRequested();
                }
            }
            catch (AbandonedMutexException) { }
            catch { mutex.Dispose(); throw; }
            held.Add(mutex);
        }
    }

    public void Dispose()
    {
        foreach (var mutex in held)
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
        held.Clear();
    }
}
