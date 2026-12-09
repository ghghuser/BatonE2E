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

    private AppSettings _set;
    /// <summary>いま使っているプロファイル名（保存時に config.json へ記録）。</summary>
    private string _curProfile = "";
    private RelayEngine? _engine;
    private readonly ConcurrentQueue<(LogLv Lv, string Line)> _pending = new();
    private readonly List<(LogLv Lv, string Line)> _logs = new();
    private readonly DispatcherTimer _statTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Brush _okBrush, _errBrush, _textBrush;

    private readonly TextBox _vSrvServer, _vSrvPort, _vSrvMount, _vSrvUser, _vSrvPass, _vSrvTls, _vSrvFp, _vViewUrl, _vViewPass, _vPublicUrl;
    private readonly TextBox[] _vInfo;   // 配信情報（曲名・番組名・ジャンル・番組説明・関連URL・ビットレート）

    public MainWindow(AppSettings settings, bool settingsCorrupted)
    {
        _set = settings;
        _curProfile = settings.CurrentProfile;
        InitializeComponent();
        _okBrush = (Brush)FindResource("OkBrush");
        _errBrush = (Brush)FindResource("ErrBrush");
        _textBrush = (Brush)FindResource("TextBrush");
        Title = AppInfo.Title;
        // 見出しは一覧の外に固定し、幅は一覧（スクロールバーを除いた幅）にそろえる
        FillConnRow(gConnHead, new[] { "gui.conn.col.ip", "gui.conn.col.id", "gui.conn.col.host", "gui.conn.col.agent", "gui.conn.col.time" }.Select(k => Loc.Get(k)).ToArray(), "MutedBrush", false);
        spConn.SizeChanged += (_, e) => gConnHead.Width = e.NewSize.Width;
        chkPause.Content = Loc.Get("gui.conn.pause");
        chkPause.ToolTip = Loc.Get("gui.tip.pause");
        chkPause.Checked += (_, _) => _engine?.SetPaused(true);
        chkPause.Unchecked += (_, _) => _engine?.SetPaused(false);
        // 右の欄は、左のメイン画面の最小幅を残した範囲までしか広げない（超えると右側がはみ出して崩れる）
        gRoot.SizeChanged += (_, e) => colSide.MaxWidth = Math.Max(colSide.MinWidth, e.NewSize.Width - gRoot.ColumnDefinitions[0].MinWidth);

        AppLog.Written += (lv, line) => _pending.Enqueue((lv, line));

        // 文言
        rbStatus.Content = Loc.Get("gui.tab.main");
        rbRelay.Content = Loc.Get("gui.tab.relay");
        rbMirror.Content = Loc.Get("gui.tab.mirror");
        btnGear.ToolTip = Loc.Get("gui.gear.tip");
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
        // 公開URLは自分で入力する（トンネルのURLはアプリから分からないため）。プロファイルに含める
        _vPublicUrl = AddRow(gView, "gui.lbl.publicurl");
        _vPublicUrl.IsReadOnly = false;
        _vPublicUrl.ToolTip = Loc.Get("gui.tip.publicurl");
        _vPublicUrl.TextChanged += (_, _) =>
        {
            if (_running != null) _running.PublicUrl = _vPublicUrl.Text.Trim();
            UpdateDirty();
        };

        tbBoxInfo.Text = Loc.Get("gui.box.info");
        _vInfo = new[] { "gui.lbl.song", "gui.lbl.progname", "gui.lbl.genre", "gui.lbl.progdesc", "gui.lbl.progurl", "gui.lbl.bitrate" }
            .Select(k => AddRow(gInfo, k)).ToArray();

        rbLogAll.Content = Loc.Get("gui.log.all");
        rbLogWarn.Content = Loc.Get("gui.log.warn");
        btnLogCopy.Content = Loc.Get("gui.log.copy");
        btnLogSave.Content = Loc.Get("gui.log.save");
        btnLogClear.Content = Loc.Get("gui.log.clear");

        BuildSettingsForm();

        // 操作
        rbStatus.Checked += (_, _) => ShowPanel(0);
        rbRelay.Checked += (_, _) => ShowPanel(1);
        rbMirror.Checked += (_, _) => ShowPanel(2);
        btnGear.Click += (_, _) => OpenGear(GearTab.Settings);
        rbLogAll.Checked += (_, _) => RebuildLog();
        rbLogWarn.Checked += (_, _) => RebuildLog();
        btnStartStop.Click += OnStartStop;
        btnBell.Click += (_, _) => chkSoundOn.IsChecked = chkSoundOn.IsChecked != true;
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
        public double SideWidth { get; set; }
        /// <summary>右の欄のうち、ログ欄が占める高さの割合。</summary>
        public double LogRatio { get; set; }
    }

    private static string UiStatePath => Path.Combine(AppContext.BaseDirectory, "window.json");

    private void RestoreUiState()
    {
        try
        {
            if (!File.Exists(UiStatePath)) return;
            var u = System.Text.Json.JsonSerializer.Deserialize<UiState>(File.ReadAllText(UiStatePath));
            if (u == null) return;
            if (u.SideWidth > 0 && u.Width >= MinWidth && u.Height >= MinHeight && u.Width < 20000 && u.Height < 20000)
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
            if (u.SideWidth >= colSide.MinWidth && u.SideWidth < 4000) colSide.Width = new GridLength(u.SideWidth);
            if (u.LogRatio > 0.05 && u.LogRatio < 0.95)
            {
                rowTabs.Height = new GridLength(1 - u.LogRatio, GridUnitType.Star);
                rowLog.Height = new GridLength(u.LogRatio, GridUnitType.Star);
            }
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
                SideWidth = Math.Min(colSide.Width.Value, colSide.MaxWidth),
                LogRatio = LogRatio(),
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
        // 0=ステータス 1=本家 2=鏡（詳細設定は⚙のウィンドウ）。下のメッセージ欄は共通で、中身だけ切り替える
        svStatus.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
        svRelay.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        svMirror.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private double LogRatio()
    {
        var tabs = rowTabs.Height.Value;
        var log = rowLog.Height.Value;
        return tabs + log > 0 ? log / (tabs + log) : 0.5;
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
        eng.Stats.SourceChanged += OnSourceChanged;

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
        if (eng != null) eng.Stats.SourceChanged -= OnSourceChanged;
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
        tbMode.Text = Loc.Get(mirror ? "gui.mode.mirror" : "gui.mode.relay");
        var urlRow = Grid.GetRow(_vViewUrl);
        foreach (UIElement ch in gSource.Children)
            if (Grid.GetRow(ch) != urlRow) ch.Visibility = mirror ? Visibility.Collapsed : Visibility.Visible;
        tbBoxSource.Visibility = mirror ? Visibility.Collapsed : Visibility.Visible;
        cardInfo.Visibility = mirror ? Visibility.Collapsed : Visibility.Visible;   // 鏡は暗号文しか扱わないので、中身は分からない
    }

    private string UpstreamText(EngineStats st, EngineOptions o) => st.Upstream switch
    {
        UpstreamStatus.Connected => Loc.Get("gui.up.connected", o.UpstreamUrl),
        UpstreamStatus.Waiting => Loc.Get("gui.up.waiting", st.UpstreamError, st.UpstreamRetry),
        UpstreamStatus.Connecting when st.UpstreamRetry > 0 => Loc.Get("gui.up.retrying", o.UpstreamUrl, st.UpstreamRetry),
        UpstreamStatus.Connecting => Loc.Get("gui.up.connecting", o.UpstreamUrl),
        _ => "",
    };

    /// <summary>配信ソフトから届いた情報を表示する。変わったときだけ書き換える（選択してコピーできるように）。</summary>
    private void ShowStreamInfo(EngineStats? st)
    {
        var i = st?.Info ?? StreamInfo.Empty;
        var song = st?.SongTitle ?? "";
        var values = new[] { song, i.Name, i.Genre, i.Description, i.Url, i.Bitrate > 0 ? i.Bitrate + " kbps" : "" };
        for (var n = 0; n < values.Length; n++)
        {
            var text = values[n].Length > 0 ? values[n] : "—";
            if (_vInfo[n].Text != text) _vInfo[n].Text = text;
        }
        var line = string.Join("  /  ", new[] { song.Length > 0 ? "♪ " + song : "", i.Name }.Where(x => x.Length > 0));
        tbSong.Text = line;
        tbSong.ToolTip = line.Length > 0 ? line : null;
        tbSong.Visibility = line.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateStats()
    {
        var eng = _engine;
        if (eng == null)
        {
            tbState.Text = Loc.Get("gui.state.stopped");
            tbState.Foreground = _textBrush;
            UpdateDot(null);
            UpdateTiles(null);
            tbSource.Text = "";
            ShowStreamInfo(null);
            tbProblem.Text = "";
            chkPause.IsEnabled = false;
            chkPause.IsChecked = false;
            tbConnSummary.Text = "";
            spConn.Children.Clear();
            _connShown = null;
            return;
        }
        var st = eng.Stats;
        ShowStreamInfo(st);
        chkPause.IsEnabled = true;
        UpdateConnections(eng);
        var live = st.SourceActive;
        var mirror = eng.Options.IsMirror;
        // 鏡は「上流へ接続中」「接続したが配信待ち」「受信中」を分けて、どこで止まっているか分かるようにする
        var key = !mirror ? (live ? "gui.state.live" : "gui.state.running")
            : live ? "gui.state.mirror.live"
            : st.Upstream == UpstreamStatus.Connected ? "gui.state.mirror.running" : "gui.state.mirror.connecting";
        tbState.Text = Loc.Get(key);
        var problem = mirror ? null : st.LastProblem;
        tbProblem.Text = problem == null ? "" : Loc.Get("gui.problem", problem.At.ToString("HH:mm:ss"), problem.Text);
        tbState.Foreground = live ? _okBrush : _textBrush;
        UpdateDot(eng);
        UpdateTiles(eng);
        tbSource.Text = mirror ? UpstreamText(st, eng.Options) : live ? Loc.Get("gui.src.active", st.SourceMime) : Loc.Get("gui.src.waiting");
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
            var val = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Text = "—", HorizontalAlignment = HorizontalAlignment.Right };
            var sub = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            cap.FontSize = 11;
            var line = new DockPanel();
            DockPanel.SetDock(cap, Dock.Left);
            line.Children.Add(cap);
            line.Children.Add(val);
            var box = new StackPanel();
            box.Children.Add(line);
            box.Children.Add(sub);
            var card = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 6), Child = box };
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
        SetTile(Tile.Viewers, $"{eng.Hub?.ViewerCount ?? 0} / {eng.Options.MaxViewers}", Loc.Get("gui.tile.viewers.sub", st.PeakViewers, st.TotalViewers));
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

    /// <summary>状態の枠の丸の色。灰=停止中／黄=入力待ち／緑=入力あり。</summary>
    private void UpdateDot(RelayEngine? eng)
    {
        var key = eng == null ? "MutedBrush" : eng.Stats.SourceActive ? "OkBrush" : "WarnBrush";
        pillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, key);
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
            var g = new Grid { Background = Brushes.Transparent, ContextMenu = ConnMenu(r) };
            var time = r.Connected
                ? Loc.Get("gui.conn.since", r.Start.ToString("HH:mm:ss"))
                : Loc.Get("gui.conn.range", r.Start.ToString("HH:mm:ss"), r.End!.Value.ToString("HH:mm:ss"));
            // 切断した人は灰色
            FillConnRow(g, new[] { r.Ip, r.ViewerId.Length > 0 ? r.ViewerId : "-", r.Host.Length > 0 ? r.Host : "-", r.Agent.Length > 0 ? r.Agent : "-", time }, r.Connected ? "TextBrush" : "MutedBrush", true);
            spConn.Children.Add(g);
        }
    }

    /// <summary>接続一覧の1行（見出しも同じ形）。列の幅をそろえ、薄い罫線を引く。</summary>
    private static void FillConnRow(Grid g, string[] texts, string brush, bool tips)
    {
        var widths = new[]
        {
            new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ConnIp" },
            new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ConnId" },
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "ConnTime" },
        };
        foreach (var w in widths) g.ColumnDefinitions.Add(w);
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
