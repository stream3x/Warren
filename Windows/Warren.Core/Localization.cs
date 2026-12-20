using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Warren;

/// <summary>
/// Warren's translations. The keys are the English text, with %@ for text and %lld for numbers,
/// exactly as in the Mac app, whose Localizable.strings and .stringsdict files are read as they are.
/// Windows-only text comes from Localization/&lt;language&gt;.json and wins over the Mac file, so a
/// sentence about Finder or the Trash can say File Explorer or the Recycle Bin instead.
/// The Linux app adds its own files on top, and aliases.json, which swaps a Windows sentence in the
/// shared code for the one Linux uses.
/// </summary>
public static partial class L
{
    /// <summary>Languages Warren is translated into, as the Mac app names them.</summary>
    public static readonly string[] Languages =
        ["en", "ar", "de", "es", "fr", "he", "it", "ja", "ko", "pt-BR", "ru", "uk", "zh-Hans"];

    static Dictionary<string, string> strings = new();
    static Dictionary<string, Dictionary<string, string>> plurals = new();
    static Dictionary<string, Dictionary<string, string>> englishPlurals = new();
    static Dictionary<string, string> aliases = new();

    /// <summary>The language in use, one of <see cref="Languages"/>.</summary>
    public static string Language { get; private set; } = "en";
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
    public static bool IsRightToLeft => Language is "he" or "ar";

    /// <summary>Picks the language: <paramref name="choice"/> when set, otherwise Windows' display language.</summary>
    public static void Load(string? choice)
    {
        Language = choice is not null && Languages.Contains(choice) ? choice : Match(CultureInfo.CurrentUICulture);
        try { Culture = CultureInfo.GetCultureInfo(Language == "zh-Hans" ? "zh-CN" : Language); }
        catch (CultureNotFoundException) { Culture = CultureInfo.InvariantCulture; }

        strings = new();
        plurals = new();
        englishPlurals = new();
        var asm = typeof(L).Assembly;
        aliases = LoadAliases(asm);
        LoadMac(asm, "en", new(), englishPlurals);
        LoadJson(asm, "win/en.json", new(), englishPlurals);
        // English text can be reworded for Linux too; elsewhere the key is the English text.
        LoadJson(asm, "linux/en.json", Language == "en" ? strings : new(), englishPlurals);
        if (Language != "en")
        {
            LoadMac(asm, Language, strings, plurals);
            LoadJson(asm, $"win/{Language}.json", strings, plurals);
            LoadJson(asm, $"linux/{Language}.json", strings, plurals);
        }
    }

    /// <summary>The closest translation for a Windows culture (zh-TW falls back to English).</summary>
    public static string Match(CultureInfo culture)
    {
        for (var c = culture; c != CultureInfo.InvariantCulture && !string.IsNullOrEmpty(c.Name); c = c.Parent)
        {
            var name = c.Name;
            if (name is "zh-CN" or "zh-SG" or "zh-Hans") return "zh-Hans";
            if (name.StartsWith("zh")) return "en";
            if (name.StartsWith("pt")) return "pt-BR";
            if (name is "iw" or "iw-IL") return "he";
            if (Languages.Contains(name)) return name;
        }
        return "en";
    }

    /// <summary>The language's own name for itself, e.g. "Deutsch", "עברית".</summary>
    public static string NativeName(string code)
    {
        try
        {
            var c = CultureInfo.GetCultureInfo(code == "zh-Hans" ? "zh-Hans" : code);
            var name = c.NativeName;
            return name.Length > 0 ? char.ToUpper(name[0], c) + name[1..] : code;
        }
        catch (CultureNotFoundException) { return code; }
    }

    // MARK: - Lookup

    /// <summary>The translation of <paramref name="key"/> with its %@ and %lld filled in.</summary>
    public static string T(string key, params object[] args)
    {
        key = aliases.GetValueOrDefault(key, key);
        if (plurals.TryGetValue(key, out var forms) || englishPlurals.TryGetValue(key, out forms))
        {
            var useEnglish = !plurals.ContainsKey(key);
            var countArg = forms.TryGetValue("__count", out var pos) ? int.Parse(pos) - 1 : FirstNumber(key);
            long count = countArg >= 0 && countArg < args.Length ? Convert.ToInt64(args[countArg]) : 0;
            var category = PluralCategory(useEnglish ? "en" : Language, count);
            var form = forms.GetValueOrDefault(category) ?? forms.GetValueOrDefault("other") ?? key;
            return Format(form, args);
        }
        return Format(strings.GetValueOrDefault(key) ?? key, args);
    }

    /// <summary>True when the key has a translation in the language in use (tests and the check script).</summary>
    public static bool Has(string key)
    {
        key = aliases.GetValueOrDefault(key, key);
        return Language == "en" || strings.ContainsKey(key) || plurals.ContainsKey(key);
    }

    static int FirstNumber(string key)
    {
        int index = 0;
        foreach (Match m in Placeholder().Matches(key))
        {
            if (m.Value == "%%") continue;
            if (m.Groups[2].Value == "lld")
                return m.Groups[1].Success ? int.Parse(m.Groups[1].Value) - 1 : index;
            index++;
        }
        return 0;
    }

