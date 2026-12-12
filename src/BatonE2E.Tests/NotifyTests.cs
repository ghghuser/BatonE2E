using BatonE2E.Core.Config;
using BatonE2E.Core.Engine;

namespace BatonE2E.Tests;

internal static class NotifyTests
{
    public static void Run()
    {
        HeaderTextCases();
        var n = new JoinNotifier();
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0);
        T.Check("通知音: 最初の接続は鳴らす", n.ShouldNotify("1.1.1.1", t0));
        T.Check("通知音: 全体で3秒以内の接続は鳴らさない", !n.ShouldNotify("2.2.2.2", t0.AddSeconds(2)));
        T.Check("通知音: 3秒たてば別の接続元は鳴らす", n.ShouldNotify("2.2.2.2", t0.AddSeconds(4)));
        T.Check("通知音: 同じ接続元は30秒以内は鳴らさない（再接続の連打対策）", !n.ShouldNotify("1.1.1.1", t0.AddSeconds(20)));
        T.Check("通知音: 同じ接続元も30秒たてば鳴らす", n.ShouldNotify("1.1.1.1", t0.AddSeconds(65)));

        var cu = new JoinNotifier(10, 1);
        T.Check("通知音の間引き: 設定した秒数（同じ接続元10秒・全体1秒）で動き、0なら制限なし",
            cu.ShouldNotify("a", t0) && !cu.ShouldNotify("b", t0) && cu.ShouldNotify("b", t0.AddSeconds(2)) && !cu.ShouldNotify("a", t0.AddSeconds(5)) && cu.ShouldNotify("a", t0.AddSeconds(11))
            && new JoinNotifier(0, 0).ShouldNotify("x", t0) && new JoinNotifier(0, 0).ShouldNotify("x", t0));
        var nf = new AppSettings { NotifyPerClientSec = -5, NotifyGlobalSec = 99999 };
        nf.Normalize();
        T.Check("通知音の間引き: 既定30秒・3秒、範囲外は丸め、全体の設定として扱う", new AppSettings().NotifyPerClientSec == 30 && new AppSettings().NotifyGlobalSec == 3
            && nf.NotifyPerClientSec == 0 && nf.NotifyGlobalSec == 3600 && !new AppSettings { NotifyGlobalSec = 9 }.ProfileJson().Contains("NotifyGlobalSec"));
        var big = new JoinNotifier();
        var t = t0;
        var okAll = true;
        for (var i = 0; i < 3000; i++) { t = t.AddSeconds(4); okAll &= big.ShouldNotify("host" + i, t); }
        T.Check("通知音: 接続元が大量でも記録が膨らまず動き続ける", okAll);

        var every = new JoinNotifier();
        T.Check("通知のタイミング: 人が増えるたび", every.ShouldNotify("a", t0, 1, JoinNotifier.Every) && every.ShouldNotify("b", t0.AddSeconds(4), 2, JoinNotifier.Every));
        var zero = new JoinNotifier();
        T.Check("通知のタイミング: 0から1のたび（2人目以降は鳴らさない）", zero.ShouldNotify("a", t0, 1, JoinNotifier.FromZero)
            && !zero.ShouldNotify("b", t0.AddSeconds(4), 2, JoinNotifier.FromZero) && zero.ShouldNotify("c", t0.AddSeconds(8), 1, JoinNotifier.FromZero));
        T.Check("通知のタイミング: 0から1でも、同じ接続元の30秒以内の再接続は鳴らさない", !zero.ShouldNotify("a", t0.AddSeconds(20), 1, JoinNotifier.FromZero));
        var one = new JoinNotifier();
        T.Check("通知のタイミング: 最初の一人のみ（全員いなくなった後も鳴らさない）", one.ShouldNotify("a", t0, 1, JoinNotifier.FirstOnly)
            && !one.ShouldNotify("b", t0.AddSeconds(100), 1, JoinNotifier.FirstOnly) && !one.ShouldNotify("c", t0.AddSeconds(200), 2, JoinNotifier.FirstOnly));
        var nm = new AppSettings { NotifyMode = "???" };
        nm.Normalize();
        T.Check("通知のタイミング: 既定は人が増えるたび。不正な値は戻し、全体の設定として扱う", nm.NotifyMode == JoinNotifier.Every
            && new AppSettings().NotifyMode == JoinNotifier.Every && !new AppSettings { NotifyMode = JoinNotifier.FirstOnly }.ProfileJson().Contains("NotifyMode"));

        T.Check("通知音: 設定の既定は同梱サンプルの相対パス（個別にオン）", new AppSettings().NotifySound == "sounds/viewer-join.wav" && new AppSettings().SourceOnSound == "sounds/source-on.wav" && new AppSettings().SourceOnSoundEnabled && new AppSettings().SourceOffSoundEnabled && new AppSettings().Check() == null);
        T.Check("通知音: wav/mp3/wmaは許可（大文字も可）", new[] { "a.wav", @"C:\x\b.MP3", "c.wma" }.All(f => new AppSettings { NotifySound = f }.Check() == null));
        var bad = new AppSettings { NotifySound = "evil.exe" }.Check();
        T.Check("通知音: 音声以外の拡張子は保存不可", bad != null && bad.Key == "gui.err.soundext" && bad.Field == "NotifySound");
    }

    private static void HeaderTextCases()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        string AsHeader(byte[] b) => System.Text.Encoding.Latin1.GetString(b);   // ヘッダーはLatin-1として読み込まれる
        var sj = System.Text.Encoding.GetEncoding(932);
        T.Check("ヘッダーの文字コード: ASCIIはそのまま", HeaderText.Decode("test v2") == "test v2");
        T.Check("ヘッダーの文字コード: Shift_JIS（日本語Windowsの配信ソフト）を読める", HeaderText.Decode(AsHeader(sj.GetBytes("テスト配信v2"))) == "テスト配信v2");
        T.Check("ヘッダーの文字コード: UTF-8を読める", HeaderText.Decode(AsHeader(System.Text.Encoding.UTF8.GetBytes("テスト配信v2"))) == "テスト配信v2");
        T.Check("ヘッダーの文字コード: 半角カナのShift_JISも読める", HeaderText.Decode(AsHeader(sj.GetBytes("ﾃｽﾄ"))) == "ﾃｽﾄ");
    }
}
