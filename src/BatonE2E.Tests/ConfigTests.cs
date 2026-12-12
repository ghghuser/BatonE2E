using System.Text;
using BatonE2E.Core.Config;
using BatonE2E.Core.Crypto;
using BatonE2E.Core.Engine;

namespace BatonE2E.Tests;

internal static class ConfigTests
{
    public static void Run()
    {
        var dir = Path.Combine(Path.GetTempPath(), "batone2e-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, "config.json");
        try
        {
            var d = AppSettings.Load(p, out var bad);
            T.Check("設定: 無ければ既定値", d.SourcePort == 8000 && d.Mount == "/stream" && !bad);

            var s = new AppSettings { Mount = "live", SourcePort = 99999, SourceTls = "BOGUS", PageTitle = "日本語の題名", MaxViewers = 0 };
            s.Save(p);
            var r = AppSettings.Load(p, out bad);
            T.Check("設定: 保存して読み戻せる（値は安全な範囲へ補正）",
                r.Mount == "/live" && r.SourcePort == 8000 && r.SourceTls == "auto" && r.PageTitle == "日本語の題名" && r.MaxViewers == 1 && !bad);
            T.Check("設定: 日本語がエスケープされず保存", File.ReadAllText(p).Contains("日本語の題名"));

            r.ViewPort = 9090; r.Save(p);
            r.ViewPort = 9091; r.Save(p);
            var pbd = AppSettings.BackupDir(p);
            T.Check("設定: 変更のたびにバックアップが作られる", Directory.GetFiles(pbd, "config-*.json").Length == 2);
            r.Save(p);
            T.Check("設定: 内容が同じならバックアップを増やさない", Directory.GetFiles(pbd, "config-*.json").Length == 2);
            var b = AppSettings.LoadLatestBackup(p, "");
            T.Check("設定: 最新のバックアップを読み出せる", b != null && b.ViewPort == 9090);

            for (var i = 0; i < 14; i++) { r.ViewPort = 10000 + i; r.Save(p); }
            T.Check("設定: バックアップは直近10件まで", Directory.GetFiles(pbd, "config-*.json").Length == AppSettings.BackupKeep);

            File.WriteAllText(p, "{ これはJSONではない");
            var c = AppSettings.Load(p, out bad);
            T.Check("設定: 壊れていれば既定値で起動し退避する", bad && c.SourcePort == 8000 && Directory.GetFiles(dir, "config.json.broken-*").Length == 1);

            RunProfileSplit(dir);
            RunDraft(dir);

            var o = new AppSettings().ToEngineOptions();
            T.Check("設定: パスワード空なら自動生成", o.SourcePassword.Length >= 16 && o.ViewPassword.Length >= 20);
            var ti = new AppSettings { SourceIdleSec = 45, ViewerQueue = 128 }.ToEngineOptions();
            var tc = new AppSettings { SourceIdleSec = 1, ViewerQueue = 1 }.ToEngineOptions();
            T.Check("設定: 無通信タイムアウトと遅い視聴者の基準（既定30秒・64件）がエンジンへ渡り、範囲外は丸める",
                o.SourceIdleTimeout == TimeSpan.FromSeconds(30) && o.ViewerQueue == 64
                && ti.SourceIdleTimeout == TimeSpan.FromSeconds(45) && ti.ViewerQueue == 128
                && tc.SourceIdleTimeout == TimeSpan.FromSeconds(5) && tc.ViewerQueue == 8);
            var rt = new AppSettings { UpstreamRetrySec = 5, UpstreamRetryMaxSec = 3 }.ToEngineOptions();
            T.Check("設定: 上流への再接続の待ち時間（既定2秒→最大60秒）がエンジンへ渡り、最大が最初より小さければ最初に合わせる",
                o.UpstreamRetryMs == 2000 && o.UpstreamRetryMaxMs == 60_000 && rt.UpstreamRetryMs == 5000 && rt.UpstreamRetryMaxMs == 5000);
            var asd = new AppSettings();
            var asc = new AppSettings { AutoStopViewers = -3, AutoStopMinutes = 0 };
            asc.Normalize();
            T.Check("設定: 自動停止は既定オフ（0人以下が30分）、範囲外は丸め、プロファイルに保存する",
                !asd.AutoStopEnabled && asd.AutoStopViewers == 0 && asd.AutoStopMinutes == 30 && asc.AutoStopViewers == 0 && asc.AutoStopMinutes == 1
                && new AppSettings { AutoStopEnabled = true }.ProfileJson().Contains("AutoStopEnabled"));
            var o2 = new AppSettings { ViewPassword = "固定" }.ToEngineOptions();
            T.Check("設定: パスワード指定ならそのまま使う", o2.ViewPassword == "固定");
            var mir = new AppSettings { Mode = "mirror", UpstreamUrl = "https://a.ts.net/live", ViewPort = 9000, SourcePort = 9000, ViewPassword = "x", SourceTls = "off", SourceBind = "0.0.0.0" };
            T.Check("ミラー設定: 配信ソフト側の設定（同じポート・短いパスワード等）は検査しない", mir.Check() == null && mir.SecurityWarnings().Count == 0);
            T.Check("ミラー設定: 上流URLが空・不正なら保存不可", new AppSettings { Mode = "mirror" }.Check()?.Key == "gui.err.upstream"
                && new AppSettings { Mode = "mirror", UpstreamUrl = "ftp://x" }.Check()?.Field == "UpstreamUrl");
            T.Check("ミラー設定: 自分自身を指すURLは保存不可", new AppSettings { Mode = "mirror", UpstreamUrl = "http://127.0.0.1:8080/", ViewPort = 8080 }.Check()?.Key == "gui.err.upstreamself");
            var md = new AppSettings();
            T.Check("ミラー対策の設定: 既定はページ配信オフ・一覧は空・登録ミラーだけ許可", !md.MirrorServePage && md.AllowedMirrors == "" && md.MirrorPolicy == "listed");
            var mf = new AppSettings { MirrorOrder = "mirrors", ViewPassword = "abcdefgh" };
            T.Check("接続の順番: 既定は元が先。「ミラーが先」はエンジンへ渡り、不正な値は元が先に戻る", md.MirrorOrder == "origin" && !md.ToEngineOptions().MirrorFirst
                && mf.ToEngineOptions().MirrorFirst && new AppSettings { MirrorOrder = "x", ViewPassword = "abcdefgh" }.ToEngineOptions().MirrorFirst == false);
            var mn = new AppSettings { MirrorPolicy = "???", AllowedMirrors = null! };
            mn.Normalize();
            T.Check("ミラー対策の設定: 不正な許可の値は「登録だけ」に戻る", mn.MirrorPolicy == "listed" && mn.AllowedMirrors == "");
            var ml = MirrorUrl.ParseList(new[] { "# memo", "", " https://m1.example/live_mirror-1 ", "https://m1.example/live_mirror-1/", "ws://10.0.0.2:9000/x" });
            T.Check("登録ミラー一覧: 空行とコメントを無視し、重複をまとめて接続先にする", ml.BadLine == null
                && ml.Uris.Select(u => u.AbsoluteUri).SequenceEqual(new[] { "wss://m1.example/live_mirror-1/ws", "ws://10.0.0.2:9000/x/ws" }));
            var mb = new AppSettings { AllowedMirrors = "https://ok.example/a\r\nftp://x" }.Check();
            T.Check("登録ミラー一覧: 不正な行は行番号付きで保存不可", mb?.Key == "gui.err.mirrorlist" && mb.Field == "AllowedMirrors" && mb.Args[0].ToString()!.StartsWith("2:"));
            string Many(int n) => string.Join("\n", Enumerable.Range(1, n).Select(i => $"https://m{i}.example/x"));
            T.Check("登録ミラー一覧: 20件までは保存でき、21件は不可", new AppSettings { AllowedMirrors = Many(20) }.Check() == null
                && new AppSettings { AllowedMirrors = Many(21) }.Check()?.Key == "gui.err.mirrormany");
            T.Check("登録ミラー一覧: ミラーでも不正な行は保存不可で、正しい一覧は保存できる",
                new AppSettings { Mode = "mirror", UpstreamUrl = "https://a.ts.net/x", ViewPort = 9000, AllowedMirrors = "ftp://x" }.Check()?.Key == "gui.err.mirrorlist"
                && new AppSettings { Mode = "mirror", UpstreamUrl = "https://a.ts.net/x", ViewPort = 9000, AllowedMirrors = "https://ok.example/a_mirror-1" }.Check() == null);
            T.Check("ミラー対策の警告: 元の「誰でも」は警告し、ミラーのページ配信は警告せず、使わない側の設定では出ない",
                new AppSettings { MirrorPolicy = "any" }.SecurityWarnings().SequenceEqual(new[] { "gui.sec.anymirror" })
                && new AppSettings { Mode = "mirror", MirrorServePage = true }.SecurityWarnings().Count == 0   // ミラー運営者自身には警告しない
                && new AppSettings { MirrorServePage = true }.SecurityWarnings().Count == 0
                && new AppSettings { Mode = "mirror", MirrorPolicy = "any" }.SecurityWarnings().Count == 0);
            var src = new AppSettings { AllowedMirrors = "https://m.example/x", MirrorPolicy = "any", MirrorServePage = true, ViewPassword = "abcdefgh", SourcePassword = "src-secret" }.ToEngineOptions();
            src.Validate();
            src.Validate();
            T.Check("ミラー対策の設定: 元のエンジン設定へ一覧と許可が渡り、ページ配信は無効（検査を2回しても変わらない）",
                src.AllowedMirrors.SequenceEqual(new[] { "https://m.example/x" }) && src.MirrorPolicy == MirrorPolicy.Any && !src.MirrorServePage);
            var dst = new AppSettings { Mode = "mirror", UpstreamUrl = "https://a.ts.net/x", ViewPort = 9000, MirrorServePage = true, AllowedMirrors = "https://m.example/x", MirrorPolicy = "any" }.ToEngineOptions();
            dst.Validate();
            T.Check("ミラー対策の設定: ミラーのエンジン設定はページ配信を引き継ぎ、元の一覧と許可は使わない",
                dst.MirrorServePage && dst.AllowedMirrors.Count == 0 && dst.MirrorPolicy == MirrorPolicy.Listed);
            T.Check("テーマ: 既定はauto、不正な値はautoに戻る。light/darkはそのまま", new AppSettings().Theme == "auto" && NormTheme("blue") == "auto" && NormTheme("light") == "light" && NormTheme("dark") == "dark");
            var pq = Path.Combine(dir, "snd.json");
            new AppSettings { NotifySoundEnabled = false, Theme = "dark" }.Save(pq);
            var rq = AppSettings.TryRead(pq);
            T.Check("通知音のオンオフ・テーマ: 既定はオン/auto。保存して読み戻しても保たれる", new AppSettings().NotifySoundEnabled && rq != null && !rq.NotifySoundEnabled && rq.Theme == "dark");
            T.Check("言語: 既定はsystem、不正な値もsystemに戻る。ja/enはそのまま", new AppSettings().Language == "system" && Norm("fr") == "system" && Norm("ja") == "ja" && Norm("en") == "en");
            T.Check("言語: systemはOSの言語が日本語ならja、それ以外はen", BatonE2E.Core.Loc.Resolve("system", "ja") == "ja" && BatonE2E.Core.Loc.Resolve("system", "JA") == "ja"
                && BatonE2E.Core.Loc.Resolve("system", "en") == "en" && BatonE2E.Core.Loc.Resolve("system", "fr") == "en" && BatonE2E.Core.Loc.Resolve("ja", "en") == "ja" && BatonE2E.Core.Loc.Resolve("en", "ja") == "en");
            T.Check("ミラー設定: ミラー番号は1〜99に収まる", Num(0) == 1 && Num(5) == 5 && Num(500) == 99);
            T.Check("ミラー設定: 通常モードではURLが空でも問題なし・不正なモード名は通常に戻る",
                new AppSettings { UpstreamUrl = "" }.Check() == null && new AppSettings { Mode = "???" }.IsMirror == false);
            var mo = mir.ToEngineOptions();
            T.Check("ミラー設定: エンジン設定へ変換するとミラーになり、パスワードは作らない", mo.IsMirror && mo.UpstreamUrl == mir.UpstreamUrl && mo.SourcePassword == "" && mo.ViewPassword == "");
            T.Check("ミラー設定: 通常モードではミラーにならない", !new AppSettings { UpstreamUrl = "https://a.ts.net/x" }.ToEngineOptions().IsMirror);
            T.Check("パスワード: 7文字は拒否・8文字は許可", new AppSettings { ViewPassword = "abcdefg" }.Check() != null && new AppSettings { ViewPassword = "abcdefgh" }.Check() == null);
            T.Check("パスワード: 日本語8文字は許可・12文字未満は警告", new AppSettings { ViewPassword = "ぱすわーどです" + "ね" }.Check() == null && new AppSettings { ViewPassword = "ぱすわーどですね" }.IsWeakViewPassword);
            // 日本語（濁点の合成/分解違い）でも同じ鍵になること（NFC正規化）
            var nfc = "ぱすわーど".Normalize(NormalizationForm.FormC);
            var nfd = "ぱすわーど".Normalize(NormalizationForm.FormD);
            using var jenc = FrameEncryptor.Create(nfc, CryptoConstants.DefaultIterations);
            var jhdr = StreamHeader.Parse(jenc.Header.ToJson())!;
            using var jdec = FrameDecryptor.Create(nfd, jhdr);
            T.Check("パスワード: 日本語（NFC/NFD違い）でも確認ブロックを検証できる", nfc != nfd && jdec.VerifyConfirmation(jenc.ConfirmationFrame()));
            T.Check("視聴パス: 正規化", EngineOptions.NormalizeViewPath("") == "/" && EngineOptions.NormalizeViewPath("live") == "/live"
                && EngineOptions.NormalizeViewPath("/a/b/") == "/a/b" && EngineOptions.NormalizeViewPath("/a b") == "/"
                && EngineOptions.NormalizeViewPath("/a/../b") == "/" && EngineOptions.NormalizeViewPath("/a?x") == "/" && EngineOptions.NormalizeViewPath("/日本") == "/"
                && EngineOptions.NormalizeViewPath("//") == "/" && EngineOptions.NormalizeViewPath("/a//b") == "/");
            T.Check("sourceの待ち受け: 外部アドレスはTLSなし・弱いパスワードを拒否",
                new AppSettings { SourceBind = "0.0.0.0", SourceTls = "off" }.Check() != null
                && new AppSettings { SourceBind = "0.0.0.0", SourcePassword = "short" }.Check() != null
                && new AppSettings { SourceBind = "0.0.0.0", SourcePassword = "long-enough-pass" }.Check() == null
                && new AppSettings { SourceBind = "127.0.0.1", SourceTls = "off", SourcePassword = "a" }.Check() == null);
            var nb = new AppSettings { SourceBind = "不正" }; nb.Normalize();
            T.Check("sourceの待ち受け: 不正な値は127.0.0.1へ戻す", nb.SourceBind == "127.0.0.1");
            var bad1 = new AppSettings { DenyRules = "ip:1.1.1.1\nfoo:bar" }.Check();
            T.Check("設定: 拒否リストの誤りは行番号付きで検出", bad1 != null && bad1.Key == "gui.err.denyrule" && bad1.Field == "DenyRules" && bad1.Args[0].ToString()!.StartsWith("2:"));
            T.Check("設定: 正しい拒否リストは通る", new AppSettings { DenyRules = "# memo\nip:1.1.1.1\nua:bot" }.Check() == null);
            var sw = new AppSettings { SourceTls = "off", AcceptAnySourceUser = true, MaxConnPerClient = 0, RateMaxRequests = 0, UseProxyHeader = false, ViewPassword = "abcdefgh", SourcePassword = "abc" }.SecurityWarnings();
            T.Check("セキュリティ警告: 下がる設定を全て検出", new[] { "gui.sec.tlsoff", "gui.sec.anyuser", "gui.sec.weakview", "gui.sec.weaksrc", "gui.sec.noconnlimit", "gui.sec.norate", "gui.sec.noproxy" }.All(sw.Contains));
            T.Check("セキュリティ警告: 既定の設定では出ない", new AppSettings().SecurityWarnings().Count == 0);
            T.Check("設定: 受け口と視聴のポート重複を検出", new AppSettings { SourcePort = 8000, ViewPort = 8000 }.Check() != null);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    private static void RunProfileSplit(string dir)
    {
        var d1 = Path.Combine(dir, "split");
        Directory.CreateDirectory(d1);
        var m = Path.Combine(d1, "config.json");
        var a = new AppSettings { SourcePort = 9555, Theme = "dark", PageTitle = "夜", CurrentProfile = "夜用" };
        a.Save(m);
        var cfgText = File.ReadAllText(m);
        T.Check("保存: プロファイル使用中のconfig.jsonは全体設定と現在のプロファイル名だけ", cfgText.Contains("\"CurrentProfile\"") && cfgText.Contains("\"Theme\"") && !cfgText.Contains("SourcePort") && !cfgText.Contains("PageTitle"));
        var profText = File.ReadAllText(Path.Combine(d1, "profiles", "夜用.json"));
        T.Check("保存: プロファイルに中継の設定が入り、全体設定は入らない", profText.Contains("9555") && profText.Contains("夜") && !profText.Contains("Theme") && !profText.Contains("CurrentProfile"));
        var l = AppSettings.Load(m, out _);
        T.Check("読込: 現在のプロファイルと全体設定を合わせて読む", l.CurrentProfile == "夜用" && l.SourcePort == 9555 && l.Theme == "dark" && l.PageTitle == "夜");

        l.CurrentProfile = "朝用"; l.SourcePort = 9777; l.Save(m);
        var l2 = AppSettings.Load(m, out _);
        T.Check("プロファイル: 現在のプロファイル名のファイルを読む（他のプロファイルは変わらない）",
            l2.CurrentProfile == "朝用" && l2.SourcePort == 9777 && ProfileStore.Load(m, "夜用", l2)!.SourcePort == 9555);

        l2.CurrentProfile = ""; l2.SourcePort = 9888; l2.Save(m);
        var l3 = AppSettings.Load(m, out _);
        T.Check("（なし）: プロファイル名が空なら全項目をconfig.jsonに保存して読む", l3.CurrentProfile == "" && l3.SourcePort == 9888 && File.ReadAllText(m).Contains("SourcePort"));

        var d3 = Path.Combine(dir, "split3");
        Directory.CreateDirectory(d3);
        File.WriteAllText(Path.Combine(d3, "config.json"), "{ \"CurrentProfile\": \"../evil\", \"SourcePort\": 9003 }");
        var mg3 = AppSettings.Load(Path.Combine(d3, "config.json"), out _);
        T.Check("設定: config.jsonの不正なプロファイル名はフォルダ外を読まず「（なし）」扱い", mg3.CurrentProfile == "" && mg3.SourcePort == 9003 && !File.Exists(Path.Combine(d3, "evil.json")));
    }

    private static void RunDraft(string dir)
    {
        foreach (var profile in new[] { "", "夜用" })
        {
            var label = profile.Length == 0 ? "控え（プロファイルなし）: " : "控え（プロファイルあり）: ";
            var d = Path.Combine(dir, "draft" + profile.Length);
            Directory.CreateDirectory(d);
            var m = Path.Combine(d, "config.json");
            var saved = new AppSettings { SourcePort = 9100, CurrentProfile = profile };
            saved.Save(m);
            var screen = new AppSettings { SourcePort = 9200, CurrentProfile = profile, ViewPassword = "abc" };
            saved.SaveConfig(m, screen);
            var loaded = AppSettings.Load(m, out var bad);
            var draft = AppSettings.LoadDraft(m, loaded);
            T.Check(label + "保存済みの内容は変えずに、画面の内容を復元できる", !bad && loaded.SourcePort == 9100 && loaded.CurrentProfile == profile
                && draft != null && draft.SourcePort == 9200 && draft.ViewPassword == "abc" && draft.CurrentProfile == profile);
            if (profile.Length > 0)
                T.Check(label + "プロファイルのファイルは書き換えない", ProfileStore.Load(m, profile, loaded)!.SourcePort == 9100);

            var bdir = AppSettings.BackupDir(m);
            int Backups() => Directory.Exists(bdir) ? Directory.GetFiles(bdir, "config-*.json").Length : 0;
            var before = Backups();
            for (var i = 0; i < 5; i++) { screen.SourcePort = 9300 + i; saved.SaveConfig(m, screen); }
            T.Check(label + "控えだけの書き換えではバックアップを増やさない", Backups() == before);

            saved.SaveConfig(m, saved);
            T.Check(label + "保存済みと同じ内容なら控えを残さない", !File.ReadAllText(m).Contains("\"Draft\"") && AppSettings.LoadDraft(m, saved) == null);
            saved.SaveConfig(m, screen);
            screen.Save(m);
            T.Check(label + "保存すると控えは消える", AppSettings.LoadDraft(m, AppSettings.Load(m, out _)) == null);
        }
        var broken = Path.Combine(dir, "draft-broken.json");
        File.WriteAllText(broken, "{ \"Draft\": { \"SourcePort\": \"abc\" } }");
        T.Check("控え: 壊れた控え・ファイルが無い場合は復元しない", AppSettings.LoadDraft(broken, new AppSettings()) == null
            && AppSettings.LoadDraft(Path.Combine(dir, "none.json"), new AppSettings()) == null);
        T.Check("全体の設定の比較: 中継の設定の違いは無視し、全体の設定の違いは検出する", new AppSettings { SourcePort = 1 }.SameGlobals(new AppSettings())
            && !new AppSettings { Theme = "dark" }.SameGlobals(new AppSettings()));
    }

    private static string NormTheme(string t) { var s = new AppSettings { Theme = t }; s.Normalize(); return s.Theme; }

    private static string Norm(string lang) { var s = new AppSettings { Language = lang }; s.Normalize(); return s.Language; }
    private static int Num(int n) { var s = new AppSettings { MirrorNumber = n }; s.Normalize(); return s.MirrorNumber; }
}
