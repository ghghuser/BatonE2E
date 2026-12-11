using System.Net;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using BatonE2E.Core.Logging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BatonE2E.Core.Engine;

/// <summary>視聴用のHTTPサーバー（Kestrel）。GET / で視聴ページ、GET /ws でWebSocket。</summary>
internal sealed class ViewerServer : IAsyncDisposable
{
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);
    private readonly WebApplication _app;
    private readonly EngineOptions _o;
    private readonly StreamHub _hub;
    private readonly AccessControl _ac;
    private string? _embedded;

    private ViewerServer(WebApplication app, EngineOptions o, StreamHub hub, AccessControl ac) { _app = app; _o = o; _hub = hub; _ac = ac; }

    public static async Task<ViewerServer> StartAsync(EngineOptions o, StreamHub hub)
    {
        var ip = IPAddress.Parse(o.ViewBind);
        if (!IPAddress.IsLoopback(ip) && !o.AllowExternalBind)
            throw new InvalidOperationException("external-bind-not-allowed");

        var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        b.Logging.ClearProviders();
        b.Services.Configure<HostOptions>(h => h.ShutdownTimeout = TimeSpan.FromSeconds(3));
        b.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 1024;
            k.Listen(ip, o.ViewPort);
        });
        var app = b.Build();
        var ac = new AccessControl(o.Access);
        ac.Banned += ip => hub.KickRemote(ip, "rate");
        var me = new ViewerServer(app, o, hub, ac);
        app.Use(me.AccessMiddlewareAsync);
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        var vp = EngineOptions.NormalizeViewPath(o.ViewPath);
        var basePath = vp == "/" ? "/" : vp + "/";
        // ミラーは既定で視聴ページを配信しない（ページ＝プログラムは元から配信され、ミラーは暗号文のWebSocketだけ）
        if (!o.IsMirror || o.MirrorServePage) app.MapGet(vp, me.ServePageAsync);
        // 末尾の「/」あり・なしは同じ経路として扱われる（両方登録すると曖昧一致エラーになる）
        app.MapGet(basePath + "ws", me.HandleSocketAsync);
        await app.StartAsync();
        AppLog.Info(Loc.Get("log.view.listen", o.ViewBind, o.ViewPort));
        return me;
    }

    /// <summary>手動の切断。しばらくは同じ接続元を断る。</summary>
    public void Disconnect(string ip, int blockSeconds)
    {
        _ac.Block(ip, blockSeconds);
        _hub.KickRemote(ip, "kick");
    }

    /// <summary>手動の接続拒否。</summary>
    public void Deny(string ip)
    {
        _ac.Deny(ip);
        _hub.KickRemote(ip, "deny");
    }

    /// <summary>全リクエストの入口: 拒否リスト → 連打制限。接続元IPは ctx.Items["clientIp"] に入れる。</summary>
    private async Task AccessMiddlewareAsync(HttpContext ctx, Func<Task> next)
    {
        var ip = ClientIp.Resolve(ctx.Connection.RemoteIpAddress, ctx.Request.Headers["X-Forwarded-For"].ToString(), _o.Access.UseProxyHeader);
        ctx.Items["clientIp"] = ip;
        var r = _ac.Check(ip, ctx.Request.Headers.UserAgent.ToString(), ctx.Request.Host.Host);
        if (r.Decision == AccessDecision.Denied)
        {
            _hub.Stats.Connections.Reject(RejectKind.Denied, ip);
            if (r.LogIt) AppLog.Warn(Loc.Get("log.access.denied", ip));
            ctx.Response.StatusCode = 403;
            return;
        }
        if (r.Decision == AccessDecision.RateLimited)
        {
            _hub.Stats.Connections.Reject(RejectKind.RateLimited, ip);
            if (r.NewBan) AppLog.Warn(Loc.Get("log.access.rate", ip, _o.Access.RateWindowSec, _o.Access.RateMaxRequests, r.RetryAfterSec));
            ctx.Response.Headers["Retry-After"] = r.RetryAfterSec.ToString();
            ctx.Response.StatusCode = 429;
            return;
        }
        await next();
    }

    private async Task ServePageAsync(HttpContext c)
    {
        var r = c.Response;
        r.ContentType = "text/html; charset=utf-8";
        r.Headers.CacheControl = "no-store";
        r.Headers["X-Content-Type-Options"] = "nosniff";
        r.Headers["Referrer-Policy"] = "no-referrer";
        r.Headers["Content-Security-Policy"] =
            $"default-src 'none'; script-src {ViewerTemplate.StockScriptHash}; style-src 'unsafe-inline'; " +
            "connect-src 'self' ws: wss:; media-src blob: mediastream:; base-uri 'none'; form-action 'none'";
        await r.WriteAsync(LoadPage().Replace("{{TITLE}}", WebUtility.HtmlEncode(_o.PageTitle)).Replace("{{MIRRORS}}", WebUtility.HtmlEncode(MirrorsJson())), c.RequestAborted);
    }

    /// <summary>ページへ埋め込む、登録ミラーの一覧（WebSocketの接続先）と許可モード。ミラー自身のページには埋め込まない。</summary>
    private string MirrorsJson()
    {
        if (_o.IsMirror)
        {
            var origin = _o.MirrorShowOrigin ? StreamInfo.WebUrl(MirrorUrl.ToPageUri(_o.UpstreamUrl)?.AbsoluteUri ?? "") : "";
            return System.Text.Json.JsonSerializer.Serialize(new { mirrors = Array.Empty<string>(), any = false, first = false, origin });
        }
        var list = MirrorUrl.ParseList(_o.AllowedMirrors).Uris.Select(u => u.AbsoluteUri).ToArray();
        return System.Text.Json.JsonSerializer.Serialize(new { mirrors = list, any = _o.MirrorPolicy == MirrorPolicy.Any, first = _o.MirrorFirst });
    }

    private bool _scriptWarned;

    private string LoadPage()
    {
        // ミラーは標準の視聴ページだけを配信する（viewer.html / viewer.css による差し替えを受け付けない）
        if (_o.IsMirror) return _embedded ??= ViewerTemplate.NormalizeNewlines(ViewerTemplate.ReadEmbedded());
        var file = _o.ViewerPageFile ?? ViewerTemplate.FindFile("viewer.html");
        var custom = file != null && File.Exists(file);
        var html = ViewerTemplate.NormalizeNewlines(custom ? File.ReadAllText(file!, Encoding.UTF8) : (_embedded ??= ViewerTemplate.ReadEmbedded()));
        // CSPは標準のスクリプトだけを許可する。差し替えたページのスクリプトが標準と違えば動かないので、ログで知らせる
        if (custom && !_scriptWarned && ViewerTemplate.ScriptHashOf(html) != ViewerTemplate.StockScriptHash)
        {
            _scriptWarned = true;
            AppLog.Warn(Loc.Get("log.viewer.scriptchanged"));
        }
        // 題名の色。viewer.css より前に入れるので、viewer.css で指定した色があればそちらが勝つ
        var color = EngineOptions.NormalizeColor(_o.TitleColor);
        if (color.Length > 0) html = AddToHead(html, "#h1{color:" + color + "}");
        // viewer.css（viewerフォルダ）があれば、ページの<head>末尾へ差し込む（CSPの都合で外部ファイルではなく埋め込み）
        var cssFile = ViewerTemplate.FindFile("viewer.css");
        if (cssFile != null)
        {
            var css = File.ReadAllText(cssFile, Encoding.UTF8).Replace("</style", "<\\/style", StringComparison.OrdinalIgnoreCase);
            html = AddToHead(html, css);
        }
        return html;
    }

    private static string AddToHead(string html, string css)
    {
        var i = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        var tag = "<style>\n" + css + "\n</style>\n";
        return i >= 0 ? html.Insert(i, tag) : tag + html;
    }

    private async Task HandleSocketAsync(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        var remote = ctx.Items["clientIp"] as string ?? "?";
        if (_hub.Paused) { ctx.Response.StatusCode = 503; return; }
        if (!_ac.TryAcquire(remote))
        {
            _hub.Stats.Connections.Reject(RejectKind.ConnLimit, remote);
            AppLog.Warn(Loc.Get("log.access.percli", remote, _o.Access.MaxConnPerClient));
            ctx.Response.StatusCode = 429;
            return;
        }
        try { await HandleSocketCoreAsync(ctx, remote); }
        finally { _ac.Release(remote); }
    }

    private async Task HandleSocketCoreAsync(HttpContext ctx, string remote)
    {
        if (!_hub.Ready)
        {
            AppLog.Warn(Loc.Get("log.viewer.notready", remote));
            ctx.Response.StatusCode = 503;
            return;
        }
        var v = _hub.TryAddViewer(_o.ViewerQueue, remote);
        if (v == null)
        {
            _hub.Stats.Connections.Reject(RejectKind.Full, remote);
            AppLog.Warn(Loc.Get("log.viewer.full", _o.MaxViewers, remote));
            ctx.Response.StatusCode = 503;
            return;
        }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        AppLog.Info(Loc.Get("log.viewer.connect", remote, _hub.ViewerCount));
        var connId = _hub.Stats.Connections.Open(remote, ctx.Request.Headers.UserAgent.ToString());
        _hub.Stats.RaiseViewerJoined(remote, v.CountAtJoin);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var recv = Task.Run(() => DrainIncomingAsync(ws, cts, text =>
        {
            if (text.StartsWith("id:", StringComparison.Ordinal)) _hub.Stats.Connections.SetViewerId(connId, text[3..]);
        }), ctx.RequestAborted);
        try
        {
            await SendAsync(ws, Encoding.UTF8.GetBytes(v.HeaderJson), WebSocketMessageType.Text, cts.Token);
            await SendAsync(ws, v.Confirm, WebSocketMessageType.Binary, cts.Token);
            _hub.Stats.AddBytesOut(v.Confirm.Length + v.HeaderJson.Length);
            await foreach (var frame in v.Reader.ReadAllAsync(cts.Token))
            {
                if (v.Kicked) break;
                await SendAsync(ws, frame, WebSocketMessageType.Binary, cts.Token);
                _hub.Stats.AddBytesOut(frame.Length);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            await cts.CancelAsync();
            _hub.RemoveViewer(v);
            _hub.Stats.Connections.Close(connId);
            await recv;
            await CloseQuietlyAsync(ws, v.Kicked);
            AppLog.Info(Loc.Get("log.viewer.disconnect", remote, _hub.ViewerCount));
        }
    }

    /// <summary>送信に時間がかかる（遅い）視聴者は、タイムアウトで切断する。</summary>
    private static async Task SendAsync(WebSocket ws, byte[] data, WebSocketMessageType type, CancellationToken ct)
    {
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(SendTimeout);
        await ws.SendAsync(data.AsMemory(), type, true, t.Token);
    }

    /// <summary>視聴者からの受信は、閉じ要求の検出と、短い1行の通知（端末の乱数ID）だけ。ほかは読み捨てる。</summary>
    private static async Task DrainIncomingAsync(WebSocket ws, CancellationTokenSource cts, Action<string> onText)
    {
        var buf = new byte[256];
        try
        {
            while (!cts.IsCancellationRequested)
            {
                var r = await ws.ReceiveAsync(buf.AsMemory(), cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                if (r.MessageType == WebSocketMessageType.Text && r.EndOfMessage && r.Count <= 16)
                    onText(Encoding.ASCII.GetString(buf, 0, r.Count));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
        await cts.CancelAsync();
    }

    private static async Task CloseQuietlyAsync(WebSocket ws, bool slow)
    {
        try
        {
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var t = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await ws.CloseAsync(slow ? WebSocketCloseStatus.PolicyViolation : WebSocketCloseStatus.NormalClosure, slow ? "slow" : "", t.Token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
