namespace Files2Folder;

internal static class LocalData
{
    internal static void WithLock(string name, Action action)
    {
        using var mutex = new Mutex(false, @"Local\Files2FolderEnhanced." + name);
        try
        {
            if (!mutex.WaitOne(5000)) throw new IOException("Local data busy / 本地记录正被占用");
        }
        catch (AbandonedMutexException) { }
        try { action(); }
        finally { mutex.ReleaseMutex(); }
    }
}
