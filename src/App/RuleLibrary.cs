using System.Security.Cryptography;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Microsoft.Win32;

namespace Files2Folder;

internal sealed record RuleSet(string Name, NamingStep[] Steps, FileFilter Filter)
{
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 64 || Name != Name.Trim() ||
            Name.Any(char.IsControl) || Steps == null || Filter == null)
            throw new ArgumentException("Use a name of 1–64 characters and define steps and filters. / 请输入 1 至 64 字的名称并提供步骤与筛选条件。");
        Moves.ValidateSteps(Steps);
        Filter.Validate();
        if (Filter.ModifiedFrom?.Year is < 1753 or > 9998 || Filter.ModifiedThrough?.Year is < 1753 or > 9998)
            throw new ArgumentException("Choose a date between 1753 and 9998. / 日期范围应在 1753 至 9998 年内。");
    }

    internal static long? Bytes(string text, int unit)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        if (unit is < 0 or > 3 || !decimal.TryParse(text, style, CultureInfo.CurrentCulture, out var value) &&
            !decimal.TryParse(text, style, CultureInfo.InvariantCulture, out value) ||
            value > (decimal)long.MaxValue / (1L << (unit * 10)))
            throw new ArgumentException("Check the file size and unit. / 请检查文件大小和单位。");
        return (long)decimal.Round(value * (1L << (unit * 10)), MidpointRounding.AwayFromZero);
    }

    internal static RuleSet[] Presets(bool chinese) =>
    [
        new(chinese ? "影视与关联文件" : "Films and sidecars", [new(NamingRule.Sidecars)],
            new() { Extensions = "mp4,mkv,avi,mov,m4v,wmv,ts,m2ts,webm,mpg,mpeg,flv,srt,ass,ssa,vtt,sup,sub,idx,nfo,png,jpg,jpeg,webp" }),
        new(chinese ? "字幕" : "Subtitles", [new(NamingRule.FixedName, chinese ? "字幕" : "Subtitles")],
            new() { Extensions = "srt,ass,ssa,vtt,sup,sub,idx" }),
        new(chinese ? "图片" : "Pictures", [new(NamingRule.FixedName, chinese ? "图片" : "Pictures")],
            new() { Extensions = "jpg,jpeg,png,webp,heic,heif,avif,gif,bmp,tif,tiff,svg" }),
        new(chinese ? "文档" : "Documents", [new(NamingRule.FixedName, chinese ? "文档" : "Documents")],
            new() { Extensions = "pdf,doc,docx,xls,xlsx,ppt,pptx,odt,ods,odp,txt,md,rtf,csv" })
    ];
}

internal sealed class RuleLibrary(RegistryKey user)
{
    private const string Key = "SavedRules";
    private const int Limit = 512 * 1024;
    private sealed record Document(int Version, RuleSet[] Rules);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<NamingRule>(allowIntegerValues: false) }
    };
    private byte[] original = [];
    internal RuleSet[] Saved { get; private set; } = [];

    private static void Validate(RuleSet[] rules)
    {
        if (rules == null || rules.Length > 64) throw new ArgumentException("Limit of 64 rules / 最多保存 64 套规则");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            if (rule == null) throw new ArgumentException("Missing rule / 规则缺失");
            rule.Validate();
            if (!names.Add(rule.Name))
                throw new ArgumentException($"Duplicate rule name: {rule.Name} / 规则名重复：{rule.Name}");
        }
    }

    private static byte[] Encode(RuleSet[] rules)
    {
        Validate(rules);
        var json = JsonSerializer.SerializeToUtf8Bytes(new Document(1, rules), Options);
        if (json.Length > Limit) throw new InvalidDataException("Rules exceed 512 KiB / 规则超过 512 KiB");
        return json;
    }

    private static RuleSet[] Decode(byte[] json)
    {
        if (json.Length > Limit || JsonSerializer.Deserialize<Document>(json, Options) is not { Version: 1, Rules.Length: > 0 } doc)
            throw new InvalidDataException("Invalid rules file or unsupported version / 规则文件无效或版本不支持");
        Validate(doc.Rules);
        return doc.Rules;
    }

    private byte[] Read()
    {
        using var key = user.OpenSubKey(ClassicMenu.Preferences);
        return key?.GetValue(Key, null, RegistryValueOptions.DoNotExpandEnvironmentNames) switch
        {
            null => [],
            byte[] { Length: > 0 and < 1048576 } data => data,
            _ => throw new InvalidDataException("Invalid saved rules / 无法识别已保存的规则")
        };
    }

    internal void Load()
    {
        var stored = Read();
        Saved = stored.Length == 0 ? [] : Decode(ProtectedData.Unprotect(stored, null, DataProtectionScope.CurrentUser));
        original = stored;
    }

    internal void Save(RuleSet rule, int index = -1)
    {
        RuleSet[] updated = index == -1 ? [.. Saved, rule] : [.. Saved];
        if (index != -1) updated[index] = rule;
        Commit(updated);
    }

    internal void Remove(int index)
    {
        if ((uint)index >= (uint)Saved.Length) throw new ArgumentOutOfRangeException(nameof(index));
        Commit(Saved.Where((_, i) => i != index).ToArray());
    }

    private void Commit(RuleSet[] rules)
    {
        byte[] next = rules.Length == 0 ? [] :
            ProtectedData.Protect(Encode(rules), null, DataProtectionScope.CurrentUser);
        LocalData.WithLock("Rules", () =>
        {
            if (!Read().AsSpan().SequenceEqual(original))
                throw new InvalidOperationException("Rules changed in another window. Reopen the library. / 其他窗口已更新规则，请重新打开规则管理器。");
            using var key = user.CreateSubKey(ClassicMenu.Preferences);
            if (next.Length == 0) key.DeleteValue(Key, false);
            else key.SetValue(Key, next, RegistryValueKind.Binary);
            original = next;
            Saved = rules;
        });
    }

    internal int Import(string path)
    {
        CheckPath(path);
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Choose a regular JSON file / 请选择普通 JSON 文件");
        using var stream = File.OpenRead(path);
        if (stream.Length > Limit) throw new InvalidDataException("Rules exceed 512 KiB / 规则超过 512 KiB");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var rules = Decode(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes[3..] : bytes);
        Commit([.. Saved, .. rules]);
        return rules.Length;
    }

    internal static void Export(string path, RuleSet[] rules)
    {
        CheckPath(path);
        if (File.Exists(path) || Directory.Exists(path))
            throw new IOException("Choose a new filename. Existing files are never overwritten. / 文件已存在，请使用新的文件名。");
        if (rules.Length == 0) throw new ArgumentException("Select rules to export / 请选择要导出的规则");
        var data = Encode(rules);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(data);
    }

    private static void CheckPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal) ||
            path.AsSpan(2).Contains(':'))
            throw new ArgumentException("Choose a regular JSON file / 请选择普通 JSON 文件");
    }
}
