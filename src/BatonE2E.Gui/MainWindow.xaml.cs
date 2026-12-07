using System.IO;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BatonE2E.Core;
using BatonE2E.Core.Config;
using BatonE2E.Core.Engine;
using BatonE2E.Core.Logging;
using BatonE2E.Core.Security;
using Microsoft.Win32;

namespace BatonE2E.Gui;

public partial class MainWindow : Window
{
    private const int MaxLogLines = 5000;

    /// <summary>開閉ボタンの文字。ログ（右の欄）は、閉じていれば「ログ »」（右へ開く）・開いていれば「« ログ」（しまう）。設定（左の欄）はその鏡写し（閉じていれば「« 設定」・開いていれば「設定 »」）。</summary>
    private void UpdateToggles()
    {
        var log = Loc.Get("gui.tab.log");
        tglLog.Content = tglLog.IsChecked == true ? "« " + log : log + " »";
        var set = Loc.Get("gui.tab.settings");
        tglSet.Content = tglSet.IsChecked == true ? set + " »" : "« " + set;
    }

    private AppSettings _set;
    /// <summary>いま使っているプロファイル名（保存時に config.json へ記録）。</summary>
    private string _curProfile = "";
    private RelayEngine? _engine;
    private readonly ConcurrentQueue<(LogLv Lv, string Line)> _pending = new();
    private readonly List<(LogLv Lv, string Line)> _logs = new();
    private readonly DispatcherTimer _statTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Brush _okBrush, _errBrush, _textBrush;

    private readonly TextBox _vSrvServer, _vSrvPort, _vSrvMount, _vSrvUser, _vSrvPass, _vSrvTls, _vSrvFp, _vViewUrl, _vViewPass;

