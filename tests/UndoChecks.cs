using Files2Folder;
using System.Security.Cryptography;

static class UndoChecks
{
    public static void Test()
    {
        var root = Directory.CreateTempSubdirectory("F2F-Restore-");
        try
        {
            string At(string name) => Path.GetFullPath(name, root.FullName);
            string Put(string name)
            {
                var path = At(name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, Guid.NewGuid().ToString());
                return path;
            }
            static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            Dictionary<string, string> Snapshot() =>
                Directory.EnumerateFiles(root.FullName, "*", SearchOption.AllDirectories).ToDictionary(p => p, Hash);
            void Verify(Dictionary<string, string> expected)
            {
                var actual = Snapshot();
                if (actual.Count != expected.Count || expected.Any(pair => actual[pair.Key] != pair.Value))
                    throw new Exception("Incorrect restored paths or hashes");
            }
            static void Expect(bool pass, string what)
            {
                if (!pass) throw new Exception(what);
            }
            static MoveRecord[] Receipts(IReadOnlyList<Item> results) =>
                results.Where(i => i.State == State.Moved).Select(i => i.Receipt ?? throw new Exception("Missing receipt")).ToArray();

            string[] source = [Put("demo/影 片.v2.mp4"), Put("demo/影 片.v2.srt"), Put("demo/B.txt")];
            Put("demo/影 片.v2/unselected");
            var before = Snapshot();
            var records = Receipts(Moves.Execute(Moves.Preview(source)));
            var unstable = records[0] with { PathBasedId = true };
            Expect(!unstable.CanVerify() && Moves.PreviewUndo([unstable]).Single().State == State.Skipped,
                "Path-derived IDs must never authorize undo");
            var preview = Moves.PreviewUndo(records);
            Expect(records.Length == 3 && preview.All(i => i.State == State.Ready), "undo preview: " + string.Join(", ", preview));
            var restored = Moves.Execute(preview);
            Expect(restored.All(i => i.State == State.Moved && i.Receipt == null), "undo failed: " + string.Join(", ", restored));
            Verify(before);
            Expect(Directory.Exists(At("demo/B")) && Directory.Exists(At("demo/影 片.v2")), "undo deleted a folder");
            Console.WriteLine("PASS undo grouped files with identical paths and hashes, directories retained");

            records = Receipts(Moves.Execute(Moves.PreviewMerge(source, "combined")));
            preview = Moves.PreviewUndo(records);
            Put("demo/影 片.v2.mp4");
            var savedTime = File.GetLastWriteTimeUtc(records[1].Current);
            Thread.Sleep(20);
            File.WriteAllText(records[1].Current, Guid.NewGuid().ToString());
            File.SetLastWriteTimeUtc(records[1].Current, savedTime);
            before = Snapshot();
            restored = Moves.Execute(preview);
            Expect(restored.Select(i => i.State).SequenceEqual([State.Skipped, State.Skipped, State.Moved]),
                "unsafe undo: " + string.Join(", ", restored));
            before[records[2].Original] = before[records[2].Current];
            before.Remove(records[2].Current);
            Verify(before);
            Console.WriteLine("PASS undo refuses occupied original and same-size edit with restored timestamp");

            var file = Put("swapped/once.txt");
            var entry = Receipts(Moves.Execute(Moves.Preview([file]))).Single();
            File.Move(entry.Current, At("swapped/original.txt"));
            File.Copy(At("swapped/original.txt"), entry.Current);
            before = Snapshot();
            Expect(Moves.PreviewUndo([entry]).Single().State == State.Skipped, "replacement accepted");
            foreach (var invalid in new[] { entry with { Original = At("outside/once.txt") },
                entry with { Original = At("swapped/wrong.txt") }, entry with { Changed = 0 },
                entry with { File = entry.File with { Index = 0 } }, entry with { Original = @"..\once.txt" } })
                Expect(Moves.PreviewUndo([invalid]).Single().State == State.Skipped, "invalid history");
            Verify(before);
            Console.WriteLine("PASS replaced file, invalid routes and missing undo identity refused");

            var folders = new[] { At("extract/A"), At("extract/B") };
            Put("extract/A/a.txt");
            Put("extract/A/nested/inside.txt");
            Put("extract/B/B");
            Put("extract/B/README");
            Put("extract/A/common.dat");
            Put("extract/B/common.dat");
            Put("extract/exists.txt");
            Put("extract/B/exists.txt");
            before = Snapshot();
            var plan = Moves.PreviewExtract(folders);
            Expect(plan.Count == 6 && plan.Count(i => i.State == State.Ready) == 3,
                "wrong extraction list: " + string.Join(", ", plan.Select(i => $"{Path.GetFileName(i.Source)} {i.State} {i.Reason}")));
            var extracted = Moves.Execute(plan);
            records = Receipts(extracted);
            Expect(records.Length == 3 && extracted.Count(i => i.State == State.Skipped) == 3, "extract failed: " + string.Join(", ", extracted));
            var moved = new Dictionary<string, string>(before);
            foreach (string name in new[] { "A/a.txt", "A/common.dat", "B/README" })
            {
                string full = At("extract/" + name);
                moved.Add(At("extract/" + Path.GetFileName(full)), moved[full]);
                moved.Remove(full);
            }
            Verify(moved);
            Expect(Moves.Execute(Moves.PreviewUndo(records)).All(i => i.State == State.Moved), "undo extraction");
            Verify(before);
            Console.WriteLine("PASS direct extraction, nested files untouched, destination collisions and full undo");

            Directory.CreateDirectory(At("empty"));
            Expect(Moves.PreviewExtract([At("empty"), At("extract/exists.txt"), At("empty")]).All(i => i.State == State.Skipped),
                "empty, ordinary file or duplicate accepted");
            Put("parent/child/only.txt");
            entry = Receipts(Moves.Execute(Moves.PreviewExtract([At("parent/child")]))).Single();
            Directory.Move(At("parent/child"), At("parent/old"));
            Expect(Moves.PreviewUndo([entry]).Single().State == State.Skipped && !Directory.Exists(At("parent/child")), "missing folder recreated");
            Directory.CreateDirectory(At("parent/child"));
            Expect(Moves.PreviewUndo([entry]).Single().State == State.Skipped && File.Exists(entry.Current), "replaced original folder accepted");
            Console.WriteLine("PASS extraction rejects non-folders, empty selections, missing and substituted restore folders");

            var checking = new[] { Put("checks/unchanged.txt"), Put("checks/missing.txt"),
                Put("checks/replaced.txt"), Put("checks/occupied.txt") };
            var checkedMoves = Moves.Execute(Moves.Preview(checking));
            File.Move(checkedMoves[1].Destination, At("elsewhere.txt"));
            File.AppendAllText(checkedMoves[2].Destination, "changed");
            Put("checks/occupied.txt");
            before = Snapshot();
            var observations = Moves.VerifyLocations(checkedMoves);
            Expect(observations.Select(i => i.Location).SequenceEqual([LocationCheck.Matches, LocationCheck.Review,
                LocationCheck.Review, LocationCheck.Review]), "Incorrect location checks");
            Expect(observations.All(i => i.State == State.Moved) && observations.Select(i => i.Receipt)
                .SequenceEqual(checkedMoves.Select(i => i.Receipt)), "Verification changed prior results");
            using var cancelled = new CancellationTokenSource();
            var stopped = Moves.VerifyLocations(checkedMoves, cancelled.Token, n => { if (n == 1) cancelled.Cancel(); });
            Expect(stopped.Skip(1).All(i => i.Location == LocationCheck.NotChecked), "Verification ignored cancel");
            var repeated = Moves.VerifyLocations(observations, cancelled.Token);
            Expect(repeated[0].Location == LocationCheck.NotChecked && repeated[1].Location == LocationCheck.Review,
                "Cancelled recheck kept a stale match or hid a warning");
            Verify(before);
            Console.WriteLine("PASS read-only location checks preserve history and contents, unsafe IDs block undo");
        }
        finally { root.Delete(true); }
    }
}
