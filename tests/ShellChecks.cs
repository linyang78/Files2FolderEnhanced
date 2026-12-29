using System.Diagnostics;
using Files2Folder;

static class ShellChecks
{
    public static void CheckInvalidInput()
    {
        string file = Path.GetTempFileName();
        void Reject<T>(int count, int length, params byte[] data) where T : Exception
        {
            using (var writer = new BinaryWriter(File.Create(file)))
            {
                writer.Write(count);
                for (int i = 0; i < Math.Min(count, 1024); i++)
                {
                    writer.Write(length);
                    writer.Write(data);
                }
            }
            using var handle = File.OpenHandle(file);
            string value = handle.DangerousGetHandle().ToString();
            handle.SetHandleAsInvalid(); // Selection.Read owns the incoming handle.
            try { Selection.Read(value); throw new Exception("Invalid selection accepted"); }
            catch (T) { }
        }
        try
        {
            Reject<InvalidDataException>(100001, 1);
            Reject<InvalidDataException>(1, 32768);
            Reject<EndOfStreamException>(1, 2, 65, 0);
            Reject<System.Text.DecoderFallbackException>(1, 1, 0, 0xd8);
            Reject<InvalidDataException>(1, 1, 0, 0);
            Reject<InvalidDataException>(1024, 32767, System.Text.Encoding.Unicode.GetBytes(new string('a', 32767)));
            Console.WriteLine("PASS oversized, truncated and malformed selections rejected");
        }
        finally { File.Delete(file); }
    }

    public static void Receive(string[] args)
    {
        string root = Environment.GetEnvironmentVariable("F2F_PROBE") ?? throw new InvalidOperationException();
        var (paths, extract) = Selection.Parse(args);
        if (extract != (Environment.GetEnvironmentVariable("F2F_FOLDERS") == "1")) throw new Exception("Wrong action");
        File.WriteAllLines(Path.Combine(root, "sending"), paths);
        File.Move(Path.Combine(root, "sending"), Path.Combine(root, "received"));
    }

    public static void Test(string folder)
    {
        foreach (bool extract in new[] { false, true })
        foreach (int n in new[] { 1, 50, 100, 500 })
        {
            var dir = Directory.CreateTempSubdirectory("F2F-Selection-" + new string('x', 50));
            try
            {
                var paths = Enumerable.Range(0, n).Select(i => Path.Combine(dir.FullName,
                    extract ? $"中文 [folder] {i}" : $"中文 [file] {i}.txt")).ToArray();
                foreach (string path in paths)
                    if (extract) Directory.CreateDirectory(path);
                    else File.WriteAllText(path, "");
                var launch = new ProcessStartInfo(Path.GetFullPath(Path.Combine(folder, "Probe.exe")))
                {
                    ArgumentList = { dir.FullName, n.ToString() },
                    Environment = { ["F2F_PROBE"] = dir.FullName, ["F2F_FOLDERS"] = extract ? "1" : "0" }
                };
                if (extract) launch.ArgumentList.Add("folders");
                using var process = Process.Start(launch)!;
                if (!process.WaitForExit(30000)) throw new TimeoutException();
                if (process.ExitCode != 0) throw new Exception($"Probe failed: {process.ExitCode}");
                var received = File.ReadAllLines(Path.Combine(dir.FullName, "received"));
                if (!paths.SequenceEqual(received, StringComparer.OrdinalIgnoreCase) ||
                    !paths.Select(Path.GetFileName).SequenceEqual(received.Select(Path.GetFileName))) throw new Exception($"Selection mismatch {received.Length}: {paths[0]} vs {received.FirstOrDefault()}");
                Console.WriteLine($"PASS IShellItemArray {(extract ? "folders" : "files")} {n}, {paths.Sum(p => p.Length)} chars");
            }
            finally { dir.Delete(true); }
        }
    }
}


