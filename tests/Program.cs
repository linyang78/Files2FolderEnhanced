using Files2Folder;
using System.Diagnostics;
using System.Security.Cryptography;

if (args is ["--selection" or "--folder-selection", _]) { ShellChecks.Receive(args); return; }
if (args is ["--shell", var folder]) { ShellChecks.Test(folder); return; }
if (args is ["--paced"]) { PacedRun.Test(); return; }
if (args is ["--layout"]) { LayoutChecks.Test(); return; }
if (args is ["--headless"]) Console.WriteLine("Headless run: window interaction and layout tests excluded.");
else
{
    if (args is not ([] or ["--ui"])) throw new ArgumentException("Unknown test option");
    MainForm.CheckInteraction();
    if (args is ["--ui"]) return;
    LayoutChecks.Test();
}
MenuChecks.Test();
ShellChecks.CheckInvalidInput();
BatchChecks.Test();
UndoChecks.Test();
HistoryChecks.Test();
BatchHistoryChecks.Test();
RuleChecks.Test();

static void Expect(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

var root = Directory.CreateTempSubdirectory("F2F-");
try
{
    string At(string relative) => Path.Combine(root.FullName, relative.Replace('/', '\\'));
    string Put(string relative)
    {
        string path = At(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, relative + Guid.NewGuid());
        return path;
    }

    Dictionary<string, string> Snapshot() => Directory.EnumerateFiles(root.FullName, "*",
        new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false }).ToDictionary(p => p, p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));

    void Verify(string title, IReadOnlyList<Item> plan, params (string from, string to)[] moves)
    {
        var expected = Snapshot();
        foreach (var (from, to) in moves)
        {
            expected.Add(At(to), expected[At(from)]);
            expected.Remove(At(from));
        }
        var results = Moves.Execute(plan);
        Expect(results.Count == plan.Count && results.Count(i => i.State == State.Moved) == moves.Length &&
            results.All(i => i.State is State.Moved or State.Skipped), title + string.Join("\n", results.Take(5)));
        var actual = Snapshot();
        Expect(actual.Count == expected.Count && expected.All(p => actual[p.Key] == p.Value), title);
        Console.WriteLine($"PASS {title}, {actual.Count} files verified");
    }

    IReadOnlyList<Item> Select(params string[] files) => Moves.Preview(files.Select(Put));
    Verify("single", Select("A.mp4"), ("A.mp4", "A/A.mp4"));
    Put("set/B.mp4");
    Verify("partial selection", Select("set/A.mp4", "set/C.mp4"),
        ("set/A.mp4", "set/A/A.mp4"), ("set/C.mp4", "set/C/C.mp4"));
    Verify("three", Select("t/A.mp4", "t/B.mp4", "t/C.mp4"),
        ("t/A.mp4","t/A/A.mp4"), ("t/B.mp4","t/B/B.mp4"), ("t/C.mp4","t/C/C.mp4"));
    Verify("switch parent", Select("p/a.txt", "q/a.txt", "p/b.txt"),
        ("p/a.txt","p/a/a.txt"), ("q/a.txt","q/a/a.txt"), ("p/b.txt","p/b/b.txt"));
    string[] siblings = [Put("held/set/a.txt"), Put("held/set/b.txt")];
    var pinned = Moves.Preview(siblings, progress: n =>
    {
        if (n != 1) return;
        foreach (string directory in new[] { "held", "held/set" })
        {
            try { Directory.Move(At(directory), At("substitute")); throw new Exception("Ancestor was not pinned"); }
            catch (IOException ex) when ((ex.HResult & 0xffff) == 32) { }
        }
    });
    Directory.Move(At("held"), At("released"));
    Directory.Move(At("released"), At("held"));
    Verify("pinned ancestors released after preview", pinned,
        ("held/set/a.txt","held/set/a/a.txt"), ("held/set/b.txt","held/set/b/b.txt"));
    Put("同 名[1]🎞.v2/keep");
    Verify("unicode, reuse, shared stem", Select("同 名[1]🎞.v2.mp4", "同 名[1]🎞.v2.srt"),
        ("同 名[1]🎞.v2.mp4","同 名[1]🎞.v2/同 名[1]🎞.v2.mp4"),
        ("同 名[1]🎞.v2.srt","同 名[1]🎞.v2/同 名[1]🎞.v2.srt"));
    string deep = new string('d', 140) + "/" + new string('e', 130);
    Verify("long", Select(deep + "/x.dat"), (deep + "/x.dat",deep + "/x/x.dat"));
    string wide = new string('长', 120) + " 🎞";
    Verify("rename buffer grows and shrinks across Unicode paths",
        Select("reuse/start.txt", $"reuse/{wide}.mkv", "reuse/z.srt", "reuse/图 [2].png"),
        ("reuse/start.txt", "reuse/start/start.txt"), ($"reuse/{wide}.mkv", $"reuse/{wide}/{wide}.mkv"),
        ("reuse/z.srt", "reuse/z/z.srt"), ("reuse/图 [2].png", "reuse/图 [2]/图 [2].png"));
    Put("exists/exists.mp4");
    Put("blocked");
    Verify("conflicts", Select("exists.mp4","blocked.dat","noext",".gitignore"));
    Verify("bad input", Moves.Preview([At("missing"), At("set"), At("CON.txt"), @"C:\..\x.txt",
        "x.txt", At("x:ads"), At("trailing .txt"), At("LPT¹.txt")]));
    var namesToReject = new[] { "CoN.txt", "nUl.config", "cOnIn$.log", "ConOut$.data", "Com4.bin", "lpt².txt",
        "prn .cfg", "aUx.v2.avi", "a*.txt", "test?.srt", @"bad.\x.txt", @"bad \x.mp4", "\ud800.txt", "\udc00.txt", "a.\ud800" };
    foreach (string invalid in namesToReject)
    {
        var reason = Moves.Preview([Path.Combine(root.FullName, invalid)]).Single();
        Expect(reason.State == State.Skipped && reason.Reason.Contains(" / "), "name validation: " + invalid);
    }
    Console.WriteLine("PASS reserved names, unsafe components and invalid surrogate pairs");
    var race = Select("race.mov");
    Put("race/race.mov");
    Verify("concurrent destination", race);
    var swap = Select("swap.mov");
    File.Move(At("swap.mov"), At("swapped"));
    Put("swap.mov");
    Verify("source replaced", swap);
    string edited = Put("edited.txt");
    var editedPlan = Moves.Preview([edited]);
    var savedWrite = File.GetLastWriteTimeUtc(edited);
    Thread.Sleep(20);
    var content = File.ReadAllBytes(edited);
    content[^1] ^= 1;
    File.WriteAllBytes(edited, content);
    File.SetLastWriteTimeUtc(edited, savedWrite);
    Verify("same-length edit with restored modification time after preview", editedPlan);
    string unique = Put("unique.txt");
    Verify("duplicate", Moves.Preview([unique, unique]), ("unique.txt","unique/unique.txt"));

    var related = new[] { Put("media/Film.mp4"), Put("media/Film.v2.mkv"), Put("media/Film.v2.zh-Hans.srt"),
        Put("media/Film.v2.eng.forced.ass"), Put("media/Film.cover.jpg"), Put("other/Film.zh.srt") };
    Put("other/Film.mp4");
    Put("media/Film.fr.srt");
    Verify("selected sidecars use the longest video stem in their own folder", Moves.PreviewRule(related, NamingRule.Sidecars, ""),
        ("media/Film.mp4", "media/Film/Film.mp4"), ("media/Film.v2.mkv", "media/Film.v2/Film.v2.mkv"),
        ("media/Film.v2.zh-Hans.srt", "media/Film.v2/Film.v2.zh-Hans.srt"),
        ("media/Film.v2.eng.forced.ass", "media/Film.v2/Film.v2.eng.forced.ass"),
        ("media/Film.cover.jpg", "media/Film/Film.cover.jpg"), ("other/Film.zh.srt", "other/Film.zh/Film.zh.srt"));
    Verify("prefix includes matching files only", Moves.PreviewRule(
        [Put("prefix/旅程_01.txt"), Put("prefix/旅程_02.txt"), Put("prefix/leave.txt"), Put("prefix/_empty.txt")],
        NamingRule.Prefix, "_"), ("prefix/旅程_01.txt","prefix/旅程/旅程_01.txt"),
        ("prefix/旅程_02.txt","prefix/旅程/旅程_02.txt"));
    Verify("remove literal from folder only", Moves.PreviewRule([Put("label/Film [4K].mp4"), Put("label/untagged.txt")],
        NamingRule.RemoveText, "[4K]"), ("label/Film [4K].mp4", "label/Film/Film [4K].mp4"));
    Verify("regex match, unsafe resulting folder rejected", Moves.PreviewRule(
        [Put("rx/AB-12 preview.jpg"), Put("rx/CON sample.jpg"), Put("rx/no-match.txt")],
        NamingRule.Match, @"^[A-Z]+(-\d+)?"), ("rx/AB-12 preview.jpg", "rx/AB-12/AB-12 preview.jpg"));
    foreach (string pattern in new[] { "", "[", @"(.)\1", "^", new string('x', 256) })
        Expect(Moves.PreviewRule([At("rx/CON sample.jpg")], NamingRule.Match, pattern).Single().State == State.Skipped,
            "bad regex accepted");
    Console.WriteLine("PASS empty, invalid, unsupported and overlong patterns");

    string[] from = [Put("merge/甲.v2.mp4"), Put("merge/B [1].srt"), Put("merge/README")];
    Put("merge/unselected.txt");
    var group = Moves.PreviewMerge([.. from, from[0]], "新建 [合集].v1");
    Expect(!Directory.Exists(At("merge/新建 [合集].v1")) && group[^1].State == State.Skipped &&
        group.Take(3).All(i => i.State == State.Ready), "merge preview must not create anything");
    Verify("merge selected files, preserve names and skip duplicate", group,
        ("merge/甲.v2.mp4", "merge/新建 [合集].v1/甲.v2.mp4"),
        ("merge/B [1].srt", "merge/新建 [合集].v1/B [1].srt"),
        ("merge/README", "merge/新建 [合集].v1/README"));

    string[] pair = [Put("group/test-a.txt"), Put("group/test-b.txt")];
    var mixed = Moves.PreviewMerge([pair[0], Put("different/test-b.txt")], "reject");
    Expect(mixed.All(i => i.State == State.Skipped && i.Reason.Contains("one folder")), "mixed merge");
    Verify("mixed parents rejected as a batch", mixed);
    Put("group/existing/keep.txt");
    Put("group/occupied");
    foreach (string name in new[] { "", " ", ".", "..", @"..\other", "a/b", @"Z:\folder", "NUL.txt",
        "trailing.", "trailing ", "x:stream", new string('x', 256), "existing", "occupied" })
    {
        var invalid = Moves.PreviewMerge(pair, name);
        Expect(invalid.Count == pair.Length && invalid.All(i => i.State == State.Skipped && i.Reason.Length > 0),
            "unsafe merge name: " + name);
    }
    Console.WriteLine("PASS merge refuses invalid names and occupied destinations");
    var raced = Moves.PreviewMerge(pair, "claimed");
    Put("group/claimed/keep.txt");
    Verify("new folder claimed after preview", raced);
    var again = Moves.PreviewMerge(pair, "claimed");
    Expect(again.All(i => i.State == State.Skipped), "existing merge folder reused");

    var replaced = Moves.PreviewMerge(pair, "new");
    var previous = Snapshot();
    var partial = Moves.Execute(replaced, progress: n =>
    {
        if (n != 1) return;
        Directory.Move(At("group/new"), At("group/moved"));
        Directory.CreateDirectory(At("group/new"));
    }, delayMs: 100);
    var current = Snapshot();
    Expect(partial[0].State == State.Moved && partial[1].State == State.Skipped &&
        previous.Count == current.Count && previous[pair[0]] == current[At("group/moved/test-a.txt")] &&
        previous[pair[1]] == current[pair[1]] && !Directory.EnumerateFileSystemEntries(At("group/new")).Any(),
        "merge must reject a substituted directory");
    Console.WriteLine("PASS merge folder replaced between paced moves");

    string[] cancellable = [Put("paced-merge/x.txt"), Put("paced-merge/y.txt"), Put("paced-merge/z.txt")];
    using var groupStop = new CancellationTokenSource();
    previous = Snapshot();
    var groupResult = Moves.Execute(Moves.PreviewMerge(cancellable, "together"), groupStop.Token,
        n => { if (n == 2) groupStop.CancelAfter(50); }, delayMs: 150);
    current = Snapshot();
    Expect(groupResult.Select(i => i.State).SequenceEqual([State.Moved, State.Moved, State.Cancelled]) &&
        previous.Count == current.Count && previous[cancellable[0]] == current[At("paced-merge/together/x.txt")] &&
        previous[cancellable[1]] == current[At("paced-merge/together/y.txt")] &&
        previous[cancellable[2]] == current[cancellable[2]], "merge cancellation");
    Console.WriteLine("PASS cancel a paced merge after two files");

    string[] waiting = [Put("interleaved/a.txt"), Put("interleaved/b.txt"), Put("interleaved/c.txt")];
    previous = Snapshot();
    string? intruderHash = null;
    var interleaved = Moves.Execute(Moves.PreviewMerge(waiting, "album"), progress: n =>
    {
        if (n == 1)
        {
            var intruder = Put("interleaved/album/b.txt");
            intruderHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(intruder)));
        }
    });
    current = Snapshot();
    Expect(interleaved.Select(i => i.State).SequenceEqual([State.Moved, State.Skipped, State.Moved]) &&
        current.Count == previous.Count + 1 && current[At("interleaved/album/b.txt")] == intruderHash &&
        current[At("interleaved/album/a.txt")] == previous[waiting[0]] && current[waiting[1]] == previous[waiting[1]] &&
        current[At("interleaved/album/c.txt")] == previous[waiting[2]], "merge collision during execution");
    Console.WriteLine("PASS merge preserves both versions of a late conflict and continues");

    var locked = Select("busy.txt", "free.txt");
    var before = Snapshot();
    using (File.Open(At("busy.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        var r = Moves.Execute(locked);
        Expect(r[0].State == State.Failed && r[1].State == State.Moved, "partial failure");
    }
    var after = Snapshot();
    Expect(before.Count == after.Count && before[At("busy.txt")] == after[At("busy.txt")] &&
        before[At("free.txt")] == after[At("free/free.txt")], "locked hashes");
    Console.WriteLine("PASS locked and partial failure");
    using var token = new CancellationTokenSource();
    var cancel = Select("one.dat", "two.dat");
    before = Snapshot();
    var stopped = Moves.Execute(cancel, token.Token, n => { if (n == 1) token.Cancel(); });
    after = Snapshot();
    Expect(stopped[0].State == State.Moved && stopped[1].State == State.Cancelled &&
        before.Count == after.Count && before[At("one.dat")] == after[At("one/one.dat")] &&
        before[At("two.dat")] == after[At("two.dat")], "cancel");
    Console.WriteLine("PASS cancellation");

    string first = Put("paced/first.txt"), second = Put("paced/second.txt"), third = Put("paced/third.txt");
    before = Snapshot();
    var timer = new Stopwatch();
    void CheckInterval(int n)
    {
        if (n == 1)
        {
            Directory.Move(At("paced"), At("unlocked"));
            Directory.Move(At("unlocked"), At("paced"));
            timer.Restart();
        }
        if (n == 3) Expect(timer.ElapsedMilliseconds >= 120, "items ran too close together");
    }
    var paced = Moves.Preview([first, first, second], progress: CheckInterval, delayMs: 160);
    var done = Moves.Execute(paced, progress: CheckInterval, delayMs: 160);
    Expect(done.Select(i => i.State).SequenceEqual([State.Moved, State.Skipped, State.Moved]), "paced results");
    after = Snapshot();
    Expect(after.Count == before.Count && before[first] == after[At("paced/first/first.txt")] &&
        before[second] == after[At("paced/second/second.txt")] && before[third] == after[third], "paced hashes");
    Console.WriteLine("PASS preview and move intervals, unlocked while waiting, duplicate skipped");

    string last = Put("paced/last.txt");
    before = Snapshot();
    using var previewStop = new CancellationTokenSource();
    try
    {
        Moves.Preview([third, last], previewStop.Token, n =>
        {
            if (n == 1) { timer.Restart(); previewStop.CancelAfter(50); }
        }, delayMs: 5000);
        throw new Exception("preview ignored cancellation");
    }
    catch (OperationCanceledException) { Expect(timer.ElapsedMilliseconds < 3000, "blocked preview"); }
    using var moveStop = new CancellationTokenSource();
    var interrupted = Moves.Execute(Moves.Preview([third, last]), moveStop.Token, n =>
    {
        if (n == 1) { timer.Restart(); moveStop.CancelAfter(50); }
    }, delayMs: 5000);
    Expect(timer.ElapsedMilliseconds < 3000 && interrupted[0].State == State.Moved &&
        interrupted[1].State == State.Cancelled && !Directory.Exists(At("paced/last")), "blocked move");
    after = Snapshot();
    Expect(after.Count == before.Count && before[third] == after[At("paced/third/third.txt")] &&
        before[last] == after[last], "cancel during delay hashes");
    Console.WriteLine("PASS interrupt preview and move waits, no pending folder created");

    foreach (int invalid in new[] { -1, 60001 })
    {
        try { Moves.Execute(Moves.Preview([last]), delayMs: invalid); throw new Exception("invalid delay"); }
        catch (ArgumentOutOfRangeException) { }
    }
    Expect(File.Exists(last), "invalid delay changed files");
    Console.WriteLine("PASS invalid delays rejected before execution");
    foreach (int n in new[] { 50, 100, 500 })
    {
        var names = Enumerable.Range(1, n).Select(i => $"batch{n}/{i}").ToArray();
        Verify($"batch {n}", Select(names.Select(s => s + ".txt").ToArray()),
            names.Select((s, i) => (s + ".txt", $"{s}/{i+1}.txt")).ToArray());
    }
    var album = Enumerable.Range(1, 500).Select(i => $"album/{i}.txt").ToArray();
    Verify("merge 500", Moves.PreviewMerge(album.Select(Put).ToArray(), "all"),
        album.Select((file, i) => (file, $"album/all/{i+1}.txt")).ToArray());
}
finally { root.Delete(true); }

