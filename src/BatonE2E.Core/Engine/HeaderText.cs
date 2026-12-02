using System.Text;

namespace BatonE2E.Core.Engine;

/// <summary>ヘッダー値（Latin-1として読み込み済みの文字列）を、表示用に正しく解釈し直す。
/// 配信ソフトはStream Nameなどを UTF-8 または日本語Windowsの既定（Shift_JIS＝cp932）で送ってくる。</summary>
public static class HeaderText
{
    private static readonly Encoding Strict = new UTF8Encoding(false, true);
    private static readonly Encoding? Sjis = Open();

    private static Encoding? Open()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
        }
        catch { return null; }
    }

    /// <summary>バイト列として UTF-8 で読めればそれ、読めなければ Shift_JIS、どちらもだめなら元の文字列。</summary>
    public static string Decode(string latin1)
    {
        var hasHigh = false;
        foreach (var ch in latin1) { if (ch > 0x7F) { hasHigh = true; break; } if (ch > 0xFF) return latin1; }
        if (!hasHigh) return latin1;
        var bytes = Encoding.Latin1.GetBytes(latin1);
        try { return Strict.GetString(bytes); } catch (DecoderFallbackException) { }
        return Sjis?.GetString(bytes) ?? latin1;
    }
}
