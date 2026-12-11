using System.Globalization;
using System.Text;

namespace BatonE2E.Core.Engine;

/// <summary>配信ソフトが接続時に知らせてくる配信の情報（番組名など）。どれも相手が自由に書ける文字列なので、長さと内容を絞って持つ。</summary>
public sealed record StreamInfo(string Name, string Genre, string Description, string Url, int Bitrate, string Dj)
{
    public static readonly StreamInfo Empty = new("", "", "", "", 0, "");

    /// <summary>視聴ページに載せるかを個別に選べる項目（配信情報の送信データの名前。note は利用者が書く備考）。</summary>
    public static readonly IReadOnlyList<string> PageItems = new[] { "name", "dj", "genre", "desc", "url", "note" };
    public const int MaxNote = 200;

    /// <summary>「載せない項目」の指定（カンマ区切り）を、知っている項目だけの形にそろえる。</summary>
    public static string NormalizeHidden(string? hidden)
    {
        var set = (hidden ?? "").Split(',').Select(x => x.Trim()).ToHashSet();
        return string.Join(",", PageItems.Where(set.Contains));
    }

    /// <summary>ヘッダーから作る。Icecast2（ice-）・Shoutcast（icy-）・Icecast1（x-audiocast-）の順に探す。</summary>
    public static StreamInfo From(Func<string, string?> header)
    {
        // ねとらじ形式の追加ヘッダー: x-ladio-info: charset=<sjis|utf8>;dj=<%表記のDJ名>
        // charset が指定されていれば、番組名などもその文字コードで届く
        var ladio = (header("x-ladio-info") ?? "").Split(';')
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First()[1].Trim());
        var charset = ladio.GetValueOrDefault("charset", "").ToLowerInvariant();
        var dj = Clean(HeaderText.Decode(Unescape(ladio.GetValueOrDefault("dj", "")), charset), 100);
        string Get(string name, int max) => Clean(HeaderText.Decode(
            header("ice-" + name) ?? header("icy-" + name) ?? header("x-audiocast-" + name) ?? "", charset), max);
        var br = header("ice-bitrate") ?? header("icy-br") ?? header("x-audiocast-bitrate") ?? "";
        _ = int.TryParse(br.Split(',')[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var kbps);
        return new StreamInfo(Get("name", 100), Get("genre", 100), Get("description", 300), WebUrl(Get("url", 300)), kbps is > 0 and < 100_000 ? kbps : 0, dj);
    }

    /// <summary>%表記をバイトに戻す（結果は1文字＝1バイト）。「+」は空白にせず、そのまま残す。</summary>
    private static string Unescape(string s) =>
        Encoding.Latin1.GetString(System.Web.HttpUtility.UrlDecodeToBytes(s.Replace("+", "%2B"), Encoding.Latin1));

    /// <summary>制御文字と、文字の向きを変える記号を除き、長さを切る。</summary>
    public static string Clean(string s, int max)
    {
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (sb.Length >= max) break;
            if (!char.IsControl(ch) && ch is not (>= '\u202A' and <= '\u202E') and not (>= '\u2066' and <= '\u2069')) sb.Append(ch);
        }
        if (sb.Length > 0 && char.IsHighSurrogate(sb[^1])) sb.Length--;
        return sb.ToString().Trim();
    }

    /// <summary>http / https のURLだけを通す（それ以外は空）。</summary>
    public static string WebUrl(string s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps)
        && u.UserInfo.Length == 0 ? s : "";
}
