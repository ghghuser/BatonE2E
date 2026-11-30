using System.Text;

namespace BatonE2E.Core;

/// <summary>Lang/*.ini（キー=文）の読み込み。テキストエディタで修正可能。</summary>
public static class Loc
{
    private static Dictionary<string, string> _map = new();

    public static string Language { get; private set; } = "ja";

    public static IReadOnlyDictionary<string, string> Map => _map;

    /// <summary>設定値（system / ja / en）を、実際に使う言語（ja / en）へ。system はOSの表示言語が日本語なら ja、それ以外は en。</summary>
    public static string Resolve(string? setting, string? osLanguage = null)
    {
        if (setting == "ja" || setting == "en") return setting;
        var os = osLanguage ?? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return string.Equals(os, "ja", StringComparison.OrdinalIgnoreCase) ? "ja" : "en";
    }

    public static void Load(string langDir, string language)
    {
        Language = language;
        _map = Build(langDir, language);
    }

    /// <summary>exeに内蔵した文言を下地にして、langDir の ini があればその内容で上書きする。
    /// ファイルが無い・読めない・一部のキーが足りない場合も、内蔵の文言で表示できる。</summary>
    public static Dictionary<string, string> Build(string langDir, string language)
    {
        var map = Embedded(language);
        var path = Path.Combine(langDir, language + ".ini");
        try
        {
            if (File.Exists(path))
                foreach (var kv in Parse(File.ReadAllText(path, Encoding.UTF8))) map[kv.Key] = kv.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 内蔵の文言を使う */ }
        return map;
    }

    private static Dictionary<string, string> Embedded(string language)
    {
        using var s = typeof(Loc).Assembly.GetManifestResourceStream($"lang.{language}.ini");
        if (s == null) return new(StringComparer.Ordinal);
        using var rd = new StreamReader(s, Encoding.UTF8);
        return Parse(rd.ReadToEnd());
    }

    public static Dictionary<string, string> Parse(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
            var i = line.IndexOf('=');
            if (i <= 0) continue;
            d[line[..i].Trim()] = line[(i + 1)..].Replace("\\n", "\n");
        }
        return d;
    }

    /// <summary>キーに対応する文を返す。未定義ならキー名をそのまま返す。{0}等は書式引数。</summary>
    public static string Get(string key, params object[] args)
    {
        if (!_map.TryGetValue(key, out var s)) return key;
        return args.Length == 0 ? s : string.Format(s, args);
    }
}
