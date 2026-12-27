using System.Text.RegularExpressions;

namespace Files2Folder;

public enum NamingRule { FileStem, Sidecars, Prefix, RemoveText, Match }

public static partial class Moves
{
    public static IReadOnlyList<Item> PreviewRule(IReadOnlyList<string> paths, NamingRule rule, string text,
        CancellationToken stop = default, Action<int>? progress = null, int delayMs = 0, BatchControl? control = null)
    {
        if (rule == NamingRule.FileStem) return Preview(paths, stop, progress, delayMs, control);
        stop.ThrowIfCancellationRequested();
        IReadOnlyList<Item> Reject(string reason) =>
            paths.Select(path => new Item(path) { State = State.Skipped, Reason = reason }).ToArray();
        if (rule == NamingRule.Sidecars)
        {
            var videos = new HashSet<(string? Parent, string Stem)>();
            foreach (string path in paths)
            {
                stop.ThrowIfCancellationRequested();
                if (Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".mkv" or ".avi" or ".mov" or
                    ".m4v" or ".wmv" or ".ts" or ".m2ts" or ".webm" or ".mpg" or ".mpeg" or ".flv")
                    videos.Add((Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path)));
            }
            return BuildPlan(paths, null, stop, progress, delayMs, control, path =>
            {
                string stem = Path.GetFileNameWithoutExtension(path);
                if (Path.GetExtension(path).ToLowerInvariant() is ".srt" or ".ass" or ".ssa" or ".vtt" or
                    ".sup" or ".sub" or ".idx" or ".nfo" or ".png" or ".jpg" or ".jpeg" or ".webp")
                {
                    var parent = Path.GetDirectoryName(path);
                    // Prefer the longest selected stem, including an exact match, in this folder only.
                    var prefix = stem;
                    while (prefix.Length > 0)
                    {
                        if (videos.Contains((parent, prefix))) return prefix;
                        int dot = prefix.LastIndexOf('.');
                        if (dot <= 0) break;
                        prefix = prefix[..dot];
                    }
                }
                return stem;
            });
        }
        if (!Enum.IsDefined(rule) || string.IsNullOrEmpty(text) || text.Length > 255 || !ValidUnicode(text))
            return Reject("Invalid rule text / 规则内容无效，请输入 1 至 255 个字符");

        Regex? pattern = null;
        if (rule == NamingRule.Match)
        {
            try
            {
                pattern = new Regex(text, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
                    TimeSpan.FromMilliseconds(100));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                return Reject("Invalid or unsupported pattern / 正则表达式无效或不受支持");
            }
        }
        return BuildPlan(paths, null, stop, progress, delayMs, control, path =>
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            if (pattern != null)
            {
                try
                {
                    var match = pattern.Match(stem);
                    if (match.Length > 0) return match.Value.Trim();
                }
                catch (RegexMatchTimeoutException) { throw new Skip("Pattern timed out / 正则匹配超时"); }
            }
            else
            {
                int index = stem.IndexOf(text, StringComparison.Ordinal);
                if (index >= 0)
                    return (rule == NamingRule.Prefix ? stem[..index] : stem.Replace(text, "", StringComparison.Ordinal)).Trim();
            }
            throw new Skip("No match / 文件主名未匹配规则");
        });
    }
}
