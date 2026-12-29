using System.Security.Cryptography;
using System.Text.Json;
using Files2Folder;

internal static class BatchHistoryChecks
{
    private static void Expect(bool value, string error)
    {
        if (!value) throw new Exception(error);
    }

    internal static void Test()
    {
        var root = Directory.CreateTempSubdirectory("F2F-BatchHistory-");
        try
        {
            using var key = MenuChecks.OpenPrivate(root.FullName);
            string At(string name) => Path.GetFullPath(name, root.FullName);
            string Put(string name)
            {
                var path = At("data/" + name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(128));
                return path;
            }
            string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            var original = new[] { Put("first.txt"), Put("第二份.txt"), Put("last.mp4"), Put("legacy.txt") }
                .ToDictionary(p => p, Hash);
            var store = new History(At("state"));
            var legacy = Moves.Execute(Moves.Preview([At("data/legacy.txt")])).Single().Receipt!;
            var v1 = new { Id = Guid.NewGuid(), SavedAt = DateTimeOffset.Now.AddDays(-2), Records = new[] { legacy } };
            Directory.CreateDirectory(At("state"));
            var oldBytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(v1), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(At("state/last-move.dat"), [.. "Files2Folder undo v1\n"u8, ..oldBytes]);
            Expect(store.Load() is { Legacy: true, Records.Length: 1 }, "Legacy history not readable");
            var merge = Moves.Execute(Moves.PreviewMerge([At("data/first.txt"), At("data/第二份.txt")], "旅途"));
            var separate = Moves.Execute(Moves.Preview([At("data/last.mp4")]));
            var a = new History.Checkpoints(store, key, true, MoveKind.Merge);
            a.Add(merge[0].Receipt!);
            var stale = store.Load()!;
            Thread.Sleep(25);
            var b = new History.Checkpoints(store, key, true, MoveKind.Separate);
            b.Add(separate[0].Receipt!);
            a.Add(merge[1].Receipt!);
            store.SaveResults(separate, null, key, b);
            store.SaveResults(merge, null, key, a);
            try { store.CheckCurrent(stale); throw new Exception("Accepted expired checkpoint selection"); }
            catch (InvalidOperationException) { }
            var reloaded = new History(At("state"));
            var list = reloaded.Search("");
            Expect(list.Entries.Length == 3 && list.Unreadable == 0 && list.Entries[0].Id == b.Id &&
                reloaded.Load()!.Id == b.Id && reloaded.Search("LAST.MP4").Entries.Single().Id == b.Id &&
                reloaded.Search("旅途").Entries.Single().Id == a.Id && reloaded.Search("第二份").Entries.Single().Pending == 2 &&
                reloaded.Search(v1.SavedAt.ToLocalTime().ToString("yyyy-MM-dd")).Entries.Single().Legacy, "Batch list, search or order");
            var saved = reloaded.Open(list.Entries.Single(e => e.Kind == MoveKind.Merge));
            var aside = new HashSet<string> { saved.Records[1].Current };
            var selected = saved.Rows("first.txt").Select(r => r.File.Current).ToArray();
            var result = Moves.Execute(Moves.PreviewUndo(saved.Selected(selected)));
            Expect(result.Count == 1 && result[0].State == State.Moved, "Unexpected search selection");
            reloaded.SaveResults(result, saved, key);
            Expect(!File.Exists(saved.Records[1].Original) && File.Exists(saved.Records[1].Current) &&
                Hash(saved.Records[0].Original) == original[saved.Records[0].Original] &&
                reloaded.Load()!.Id == b.Id, "Unexpected selected undo changes to other files or batches");
            try { store.Remove(saved.Entry); throw new Exception("Stale history removal"); }
            catch (InvalidOperationException) { }
            var partial = reloaded.Search("旅途").Entries.Single();
            Expect(partial is { Pending: 1, Restored: 1 }, "Partial restore not recorded");
            var outstanding = reloaded.Open(partial);
            var leftAlone = Moves.Execute(Moves.PreviewUndo(outstanding.Records), excluded: aside);
            Expect(leftAlone.Single() is { State: State.Skipped, Excluded: true }, "Unrequested item restored");
            var collision = Put("第二份.txt");
            string preserved = Hash(collision);
            var blocked = Moves.Execute(Moves.PreviewUndo(outstanding.Records));
            reloaded.SaveResults(blocked, outstanding, key);
            Expect(blocked[0].State == State.Skipped && Hash(collision) == preserved && reloaded.Open(partial).Records.Length == 1,
                "Unexpected conflict overwrite");
            File.Move(collision, At("preserved-collision.txt"));
            foreach (var entry in reloaded.Search("").Entries)
            {
                var batch = reloaded.Open(entry);
                var restore = Moves.Execute(Moves.PreviewUndo(batch.Records));
                Expect(restore.All(i => i.State == State.Moved), "Restore failed");
                reloaded.SaveResults(restore, batch, key);
            }
            Expect(!reloaded.Exists && reloaded.Load() == null && reloaded.Search("").Entries.Sum(e => e.Restored) == 4 &&
                reloaded.Search("第二份").Entries.Single().Pending == 0 &&
                original.All(p => Hash(p.Key) == p.Value) && Hash(At("preserved-collision.txt")) == preserved,
                "Restored history missing or contents changed");
            Console.WriteLine("PASS batch history search, v1 migration, interleaved writers, selective undo, conflicts and complete hashes");

            var stillRunning = Moves.Execute(Moves.Preview([Put("running.txt")])).Single().Receipt!;
            var journal = new History.Checkpoints(store, key, true);
            journal.Add(stillRunning);
            var expected = new Dictionary<string, string>();
            for (int i = 0; i < History.Capacity + 3; i++)
            {
                var path = Put($"retained-{i:D2}.txt");
                var hash = Hash(path);
                var moved = Moves.Execute(Moves.Preview([path]));
                expected.Add(moved[0].Destination, hash);
                store.SaveResults(moved, null, key);
            }
            var retained = store.Search("").Entries;
            Expect(retained.Count(e => !e.Interrupted) == History.Capacity && retained.Single(e => e.Interrupted).Id == journal.Id &&
                store.Search("retained-00").Entries.Length == 0 && store.Search("retained-22").Entries.Length == 1,
                "Wrong history capacity policy");
            var unrelated = At("state/other.dat");
            File.WriteAllText(unrelated, "keep");
            store.Remove(retained[0]);
            Expect(store.Search("").Entries.Length == History.Capacity, "Single record removal");
            store.Clear();
            Expect(!store.Exists && store.Search("").Entries.Length == 0 && File.ReadAllText(unrelated) == "keep" &&
                expected.All(kv => Hash(kv.Key) == kv.Value) && File.Exists(stillRunning.Current), "Clearing history touched files");
            Console.WriteLine("PASS history retention limit, protected journals, single record removal and safe clearing");
        }
        finally { root.Delete(true); }
    }
}