    public MainWindow(AppSettings settings, bool settingsCorrupted)
    {
        _set = settings;
        _curProfile = settings.CurrentProfile;
        InitializeComponent();
        _okBrush = (Brush)FindResource("OkBrush");
        _errBrush = (Brush)FindResource("ErrBrush");
        _textBrush = (Brush)FindResource("TextBrush");
        Title = AppInfo.Title;

        AppLog.Written += (lv, line) => _pending.Enqueue((lv, line));

        // 文言
        _logPane = new SidePane(colLog, pLog, splitLog, 410, 240, false);
        _setPane = new SidePane(colSet, pSetPane, splitSet, 500, 340, true);
        btnHelp.Content = Loc.Get("gui.btn.help");
        UpdateToggles();
        rbRelay.Content = Loc.Get("gui.tab.relay");
        rbMirror.Content = Loc.Get("gui.tab.mirror");
        rbSystem.Content = Loc.Get("gui.tab.system");
        tbBoxSource.Text = Loc.Get("gui.box.source");
        tbBoxView.Text = Loc.Get("gui.box.view");
        tbBoxConn.Text = Loc.Get("gui.box.conn");
        BuildTiles();
        tbTunnel.Text = Loc.Get("gui.hint.tunnel");
        _vSrvServer = AddRow(gSource, "gui.lbl.server");
        _vSrvPort = AddRow(gSource, "gui.lbl.port");
        _vSrvMount = AddRow(gSource, "gui.lbl.mount");
        _vSrvUser = AddRow(gSource, "gui.lbl.user");
        _vSrvPass = AddRow(gSource, "gui.lbl.password");
        _vSrvTls = AddRow(gSource, "gui.lbl.tls");
        _vSrvFp = AddRow(gSource, "gui.lbl.fp");
        _vViewUrl = AddRow(gSource, "gui.lbl.viewurl");
        _vViewPass = AddRow(gView, "gui.lbl.viewpass");

        rbLogAll.Content = Loc.Get("gui.log.all");
        rbLogWarn.Content = Loc.Get("gui.log.warn");
        btnLogCopy.Content = Loc.Get("gui.log.copy");
        btnLogSave.Content = Loc.Get("gui.log.save");
        btnLogClear.Content = Loc.Get("gui.log.clear");

        BuildSettingsForm();

        // 操作
        rbRelay.Checked += (_, _) => ShowPanel(1);
        rbMirror.Checked += (_, _) => ShowPanel(2);
        rbSystem.Checked += (_, _) => ShowPanel(3);
        tglLog.Checked += (_, _) => { UpdateToggles(); SetPaneOpen(_logPane, true); };
        tglLog.Unchecked += (_, _) => { UpdateToggles(); SetPaneOpen(_logPane, false); };
        tglSet.Checked += (_, _) => { UpdateToggles(); SetPaneOpen(_setPane, true); };
        tglSet.Unchecked += (_, _) => { UpdateToggles(); SetPaneOpen(_setPane, false); };
        btnHelp.Click += (_, _) => OpenHelp();
        rbLogAll.Checked += (_, _) => RebuildLog();
        rbLogWarn.Checked += (_, _) => RebuildLog();
        btnStartStop.Click += OnStartStop;
        btnBell.Click += (_, _) => chkSoundOn.IsChecked = chkSoundOn.IsChecked != true;
        splitLog.DragCompleted += (_, _) => _logPane.Remember();
        splitSet.DragCompleted += (_, _) => _setPane.Remember();
        btnLogCopy.Click += (_, _) => CopyText(txtLog.Text);
        btnLogSave.Click += OnLogSave;
        btnLogClear.Click += (_, _) => { _logs.Clear(); txtLog.Clear(); tbLogCount.Text = Loc.Get("gui.log.lines", 0); };
        _statTimer.Tick += (_, _) => { UpdateStats(); UpdateTray(); GraphTick(); };
        _logTimer.Tick += (_, _) => FlushLogs();
        _statTimer.Start();
        _logTimer.Start();

        // 前回の未保存の変更があれば、画面に復元する（画面を書き込む前に読む）
        var draft = AppSettings.LoadDraft(App.ConfigPath, _set);
        _draftTimer.Tick += (_, _) => FlushDraft();
        LoadUi(draft ?? _set);
        if (draft != null)
        {
            SetMsg(Loc.Get("gui.set.restored"), Msg.Warn);
            AppLog.Info(Loc.Get("gui.set.restored"));
        }
        UpdateSecBanner();
        RestoreUiState();
        ShowStoppedValues();
        UpdateStats();
        InitTray();
        InitGraph();
        tbLogCount.Text = Loc.Get("gui.log.lines", 0);
        if (settingsCorrupted)
        {
            AppLog.Warn(Loc.Get("gui.set.corrupt"));
            SetMsg(Loc.Get("gui.set.corrupt"));
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        AppTheme.SetTitleBar(this);
        AppTheme.Changed += () => AppTheme.SetTitleBar(this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_engine != null)
        {
            if (!ConfirmDialog.Ask(this, Loc.Get("gui.confirm.close"), AppInfo.Name, false))
            {
                e.Cancel = true;
                return;
            }
            var eng = _engine;
            _engine = null;
            try { Task.Run(async () => await eng.DisposeAsync()).Wait(5000); } catch { /* 終了時の失敗は無視 */ }
        }
        FlushDraft();
        SaveUiState();
        base.OnClosing(e);
    }

    // ---------- ウィンドウ位置・大きさの保存と復元（window.json） ----------

    private sealed class UiState
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Maximized { get; set; }
        public bool LogOpen { get; set; } = true;
        public bool SettingsOpen { get; set; }
    }

    private static string UiStatePath => Path.Combine(AppContext.BaseDirectory, "window.json");

