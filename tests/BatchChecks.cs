using System.Diagnostics;
using System.Security.Cryptography;
using Files2Folder;

static class BatchChecks
{
    public static void Test()
    {
        var root = Directory.CreateTempSubdirectory("F2F-Control-");
        try
        {
            var paths = Enumerable.Range(1, 4).Select(i => Path.Combine(root.FullName, $"{i}.txt")).ToArray();
            foreach (var path in paths) File.WriteAllText(path, Guid.NewGuid().ToString());
            static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            var before = paths.Select(Hash).ToArray();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var clock = Stopwatch.StartNew();
            var rest = new BatchControl { RestEvery = 2, RestMs = 180 };
            var plan = Moves.Preview(paths, timeout.Token, n =>
            {
                if (n == 2) clock.Restart();
                if (n == 3 && clock.ElapsedMilliseconds < 140) throw new Exception("Missed rest");
            }, delayMs: 1, control: rest);
            if (rest.EstimateRemaining(4, 0) != TimeSpan.Zero || rest.CurrentFile != "4.txt")
                throw new Exception("Incorrect preview progress");
            Console.WriteLine("PASS periodic rest and completion estimate");

            var paused = new BatchControl();
            paused.Pause();
            var waiting = Task.Run(() => Moves.Preview(paths, timeout.Token, control: paused));
            if (waiting.Wait(100) || paused.CurrentFile.Length != 0) throw new Exception("Paused preview progressed");
            paused.Resume();
            if (waiting.GetAwaiter().GetResult().Count != paths.Length) throw new Exception("Preview failed to resume");
            Console.WriteLine("PASS manual pause before preview and resume");

            var emptyA = Directory.CreateDirectory(Path.Combine(root.FullName, "empty-a")).FullName;
            var emptyB = Directory.CreateDirectory(Path.Combine(root.FullName, "empty-b")).FullName;
            var listing = new BatchControl { RestEvery = 1, RestMs = 180 };
            clock.Restart();
            var empty = Moves.PreviewExtract([emptyA, emptyB], timeout.Token, delayMs: 5, control: listing);
            if (clock.ElapsedMilliseconds < 140 || empty.Count != 2 || empty.Any(i => i.State != State.Skipped))
                throw new Exception("Folder listing missed its periodic rest");
            var unreadable = new BatchControl { FailureLimit = 1 };
            using (File.Open(paths[0], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var scanning = Task.Run(() => Moves.PreviewExtract([paths[0], emptyB], timeout.Token, control: unreadable));
                if (!SpinWait.SpinUntil(() => unreadable.Reason == PauseReason.Failures || scanning.IsCompleted, 3000) ||
                    scanning.IsCompleted) throw new Exception("Folder read failure did not pause before the next folder");
                unreadable.Resume();
                if (!scanning.GetAwaiter().GetResult().Select(i => i.State).SequenceEqual([State.Failed, State.Skipped]))
                    throw new Exception("Wrong extraction result after a listing failure");
            }
            Console.WriteLine("PASS extraction pauses on folder listing failures and rests between folders");

            var failures = new BatchControl { FailureLimit = 2 };
            using var first = File.Open(paths[0], FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var second = File.Open(paths[1], FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var signal = new ManualResetEventSlim();
            var task = Task.Run(() => Moves.Execute(plan, timeout.Token, n =>
            {
                if (n == 2) signal.Set();
                if (n == 3) failures.Pause();
            }, control: failures));
            if (!signal.Wait(4000) || failures.Reason != PauseReason.Failures || !File.Exists(paths[2]))
                throw new Exception("Failure limit did not pause safely");
            failures.Resume();
            if (!SpinWait.SpinUntil(() => failures.Reason == PauseReason.Manual, 4000))
                throw new Exception("Manual pause after resume failed");
            timeout.Cancel();
            var done = task.GetAwaiter().GetResult();
            first.Dispose();
            second.Dispose();
            if (!done.Select(x => x.State).SequenceEqual([State.Failed, State.Failed, State.Moved, State.Cancelled]) ||
                !before.SequenceEqual(done.Select(x => Hash(x.State == State.Moved ? x.Destination : x.Source))) ||
                Directory.EnumerateFiles(root.FullName, "*", SearchOption.AllDirectories).Count() != 4)
                throw new Exception("Incorrect paused task results or content");
            Console.WriteLine("PASS automatic failure pause, resume and cancel while paused with verified hashes");
        }
        finally { root.Delete(true); }
    }
}
