using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using BatonE2E.Core;
using BatonE2E.Core.Engine;

namespace BatonE2E.Gui;

public partial class MainWindow
{
    // ---------- 接続一覧の列の幅 ----------

    private const int ConnColumns = 5;
    private const double ConnMinWidth = 36;
    private static readonly string?[] ConnShared = { "ConnIp", "ConnId", null, null, "ConnTime" };

    /// <summary>手で変えた列の幅（比率）。null は自動。比率なので、画面の幅を変えると全部の列が一緒に伸び縮みする。</summary>
    private double[]? _connWidths;

    private void InitConnList()
    {
        // 見出しは一覧の外に固定し、幅は一覧（スクロールバーを除いた幅）にそろえる
        FillConnRow(gConnHead, new[] { "gui.conn.col.ip", "gui.conn.col.id", "gui.conn.col.host", "gui.conn.col.agent", "gui.conn.col.time" }.Select(k => Loc.Get(k)).ToArray(), "MutedBrush", false);
        spConn.SizeChanged += (_, e) => gConnHead.Width = e.NewSize.Width;

        // 見出しの境目に、ドラッグするつまみを置く。ダブルクリックで自動の幅に戻す
        for (var i = 0; i < ConnColumns - 1; i++)
        {
            var left = i;
            var grip = new Thumb { Style = (Style)FindResource("ColumnGrip") };
            grip.DragStarted += (_, _) => _connWidths = gConnHead.ColumnDefinitions.Select(c => c.ActualWidth).ToArray();
            grip.DragDelta += (_, e) => ResizeConn(left, e.HorizontalChange);
            grip.MouseDoubleClick += (_, _) => { _connWidths = null; ApplyConnWidthsAll(); };
            Grid.SetColumn(grip, i);
            gConnHead.Children.Add(grip);
        }
    }

    /// <summary>境目の左の列を広げた分だけ、右の列を狭める（全体の幅は変わらない）。</summary>
    private void ResizeConn(int left, double change)
    {
        if (_connWidths is not { } w) return;
        var d = Math.Clamp(change, Math.Min(0, ConnMinWidth - w[left]), Math.Max(0, w[left + 1] - ConnMinWidth));
        w[left] += d;
        w[left + 1] -= d;
        ApplyConnWidthsAll();
    }

    private void RestoreConnWidths(double[]? w)
    {
        if (w is not { Length: ConnColumns } || !w.All(x => x > 0 && x < 100_000)) return;
        _connWidths = w;
        ApplyConnWidthsAll();
    }

    private void ApplyConnWidthsAll()
    {
        ApplyConnWidths(gConnHead);
        foreach (var g in spConn.Children.OfType<Grid>()) ApplyConnWidths(g);
    }

    private void ApplyConnWidths(Grid g)
    {
        // 自動のとき: IP・端末ID・時刻は中身に合わせ（全行で共通）、ホスト名とブラウザで残りを分ける
        for (var i = 0; i < ConnColumns; i++)
        {
            var c = g.ColumnDefinitions[i];
            c.SharedSizeGroup = _connWidths == null ? ConnShared[i] : null;
            c.Width = _connWidths != null ? new GridLength(Math.Max(_connWidths[i], 1), GridUnitType.Star)
                : ConnShared[i] != null ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        }
    }

    // ---------- 接続一覧 ----------

    private (EngineStats Stats, int Version)? _connShown;

    /// <summary>接続中（上）と切断済み（下・灰色）の一覧と、拒否した接続の数。一覧は変わったときだけ作り直す。</summary>
    private void UpdateConnections(RelayEngine eng)
    {
        var c = eng.Stats.Connections;
        UpdateConnSummary(eng);
        var ver = c.Version;
        if (_connShown is { } s && ReferenceEquals(s.Stats, eng.Stats) && s.Version == ver) return;
        _connShown = (eng.Stats, ver);
        spConn.Children.Clear();
        var rows = c.Snapshot();
        if (rows.Count == 0)
        {
            var none = new TextBlock { Text = Loc.Get("gui.conn.none") };
            none.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            spConn.Children.Add(none);
            return;
        }
        foreach (var r in rows)
        {
            var g = new Grid { Background = Brushes.Transparent, ContextMenu = ConnMenu(r) };
            var time = r.Connected
                ? Loc.Get("gui.conn.since", r.Start.ToString("HH:mm:ss"))
                : Loc.Get("gui.conn.range", r.Start.ToString("HH:mm:ss"), r.End!.Value.ToString("HH:mm:ss"));
            // 切断した人は灰色
            FillConnRow(g, new[] { r.Ip, r.ViewerId.Length > 0 ? r.ViewerId : "-", r.Host.Length > 0 ? r.Host : "-", r.Agent.Length > 0 ? r.Agent : "-", time }, r.Connected ? "TextBrush" : "MutedBrush", true);
            spConn.Children.Add(g);
        }
    }

