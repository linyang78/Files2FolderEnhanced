using System.Text.RegularExpressions;

namespace Files2Folder;

public sealed record FileFilter
{
    public static FileFilter All { get; } = new();
    public string Extensions { get; init; } = "";
    public string ExcludeExtensions { get; init; } = "";
    public string Keywords { get; init; } = "";
    public string ExcludeKeywords { get; init; } = "";
    public string Pattern { get; init; } = "";
    public string ExcludePattern { get; init; } = "";
    public long? MinBytes { get; init; }
    public long? MaxBytes { get; init; }
    public DateOnly? ModifiedFrom { get; init; }
    public DateOnly? ModifiedThrough { get; init; }

    public void Validate() => Compile();

    internal Func<string, string?> Compile()
    {
        if (MinBytes is < 0 || MaxBytes is < 0 || MinBytes > MaxBytes || ModifiedFrom > ModifiedThrough)
            throw new ArgumentException("Invalid size or date range / 大小或日期范围无效");
        foreach (string value in new[] { Extensions, ExcludeExtensions, Keywords, ExcludeKeywords, Pattern, ExcludePattern })
            if (value is null or { Length: > 512 } || value.Any(char.IsControl) || !Moves.ValidUnicode(value))
                throw new ArgumentException("Invalid filter text / 筛选内容无效或过长");
        var allow = ExtensionSet(Extensions);
        var deny = ExtensionSet(ExcludeExtensions);
        var required = Terms(Keywords);
        var blocked = Terms(ExcludeKeywords);
        Regex? include = Pattern.Length == 0 ? null : Moves.CompilePattern(Pattern);
        Regex? exclude = ExcludePattern.Length == 0 ? null : Moves.CompilePattern(ExcludePattern);
        return name =>
        {
            var extension = Path.GetExtension(name);
            try
            {
                if (deny.Contains(extension)) return "Extension blocked / 扩展名已排除";
                if (allow.Count > 0 && !allow.Contains(extension)) return "Extension not included / 扩展名未列入包含范围";
                if (ContainsAny(name, blocked)) return "Blocked keyword / 包含排除关键词";
                if (required.Length > 0 && !ContainsAny(name, required)) return "No required keyword / 未命中包含关键词";
                if (exclude?.IsMatch(name) == true) return "Blocked by regex / 命中排除正则";
                if (include?.IsMatch(name) == false) return "No regex match / 未命中包含正则";
                return null;
            }
            catch (RegexMatchTimeoutException) { throw new Skip("Pattern timed out / 正则匹配超时"); }
        };
    }

    private static bool ContainsAny(string name, string[] terms)
    {
        foreach (var term in terms)
            if (name.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string[] Terms(string value)
    {
        var terms = value.Split([',', ';', '，', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0 && value.Length > 0)
            throw new ArgumentException("Enter at least one filter value / 筛选条件不能为空白或分隔符");
        return terms;
    }

    private static HashSet<string> ExtensionSet(string list)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in Terms(list))
        {
            if (raw == "-") { result.Add(""); continue; }
            var ext = raw.StartsWith("*.", StringComparison.Ordinal) ? raw[2..] : raw.StartsWith('.') ? raw[1..] : raw;
            if (ext.Length is 0 or > 254 || ext.Contains('.') || ext.Any(char.IsWhiteSpace) ||
                ext.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("Use final extensions such as mp4, jpg or - for no extension / 请填最后一个扩展名，无扩展名填 -");
            result.Add("." + ext);
        }
        return result;
    }

    internal string? Rejection(Identity file)
    {
        if (MinBytes is long min && file.Size < (ulong)min) return "Below minimum size / 小于最小文件大小";
        if (MaxBytes is long max && file.Size > (ulong)max) return "Above maximum size / 超过最大文件大小";
        if (ModifiedFrom == null && ModifiedThrough == null) return null;
        const string missing = "No modification date / 无法读取修改日期";
        if (file.Written is 0 or > long.MaxValue) return missing;
        try
        {
            var localDate = DateOnly.FromDateTime(DateTime.FromFileTime((long)file.Written));
            if (localDate < ModifiedFrom) return "Before start date / 修改时间早于起始日期";
            if (localDate > ModifiedThrough) return "After end date / 修改时间晚于截止日期";
            return null;
        }
        catch (ArgumentOutOfRangeException) { return missing; }
    }
}
