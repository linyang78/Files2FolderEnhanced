using System.Security.Cryptography;
using Files2Folder;

static class HistoryChecks
{
    public static void Test()
    {
        var root = Directory.CreateTempSubdirectory("F2F-History-");
        try
        {
            string At(string name) => Path.GetFullPath(name, root.FullName);
            var store = new History(At("state"));
            if (store.Exists || store.Load() != null) throw new Exception("Unexpected history");
            string[] names = [At("first.txt"), At("second.txt")];
            foreach (var path in names) File.WriteAllText(path, Guid.NewGuid().ToString());
            var before = names.Select(File.ReadAllText).ToArray();
            var result = Moves.Execute(Moves.Preview(names));
            store.SaveResults(result, null);
            var entry = new History(At("state")).Load()!;
            if (entry.Records.Length != 2 || !entry.Records.SequenceEqual(result.Select(i => i.Receipt)))
                throw new Exception("History round-trip failed");
            var statePath = Directory.EnumerateFiles(At("state")).Single();
            var encrypted = File.ReadAllBytes(statePath);
            if (encrypted.AsSpan().IndexOf("first.txt"u8) >= 0) throw new Exception("History contains cleartext");
            store.SaveResults(Moves.Execute(Moves.Preview([At("missing.txt")])), null);
            store.CheckCurrent(entry);
            File.WriteAllText(names[0], "conflict");
            var partial = Moves.Execute(Moves.PreviewUndo(entry.Records));
            store.SaveResults(partial, entry);
            var left = store.Load()!;
            if (left.Records.Single() != entry.Records[0] || File.ReadAllText(names[0]) != "conflict" ||
                File.ReadAllText(names[1]) != before[1]) throw new Exception("Partial history lost");
            try { store.SaveResults(partial, entry); throw new Exception("Stale history accepted"); }
            catch (InvalidOperationException) { }
            File.Move(names[0], At("preserved-conflict.txt"));
            store.SaveResults(Moves.Execute(Moves.PreviewUndo(left.Records)), left);
            if (store.Exists || !names.Select(File.ReadAllText).SequenceEqual(before) ||
                File.ReadAllText(At("preserved-conflict.txt")) != "conflict") throw new Exception("Undo retry failed");
            using (var key = MenuChecks.OpenPrivate(root.FullName))
            {
                new Preferences { KeepHistory = false }.Save(key, new Preferences());
                try { store.SaveResults(result, null, key); throw new Exception("Disabled history recreated"); }
                catch (InvalidOperationException) { }
                if (store.Exists) throw new Exception("Disabled history recreated on disk");
            }
            Console.WriteLine("PASS disabled history cannot be recreated by another running batch");
            encrypted[^1] ^= 1;
            File.WriteAllBytes(statePath, encrypted);
            try { store.Load(); throw new Exception("Damaged history accepted"); }
            catch (CryptographicException) { }
            store.Clear();
            if (store.Exists) throw new Exception("History clear failed");
            File.WriteAllText(statePath, "unrelated file to preserve");
            try { store.SaveResults(result, null); throw new Exception("Unrelated data replaced"); }
            catch (InvalidDataException) { }
            try { store.Clear(); throw new Exception("Unrelated data removed"); }
            catch (InvalidDataException) { }
            if (File.ReadAllText(statePath) != "unrelated file to preserve") throw new Exception("State file damaged");
            Console.WriteLine("PASS current-user protected history, restart, partial undo, stale writes, retry and damage");
        }
        finally { root.Delete(true); }

        using var held = new DriveLease();
        held.Acquire(['Y'], default, _ => throw new Exception("Unexpected test drive contention"));
        using var timeout = new CancellationTokenSource(5000);
        var test = Task.Run(() =>
        {
            using var lease = new DriveLease();
            try
            {
                lease.Acquire(['Y', 'X'], timeout.Token, drive =>
                {
                    if (drive != 'Y') throw new Exception("Order");
                    timeout.Cancel();
                });
                throw new Exception("Concurrent tasks not serialized");
            }
            catch (OperationCanceledException) { }
        });
        test.GetAwaiter().GetResult();
        held.Dispose();
        using var next = new DriveLease();
        next.Acquire(['X', 'Y'], default, _ => throw new Exception("Leaked drive lock"));
        Console.WriteLine("PASS same-drive exclusion, ordered acquisition and queue cancellation");
    }
}