    [GeneratedRegex(@"%%|%(?:(\d+)\$)?(@|lld|ld|d)")]
    private static partial Regex Placeholder();

    /// <summary>Fills %@, %lld, %1$@, %2$lld (and %%) from <paramref name="args"/>.</summary>
    public static string Format(string format, object[] args)
    {
        if (args.Length == 0 && !format.Contains('%')) return format;
        int next = 0;
        return Placeholder().Replace(format, m =>
        {
            if (m.Value == "%%") return "%";
            int index = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) - 1 : next++;
            if (index < 0 || index >= args.Length) return m.Value;
            var arg = args[index];
            return arg switch
            {
                int or long or short when m.Groups[2].Value != "@" => Convert.ToInt64(arg).ToString("N0", Culture),
                IFormattable f => f.ToString(null, Culture),
                _ => arg?.ToString() ?? "",
            };
        });
    }

    /// <summary>CLDR plural categories for whole numbers, for Warren's languages.</summary>
    public static string PluralCategory(string language, long n)
    {
        n = Math.Abs(n);
        long mod10 = n % 10, mod100 = n % 100;
        switch (language)
        {
            case "ja" or "ko" or "zh-Hans":
                return "other";
            case "fr" or "pt-BR":
                return n is 0 or 1 ? "one" : "other";
            case "ru" or "uk":
                if (mod10 == 1 && mod100 != 11) return "one";
                if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14) return "few";
                return "many";
            case "he":
                return n == 1 ? "one" : n == 2 ? "two" : "other";
            case "ar":
                if (n == 0) return "zero";
                if (n == 1) return "one";
                if (n == 2) return "two";
                if (mod100 is >= 3 and <= 10) return "few";
                if (mod100 is >= 11 and <= 99) return "many";
                return "other";
            default:
                return n == 1 ? "one" : "other";
        }
    }

    // MARK: - Reading the files

    static void LoadMac(Assembly asm, string code, Dictionary<string, string> into,
                        Dictionary<string, Dictionary<string, string>> pluralsInto)
    {
        foreach (var name in asm.GetManifestResourceNames())
        {
            var normalized = name.Replace('\\', '/');
            if (!normalized.StartsWith($"mac/{code}.lproj/")) continue;
            using var stream = asm.GetManifestResourceStream(name)!;
            if (normalized.EndsWith(".strings")) ParseStrings(stream, into);
            else if (normalized.EndsWith(".stringsdict")) ParseStringsDict(stream, pluralsInto);
        }
    }

    static Dictionary<string, string> LoadAliases(Assembly asm)
    {
        using var stream = asm.GetManifestResourceStream("linux/aliases.json");
        return stream is null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? new();
    }

    static void LoadJson(Assembly asm, string resource, Dictionary<string, string> into,
                         Dictionary<string, Dictionary<string, string>> pluralsInto)
    {
        using var stream = asm.GetManifestResourceStream(resource);
        if (stream is null) return;
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.TryGetProperty("strings", out var s))
            foreach (var p in s.EnumerateObject()) into[p.Name] = p.Value.GetString() ?? "";
        if (doc.RootElement.TryGetProperty("plurals", out var pl))
            foreach (var p in pl.EnumerateObject())
                pluralsInto[p.Name] = p.Value.EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetString() ?? "");
    }

    static readonly Regex StringsLine = new(@"^""((?:[^""\\]|\\.)*)""\s*=\s*""((?:[^""\\]|\\.)*)"";\s*$");

    internal static void ParseStrings(Stream stream, Dictionary<string, string> into)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            var m = StringsLine.Match(line);
            if (m.Success) into[Unescape(m.Groups[1].Value)] = Unescape(m.Groups[2].Value);
        }
    }

    static string Unescape(string s)
    {
        if (!s.Contains('\\')) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                i++;
                sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', _ => s[i] });
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    /// <summary>
    /// A .stringsdict entry: NSStringLocalizedFormatKey "%1$#@count@" names the argument that
    /// picks the form, and "count" holds one form per plural category.
    /// </summary>
    internal static void ParseStringsDict(Stream stream, Dictionary<string, Dictionary<string, string>> into)
    {
        var doc = XDocument.Load(stream);
        var root = doc.Root?.Element("dict");
        if (root is null) return;
        foreach (var (key, value) in Pairs(root))
        {
            if (value.Name != "dict") continue;
            var entry = Pairs(value).ToDictionary(p => p.Key, p => p.Value);
            var format = entry.GetValueOrDefault("NSStringLocalizedFormatKey")?.Value ?? "";
            var m = Regex.Match(format, @"%(\d+)\$#@(\w+)@");
            if (!m.Success || !entry.TryGetValue(m.Groups[2].Value, out var rule)) continue;
            var forms = Pairs(rule)
                .Where(p => p.Value.Name == "string" && !p.Key.StartsWith("NSStringFormat"))
                .ToDictionary(p => p.Key, p => p.Value.Value);
            forms["__count"] = m.Groups[1].Value;
            into[key] = forms;
        }
    }

    static IEnumerable<(string Key, XElement Value)> Pairs(XElement dict)
    {
        var items = dict.Elements().ToList();
        for (int i = 0; i + 1 < items.Count; i += 2)
            if (items[i].Name == "key") yield return (items[i].Value, items[i + 1]);
    }
}
