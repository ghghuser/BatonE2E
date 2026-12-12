using BatonE2E.Core.Crypto;

namespace BatonE2E.Core.Engine;

public enum SourceTlsMode { Auto, Off, On }

/// <summary>視聴ページがミラーへ接続してよい範囲。Listed=登録ミラーだけ／Any=URLで指定されたミラーも利用者の確認のうえ許可。</summary>
public enum MirrorPolicy { Listed, Any }

public sealed class EngineOptions
{
    public int SourcePort { get; set; } = 8000;
    /// <summary>source受け口の待ち受けアドレス。既定は127.0.0.1（このPC内のみ）。それ以外は外部から接続可能になるため、TLSと強いパスワードを必須とする（Validate）。</summary>
    public string SourceBind { get; set; } = "127.0.0.1";
    /// <summary>auto: 最初の1バイトで平文/TLSを判定。off: 平文のみ。on: TLSのみ。</summary>
    public SourceTlsMode SourceTls { get; set; } = SourceTlsMode.Auto;
    /// <summary>証明書の保存先。未指定なら exe と同じ場所の tls フォルダ。</summary>
    public string? CertDir { get; set; }
    /// <summary>証明書を作り直す（oddcast側の保存済み指紋の削除が必要）。</summary>
    public bool RegenCert { get; set; }
    /// <summary>ユーザー名を問わずに受け付ける（配信ソフトにユーザー名欄がない場合の逃げ道。パスワードは必ず検査）。</summary>
    public bool AcceptAnySourceUser { get; set; }
    /// <summary>送信が重なったとき、最初の接続を保ち、後から来た接続を断る（既定はfalse＝新しい接続に乗り換える）。</summary>
    public bool KeepFirstSource { get; set; }
    /// <summary>送信元から何も届かない状態がこの時間続いたら切断する。</summary>
    public TimeSpan SourceIdleTimeout { get; set; } = TimeSpan.FromSeconds(30);
    /// <summary>視聴ページの題名・見出し。既定ではアプリ名を出さない。</summary>
    public string PageTitle { get; set; } = "ライブ配信";
    /// <summary>視聴ページの題名の色（"#RRGGBB"。空ならページの既定の色）。</summary>
    public string TitleColor { get; set; } = "";

