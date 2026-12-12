namespace BatonE2E.Core.Engine;

/// <summary>視聴者の接続通知（音）を出す頻度の制限。自動再接続や連打で鳴り続けないようにする。
/// 同じ接続元は PerClient に1回、全体でも Global に1回まで（既定は30秒・3秒。設定で変えられる）。</summary>
public sealed class JoinNotifier
{
    /// <summary>知らせるタイミング: 人が増えるたび。</summary>
    public const string Every = "every";
    /// <summary>知らせるタイミング: 0人から1人になるたび。</summary>
    public const string FromZero = "fromzero";
    /// <summary>知らせるタイミング: 最初の1人のみ（この通知器を作ってから1回＝中継の開始ごとに1回）。</summary>
    public const string FirstOnly = "first";

    private bool _seenAny;
    public const int DefaultPerClientSec = 30;
    public const int DefaultGlobalSec = 3;
    public TimeSpan PerClient { get; }
    public TimeSpan Global { get; }

    public JoinNotifier(int perClientSec = DefaultPerClientSec, int globalSec = DefaultGlobalSec)
    {
        PerClient = TimeSpan.FromSeconds(Math.Max(0, perClientSec));
        Global = TimeSpan.FromSeconds(Math.Max(0, globalSec));
    }
    private const int MaxTracked = 1000;

    private readonly Dictionary<string, DateTime> _last = new();
    private DateTime _lastAny = DateTime.MinValue;
    private readonly object _lock = new();

    /// <summary>接続1件について、設定されたタイミング（<paramref name="mode"/>）で通知してよければ true。
    /// 音がオフの間も呼ぶこと（「最初の1人」が過ぎたことを覚えるため）。</summary>
    public bool ShouldNotify(string remote, DateTime now, int viewers, string mode)
    {
        bool first;
        lock (_lock)
        {
            first = !_seenAny;
            _seenAny = true;
        }
        return mode switch
        {
            FirstOnly => first,
            FromZero => viewers == 1 && ShouldNotify(remote, now),
            _ => ShouldNotify(remote, now),
        };
    }

    /// <summary>頻度の制限だけを見て、今、通知してよければ true（その場合は記録も更新する）。</summary>
    public bool ShouldNotify(string remote, DateTime now)
    {
        lock (_lock)
        {
            if (now - _lastAny < Global) return false;
            if (_last.TryGetValue(remote, out var t) && now - t < PerClient) return false;
            if (_last.Count >= MaxTracked)
                foreach (var k in _last.Where(kv => now - kv.Value >= PerClient).Select(kv => kv.Key).ToList()) _last.Remove(k);
            if (_last.Count >= MaxTracked) _last.Clear();
            _last[remote] = now;
            _lastAny = now;
            return true;
        }
    }
}
