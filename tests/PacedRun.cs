using System.Diagnostics;
using System.Security.Cryptography;
using Files2Folder;

// Optional real-time test. Only files in this temporary local tree are processed.
static class PacedRun
{
    public static void Test()
    {
        const int count = 500;
        var temp = Directory.CreateTempSubdirectory("F2F-Paced-");
        try
        {
            string root = Directory.CreateDirectory(Path.Combine(temp.FullName, "files")).FullName;
            var store = new History(Path.Combine(temp.FullName, "state"));
            string At(string name) => Path.Combine(root, name);
            string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            int Total() => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Count();
            var paths = Enumerable.Range(1, count).Select(i => At($"旅行 Day [{i:D3}].v2.txt")).ToArray();
            foreach (string path in paths.Append(At("leave-me.txt"))) File.WriteAllText(path, Guid.NewGuid().ToString());
            var original = Directory.GetFiles(root).ToDictionary(p => p, Hash);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(45));
            var token = timeout.Token;

            IReadOnlyList<Item> Run(string label, int ms, int every,
                Func<int, BatchControl, Action<int>, IReadOnlyList<Item>> action)
            {
                var control = new BatchControl
                {
                    RestEvery = every, RestMs = 15000, FailureLimit = 3, PauseOnDisconnect = true,
                    Filter = label == "preview" ? new FileFilter { Extensions = "txt", Keywords = "旅行", MinBytes = 1 } : FileFilter.All
                };
                var clock = Stopwatch.StartNew();
                long last = 0, min = long.MaxValue;
                int rests = 0, completed = 0;
                var result = action(ms, control, n =>
                {
                    long now = clock.ElapsedMilliseconds;
                    if (n != ++completed) throw new Exception("Progress out of order");
                    if (n > 1)
                    {
                        long elapsed = now - last;
                        if (every > 0 && (n - 1) % every == 0)
                        {
                            if (elapsed < ms + control.RestMs - 50) throw new Exception("Short rest");
                            rests++;
                        }
                        else
                        {
                            if (elapsed < ms - 20) throw new Exception("Short interval");
                            min = Math.Min(min, elapsed);
                        }
                    }
                    last = now;
                    if (n == 1 || n % 50 == 0)
                        Console.WriteLine($"{label} {n} elapsed={clock.Elapsed.TotalSeconds:F2}s remaining={control.EstimateRemaining(count, ms)?.TotalSeconds:F1}s rests={rests}");
                });
                if (completed != count || result.Count != count || rests != (every > 0 ? (count - 1) / every : 0))
                    throw new Exception("Incorrect count or missed rest");
                Console.WriteLine($"PASS {label} {count}, {clock.Elapsed.TotalSeconds:F2}s, min gap={min}ms, rests={rests}");
                return result;
            }

            NamingStep[] recipe = [new(NamingRule.RemoveText, ".v2"), new(NamingRule.Prepend, "相册 ")];
            var preview = Run("preview", 200, 30, (ms, c, p) => Moves.PreviewSteps(paths, recipe, token, p, ms, c));
            if (preview.Any(i => i.State != State.Ready) ||
                preview[0].Destination != At(@"相册 旅行 Day [001]\旅行 Day [001].v2.txt") || Directory.GetDirectories(root).Length != 0 ||
                original.Any(x => Hash(x.Key) != x.Value)) throw new Exception("Preview side effect");
            using var user = MenuChecks.OpenPrivate(temp.FullName);
            var log = new History.Checkpoints(store, user, true, MoveKind.Separate);
            var moved = Run("move", 1000, 30, (ms, c, p) => Moves.Execute(preview, token, n =>
            {
                p(n);
                if (n < count) log.Add(c.ResultAt(n - 1)!.Receipt!);
            }, ms, c));
            if (moved.Any(i => i.State != State.Moved || Hash(i.Destination) != original[i.Source] || File.Exists(i.Source)) ||
                Total() != count + 1 || Hash(At("leave-me.txt")) != original[At("leave-me.txt")]) throw new Exception("Move failed");
            if (store.Load() is not { Interrupted: true, Records.Length: count - 1 })
                throw new Exception("Incomplete checkpoints");
            store.SaveResults(moved, null, user, log);
            var past = store.Load()!;
            if (past.Interrupted || past.Records.Length != count || store.Search("相册").Entries.Single().Id != past.Id)
                throw new Exception("Incomplete undo records");
            var back = Run("undo-preview", 100, 0, (ms, c, p) => Moves.PreviewUndo(past.Records, token, p, ms, c));
            if (back.Any(i => i.State != State.Ready)) throw new Exception("Undo unavailable");
            var restored = Run("undo", 100, 0, (ms, c, p) => Moves.Execute(back, token, p, ms, c));
            store.SaveResults(restored, past);
            if (store.Exists || store.Search("").Entries.Single() is not { Pending: 0, Restored: count } ||
                restored.Any(i => i.State != State.Moved) || Total() != count + 1 ||
                original.Any(x => Hash(x.Key) != x.Value)) throw new Exception("Undo failed");
            Console.WriteLine("PASS 501 paths and SHA-256 hashes restored, unselected file preserved, batch marked restored");
        }
        finally { temp.Delete(true); }
    }
}
