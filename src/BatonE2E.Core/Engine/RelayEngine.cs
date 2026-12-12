using System.Security.Cryptography.X509Certificates;
using BatonE2E.Core.Crypto;
using BatonE2E.Core.Logging;
using BatonE2E.Core.Security;

namespace BatonE2E.Core.Engine;

/// <summary>配信エンジン本体。UI（コンソール・GUI）はこのクラスを使うだけ。</summary>
public sealed class RelayEngine : IAsyncDisposable
{
    private readonly EngineOptions _o;
    private FrameEncryptor? _enc;
    private FrameDecryptor? _monitor;
    private SourceListener? _source;
    private ViewerServer? _viewer;
    private UpstreamClient? _upstream;
    private Timer? _infoTimer;
    private X509Certificate2? _cert;

    public EngineStats Stats { get; } = new();
    public StreamHub? Hub { get; private set; }
    public EngineOptions Options => _o;

    /// <summary>中継中に視聴者の上限を変える。</summary>
    public void SetMaxViewers(int max)
    {
        if (Hub == null || max == _o.MaxViewers) return;
        _o.MaxViewers = max;
        Hub.MaxViewers = max;
        AppLog.Info(Loc.Get("log.viewer.max", max));
    }

    /// <summary>中継中に、視聴ページの備考と、載せない項目を変える。</summary>
    public void SetPageInfo(string note, string hidden)
    {
        _o.Note = note;
        _o.HiddenInfo = hidden;
        Hub?.SetPageInfo(note, hidden);
    }

    /// <summary>新しい視聴者の受け付けを一時停止・再開する。</summary>
    public void SetPaused(bool paused)
    {
        if (Hub == null || Hub.Paused == paused) return;
        Hub.Paused = paused;
        AppLog.Info(Loc.Get(paused ? "log.viewer.paused" : "log.viewer.resumed"));
    }

    /// <summary>画面の操作で、視聴者を切断する（一定時間は再接続させない）。</summary>
    public void DisconnectViewer(string ip, int blockSeconds)
    {
        _viewer?.Disconnect(ip, blockSeconds);
        AppLog.Info(Loc.Get("log.viewer.kicked", ip, blockSeconds));
    }

    /// <summary>画面の操作で、この接続元を中継を止めるまで断る。</summary>
    public void DenyViewer(string ip)
    {
        _viewer?.Deny(ip);
        AppLog.Info(Loc.Get("log.viewer.denied", ip));
    }

    /// <summary>source受け口のTLS証明書の指紋（TLS無効なら null）。</summary>
    public string? SourceCertFingerprint { get; private set; }
    public string? SourceCertFingerprintColon { get; private set; }
    public string? SourceCertDir { get; private set; }
    /// <summary>既存の証明書を作り直した場合 true（oddcast側の保存済み指紋の削除が必要）。</summary>
    public bool SourceCertRegenerated { get; private set; }

    public RelayEngine(EngineOptions o) { _o = o; }

    public async Task StartAsync()
    {
        _o.Validate();
        try
        {
            if (_o.IsMirror)
            {
                // ミラー: 鍵を持たず、暗号文のまま中継する。視聴者は元と同じパスワードで復号する
                Hub = StreamHub.CreateMirror(_o.MaxViewers, Stats);
                // 題名は「元の題名 (鏡N)」。元から取れなければ設定の題名を使う
                var pageUri = MirrorUrl.ToPageUri(_o.UpstreamUrl);
                var baseTitle = pageUri == null ? null : await MirrorUrl.FetchTitleAsync(pageUri, CancellationToken.None);
                _o.PageTitle = (baseTitle ?? _o.PageTitle) + " (" + Loc.Get("gui.mirror.suffix", _o.MirrorNumber) + ")";
                _viewer = await ViewerServer.StartAsync(_o, Hub);
                var uri = MirrorUrl.ToWebSocketUri(_o.UpstreamUrl)!;
                _upstream = new UpstreamClient(uri, Hub, Stats, TimeSpan.FromMilliseconds(Math.Clamp(_o.UpstreamRetryMs, 50, 60_000)),
                    TimeSpan.FromMilliseconds(Math.Clamp(_o.UpstreamRetryMaxMs, 50, 3_600_000)));
                _upstream.Start();
                return;
            }
            _enc = FrameEncryptor.Create(_o.ViewPassword, _o.Iterations);
            _monitor = FrameDecryptor.Create(_o.ViewPassword, _enc.Header);
            Stats.Connections.RecountSec = _o.Access.RejectRecountSec;
            Hub = new StreamHub(_enc, _monitor, _o.MaxViewers, Stats);
            Hub.SetPageInfo(_o.Note, _o.HiddenInfo);
            if (_o.SourceTls != SourceTlsMode.Off) LoadCertificate();
            _source = new SourceListener(_o, Hub, Stats, _cert);
            _source.Start();
            _viewer = await ViewerServer.StartAsync(_o, Hub);
            var hub = Hub;
            _infoTimer = new Timer(_ =>
            {
                try { hub.RefreshInfo(); }
                catch (Exception ex) { AppLog.Debug("info: " + ex.Message); }   // 定期処理の失敗で落とさない
            }, null, 1000, 1000);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    private void LoadCertificate()
    {
        SourceCertDir = _o.CertDir ?? Path.Combine(AppContext.BaseDirectory, "tls");
        _cert = SourceCertificate.LoadOrCreate(SourceCertDir, _o.RegenCert, out var ev);
        SourceCertFingerprint = SourceCertificate.Fingerprint(_cert);
        SourceCertFingerprintColon = SourceCertificate.FingerprintColon(_cert);
        SourceCertRegenerated = ev is CertEvent.RegeneratedByRequest or CertEvent.RegeneratedExpired;
        switch (ev)
        {
            case CertEvent.Created: AppLog.Info(Loc.Get("log.tls.cert.created", SourceCertDir)); break;
            case CertEvent.Loaded: AppLog.Info(Loc.Get("log.tls.cert.loaded", _cert.NotAfter.ToString("yyyy-MM-dd"))); break;
            case CertEvent.RegeneratedExpired: AppLog.Warn(Loc.Get("log.tls.expired")); AppLog.Warn(Loc.Get("log.tls.regen")); break;
            default: AppLog.Warn(Loc.Get("log.tls.regen")); break;
        }
        AppLog.Info(Loc.Get("log.tls.fingerprint", SourceCertFingerprintColon));
    }

    public async ValueTask DisposeAsync()
    {
        if (_infoTimer != null) { await _infoTimer.DisposeAsync(); _infoTimer = null; }
        Hub?.KickAll("stop");
        if (_upstream != null) { await _upstream.DisposeAsync(); _upstream = null; }
        if (_viewer != null) { await _viewer.DisposeAsync(); _viewer = null; }
        if (_source != null) { await _source.DisposeAsync(); _source = null; }
        _cert?.Dispose(); _cert = null;
        _monitor?.Dispose(); _monitor = null;
        _enc?.Dispose(); _enc = null;
    }
}
