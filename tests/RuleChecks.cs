using System.Security.Cryptography;
using Files2Folder;

static class RuleChecks
{
    private static void Expect(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    private static void Reject(Action action)
    {
        try { action(); throw new Exception("Invalid rule accepted"); }
        catch (ArgumentException) { }
    }

    internal static void Test()
    {
        var root = Directory.CreateTempSubdirectory("F2F-Rules-");
        try
        {
            string At(string file) => Path.GetFullPath(file, root.FullName);
            string Put(string name, int size = 10, int day = 4)
            {
                var path = At(name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(size));
                File.SetLastWriteTime(path, new DateTime(2025, 4, day, 23, 59, 59, DateTimeKind.Local));
                return path;
            }
            string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            var files = new[] { Put("旅行 [4K] AB-12_景色.MP4"), Put("旅行 [4K] AB-12_景色.zh.srt"),
                Put("旅行 [4K] AB-12_sample.mp4"), Put("旅行 [4K] AB-12_trailer.mp4"), Put("旅行 [4K] AB-12.mkv"),
                Put("记录 [4K] AB-12_图.mp4"), Put("旅行 [4K] AB-12_小.mp4", 9), Put("旅行 [4K] AB-12_大.mp4", 11),
                Put("旅行 [4K] AB-12_旧.mp4", day: 3), Put("旅行 [4K] AB-12_新.mp4", day: 5),
                Put("旅行 [4K] AB-12_额外.png"), Put("旅行 [4K] AC-12_影片.mp4") };
            var unselected = Put("旅行 [4K] AB-12_景色.en.srt");
            var original = files.Append(unselected).ToDictionary(p => p, Hash);
            var filters = new FileFilter
            {
                Extensions = "*.mp4, .srt；mkv", ExcludeExtensions = "MKV", Keywords = "旅行;假日",
                ExcludeKeywords = "SAMPLE,花絮", Pattern = @"AB-\d+", ExcludePattern = "(?i)TRAILER",
                MinBytes = 10, MaxBytes = 10, ModifiedFrom = new(2025, 4, 4), ModifiedThrough = new(2025, 4, 4)
            };
            Expect(RuleSet.Bytes("1.5", 2) == 1572864 && RuleSet.Bytes("0", 1) == 0 && RuleSet.Bytes("", 3) == null &&
                RuleSet.Bytes("9223372036854775807", 0) == long.MaxValue, "Size conversion");
            Reject(() => RuleSet.Bytes("-1", 2));
            Reject(() => RuleSet.Bytes("9223372036854775807", 3));
            NamingStep[] chain = [new(NamingRule.Sidecars), new(NamingRule.RemoveText, "[4K]"),
                new(NamingRule.Prefix, "_"), new(NamingRule.Match, @"[A-Z]+-\d+"), new(NamingRule.Prepend, "片单 "),
                new(NamingRule.Append, " 选集")];
            var control = new BatchControl { Filter = filters };
            var plan = Moves.PreviewSteps(files, chain, control: control);
            Expect(plan.Take(2).All(i => i.State == State.Ready &&
                i.Destination == At("片单 AB-12 选集/" + Path.GetFileName(i.Source))) &&
                plan.Skip(2).All(i => i.State == State.Skipped && i.FilteredOut) &&
                plan.Skip(2).Select(i => i.Reason).Distinct().Count() == 10 &&
                control.Attempts == 6, "Filter order, diagnostic or range");
            Expect(Directory.GetDirectories(root.FullName).Length == 0 && original.All(x => Hash(x.Key) == x.Value),
                "Preview altered files");
            var done = Moves.Execute(plan);
            Expect(done.Count(i => i.State == State.Moved) == 2 && done.Where(i => i.State == State.Moved)
                .All(i => original[i.Source] == Hash(i.Destination)) && original[unselected] == Hash(unselected),
                "Wrong pipeline moves");
            var back = Moves.Execute(Moves.PreviewUndo(done.Take(2).Select(i => i.Receipt!).ToArray()));
            Expect(back.All(i => i.State == State.Moved) && original.All(x => Hash(x.Key) == x.Value), "Pipeline restore");
            Console.WriteLine("PASS rule pipeline, six metadata checks, inclusive date and size, allow and block lists, hashes and undo");

            var byName = new FileFilter { Extensions = "MP4,srt,mkv", ExcludeExtensions = "mkv" };
            var group = Moves.PreviewMerge(files, "Set", control: new BatchControl { Filter = byName });
            Expect(group[4].FilteredOut && group[10].FilteredOut && group.Count(i => i.State == State.Ready) == 10,
                "Merge ignored filters");
            var skip = Put("input/first/report.pdf", 1);
            var keep = Put("input/second/report.pdf", 10);
            var up = Moves.PreviewExtract([At("input/first"), At("input/second")],
                control: new BatchControl { Filter = new() { MinBytes = 10 } });
            Expect(up[0].FilteredOut && up[1].State == State.Ready, "Filtered item blocked extraction");
            var hashed = Hash(keep);
            var lifted = Moves.Execute(up);
            Expect(lifted[0].FilteredOut && File.Exists(skip) && Hash(At("input/report.pdf")) == hashed &&
                !File.Exists(keep), "Filtered extraction changed excluded file");
            var noExt = Put("README", 0);
            var only = Moves.PreviewSteps([noExt, files[0]], [new(NamingRule.FixedName, "文档")],
                control: new BatchControl { Filter = new() { Extensions = "-", MaxBytes = 0 } });
            Expect(only[0].Destination == At("文档/README") && only[1].FilteredOut, "No-extension filter");
            using (File.Open(files[1], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var early = new BatchControl { Filter = new() { Extensions = "mp4" } };
                Expect(Moves.Preview([files[1]], control: early).Single().FilteredOut && early.Attempts == 0,
                    "Excluded filename reached drive");
            }
            var changed = Moves.Preview([files[0]], control: new BatchControl { Filter = filters });
            File.AppendAllText(files[0], "changed after preview");
            Expect(Moves.Execute(changed).Single().State == State.Skipped && File.Exists(files[0]), "Stale filter preview");
            Console.WriteLine("PASS early filename filtering, merge and extraction filters, zero bytes, stale preview blocked");

            foreach (var invalid in new FileFilter[] { new() { Extensions = " , ;" }, new() { MinBytes = -1 },
                new() { MinBytes = 4, MaxBytes = 3 }, new() { Extensions = "bad/name" }, new() { Pattern = "[" },
                new() { ExcludePattern = @"(?<=a)b" }, new() { Keywords = "a\nb" },
                new() { ModifiedFrom = new(2025, 1, 2), ModifiedThrough = new(2025, 1, 1) } })
                Reject(invalid.Validate);
            Reject(() => Moves.ValidateSteps([new(NamingRule.FixedName, "..")]));
            Reject(() => Moves.ValidateSteps([new(NamingRule.Prepend, @"a\")]));
            Reject(() => Moves.ValidateSteps([new(NamingRule.Append, "a"), new(NamingRule.Sidecars)]));
            Reject(() => Moves.ValidateSteps(Enumerable.Repeat(new NamingStep(NamingRule.Append, "x"), 13).ToArray()));
            var unsafeName = Moves.PreviewSteps([files[0]], [new(NamingRule.FixedName, "CO"), new(NamingRule.Append, "N")]);
            Expect(unsafeName.Single().State == State.Skipped, "Composed a reserved folder name");
            var order = Moves.PreviewSteps([files[0]], [new(NamingRule.Match, "AB-12"), new(NamingRule.RemoveText, "[4K]")]);
            Expect(order.Single().State == State.Skipped && order[0].Reason.Contains('2'), "Rule order lost");
            Console.WriteLine("PASS invalid filters, step bounds, unsafe names and unmatched steps rejected");
            using var user = MenuChecks.OpenPrivate(root.FullName);
            var library = new RuleLibrary(user);
            library.Load();
            var stale = new RuleLibrary(user);
            stale.Load();
            var example = new RuleSet("Trip 2025", chain, filters);
            library.Save(example);
            using (var key = user.OpenSubKey(ClassicMenu.Preferences))
            {
                if (key?.GetValue("SavedRules") is not byte[] protectedRules ||
                    protectedRules.AsSpan().IndexOf("Trip 2025"u8) >= 0) throw new Exception("Plaintext rules");
            }
            try { stale.Save(example with { Name = "Other" }); throw new Exception("Lost edit"); }
            catch (InvalidOperationException) { }
            stale.Load();
            Expect(stale.Saved.Single().Steps.SequenceEqual(chain) && stale.Saved[0].Filter == filters, "Reloaded rules differ");
            Reject(() => library.Save(example with { Name = "TRIP 2025" }));
            library.Save(example with { Name = "Trip 2026" }, 0);
            library.Save(RuleSet.Presets(false)[2]);
            var export = At("rules.json");
            RuleLibrary.Export(export, library.Saved);
            var exported = File.ReadAllText(export);
            Expect(exported.Contains("Trip 2026") && exported.Contains("片单") && !exported.Contains(root.Name), "Export contains unexpected data");
            Reject(() => RuleLibrary.Export(At("wrong.txt"), [example]));
            Reject(() => RuleLibrary.Export(At("existing.txt:stream.json"), [example]));
            try { RuleLibrary.Export(export, [example]); throw new Exception("Rules overwritten"); }
            catch (IOException) { }
            Expect(File.ReadAllText(export) == exported, "Export collision damaged file");
            Reject(() => library.Import(export));
            library.Remove(0);
            library.Remove(0);
            Expect(library.Import(export) == 2 && library.Saved[0].Name == "Trip 2026" &&
                library.Saved[0].Filter == filters, "Import failed");
            foreach (string malformed in new[]{ exported.Replace("\"version\": 1", "\"version\": 7"),
                exported.Replace("\"version\": 1", "\"version\": 1, \"version\": 1"),
                exported.Replace("\"version\": 1", "\"version\": 1, \"script\": \"no\""),
                exported.Replace("\"Pictures\"", "\"..\""), "{\"version\":1,\"rules\":[null]}",
                "{}", new string('x', 512 * 1024 + 1) })
            {
                File.WriteAllText(At("bad.json"), malformed);
                try { library.Import(At("bad.json")); throw new Exception("Invalid import"); }
                catch (Exception ex) when (ex is ArgumentException or InvalidDataException or System.Text.Json.JsonException) { }
                library.Load();
                Expect(library.Saved.Length == 2 && library.Saved[0].Steps.SequenceEqual(chain), "Invalid import changed rules");
            }
            foreach (bool zh in new[] { true, false })
            {
                var presets = RuleSet.Presets(zh);
                var sample = new[] { files[0], files[1], files[10], skip };
                for (int i = 0; i < presets.Length; i++)
                {
                    var preset = presets[i];
                    preset.Validate();
                    var result = Moves.PreviewSteps(sample, preset.Steps, control: new BatchControl { Filter = preset.Filter });
                    Expect(result[i].State == State.Ready && result.Count(row => row.State == State.Ready) == (i == 0 ? 3 : 1),
                        "Unexpected preset: " + preset.Name);
                }
            }
            Console.WriteLine("PASS rule library encryption, edit, stale writes, import and export, reject unsafe JSON, four bilingual presets");
            Expect(library.Import(Path.Combine(AppContext.BaseDirectory, "example-rules.json")) == 3, "Bundled rule import");
            var samples = new[] { Put("example/AB-123.v2.mp4"), Put("example/AB-123.v2.zh.srt"),
                Put("example/AB-123 trailer.mp4"), Put("example/Trip_01.jpg"), Put("example/Trip_thumb.jpg"),
                Put("example/年度报告.pdf"), Put("example/report draft.docx") };
            string[][] targets = [["Film AB-123/AB-123.v2.mp4", "Film AB-123/AB-123.v2.zh.srt"],
                ["Trip Album/Trip_01.jpg"], ["Reports/年度报告.pdf"]];
            for (int i = 0; i < targets.Length; i++)
            {
                var preset = library.Saved[i + 2];
                var demo = Moves.PreviewSteps(samples, preset.Steps, control: new() { Filter = preset.Filter });
                Expect(demo.Where(row => row.State == State.Ready).Select(row => row.Destination)
                    .SequenceEqual(targets[i].Select(path => At("example/" + path))), "Bundled example destinations");
            }
            Console.WriteLine("PASS bundled ruleset imports and previews the documented destinations");

            var bulk = Enumerable.Range(0, 1000).Select(n => Put($"bulk/{n:D4}" + (n % 10 == 0 ? ".jpg" : ".tmp"))).ToArray();
            var hashes = bulk.ToDictionary(p => p, Hash);
            var images = RuleSet.Presets(false)[2];
            var inspect = new BatchControl { Filter = images.Filter };
            var imagePlan = Moves.PreviewSteps(bulk, images.Steps, control: inspect);
            Expect(inspect.Attempts == 100 && imagePlan.Count(i => i.FilteredOut) == 900 &&
                imagePlan.Count(i => i.State == State.Ready) == 100, "Bulk filter did unnecessary metadata checks");
            var history = new History(At("bulk-history"));
            var journal = new History.Checkpoints(history, user, false, MoveKind.Separate);
            var moving = new BatchControl();
            var results = Moves.Execute(imagePlan, control: moving, progress: n =>
            {
                if (moving.ResultAt(n - 1)?.Receipt is { } receipt) journal.Add(receipt);
            });
            Expect(moving.Attempts == 100 && history.Load() is { Interrupted: true, Records.Length: >= 69 and <= 100 } &&
                results.All(i => i.FilteredOut ? Hash(i.Source) == hashes[i.Source] :
                    i.State == State.Moved && Hash(i.Destination) == hashes[i.Source]), "Bulk move or checkpoint mismatch");
            history.SaveResults(results, null, user, journal);
            var stored = history.Load()!;
            Expect(stored.Records.Length == 100 && !stored.Interrupted && history.Search(".tmp").Entries.Length == 0,
                "Filtered files entered the history");
            var returned = Moves.Execute(Moves.PreviewUndo(stored.Records));
            history.SaveResults(returned, stored, user);
            Expect(history.Search("").Entries.Single() is { Pending: 0, Restored: 100 } &&
                Directory.EnumerateFiles(At("bulk"), "*", SearchOption.AllDirectories).Count() == 1000 &&
                hashes.All(pair => Hash(pair.Key) == pair.Value), "Bulk restoration mismatch");
            Console.WriteLine("PASS 1000 selected names, 100 inspected files, 900 exclusions, saved history and all hashes restored");
        }
        finally { root.Delete(true); }
    }
}