    private void RestoreUiState()
    {
        try
        {
            if (!File.Exists(UiStatePath)) return;
            var u = System.Text.Json.JsonSerializer.Deserialize<UiState>(File.ReadAllText(UiStatePath));
            if (u == null) return;
            if (u.Width >= MinWidth && u.Height >= MinHeight && u.Width < 20000 && u.Height < 20000)
            {
                // 画面（複数モニター含む）から外れていたら位置は復元しない
                var vl = SystemParameters.VirtualScreenLeft;
                var vt = SystemParameters.VirtualScreenTop;
                var vr = vl + SystemParameters.VirtualScreenWidth;
                var vb = vt + SystemParameters.VirtualScreenHeight;
                var visible = u.Left + 100 < vr && u.Left + u.Width - 100 > vl && u.Top < vb - 50 && u.Top + 50 > vt;
                Width = Math.Min(u.Width, SystemParameters.VirtualScreenWidth);
                Height = Math.Min(u.Height, SystemParameters.VirtualScreenHeight);
                if (visible)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = u.Left;
                    Top = u.Top;
                }
            }
            if (u.Maximized) WindowState = WindowState.Maximized;
            _logPane.Suppress = _setPane.Suppress = true;
            tglLog.IsChecked = u.LogOpen;
            tglSet.IsChecked = u.SettingsOpen;
            ApplyPaneInstant(_logPane, u.LogOpen);
            ApplyPaneInstant(_setPane, u.SettingsOpen);
            _logPane.Suppress = _setPane.Suppress = false;
            UpdateToggles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            /* 復元できなくても既定の大きさで起動 */
        }
    }

    private void SaveUiState()
    {
        try
        {
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            var u = new UiState
            {
                Left = b.Left, Top = b.Top, Width = b.Width, Height = b.Height,
                Maximized = WindowState == WindowState.Maximized || (WindowState == WindowState.Minimized && _stateBeforeMin == WindowState.Maximized),
                LogOpen = tglLog.IsChecked == true,
                SettingsOpen = tglSet.IsChecked == true,
            };
            File.WriteAllText(UiStatePath, System.Text.Json.JsonSerializer.Serialize(u));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            /* 保存できなくても終了は続行 */
        }
    }

    // ---------- 共通部品 ----------

    private TextBox AddRow(Grid g, string labelKey)
    {
        var r = g.RowDefinitions.Count;
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var lbl = new TextBlock
        {
            Text = Loc.Get(labelKey), Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 2, 12, 2),
            TextAlignment = TextAlignment.Right, HorizontalAlignment = HorizontalAlignment.Right,
        };
        Grid.SetRow(lbl, r);
        g.Children.Add(lbl);
        var tb = new TextBox { IsReadOnly = true, Margin = new Thickness(0, 2, 6, 2), MinHeight = 26 };
        Grid.SetRow(tb, r);
        Grid.SetColumn(tb, 1);
        g.Children.Add(tb);
        var b = new Button { Content = Loc.Get("gui.btn.copy"), Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(10, 2, 10, 2) };
        b.Click += (_, _) => CopyText(tb.Text);
        Grid.SetRow(b, r);
        Grid.SetColumn(b, 2);
        g.Children.Add(b);
        return tb;
    }

    private static void CopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (Exception ex) when (ex is COMException or System.Runtime.InteropServices.ExternalException) { /* 他のアプリがクリップボードを使用中 */ }
    }

    private void ShowPanel(int i)
    {
        // 1=中継 2=鏡 3=全般。3つは同じ枠（保存ボタンなど）を共有し、中身だけ切り替える
        svRelay.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        svMirror.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
        svSystem.Visibility = i == 3 ? Visibility.Visible : Visibility.Collapsed;
        // プロファイルは「中継」と「鏡」の設定のまとまり（言語やトレイなどシステムの設定は含まない）
        profileBar.Visibility = i is 1 or 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>横から出し入れできる欄（右のログ・左の設定）。開くと、ウィンドウ自体がその向きへ広がる。</summary>
    private sealed class SidePane
    {
        public SidePane(ColumnDefinition col, FrameworkElement body, GridSplitter split, double width, double minWidth, bool left)
        {
            Col = col; Body = body; Split = split; Width = width; MinWidth = minWidth; Left = left;
        }

        public ColumnDefinition Col { get; }
        public FrameworkElement Body { get; }
        public GridSplitter Split { get; }
        /// <summary>開いたときの幅（仕切りのドラッグで変わる。次に開くときもこの幅）。</summary>
        public double Width { get; set; }
        public double MinWidth { get; }
        public bool Left { get; }
        public bool Suppress { get; set; }
        public int Anim { get; set; }

        public void Remember()
        {
            if (Col.ActualWidth >= MinWidth) Width = Col.ActualWidth;
        }
    }

    private SidePane _logPane = null!, _setPane = null!;

    /// <summary>欄を開く／しまう。ウィンドウ自体が広がる・縮む（最大化中や、画面に収まらないときは内側で開閉）。</summary>
    private async void SetPaneOpen(SidePane p, bool open)
    {
        if (p == null || p.Suppress) return;
        var id = ++p.Anim;
        var from = p.Col.Width.Value;
        var to = open ? p.Width : 0;
        p.Col.MinWidth = 0;
        p.Split.Visibility = Visibility.Collapsed;
        p.Body.Visibility = Visibility.Visible;
        var wa = SystemParameters.WorkArea;
        var grow = WindowState == WindowState.Normal && Width + (to - from) <= wa.Width;
        var rightEdge = Left + Width;
        if (grow && open)
        {
            // 画面からはみ出すなら、先に寄せる（右の欄は左へ、左の欄は右の端を固定したまま左へ広げる）
            if (p.Left) rightEdge = Math.Max(rightEdge, wa.Left + Width + (to - from));
            else if (Left + Width + (to - from) > wa.Right) Left = Math.Max(wa.Left, wa.Right - (Width + (to - from)));
        }
        var baseWidth = Width - from;
        const int steps = 10;
        for (var i = 1; i <= steps; i++)
        {
            if (id != p.Anim) return;
            var t = i / (double)steps;
            var v = from + (to - from) * (1 - Math.Pow(1 - t, 3));
            p.Col.Width = new GridLength(v);
            if (grow) { Width = baseWidth + v; if (p.Left) Left = rightEdge - Width; }
            await Task.Delay(12);
        }
        if (id != p.Anim) return;
        p.Col.Width = new GridLength(to);
        if (grow) { Width = baseWidth + to; if (p.Left) Left = rightEdge - Width; }
        if (!open) p.Body.Visibility = Visibility.Collapsed;
        else { p.Col.MinWidth = p.MinWidth; p.Split.Visibility = Visibility.Visible; }
    }

    private static void ApplyPaneInstant(SidePane p, bool open)
    {
        p.Col.MinWidth = open ? p.MinWidth : 0;
        p.Col.Width = new GridLength(open ? p.Width : 0);
        p.Body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        p.Split.Visibility = p.Body.Visibility;
    }

    // ---------- 開始・停止 ----------

    private async void OnStartStop(object sender, RoutedEventArgs e) => await ToggleAsync();

    private async Task ToggleAsync()
    {
        if (!btnStartStop.IsEnabled) return;
        btnStartStop.IsEnabled = false;
        try
        {
            if (_engine == null) await StartAsync();
            else await StopAsync();
        }
        finally { btnStartStop.IsEnabled = true; }
    }

    private async Task StartAsync()
    {
        tbError.Text = "";
        // 画面の内容で開始する（未保存の変更も含む）
        var ns = ReadUi(out var err);
        err ??= ns.Check();
        if (err != null) { tbError.Text = IssueText(err); return; }
        if (!ConfirmWeaker(ns, "gui.sec.confirm.start")) return;

        tbState.Text = Loc.Get("gui.state.starting");
        var o = ns.ToEngineOptions();
        var eng = new RelayEngine(o);
        try { await eng.StartAsync(); }
        catch (Exception ex)
        {
            var m = Loc.Get("gui.err.start", ex.Message);
            AppLog.Error(m);
            tbError.Text = m;
            await eng.DisposeAsync();
            UpdateStats();
            return;
        }
        _engine = eng;
        _startedAt = DateTime.Now;
        _running = ns;
        if (ns.ProfileJson() != _set.ProfileJson())
        {
            // プロファイルが無ければ、開始した内容を config.json に正式に保存する。プロファイルは上書きしない
            if (_curProfile.Length == 0) SaveStarted(ns);
            else AppLog.Info(Loc.Get("gui.log.started.unsaved"));
        }
        _joinNotifier = new JoinNotifier();
        GraphReset();
        eng.Stats.ViewerJoined += OnViewerJoined;

        if (!o.IsMirror)
        {
            _vSrvServer.Text = o.SourceBind == "0.0.0.0" ? Loc.Get("gui.val.anyaddr") : o.SourceBind;
            _vSrvPort.Text = o.SourcePort.ToString();
            _vSrvMount.Text = o.Mount;
            _vSrvUser.Text = "source";
            _vSrvPass.Text = o.SourcePassword;
            _vSrvTls.Text = Loc.Get(o.SourceTls switch { SourceTlsMode.Off => "gui.tls.off", SourceTlsMode.On => "gui.tls.on", _ => "gui.tls.auto" });
            _vSrvFp.Text = eng.SourceCertFingerprintColon ?? "—";
        }
        // ミラーは既定で視聴ページを配信しないので、開けないURLは表示しない
        var noPage = o.IsMirror && !o.MirrorServePage;
        _vViewUrl.Text = noPage ? Loc.Get("gui.val.nopage") : $"http://127.0.0.1:{o.ViewPort}{o.ViewPath}";
        _vViewPass.Text = o.IsMirror ? Loc.Get("gui.val.samepw") : o.ViewPassword;
        tbRegen.Text = eng.SourceCertRegenerated ? Loc.Get("gui.hint.regen") : "";
        tbHint.Text = !o.IsMirror ? "" : Loc.Get(noPage ? "gui.hint.mirror.nopage" : "gui.hint.mirror", o.ViewPath);
        UpdateSourceCard();
        btnStartStop.Content = Loc.Get("gui.btn.stop");
        AppLog.Info(Loc.Get("gui.log.started"));
        foreach (var w in ns.SecurityWarnings()) AppLog.Warn(Loc.Get("gui.sec.log", Loc.Get(w)));
        UpdateSecBanner();
        UpdateStats();
    }

    private void SaveStarted(AppSettings ns)
    {
        try { ns.Save(App.ConfigPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetMsg(Loc.Get("gui.set.notsaved", ex.Message), Msg.Err);
            return;
        }
        _set = ns;
        UpdateDirty();
    }

    private async Task StopAsync()
    {
        var eng = _engine;
        _engine = null;
        if (eng != null) eng.Stats.ViewerJoined -= OnViewerJoined;
        if (eng != null) AppLog.Info(Loc.Get("gui.log.summary", eng.Stats.PeakViewers, eng.Stats.TotalViewers));
        if (eng != null) await eng.DisposeAsync();
        AppLog.Info(Loc.Get("gui.log.stopped"));
        _running = null;
        ShowStoppedValues();
        UpdateSecBanner();
        UpdateStats();
    }

    private void ShowStoppedValues()
    {
        foreach (var t in new[] { _vSrvServer, _vSrvPort, _vSrvMount, _vSrvUser, _vSrvPass, _vSrvTls, _vSrvFp, _vViewUrl, _vViewPass }) t.Text = "—";
        tbHint.Text = Loc.Get("gui.hint.stopped");
        tbRegen.Text = "";
        btnStartStop.Content = Loc.Get("gui.btn.start");
        UpdateSourceCard();
    }

    /// <summary>「接続設定情報」の枠は、ミラーでは配信ソフト向けの行を隠す（視聴URLの行だけ残す。中継中は動作中のモード、停止中は画面で選んでいるモード）。</summary>
    private void UpdateSourceCard()
    {
        var mirror = _engine?.Options.IsMirror ?? rbModeMirror.IsChecked == true;
        var urlRow = Grid.GetRow(_vViewUrl);
        foreach (UIElement ch in gSource.Children)
            if (Grid.GetRow(ch) != urlRow) ch.Visibility = mirror ? Visibility.Collapsed : Visibility.Visible;
        tbBoxSource.Visibility = mirror ? Visibility.Collapsed : Visibility.Visible;
    }

    private string UpstreamText(EngineStats st, EngineOptions o) => st.Upstream switch
    {
        UpstreamStatus.Connected => Loc.Get("gui.up.connected", o.UpstreamUrl),
        UpstreamStatus.Waiting => Loc.Get("gui.up.waiting", st.UpstreamError),
        UpstreamStatus.Connecting => Loc.Get("gui.up.connecting", o.UpstreamUrl),
        _ => "",
    };

    private void UpdateStats()
    {
        var eng = _engine;
        if (eng == null)
        {
            tbState.Text = Loc.Get("gui.state.stopped");
            tbState.Foreground = _textBrush;
            UpdatePill(null);
            UpdateTiles(null);
            tbSource.Text = "";
            tbStats.Text = "";
            tbEnc.Text = "";
            tbConnSummary.Text = "";
            spConn.Children.Clear();
            _connShown = null;
            return;
        }
        var st = eng.Stats;
        UpdateConnections(eng);
        var live = st.SourceActive;
        var mirror = eng.Options.IsMirror;
        tbState.Text = Loc.Get(mirror ? (live ? "gui.state.mirror.live" : "gui.state.mirror.running") : (live ? "gui.state.live" : "gui.state.running"));
        tbState.Foreground = live ? _okBrush : _textBrush;
        UpdatePill(eng);
        UpdateTiles(eng);
        tbSource.Text = mirror ? UpstreamText(st, eng.Options) : live ? Loc.Get("gui.src.active", st.SourceMime) : Loc.Get("gui.src.waiting");
        tbStats.Text = Loc.Get("gui.stat.viewers.full", eng.Hub?.ViewerCount ?? 0, st.PeakViewers, st.TotalViewers) + "    "
                       + Loc.Get("gui.stat.bytes", st.BytesIn / 1024) + "    "
                       + Loc.Get("gui.stat.frames", st.Frames);
        if (mirror) { tbEnc.Text = Loc.Get("gui.enc.mirror"); tbEnc.Foreground = _textBrush; }
        else if (st.CheckNg > 0) { tbEnc.Text = Loc.Get("gui.enc.ng", st.CheckNg); tbEnc.Foreground = _errBrush; }
        else if (st.Frames == 0) { tbEnc.Text = Loc.Get("gui.enc.idle"); tbEnc.Foreground = _textBrush; }
        else { tbEnc.Text = Loc.Get("gui.enc.ok", st.CheckOk); tbEnc.Foreground = _okBrush; }
    }

    // ---------- モニター（数値のタイル） ----------

    private enum Tile { Viewers, Uptime, In, Out, Enc, Rejected }

    private readonly Dictionary<Tile, (TextBlock Value, TextBlock Sub)> _tiles = new();
    private DateTime _startedAt;

    private void BuildTiles()
    {
        foreach (var (t, key) in new[] { (Tile.Viewers, "viewers"), (Tile.Uptime, "uptime"), (Tile.In, "in"), (Tile.Out, "out"), (Tile.Enc, "enc"), (Tile.Rejected, "rej") })
        {
            var cap = new TextBlock { Text = Loc.Get("gui.tile." + key) };
            cap.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            var val = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Text = "—" };
            var sub = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            var box = new StackPanel();
            box.Children.Add(cap);
            box.Children.Add(val);
            box.Children.Add(sub);
            var card = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 8, 8), Child = box };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            ugTiles.Children.Add(card);
            _tiles[t] = (val, sub);
        }
    }

    private static string Bytes(long b) => b switch
    {
        < 1024L * 1024 => $"{b / 1024} KB",
        < 1024L * 1024 * 1024 => $"{b / 1048576.0:0.0} MB",
        _ => $"{b / 1073741824.0:0.00} GB",
    };

    private void SetTile(Tile t, string value, string sub = "", string? brushKey = null)
    {
        var (v, s) = _tiles[t];
        v.Text = value;
        s.Text = sub;
        v.SetResourceReference(TextBlock.ForegroundProperty, brushKey ?? "TextBrush");
    }

    private void UpdateTiles(RelayEngine? eng)
    {
        if (eng == null)
        {
            foreach (var t in _tiles.Keys) SetTile(t, "—");
            return;
        }
        var st = eng.Stats;
        var up = DateTime.Now - _startedAt;
        SetTile(Tile.Viewers, (eng.Hub?.ViewerCount ?? 0).ToString(), Loc.Get("gui.tile.viewers.sub", st.PeakViewers, st.TotalViewers));
        SetTile(Tile.Uptime, up.TotalHours >= 24 ? $"{(int)up.TotalDays}d {up.Hours:00}:{up.Minutes:00}:{up.Seconds:00}" : $"{(int)up.TotalHours:00}:{up.Minutes:00}:{up.Seconds:00}");
        SetTile(Tile.In, Bytes(st.BytesIn), Loc.Get("gui.tile.in.sub", st.Frames));
        SetTile(Tile.Out, Bytes(st.BytesOut));
        if (eng.Options.IsMirror) SetTile(Tile.Enc, Loc.Get("gui.tile.enc.mirror"));
        else if (st.CheckNg > 0) SetTile(Tile.Enc, Loc.Get("gui.tile.enc.ng", st.CheckNg), "", "ErrBrush");
        else if (st.Frames == 0) SetTile(Tile.Enc, Loc.Get("gui.tile.enc.idle"));
        else SetTile(Tile.Enc, Loc.Get("gui.tile.enc.ok"), Loc.Get("gui.tile.enc.sub", st.CheckOk), "OkBrush");
        var rej = st.Connections.RejectedTotal;
        SetTile(Tile.Rejected, rej.ToString(), "", rej > 0 ? "WarnBrush" : null);
    }

    /// <summary>上部の常設の状態表示。どのタブ・欄を開いていても、中継中・ミラー中が分かる。</summary>
    private void UpdatePill(RelayEngine? eng)
    {
        if (eng == null)
        {
            tbPill.Text = Loc.Get("gui.state.stopped");
            pillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "MutedBrush");
            return;
        }
        var live = eng.Stats.SourceActive;
        var key = eng.Options.IsMirror ? (live ? "gui.state.mirror.live" : "gui.state.mirror.running") : (live ? "gui.state.live" : "gui.state.running");
        tbPill.Text = Loc.Get(key) + "  " + Loc.Get("gui.stat.viewers", eng.Hub?.ViewerCount ?? 0);
        pillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, live ? "OkBrush" : "WarnBrush");
    }

    // ---------- 接続一覧 ----------

    private (EngineStats Stats, int Version)? _connShown;

    /// <summary>接続中（上）と切断済み（下・灰色）の一覧と、拒否した接続の数。一覧は変わったときだけ作り直す。</summary>
    private void UpdateConnections(RelayEngine eng)
    {
        var c = eng.Stats.Connections;
        tbConnSummary.Text = Loc.Get("gui.conn.summary", c.Active, eng.Stats.TotalViewers, c.RejectedTotal,
            c.RejectedDenied, c.RejectedRate, c.RejectedConnLimit, c.RejectedFull);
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
            var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ConnIp" });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ConnTime" });
            var time = r.Connected
                ? Loc.Get("gui.conn.since", r.Start.ToString("HH:mm:ss"))
                : Loc.Get("gui.conn.range", r.Start.ToString("HH:mm:ss"), r.End!.Value.ToString("HH:mm:ss"));
            var cells = new[]
            {
                new TextBlock { Text = r.Ip, Margin = new Thickness(0, 0, 14, 0) },
                new TextBlock { Text = r.Host.Length > 0 ? r.Host : "-", TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = r.Host.Length > 0 ? r.Host : null, Margin = new Thickness(0, 0, 14, 0) },
                new TextBlock { Text = time },
            };
            for (var i = 0; i < cells.Length; i++)
            {
                if (!r.Connected) cells[i].SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");   // 切断した人は灰色
                Grid.SetColumn(cells[i], i);
                g.Children.Add(cells[i]);
            }
            spConn.Children.Add(g);
        }
    }

    // ---------- ログ ----------

    private bool PassFilter(LogLv lv) => rbLogWarn.IsChecked != true || lv >= LogLv.Warn;

    private void FlushLogs()
    {
        if (_pending.IsEmpty) return;
        var added = new List<(LogLv Lv, string Line)>();
        while (_pending.TryDequeue(out var x)) added.Add(x);
        _logs.AddRange(added);
        if (_logs.Count > MaxLogLines)
        {
            _logs.RemoveRange(0, _logs.Count - MaxLogLines + 1000);
            RebuildLog();
            return;
        }
        var show = added.Where(x => PassFilter(x.Lv)).Select(x => x.Line).ToList();
        if (show.Count > 0)
        {
            var atEnd = txtLog.VerticalOffset + txtLog.ViewportHeight >= txtLog.ExtentHeight - 2;
            txtLog.AppendText(string.Join("\r\n", show) + "\r\n");
            if (atEnd) txtLog.ScrollToEnd();
        }
        tbLogCount.Text = Loc.Get("gui.log.lines", _logs.Count);
    }

    private void RebuildLog()
    {
        if (txtLog == null) return;
        var lines = _logs.Where(x => PassFilter(x.Lv)).Select(x => x.Line).ToList();
        txtLog.Text = lines.Count == 0 ? "" : string.Join("\r\n", lines) + "\r\n";
        txtLog.ScrollToEnd();
        tbLogCount.Text = Loc.Get("gui.log.lines", _logs.Count);
    }

    private void OnLogSave(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            FileName = $"BatonE2E-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = "Text (*.txt)|*.txt",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllLines(dlg.FileName, _logs.Select(x => x.Line));
            AppLog.Info(Loc.Get("gui.log.saved", dlg.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error(Loc.Get("log.error", ex.Message));
        }
    }
}
