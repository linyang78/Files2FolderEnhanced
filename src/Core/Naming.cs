using System.Text.RegularExpressions;

namespace Files2Folder;

public enum NamingRule { FileStem, Sidecars, Prefix, RemoveText, Match, Prepend, Append, FixedName }
public sealed record NamingStep(NamingRule Rule, string Text = "");

public static partial class Moves
{
    internal static Regex CompilePattern(string text)
    {
        if (text.Length is < 1 or > 255 || !ValidUnicode(text))
            throw new ArgumentException("Enter a pattern of 1–255 characters / 正则表达式长度应为 1 至 255 个字符");
        try
        {
            return new Regex(text, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
                TimeSpan.FromMilliseconds(100));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new ArgumentException("Invalid or unsupported pattern / 正则表达式无效或不受支持", ex);
        }
    }

    public static IReadOnlyList<Item> PreviewRule(IReadOnlyList<string> paths, NamingRule rule, string text,
        CancellationToken stop = default, Action<int>? progress = null, int delayMs = 0, BatchControl? control = null) =>
        rule == NamingRule.FileStem ? Preview(paths, stop, progress, delayMs, control)
        : PreviewSteps(paths, [new(rule, rule == NamingRule.Sidecars ? "" : text)], stop, progress, delayMs, control);

    public static void ValidateSteps(IReadOnlyList<NamingStep> steps) => CompileSteps(steps);

    public static IReadOnlyList<Item> PreviewSteps(IReadOnlyList<string> paths, IReadOnlyList<NamingStep> steps,
        CancellationToken stop = default, Action<int>? progress = null, int delayMs = 0, BatchControl? control = null)
    {
        stop.ThrowIfCancellationRequested();
        if (steps.Count == 0) return Preview(paths, stop, progress, delayMs, control);
        Regex?[] patterns;
        try { patterns = CompileSteps(steps); }
        catch (ArgumentException ex)
        {
            return paths.Select(path => new Item(path) { State = State.Skipped, Reason = ex.Message }).ToArray();
        }
        var sidecars = steps[0].Rule == NamingRule.Sidecars ? SidecarStems(paths, stop) : null;
        return BuildPlan(paths, null, stop, progress, delayMs, control, path =>
        {
            string stem = sidecars?.Invoke(path) ?? Path.GetFileNameWithoutExtension(path);
            for (int i = 0; i < steps.Count; i++)
            {
                var (rule, text) = steps[i];
                switch (rule)
                {
                    case NamingRule.FixedName: stem = text; break;
                    case NamingRule.Prepend: stem = text + stem; break;
                    case NamingRule.Append: stem += text; break;
                    case NamingRule.Prefix:
                    case NamingRule.RemoveText:
                        int index = stem.IndexOf(text, StringComparison.Ordinal);
                        if (index < 0) throw NoMatch(i);
                        stem = (rule == NamingRule.Prefix ? stem[..index] : stem.Replace(text, "", StringComparison.Ordinal)).Trim();
                        break;
                    case NamingRule.Match:
                        try
                        {
                            var match = patterns[i]!.Match(stem);
                            if (match.Length == 0) throw NoMatch(i);
                            stem = match.Value.Trim();
                        }
                        catch (RegexMatchTimeoutException) { throw new Skip("Pattern timed out / 正则匹配超时"); }
                        break;
                }
            }
            return stem;
        });
    }

    private static Skip NoMatch(int index) => new($"No match at step {index + 1} / 第 {index + 1} 步未匹配");

    private static Regex?[] CompileSteps(IReadOnlyList<NamingStep> steps)
    {
        if (steps.Count > 12) throw new ArgumentException("Limit of 12 steps / 最多 12 个步骤");
        var patterns = new Regex?[steps.Count];
        for (int i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step == null || !Enum.IsDefined(step.Rule) || step.Text is null or { Length: > 255 } ||
                !ValidUnicode(step.Text) || step.Text.Any(char.IsControl))
                throw new ArgumentException("Invalid rule or text / 规则或参数无效");
            if (i != 0 && step.Rule is NamingRule.Sidecars or NamingRule.FileStem or NamingRule.FixedName)
                throw new ArgumentException("Choose a starting name only in step 1 / 初始命名方式只能放在第一步");
            bool takesText = step.Rule is not (NamingRule.FileStem or NamingRule.Sidecars);
            if (takesText != (step.Text.Length != 0))
                throw new ArgumentException($"Check the text in step {i + 1} / 请检查第 {i + 1} 步的参数");
            if (step.Rule == NamingRule.Match) patterns[i] = CompilePattern(step.Text);
            if (step.Rule == NamingRule.FixedName)
            {
                try { CheckName(step.Text); }
                catch (Skip ex) { throw new ArgumentException(ex.Message, ex); }
            }
            if (step.Rule is NamingRule.Append or NamingRule.Prepend && step.Text.AsSpan().ContainsAny(InvalidNameChars))
                throw new ArgumentException("Invalid folder name characters / 文件夹名称含非法字符");
        }
        return patterns;
    }

    private static Func<string, string> SidecarStems(IReadOnlyList<string> paths, CancellationToken stop)
    {
        var videos = new HashSet<(string? Parent, string Stem)>();
        foreach (string path in paths)
        {
            stop.ThrowIfCancellationRequested();
            if (Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".mkv" or ".avi" or ".mov" or
                ".m4v" or ".wmv" or ".ts" or ".m2ts" or ".webm" or ".mpg" or ".mpeg" or ".flv")
                videos.Add((Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path)));
        }
        return path =>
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
        };
    }
}