    /// <summary>"#RRGGBB" だけを通す（ページへそのまま埋め込むため）。それ以外は空。</summary>
    public static string NormalizeColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit) ? color.ToUpperInvariant() : "";
    public string ViewBind { get; set; } = "127.0.0.1";
    public int ViewPort { get; set; } = 8080;
    /// <summary>視聴ページのURLパス（例: /live-abc）。既定は "/"。WebSocketは「パス/ws」。他のパスは404。</summary>
    public string ViewPath { get; set; } = "/";
    /// <summary>127.0.0.1以外での視聴待ち受けを許可（TLS使用時のみ有効化する想定）。</summary>
    public bool AllowExternalBind { get; set; }
    public string Mount { get; set; } = "/stream";
    /// <summary>視聴側のアクセス制御（拒否リスト・連打制限・同一クライアントの接続数）。</summary>
    public AccessOptions Access { get; set; } = new();
    public string SourcePassword { get; set; } = "";
    public string ViewPassword { get; set; } = "";
    public int MaxViewers { get; set; } = 20;
    public int ChunkSize { get; set; } = 8192;
    public int Iterations { get; set; } = CryptoConstants.DefaultIterations;
    public int ViewerQueue { get; set; } = 64;
    /// <summary>視聴ページの差し替えファイル。未指定なら exeと同じ場所の viewer.html、なければ埋め込み。</summary>
    public string? ViewerPageFile { get; set; }
    /// <summary>ミラー: 元のBatonE2Eの視聴ページのURL。指定するとミラーとして動く（配信ソフトの受け口・パスワードは使わない）。</summary>
    public string UpstreamUrl { get; set; } = "";
    public bool IsMirror => !string.IsNullOrWhiteSpace(UpstreamUrl);
    /// <summary>同じ元に対して複数のミラーを置くときの番号（1〜99）。視聴パス（上流のパス+_mirror-番号）と題名（(鏡番号)）に付く。</summary>
    public int MirrorNumber { get; set; } = 1;
    /// <summary>ミラーでも視聴ページを配信する（既定はオフ）。</summary>
    public bool MirrorServePage { get; set; }
    /// <summary>ミラーの視聴ページに、配信元（上流）のURLを表示する（既定はオフ）。</summary>
    public bool MirrorShowOrigin { get; set; }
    /// <summary>元: 登録ミラーの視聴ページURL（1要素1件）。接続先は MirrorUrl.ParseList で作る。</summary>
    public List<string> AllowedMirrors { get; set; } = new();
    /// <summary>元: ミラーの許可の範囲。</summary>
    public MirrorPolicy MirrorPolicy { get; set; } = MirrorPolicy.Listed;
    /// <summary>元: 視聴ページが登録ミラーへ先に接続する（既定はfalse＝元が先で、満員・不通ならミラー）。</summary>
    public bool MirrorFirst { get; set; }
    /// <summary>視聴ページに載せる備考。</summary>
    public string Note { get; set; } = "";
    /// <summary>視聴ページに載せない項目（<see cref="StreamInfo.PageItems"/> の名前をカンマ区切り）。</summary>
    public string HiddenInfo { get; set; } = "";
    /// <summary>ミラーが上流へ再接続するときの最初の待ち時間（以後は倍々、最大60秒）。</summary>
    public int UpstreamRetryMs { get; set; } = 2000;
    /// <summary>再接続の待ち時間は失敗のたびに倍にし、この上限（ミリ秒）で止める。</summary>
    public int UpstreamRetryMaxMs { get; set; } = 60_000;

    /// <summary>視聴URLのパスを正規化。使える文字は英数字と - _ . ~ / のみ。不正なら "/"。</summary>
    public static string NormalizeViewPath(string? path)
    {
        var p = (path ?? "").Trim();
        if (p.Length == 0) return "/";
        if (p[0] != '/') p = "/" + p;
        p = p.TrimEnd('/');
        if (p.Length == 0) return "/";
        foreach (var c in p)
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.' or '~' or '/')) return "/";
        var segs = p[1..].Split('/');
        if (segs.Any(s => s.Length == 0 || s == "." || s == "..")) return "/";
        return p;
    }

    public static bool IsLoopbackBind(string bind) => System.Net.IPAddress.TryParse(bind, out var ip) && System.Net.IPAddress.IsLoopback(ip);

    /// <summary>外部から接続できる設定のときのsourceパスワード最小文字数。</summary>
    public const int MinExternalSourcePasswordLength = 12;

    public void Validate()
    {
        if (IsMirror)
        {
            var up = MirrorUrl.ToWebSocketUri(UpstreamUrl) ?? throw new E2eCryptoException("bad-upstream-url");
            if (MirrorUrl.IsSelf(up, ViewPort)) throw new E2eCryptoException("upstream-is-self");
            // ミラーの視聴パスは利用者が決められない（どの配信のミラーかがURLで分かり、元のURLと取り違えない）
            MirrorNumber = Math.Clamp(MirrorNumber, 1, 99);
            ViewPath = MirrorUrl.MirrorViewPath(UpstreamUrl, MirrorNumber);
            // 登録ミラー一覧と許可の範囲は元の設定。ミラーでは使わない
            AllowedMirrors = new List<string>();
            MirrorPolicy = MirrorPolicy.Listed;
            MirrorFirst = false;
        }
        else
        {
            if (!System.Net.IPAddress.TryParse(SourceBind, out _)) throw new E2eCryptoException("bad-source-bind");
            if (!IsLoopbackBind(SourceBind))
            {
                if (SourceTls == SourceTlsMode.Off) throw new E2eCryptoException("source-bind-needs-tls");
                if (SourcePassword.Length < MinExternalSourcePasswordLength) throw new E2eCryptoException("source-bind-needs-strong-password");
            }
            if (string.IsNullOrEmpty(SourcePassword)) throw new E2eCryptoException("empty-source-password");
            if (string.IsNullOrEmpty(ViewPassword)) throw new E2eCryptoException("empty-view-password");
            MirrorServePage = false;   // ミラー専用の設定
            MirrorShowOrigin = false;
            var mirrors = MirrorUrl.ParseList(AllowedMirrors);
            if (mirrors.BadLine != null) throw new E2eCryptoException("bad-mirror-url: " + mirrors.BadLine);
            if (mirrors.Uris.Count > MirrorUrl.MaxListed) throw new E2eCryptoException("too-many-mirrors");
        }
        ViewPath = NormalizeViewPath(ViewPath);
        Access.MaxConnPerClient = Math.Clamp(Access.MaxConnPerClient, 0, 1000);
        Access.RateWindowSec = Math.Clamp(Access.RateWindowSec, 0, 3600);
        Access.RateMaxRequests = Math.Clamp(Access.RateMaxRequests, 0, 100000);
        Access.RateBanSec = Math.Clamp(Access.RateBanSec, 0, 86400);
        Access.RejectRecountSec = Math.Clamp(Access.RejectRecountSec, 10, 86400);
        var rerr = AccessControl.ValidateRules(Access.DenyRules);
        if (rerr != null) throw new E2eCryptoException("bad-deny-rule: " + rerr);
        if (string.IsNullOrWhiteSpace(PageTitle)) PageTitle = "ライブ配信";
        ChunkSize = Math.Clamp(ChunkSize, 1024, 262_144);
        MaxViewers = Math.Clamp(MaxViewers, 1, 1000);
        ViewerQueue = Math.Clamp(ViewerQueue, 8, 4096);
    }
}
