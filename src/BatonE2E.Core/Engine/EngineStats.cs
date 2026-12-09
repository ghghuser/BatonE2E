using BatonE2E.Core.Logging;

namespace BatonE2E.Core.Engine;

public enum UpstreamStatus { None, Connecting, Connected, Waiting }

/// <summary>画面に出す「直前の失敗」。</summary>
public sealed record EngineProblem(DateTime At, string Text);

/// <summary>画面・コンソール表示用の統計。暗号化が正しく行われているかの自己検査結果も含む。</summary>
public sealed class EngineStats
{
    private long _bytesIn, _bytesOut, _frames, _checkOk, _checkNg, _totalViewers;
    private int _peakViewers;

    public long BytesIn => Interlocked.Read(ref _bytesIn);
    /// <summary>視聴者へ送った合計バイト数（全視聴者の合計）。</summary>
    public long BytesOut => Interlocked.Read(ref _bytesOut);
    /// <summary>この中継を開始してからの、同時接続数の最大。</summary>
    public int PeakViewers => Volatile.Read(ref _peakViewers);
    /// <summary>この中継を開始してからの、延べ接続数（同じ人の再接続も1回と数える）。</summary>
    public long TotalViewers => Interlocked.Read(ref _totalViewers);
    /// <summary>視聴者の接続の一覧（接続中・切断済み）と、拒否した接続の数。</summary>
    public ConnectionTracker Connections { get; } = new();
    public long Frames => Interlocked.Read(ref _frames);
    public long CheckOk => Interlocked.Read(ref _checkOk);
    public long CheckNg => Interlocked.Read(ref _checkNg);
    private volatile bool _sourceActive;
    private volatile bool _mirror;
    private long _lastFrameTicks;

    /// <summary>ミラー（暗号文のまま中継。このPCは復号できず、自己検査もできない）として動いているか。</summary>
    public bool Mirror { get => _mirror; internal set => _mirror = value; }

    /// <summary>入力あり。ミラーでは「直近5秒以内に上流からフレームが届いた」こと。</summary>
    public bool SourceActive
    {
        get => _mirror
            ? (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastFrameTicks)) is >= 0 and < 5 * TimeSpan.TicksPerSecond
            : _sourceActive;
        set => _sourceActive = value;
    }

    /// <summary>ミラーの上流との接続の状態。</summary>
    public volatile UpstreamStatus Upstream;
    /// <summary>上流に接続できない・切れた理由（接続中は空）。</summary>
    public volatile string UpstreamError = "";
    /// <summary>上流への再接続を何回試しているか（接続できたら0に戻る）。</summary>
    public volatile int UpstreamRetry;
    /// <summary>送信元の直前の失敗（認証失敗など）。次の接続が成功したら消える。</summary>
    public volatile EngineProblem? LastProblem;
    internal void Fail(string text)
    {
        AppLog.Warn(text);
        LastProblem = new EngineProblem(DateTime.Now, text);
    }

    internal void TouchFrame() => Interlocked.Exchange(ref _lastFrameTicks, DateTime.UtcNow.Ticks);
    public volatile string SourceMime = "";
    /// <summary>配信ソフトから届いた配信の情報と曲名（送信元が切れたら空に戻る。鏡は暗号文しか扱わないので常に空）。</summary>
    public volatile StreamInfo Info = StreamInfo.Empty;
    public volatile string SongTitle = "";

    internal void AddBytesIn(int n) => Interlocked.Add(ref _bytesIn, n);
    internal void AddBytesOut(int n) => Interlocked.Add(ref _bytesOut, n);

    /// <summary>視聴者の接続が確立したとき（引数は接続元と、受け付けた直後の視聴者数）。別スレッドから呼ばれる。パスワードの正否はサーバーには分からない。</summary>
    public event Action<string, int>? ViewerJoined;
    internal void RaiseViewerJoined(string remote, int current)
    {
        Interlocked.Increment(ref _totalViewers);
        int p;
        while (current > (p = Volatile.Read(ref _peakViewers)) && Interlocked.CompareExchange(ref _peakViewers, current, p) != p) { }
        try { ViewerJoined?.Invoke(remote, current); }
        catch (Exception) { /* 通知側の失敗で配信を止めない */ }
    }

    /// <summary>送信元がつながった（true）・切れた（false）とき。乗り換えでは呼ばない。別スレッドから呼ばれる。</summary>
    public event Action<bool>? SourceChanged;
    internal void RaiseSourceChanged(bool connected)
    {
        try { SourceChanged?.Invoke(connected); }
        catch (Exception) { /* 通知側の失敗で配信を止めない */ }
    }

    internal void AddFrame() => Interlocked.Increment(ref _frames);
    internal void AddCheck(bool ok)
    {
        if (ok) Interlocked.Increment(ref _checkOk);
        else Interlocked.Increment(ref _checkNg);
    }
}
