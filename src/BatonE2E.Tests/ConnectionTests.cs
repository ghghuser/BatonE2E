using BatonE2E.Core.Engine;

namespace BatonE2E.Tests;

/// <summary>視聴者の接続一覧（接続中・切断済み・ホスト名・拒否した数）。</summary>
internal static class ConnectionTests
{
    public static async Task RunAsync()
    {
        var c = new ConnectionTracker { Resolver = ip => Task.FromResult(ip == "10.0.0.2" ? "pc2.example" : "") };
        var ac = new AccessControl(new AccessOptions { RateMaxRequests = 0 });
        ac.Block("9.9.9.9", 60);
        ac.Deny("8.8.8.8");
        T.Check("手動: 切断した接続元はしばらく断る", ac.Check("9.9.9.9", "ua", "h").Decision == AccessDecision.RateLimited);
        T.Check("手動: 接続拒否した接続元は断る", ac.Check("8.8.8.8", "ua", "h").Decision == AccessDecision.Denied);
        T.Check("手動: 他の接続元は通る", ac.Check("7.7.7.7", "ua", "h").Decision == AccessDecision.Allow);
        var a = c.Open("10.0.0.1");
        var b = c.Open("10.0.0.2");
        T.Check("接続一覧: 接続すると接続中に載る", c.Active == 2 && c.Snapshot().Count == 2 && c.Snapshot().All(x => x.Connected));
        c.Close(a);
        var s = c.Snapshot();
        T.Check("接続一覧: 接続中が上、切断した人は下（切断済み）", c.Active == 1 && s[0].Ip == "10.0.0.2" && s[0].Connected && s[1].Ip == "10.0.0.1" && !s[1].Connected && s[1].End != null);
        var ok = false;
        for (var i = 0; i < 50 && !ok; i++) { ok = c.Snapshot().Any(x => x.Host == "pc2.example"); if (!ok) await Task.Delay(20); }
        T.Check("接続一覧: ホスト名が分かり次第つく（分からなければ空）", ok && c.Snapshot().First(x => x.Ip == "10.0.0.1").Host == "");
        var v = c.Version;
        c.Close(b);
        T.Check("接続一覧: 変化のたびに版が上がる（画面は変わったときだけ作り直す）", c.Version > v && c.Active == 0);

        var ic = new ConnectionTracker { Resolver = _ => Task.FromResult("") };
        var iid = ic.Open("10.0.0.5");
        T.Check("端末ID: 不正な形は受け付けない", !ic.SetViewerId(iid, "ABC") && !ic.SetViewerId(iid, "abc<>1") && !ic.SetViewerId(iid, "abcdefg"));
        T.Check("端末ID: 決まった形は1回だけ受け付ける", ic.SetViewerId(iid, "abc234") && !ic.SetViewerId(iid, "zzz999") && ic.Snapshot()[0].ViewerId == "abc234");

        var rc = new ConnectionTracker();
        long clock = 1000;
        rc.NowMs = () => clock;
        rc.Reject(RejectKind.Denied, "1.2.3.4");
        rc.Reject(RejectKind.Denied, "1.2.3.4");
        rc.Reject(RejectKind.Denied, "5.6.7.8");
        T.Check("拒否数: 同じ接続元はすぐには数え直さない", rc.RejectedDenied == 2);
        clock += ConnectionTracker.RecountMs;
        rc.Reject(RejectKind.Denied, "1.2.3.4");
        T.Check("拒否数: 時間がたてば数える", rc.RejectedDenied == 3);
        c.Reject(RejectKind.Denied); c.Reject(RejectKind.Denied); c.Reject(RejectKind.RateLimited); c.Reject(RejectKind.ConnLimit); c.Reject(RejectKind.Full);
        T.Check("拒否した接続: 種類ごとに数え、合計も出る", c.RejectedDenied == 2 && c.RejectedRate == 1 && c.RejectedConnLimit == 1 && c.RejectedFull == 1 && c.RejectedTotal == 5);

        var big = new ConnectionTracker { Resolver = _ => Task.FromResult("") };
        var first = big.Open("1.1.1.1");
        for (var i = 0; i < ConnectionTracker.MaxKept + 50; i++) big.Close(big.Open("2.2.2." + (i % 250)));
        big.Close(first);
        T.Check("接続一覧: 切断済みの記録は上限を超えない", big.Snapshot(10000).Count <= ConnectionTracker.MaxKept);
        var live = big.Open("3.3.3.3");
        T.Check("接続一覧: 接続中は必ず切断済みより上", big.Snapshot()[0].Id == live);
    }
}
