using System.Net;

namespace BatonE2E.Core.Engine;

/// <summary>拒否した接続の種類。</summary>
public enum RejectKind { Denied, RateLimited, ConnLimit, Full }

/// <summary>接続一覧の1行（読み取り用の複製）。</summary>
public sealed record ConnectionInfo(long Id, string Ip, string Host, DateTime Start, DateTime? End, string Agent, string ViewerId = "")
{
    public bool Connected => End == null;
}

/// <summary>視聴者の接続の記録（接続中と切断済み）と、拒否した接続の数。画面表示用。別スレッドから呼ばれる。</summary>
public sealed class ConnectionTracker
{
    /// <summary>切断済みの記録を残す件数の上限（超えたら古い切断済みから捨てる）。</summary>
    public const int MaxKept = 200;

    private sealed class Rec
    {
        public long Id;
        public string Ip = "";
        public string Host = "";
        public DateTime Start;
        public DateTime? End;
        public string Agent = "";
        public string ViewerId = "";
    }

    private readonly object _lock = new();
    private readonly List<Rec> _recs = new();
    private readonly Dictionary<string, string> _hosts = new();
    private long _nextId, _den, _rate, _conn, _full;
    private int _ver;

    /// <summary>IPアドレスからホスト名を調べる処理（試験で差し替える）。調べられなければ空文字。</summary>
    public Func<string, Task<string>> Resolver { get; set; } = LookupAsync;

    /// <summary>接続・切断・ホスト名の判明のたびに増える。画面は、変わったときだけ一覧を作り直す。</summary>
    public int Version => Volatile.Read(ref _ver);
    public long RejectedDenied => Interlocked.Read(ref _den);
    public long RejectedRate => Interlocked.Read(ref _rate);
    public long RejectedConnLimit => Interlocked.Read(ref _conn);
    public long RejectedFull => Interlocked.Read(ref _full);
    public long RejectedTotal => RejectedDenied + RejectedRate + RejectedConnLimit + RejectedFull;

    public int Active { get { lock (_lock) return _recs.Count(r => r.End == null); } }

    /// <summary>同じ接続元を数え直すまでの時間。視聴ページは自動で再接続を続けるので、そのたびには数えない。</summary>
    public const int DefaultRecountSec = 300;
    public int RecountSec { get; set; } = DefaultRecountSec;
    private long RecountMs => RecountSec * 1000L;
    private readonly Dictionary<(string, RejectKind), long> _counted = new();

    /// <summary>時刻（ミリ秒。試験で差し替える）。</summary>
    public Func<long> NowMs { get; set; } = () => Environment.TickCount64;

    public void Reject(RejectKind kind, string ip = "")
    {
        if (ip.Length > 0)
        {
            lock (_lock)
            {
                var now = NowMs();
                if (_counted.TryGetValue((ip, kind), out var at) && now - at < RecountMs) return;
                if (_counted.Count >= 10_000) _counted.Clear();
                _counted[(ip, kind)] = now;
            }
        }
        switch (kind)
        {
            case RejectKind.Denied: Interlocked.Increment(ref _den); break;
            case RejectKind.RateLimited: Interlocked.Increment(ref _rate); break;
            case RejectKind.ConnLimit: Interlocked.Increment(ref _conn); break;
            default: Interlocked.Increment(ref _full); break;
        }
    }

    /// <summary>接続を記録して番号を返す。ホスト名は裏で調べて、分かり次第つける。</summary>
    public long Open(string ip, string agent = "")
    {
        long id;
        string? known;
        lock (_lock)
        {
            id = ++_nextId;
            _hosts.TryGetValue(ip, out known);
            // UserAgentは相手が自由に書ける文字列なので、制御文字を除き長さを切って持つ
            var clean = new string(agent.Where(c => !char.IsControl(c)).Take(300).ToArray());
            _recs.Add(new Rec { Id = id, Ip = ip, Host = known ?? "", Start = DateTime.Now, Agent = clean });
            Trim();
        }
        Interlocked.Increment(ref _ver);
        if (known == null) _ = ResolveAsync(ip);
        return id;
    }

    /// <summary>視聴ページが知らせてきた端末ごとの乱数ID。決まった形（英小文字と数字の6文字）だけを、1回だけ受け付ける。
    /// 相手が自由に名乗れるので、目印であって本人確認には使えない。</summary>
    public bool SetViewerId(long id, string viewerId)
    {
        if (viewerId.Length != 6 || !viewerId.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9')) return false;
        lock (_lock)
        {
            var r = _recs.Find(x => x.Id == id);
            if (r == null || r.ViewerId.Length > 0) return false;
            r.ViewerId = viewerId;
        }
        Interlocked.Increment(ref _ver);
        return true;
    }

    public void Close(long id)
    {
        lock (_lock)
        {
            var r = _recs.Find(x => x.Id == id);
            if (r != null && r.End == null) r.End = DateTime.Now;
        }
        Interlocked.Increment(ref _ver);
    }

    /// <summary>接続中（新しい順）→ 切断済み（切断が新しい順）。</summary>
    public IReadOnlyList<ConnectionInfo> Snapshot(int max = 100)
    {
        lock (_lock)
        {
            var live = _recs.Where(r => r.End == null).OrderByDescending(r => r.Start);
            var gone = _recs.Where(r => r.End != null).OrderByDescending(r => r.End);
            return live.Concat(gone).Take(max).Select(r => new ConnectionInfo(r.Id, r.Ip, r.Host, r.Start, r.End, r.Agent, r.ViewerId)).ToList();
        }
    }

    private void Trim()
    {
        while (_recs.Count > MaxKept)
        {
            var i = _recs.FindIndex(r => r.End != null);
            if (i < 0) return;
            _recs.RemoveAt(i);
        }
    }

    private async Task ResolveAsync(string ip)
    {
        string host;
        try { host = await Resolver(ip); }
        catch (Exception) { host = ""; }
        lock (_lock)
        {
            _hosts[ip] = host;
            foreach (var r in _recs.Where(r => r.Ip == ip)) r.Host = host;
        }
        Interlocked.Increment(ref _ver);
    }

    private static async Task<string> LookupAsync(string ip)
    {
        if (!IPAddress.TryParse(ip, out var a)) return "";
        if (IPAddress.IsLoopback(a)) return "localhost";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var e = await Dns.GetHostEntryAsync(a.ToString(), cts.Token);
            return e.HostName == a.ToString() ? "" : e.HostName;
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or OperationCanceledException or ArgumentException)
        {
            return "";
        }
    }
}
