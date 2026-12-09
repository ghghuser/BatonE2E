using System.Globalization;
using System.Text;

namespace BatonE2E.Core.Engine;

/// <summary>配信ソフトが接続時に知らせてくる配信の情報（番組名など）。どれも相手が自由に書ける文字列なので、長さと内容を絞って持つ。</summary>
public sealed record StreamInfo(string Name, string Genre, string Description, string Url, int Bitrate)
{
    public static readonly StreamInfo Empty = new("", "", "", "", 0);

    /// <summary>ヘッダーから作る。Icecast2（ice-）・Shoutcast（icy-）・Icecast1（x-audiocast-）の順に探す。</summary>
    public static StreamInfo From(Func<string, string?> header)
    {
        string Get(string name, int max) => Clean(HeaderText.Decode(
            header("ice-" + name) ?? header("icy-" + name) ?? header("x-audiocast-" + name) ?? ""), max);
        var br = header("ice-bitrate") ?? header("icy-br") ?? header("x-audiocast-bitrate") ?? "";
        _ = int.TryParse(br.Split(',')[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var kbps);
        return new StreamInfo(Get("name", 100), Get("genre", 100), Get("description", 300), WebUrl(Get("url", 300)), kbps is > 0 and < 100_000 ? kbps : 0);
    }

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
