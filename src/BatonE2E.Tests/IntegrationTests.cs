using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using BatonE2E.Core.Crypto;
using BatonE2E.Core.Engine;
using BatonE2E.Core.Logging;

namespace BatonE2E.Tests;

/// <summary>エンジンをプロセス内で起動し、PUT / SOURCE / ICE/1.0 で流し込んで、WebSocketで受信・復号して照合する。</summary>
internal static class IntegrationTests
{
    private const string ViewPw = "view-passphrase-0123456789";
    private const string SrcPw = "src-secret";

    internal sealed class Viewer
    {
        public readonly List<(FrameType type, byte[] data)> Frames = new();
        public string? Failure;
        public bool PasswordOk;
        public string HeaderJson = "";
        public readonly ClientWebSocket Ws = new();
        public readonly object Gate = new();

        public Task RunAsync(int port, string password) => RunAsync(port, "", password);

        /// <summary>viewPath は視聴ページのパス（ルートなら空）。WebSocketは「パス/ws」。</summary>
        public async Task RunAsync(int port, string viewPath, string password)
        {
            await Ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}{viewPath}/ws"), CancellationToken.None);
            var buf = new byte[65536];
            FrameDecryptor? dec = null;
            var first = true;
            while (Ws.State == WebSocketState.Open)
            {
                var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await Ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
                    ms.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Close) break;
                var bytes = ms.ToArray();
                if (r.MessageType == WebSocketMessageType.Text)
                {
                    HeaderJson = Encoding.UTF8.GetString(bytes);
                    dec = FrameDecryptor.Create(password, StreamHeader.Parse(HeaderJson)!);
                }
                else if (first) { PasswordOk = dec!.VerifyConfirmation(bytes); first = false; }
                else
                {
                    var st = dec!.TryDecrypt(bytes, out var t, out var p);
                    lock (Gate) { if (st == DecryptStatus.Ok) Frames.Add((t, p)); else Failure = st.ToString(); }
                }
            }
        }

        public byte[] Audio() { lock (Gate) return Frames.Where(f => f.type == FrameType.Audio).SelectMany(f => f.data).ToArray(); }
        public bool Has(FrameType t, string text) { lock (Gate) return Frames.Any(f => f.type == t && Encoding.UTF8.GetString(f.data).Contains(text)); }
    }

    public static async Task RunAsync()
    {
        AppLog.ToConsole = false;
        var o = new EngineOptions
        {
            SourcePort = FreePort(), ViewPort = FreePort(), SourcePassword = SrcPw, ViewPassword = ViewPw,
            Iterations = 100_000, ChunkSize = 1024, MaxViewers = 2, Mount = "/m",
            Access = new AccessOptions { RateMaxRequests = 0, MaxConnPerClient = 0 },
            CertDir = Path.Combine(Path.GetTempPath(), "baton-it-" + Guid.NewGuid().ToString("N")),
        };
        await using var eng = new RelayEngine(o);
        await eng.StartAsync();
        var joined = 0;
        eng.Stats.ViewerJoined += (_, _) => Interlocked.Increment(ref joined);

        var srcEvents = 0;
        eng.Stats.SourceChanged += on => { if (on) Interlocked.Increment(ref srcEvents); };
        var v = new Viewer();
        var vtask = Task.Run(() => v.RunAsync(o.ViewPort, ViewPw));
        await WaitAsync(() => v.PasswordOk);
        T.Check("結合: 確認ブロックが検証できる", v.PasswordOk);
        T.Check("結合: ヘッダーのmimeはaudio/mpeg", v.HeaderJson.Contains("audio/mpeg"));

        var rnd = new Random(7);
        byte[] Data(int n) { var b = new byte[n]; rnd.NextBytes(b); return b; }
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("source:" + SrcPw));

        // (a) PUT + chunked
        var d1 = Data(20_000);
        var r1 = await SendAsync(o.SourcePort, $"PUT /m HTTP/1.1\r\nAuthorization: Basic {basic}\r\nContent-Type: audio/mpeg\r\nTransfer-Encoding: chunked\r\n\r\n", Chunked(d1));
        T.Check("結合: PUT/chunked 応答200", r1.StartsWith("HTTP/1.1 200"));
        await WaitAsync(() => v.Audio().Length >= d1.Length);
        T.Check("結合: PUT/chunked 受信・復号した音声が元と一致", v.Audio().SequenceEqual(d1));

        // (b) SOURCE HTTP/1.0（形式変更もあり）
        var d2 = Data(15_000);
        var r2 = await SendAsync(o.SourcePort, $"SOURCE /m HTTP/1.0\r\nAuthorization: Basic {basic}\r\nContent-Type: audio/aac\r\n\r\n", d2);
        T.Check("結合: SOURCE 応答200", r2.StartsWith("HTTP/1.0 200"));
        await WaitAsync(() => v.Audio().Length >= d1.Length + d2.Length);
        T.Check("結合: SOURCE 音声が一致", v.Audio().SequenceEqual(d1.Concat(d2)));
        T.Check("結合: 形式変更(audio/aac)が通知される", v.Has(FrameType.FormatChange, "audio/aac"));

        // (c) 旧形式 ICE/1.0
        var d3 = Data(9_000);
        var r3 = await SendAsync(o.SourcePort, $"SOURCE {SrcPw} /m ICE/1.0\r\ncontent-type: audio/mpeg\r\nice-name: test\r\n\r\n", d3);
        T.Check("結合: ICE/1.0 応答200", r3.StartsWith("HTTP/1.0 200"));
        await WaitAsync(() => v.Audio().Length >= d1.Length + d2.Length + d3.Length);
        T.Check("結合: ICE/1.0 音声が一致", v.Audio().SequenceEqual(d1.Concat(d2).Concat(d3)));
        T.Check("結合: 形式がmp3へ戻る通知", v.Has(FrameType.FormatChange, "audio/mpeg"));

        // (d) oddcastの実機で確認した形式: SOURCE /mount ICE/1.0（要求行が3語。認証はBasicヘッダー）
        var d4 = Data(6_000);
        var r4 = await SendAsync(o.SourcePort, $"SOURCE /m ICE/1.0\r\ncontent-type: audio/mpeg\r\nAuthorization: Basic {basic}\r\nice-name: test\r\n\r\n", d4);
        T.Check("結合: SOURCE /mount ICE/1.0（3語形式）応答200", r4.StartsWith("HTTP/1.0 200"));
        await WaitAsync(() => v.Audio().Length >= d1.Length + d2.Length + d3.Length + d4.Length);
        T.Check("結合: SOURCE /mount ICE/1.0 音声が一致", v.Audio().SequenceEqual(d1.Concat(d2).Concat(d3).Concat(d4)));

        T.Check("結合: 送信元の接続が通知される", Volatile.Read(ref srcEvents) > 0);

        // 曲名更新
        var m = await SendAsync(o.SourcePort, $"GET /admin/metadata?mode=updinfo&mount=/m&song=%E6%9B%B2%E5%90%8D+A HTTP/1.0\r\nAuthorization: Basic {basic}\r\n\r\n", Array.Empty<byte>());
        T.Check("結合: メタデータ更新 応答200", m.StartsWith("HTTP/1.0 200"));
        await WaitAsync(() => v.Has(FrameType.Metadata, "曲名 A"));
        T.Check("結合: 曲名が暗号化されて視聴者へ届く", v.Has(FrameType.Metadata, "曲名 A"));

        // 曲名が Shift_JIS で届いても読める
        await SendAsync(o.SourcePort, $"GET /admin/metadata?mode=updinfo&mount=/m&song=%8B%C8%96%BC+B HTTP/1.0\r\nAuthorization: Basic {basic}\r\n\r\n", Array.Empty<byte>());
        await WaitAsync(() => v.Has(FrameType.Metadata, "曲名 B"));
        T.Check("結合: Shift_JIS の曲名も読める", v.Has(FrameType.Metadata, "曲名 B") && eng.Stats.SongTitle == "曲名 B");

        // 配信の情報（番組名など）。http/https 以外の関連URLは捨てる
        var hd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ice-name"] = "番組\u0001A", ["ice-genre"] = "Pop", ["ice-description"] = new string('x', 400),
            ["ice-url"] = "https://example.com/p", ["ice-bitrate"] = "128",
        };
        var info = StreamInfo.From(k => hd.TryGetValue(k, out var x) ? x : null);
        T.Check("配信情報: ヘッダーから読み取る",
            info is { Name: "番組A", Genre: "Pop", Url: "https://example.com/p", Bitrate: 128 } && info.Description.Length == 300);
        // ねとらじ形式のDJ名（x-ladio-info）。ヘッダー値は1文字＝1バイトで読み込まれている
        hd["x-ladio-info"] = "charset=sjis;dj=%82%C4%82%B7%82%C6%20DJ%2B";
        hd["ice-name"] = "\u0094\u00D4\u0091g";   // 「番組」の Shift_JIS
        var sj = StreamInfo.From(k => hd.TryGetValue(k, out var x) ? x : null);
        T.Check("配信情報: DJ名（Shift_JIS）と、指定した文字コードの番組名", sj is { Dj: "てすと DJ+", Name: "番組" });
        hd["x-ladio-info"] = "charset=utf8;dj=%E3%81%82";
        T.Check("配信情報: DJ名（UTF-8）", StreamInfo.From(k => hd.TryGetValue(k, out var x) ? x : null).Dj == "あ");
        hd["x-ladio-info"] = "dj=%82%A0";
        T.Check("配信情報: 文字コード指定なしのDJ名は自動判定", StreamInfo.From(k => hd.TryGetValue(k, out var x) ? x : null).Dj == "あ");
        T.Check("配信情報: DJ名がなければ空", info.Dj == "");
        T.Check("配信情報: http以外のURLは捨てる", StreamInfo.WebUrl("javascript:alert(1)") == "" && StreamInfo.WebUrl("ftp://a/b") == "" && StreamInfo.WebUrl("https://u:p@a/") == "");

        T.Check("結合: 配信情報に視聴者数が入る", v.Has(FrameType.Metadata, "\"viewers\":1"));

        // 備考と、視聴ページに載せない項目（載せない項目は送らない）
        T.Check("配信情報: 載せない項目の指定をそろえる", StreamInfo.NormalizeHidden(" url,x, name ,url") == "name,url");
        using (var live = new TcpClient())
        {
            await live.ConnectAsync("127.0.0.1", o.SourcePort);
            await live.GetStream().WriteAsync(Encoding.Latin1.GetBytes($"SOURCE /m HTTP/1.0\r\nAuthorization: Basic {basic}\r\nContent-Type: audio/mpeg\r\nice-name: shownname\r\nice-genre: hiddengenre\r\n\r\n"));
            await WaitAsync(() => eng.Stats.Info.Name == "shownname");
            eng.SetPageInfo("備考テスト", "genre");
            await WaitAsync(() => v.Has(FrameType.Metadata, "備考テスト"));
            string sent;
            lock (v.Gate) sent = v.Frames.Where(f => f.type == FrameType.Metadata).Select(f => Encoding.UTF8.GetString(f.data)).LastOrDefault(x => x.Contains("備考テスト")) ?? "";
            T.Check("結合: 備考が届き、載せない項目は送られない", sent.Contains("shownname") && !sent.Contains("hiddengenre"));
        }
        eng.SetPageInfo("", "");

        // 視聴ページの題名の色（"#RRGGBB" だけを埋め込む）
        T.Check("設定: 色の指定は #RRGGBB だけ", EngineOptions.NormalizeColor("#a1b2c3") == "#A1B2C3" && EngineOptions.NormalizeColor("red}</style>") == "" && EngineOptions.NormalizeColor("#12345g") == "");
        o.TitleColor = "#3366CC";
        using (var web = new HttpClient())
        {
            var html = await web.GetStringAsync($"http://127.0.0.1:{o.ViewPort}/");
            T.Check("結合: 視聴ページに題名の色が入る", html.Contains("#h1{color:#3366CC}"));
        }
        o.TitleColor = "";

        // AAC+ の別名は audio/aac として扱う
        await SendAsync(o.SourcePort, $"SOURCE /m HTTP/1.0\r\nAuthorization: Basic {basic}\r\nContent-Type: audio/aacp\r\n\r\n", Array.Empty<byte>());
        await WaitAsync(() => eng.Stats.SourceMime == "audio/aac");
        T.Check("結合: audio/aacp は audio/aac になる", eng.Stats.SourceMime == "audio/aac");

        // 何も届かない送信元は切断される
        var usual = o.SourceIdleTimeout;
        o.SourceIdleTimeout = TimeSpan.FromSeconds(1);
        using (var silent = new TcpClient())
        {
            await silent.ConnectAsync("127.0.0.1", o.SourcePort);
            var ss = silent.GetStream();
            await ss.WriteAsync(Encoding.Latin1.GetBytes($"SOURCE /m HTTP/1.0\r\nAuthorization: Basic {basic}\r\nContent-Type: audio/mpeg\r\n\r\n"));
            var rb = new byte[256];
            using var limit = new CancellationTokenSource(10_000);
            var closed = false;
            try { while (await ss.ReadAsync(rb, limit.Token) > 0) { } closed = true; }
            catch (IOException) { closed = true; }
            catch (OperationCanceledException) { }
            T.Check("結合: 無通信の送信元は切断される", closed);
        }
        o.SourceIdleTimeout = usual;

        // 認証失敗・不明形式
        var bad = Convert.ToBase64String(Encoding.UTF8.GetBytes("source:wrong"));
        var a1 = await SendAsync(o.SourcePort, $"PUT /m HTTP/1.1\r\nAuthorization: Basic {bad}\r\n\r\n", Array.Empty<byte>());
        T.Check("結合: 誤パスワードは401", a1.StartsWith("HTTP/1.0 401"));
        T.Check("結合: 直前の失敗が記録される", eng.Stats.LastProblem != null);
        var a2 = await SendAsync(o.SourcePort, "SOURCE wrong /m ICE/1.0\r\n\r\n", Array.Empty<byte>());
        T.Check("結合: ICE/1.0の誤パスワードは401", a2.StartsWith("HTTP/1.0 401"));
        var a3 = await SendAsync(o.SourcePort, "HELLO WORLD\r\n\r\n", Array.Empty<byte>());
        T.Check("結合: 不明形式は400", a3.StartsWith("HTTP/1.0 400"));

        // 暗号化の自己検査・全体の健全性
        T.Check("結合: 全フレームで復号・連番検査が成功（失敗なし）", v.Failure == null);
        T.Check("結合: 視聴者の接続イベントが1回通知される", Volatile.Read(ref joined) == 1);
        T.Check("結合: 最大同時接続1・延べ接続1", eng.Stats.PeakViewers == 1 && eng.Stats.TotalViewers == 1);
        T.Check("結合: 視聴者への送信量が統計に入る（音声の合計以上）", eng.Stats.BytesOut >= d1.Length + d2.Length + d3.Length + d4.Length);
        T.Check("結合: 自己検査が実行され、失敗0", eng.Stats.CheckOk > 0 && eng.Stats.CheckNg == 0);

        // 視聴者数の上限（MaxViewers=2: 1人目=v、2人目は可、3人目は拒否）
        var v2 = new Viewer();
        _ = Task.Run(() => v2.RunAsync(o.ViewPort, ViewPw));
        await WaitAsync(() => v2.PasswordOk);
        T.Check("結合: 2人目の視聴者は接続できる", v2.PasswordOk);
        T.Check("結合: 最大同時接続2・延べ接続2", eng.Stats.PeakViewers == 2 && eng.Stats.TotalViewers == 2);
        var rejected = false;
        try { using var v3 = new ClientWebSocket(); await v3.ConnectAsync(new Uri($"ws://127.0.0.1:{o.ViewPort}/ws"), CancellationToken.None); }
        catch (WebSocketException) { rejected = true; }
        T.Check("結合: 上限を超える接続は拒否", rejected);
        eng.SetMaxViewers(3);
        var raised = true;
        try { using var v4 = new ClientWebSocket(); await v4.ConnectAsync(new Uri($"ws://127.0.0.1:{o.ViewPort}/ws"), CancellationToken.None); }
        catch (WebSocketException) { raised = false; }
        T.Check("結合: 中継中に上限を上げると接続できる", raised);
        eng.SetPaused(true);
        var paused = false;
        try { using var v5 = new ClientWebSocket(); await v5.ConnectAsync(new Uri($"ws://127.0.0.1:{o.ViewPort}/ws"), CancellationToken.None); }
        catch (WebSocketException) { paused = true; }
        T.Check("結合: 一時停止中は新しい接続を断る", paused);
        eng.SetPaused(false);
        eng.SetMaxViewers(2);
        T.Check("結合: 拒否された接続は延べ接続に数えない", eng.Stats.TotalViewers == 3 && eng.Stats.PeakViewers == 3);

        // 視聴ページ
        using var http = new HttpClient();
        var page = await http.GetStringAsync($"http://127.0.0.1:{o.ViewPort}/");
        T.Check("結合: 視聴ページが配信される", page.Contains("<title>ライブ配信</title>") && !page.Contains("BatonE2E") && page.Contains("E2ERADIO1"));

        try { Directory.Delete(o.CertDir!, true); } catch (IOException) { }
        try { await v.Ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch (WebSocketException) { }
        _ = vtask;
    }

    /// <summary>送信が重なったとき: 既定は新しい接続に乗り換え、KeepFirstSourceなら後から来た接続を断る。</summary>
    public static async Task ConflictAsync()
    {
        AppLog.ToConsole = false;
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("source:" + SrcPw));
        string Head() => $"PUT /m HTTP/1.1\r\nAuthorization: Basic {basic}\r\nContent-Type: audio/mpeg\r\nTransfer-Encoding: chunked\r\n\r\n";
        foreach (var keep in new[] { false, true })
        {
            var o = new EngineOptions
            {
                SourcePort = FreePort(), ViewPort = FreePort(), SourcePassword = SrcPw, ViewPassword = ViewPw,
                Iterations = 100_000, ChunkSize = 1024, MaxViewers = 2, Mount = "/m", KeepFirstSource = keep,
                Access = new AccessOptions { RateMaxRequests = 0, MaxConnPerClient = 0 },
                CertDir = Path.Combine(Path.GetTempPath(), "baton-it-" + Guid.NewGuid().ToString("N")),
            };
            await using var eng = new RelayEngine(o);
            await eng.StartAsync();
            var label = keep ? "最初を保つ" : "乗り換え";

            using var a = new TcpClient();
            await a.ConnectAsync("127.0.0.1", o.SourcePort);
            var sa = a.GetStream();
            await sa.WriteAsync(Encoding.Latin1.GetBytes(Head()));
            var buf = new byte[1024];
            using var c1 = new CancellationTokenSource(5000);
            var n = await sa.ReadAsync(buf, c1.Token);
            T.Check($"結合(送信の重なり/{label}): 最初の接続は200", Encoding.Latin1.GetString(buf, 0, n).StartsWith("HTTP/1.1 200"));
            await WaitAsync(() => eng.Stats.SourceActive);

            var rb = await SendAsync(o.SourcePort, Head(), Array.Empty<byte>());
            if (keep)
            {
                T.Check($"結合(送信の重なり/{label}): 後から来た接続は403で断る", rb.StartsWith("HTTP/1.0 403"));
                await sa.WriteAsync(Encoding.ASCII.GetBytes("5\r\nhello\r\n"));
                await sa.FlushAsync();
                T.Check($"結合(送信の重なり/{label}): 最初の接続は送信中のまま", a.Connected && eng.Stats.SourceActive);
            }
            else
            {
                T.Check($"結合(送信の重なり/{label}): 後から来た接続は200で受け付ける", rb.StartsWith("HTTP/1.1 200"));
                using var c2 = new CancellationTokenSource(5000);
                var closed = false;
                try { closed = await sa.ReadAsync(buf, c2.Token) == 0; } catch (IOException) { closed = true; }
                T.Check($"結合(送信の重なり/{label}): 古い接続は切られる", closed);
            }
        }
    }

    internal static byte[] Chunked(byte[] d)
    {
        var ms = new MemoryStream();
        var sizes = new[] { 1, 700, 4096, 333, 8000 };
        var pos = 0; var i = 0;
        while (pos < d.Length)
        {
            var n = Math.Min(sizes[i++ % sizes.Length], d.Length - pos);
            ms.Write(Encoding.ASCII.GetBytes($"{n:x}\r\n")); ms.Write(d, pos, n); ms.Write("\r\n"u8);
            pos += n;
        }
        ms.Write("0\r\n\r\n"u8);
        return ms.ToArray();
    }

    /// <summary>ヘッダーを送り、応答の先頭を読み、本文を送って接続を閉じる。応答の文字列を返す。</summary>
    internal static async Task<string> SendAsync(int port, string head, byte[] body)
    {
        using var c = new TcpClient();
        await c.ConnectAsync("127.0.0.1", port);
        var s = c.GetStream();
        await s.WriteAsync(Encoding.Latin1.GetBytes(head));
        var buf = new byte[1024];
        using var cts = new CancellationTokenSource(5000);
        var n = await s.ReadAsync(buf, cts.Token);
        var resp = Encoding.Latin1.GetString(buf, 0, n);
        if (body.Length > 0) { await s.WriteAsync(body); await s.FlushAsync(); }
        await Task.Delay(100);
        return resp;
    }

    internal static async Task WaitAsync(Func<bool> cond, int ms = 10_000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!cond() && DateTime.UtcNow < end) await Task.Delay(50);
    }

    internal static int FreePort()
    {
        var l = new TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var p = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }
}