    /// <summary>接続中の人数（大きく）と、最大・延べ・拒否の数。拒否があるときは内訳も黄色で出す。</summary>
    private void UpdateConnSummary(RelayEngine eng)
    {
        var st = eng.Stats;
        var c = st.Connections;
        tbViewers.Text = $"{eng.Hub?.ViewerCount ?? 0} / {eng.Options.MaxViewers}";
        tbConnSummary.Inlines.Clear();
        tbConnSummary.Inlines.Add(new Run(Loc.Get("gui.conn.summary", st.PeakViewers, st.TotalViewers) + "    "));
        var rej = new Run(Loc.Get("gui.conn.rejected", c.RejectedTotal));
        if (c.RejectedTotal > 0)
        {
            rej.Text += " " + Loc.Get("gui.conn.rejected.detail", c.RejectedDenied, c.RejectedRate, c.RejectedConnLimit, c.RejectedFull);
            rej.SetResourceReference(TextElement.ForegroundProperty, "WarnBrush");
        }
        tbConnSummary.Inlines.Add(rej);
    }

    /// <summary>接続一覧の1行（見出しも同じ形）。列の幅をそろえ、薄い罫線を引く。</summary>
    private void FillConnRow(Grid g, string[] texts, string brush, bool tips)
    {
        for (var i = 0; i < texts.Length; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
        ApplyConnWidths(g);
        for (var i = 0; i < texts.Length; i++)
        {
            var t = new TextBlock { Text = texts[i], TextTrimming = TextTrimming.CharacterEllipsis };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            if (tips && i is 2 or 3 && texts[i] != "-") t.ToolTip = texts[i];
            var cell = new Border { Child = t, Padding = new Thickness(6, 2, 6, 2), BorderThickness = new Thickness(0, 0, i < texts.Length - 1 ? 1 : 0, 1) };
            cell.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            Grid.SetColumn(cell, i);
            g.Children.Add(cell);
        }
    }

    private const int KickBlockSeconds = 60;

    /// <summary>接続一覧の右クリックの操作。</summary>
    private ContextMenu ConnMenu(ConnectionInfo r)
    {
        var menu = new ContextMenu();
        MenuItem Item(string key, Action act)
        {
            var m = new MenuItem { Header = Loc.Get(key) };
            m.Click += (_, _) => act();
            menu.Items.Add(m);
            return m;
        }
        Item("gui.conn.kick", () => _engine?.DisconnectViewer(r.Ip, KickBlockSeconds)).IsEnabled = r.Connected;
        Item("gui.conn.deny", () => DenyFromList(r.Ip));
        Item("gui.conn.copyip", () => CopyText(r.Ip));
        return menu;
    }

    private void DenyFromList(string ip)
    {
        if (!ConfirmDialog.Ask(this, Loc.Get("gui.conn.deny.confirm", ip), AppInfo.Title, true)) return;
        _engine?.DenyViewer(ip);
        // 次回も断れるように、拒否リストにも足す（残すには［保存］）。動作中の控えにも足し、「開始し直すと反映」を出さない
        var rule = "ip:" + ip;
        static string Add(string list, string line) => list.Length == 0 || list.EndsWith('\n') ? list + line : list + "\n" + line;
        var now = tbDeny.Text.Replace("\r", "");
        if (now.Split('\n').Contains(rule)) return;
        if (_running != null) _running.DenyRules = Add(_running.DenyRules, rule);
        tbDeny.Text = Add(now, rule).Replace("\n", "\r\n");
    }
}
