using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BatonE2E.Core;
using BatonE2E.Core.Config;
using BatonE2E.Core.Engine;
using BatonE2E.Core.Logging;
using BatonE2E.Core.Security;

namespace BatonE2E.Gui;

/// <summary>設定画面（見出し：入力欄の形式。詳細は項目名・入力欄のツールチップ）。</summary>
public partial class MainWindow
{
    private enum Msg { Muted, Ok, Err, Warn }

    private TextBox tbSrcBind = null!, tbSrcPort = null!, tbViewPort = null!, tbViewPath = null!, tbPublicDomain = null!, tbMount = null!, tbPageTitle = null!,
        tbMaxViewers = null!, tbSrcPass = null!, tbViewPass = null!, tbConnLimit = null!, tbRateWin = null!, tbRateMax = null!,
        tbRateBan = null!, tbRecount = null!, tbIdle = null!, tbQueue = null!, tbStopViewers = null!, tbStopMin = null!, tbDeny = null!;
    private RadioButton rbTlsAuto = null!, rbTlsOn = null!, rbTlsOff = null!, rbConflictNew = null!, rbConflictKeep = null!;
    private ComboBox cbLang = null!;
    private TextBox tbMirrorNo = null!, tbRetry = null!, tbRetryMax = null!, tbViewPort2 = null!, tbMaxViewers2 = null!;
    private TextBox tbMirrorList = null!;
    private TextBlock tbMirrorListWarn = null!;
    private RadioButton rbPolicyListed = null!, rbPolicyAny = null!, rbOrderOrigin = null!, rbOrderMirrors = null!;
    private TextBlock tbMirrorPreview = null!;
    private Border _notifyModeBox = null!;
    /// <summary>詳細設定（⚙のウィンドウに表示する）。ウィンドウを閉じていても入力欄は保持する。</summary>
    private readonly Grid gSys = new() { Margin = new Thickness(4, 2, 10, 8) };
    private Grid _g = null!;        // いま項目を追加している先のフォーム（中継 / 鏡 / 設定）
    private int _curTab;            // その番号（1=本流 2=鏡（分流） 3=詳細設定）
    private CheckBox chkMirrorPage = null!, chkMirrorOrigin = null!, chkAnyUser = null!, chkProxy = null!, chkAutoStop = null!, chkLogFile = null!, chkTray = null!, chkSoundOn = null!;
    private ComboBox cbTheme = null!;
    private Button btnBrowseSound = null!, btnTestSound = null!;
    private RadioButton rbNotifyEvery = null!, rbNotifyZero = null!, rbNotifyFirst = null!;
    private CheckBox chkSrcOnSound = null!, chkSrcOffSound = null!;
    private TextBox tbSound = null!, tbNotifyClient = null!, tbNotifyAll = null!, tbUpstream = null!, tbSrcOnSound = null!, tbSrcOffSound = null!;
    private RadioButton rbModeRelay = null!, rbModeMirror = null!;
    private Button btnGenSrc = null!, btnGenView = null!, btnProfileSave = null!, btnProfileDelete = null!;
    private TextBox tbProfileName = null!;
    private Button btnSave = null!, btnReload = null!, btnTemplate = null!, btnOpenFolder = null!;
    private TextBlock tbDirty = null!, tbProfileLabel = null!;
    private ListBox lbProfiles = null!;
    private System.Windows.Controls.Primitives.Popup popProfiles = null!;
    private DateTime _profilePopupClosedAt = DateTime.MinValue;
    private bool _loading;
    /// <summary>未保存の控えは、入力が落ち着いてから書く。</summary>
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    /// <summary>中継を開始したときの内容（未保存の変更を含むことがある）。</summary>
    private AppSettings? _running;
    /// <summary>項目名 → 赤枠をつける入力欄（連動する欄は複数）。</summary>
    private readonly Dictionary<string, List<Control>> _fields = new();
    /// <summary>項目名 → その項目があるタブ（問題が起きたとき、そのタブへ切り替える）。</summary>
    private readonly Dictionary<string, List<int>> _fieldTabs = new();

    /// <summary>注意の文言キー → 項目の下の黄色い表示。</summary>
    private readonly Dictionary<string, TextBlock> _warns = new();

    // ---------- 組み立て ----------

    private void UseForm(Grid g, int tab) { _g = g; _curTab = tab; }

    private void BuildSettingsForm()
    {
        foreach (var g in new[] { gSet, gMirror, gSys })
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        ProfileHeader();

        // ===== 本流タブ（配信ソフトから受けて中継する設定） =====
        UseForm(gSet, 1);
        // 目的の順: 配信ソフトから受ける → 視聴者に見せる → 守る → ミラー
        Group("gui.grp.net");
        tbSrcBind = Txt(200);
        Row("gui.set.srcbind", tbSrcBind, "gui.tip.srcbind", "SourceBind", EngineOptions.MinExternalSourcePasswordLength);
        Warn("gui.sec.extbind");
        tbSrcPort = Txt(100);
        Row("gui.set.srcport", tbSrcPort, "gui.tip.srcport", "SourcePort");
        tbMount = Txt(280);
        Row("gui.set.mount", tbMount, "gui.tip.mount", "Mount");
        tbSrcPass = Txt(280);
        btnGenSrc = new Button { Content = Loc.Get("gui.set.gen"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        btnGenSrc.Click += (_, _) => tbSrcPass.Text = PassphraseGenerator.Generate(4, 4);
        Row("gui.set.srcpass", HPanel(tbSrcPass, btnGenSrc), "gui.tip.srcpass", "SourcePassword");
        Warn("gui.sec.weaksrc");
        rbTlsAuto = Choice(Loc.Get("gui.tls.auto"), "tls");
        rbTlsOn = Choice(Loc.Get("gui.tls.on"), "tls");
        rbTlsOff = Choice(Loc.Get("gui.tls.off"), "tls");
        Row("gui.set.tls", HPanel(rbTlsAuto, rbTlsOn, rbTlsOff), "gui.tip.tls", "SourceTls");
        Warn("gui.sec.tlsoff");
        chkAnyUser = Check(Loc.Get("gui.set.anyuser"));
        Row("", chkAnyUser, "gui.tip.anyuser");
        Warn("gui.sec.anyuser");
        rbConflictNew = Segment(Loc.Get("gui.conflict.new"), "conflict");
        rbConflictKeep = Segment(Loc.Get("gui.conflict.keep"), "conflict");
        Row("gui.set.conflict", Segmented(rbConflictNew, rbConflictKeep), "gui.tip.conflict", "KeepFirstSource");

        Group("gui.grp.view");
        tbViewPort = Txt(100);
        Row("gui.set.viewport", tbViewPort, "gui.tip.viewport", "ViewPort");
        tbPublicDomain = Txt(280);
        Row("gui.set.publicdomain", tbPublicDomain, "gui.tip.publicdomain", "PublicUrl");
        Warn("gui.warn.domainscheme");
        tbViewPath = Txt(280);
        Row("gui.set.viewpath", tbViewPath, "gui.tip.viewpath", "ViewPath");
        tbPageTitle = Txt(240);
        Row("gui.set.title", HPanel(tbPageTitle, BuildTitleColor()), "gui.tip.title", "PageTitle");
        tbMaxViewers = Txt(100);
        Row("gui.set.maxviewers", tbMaxViewers, "gui.tip.maxviewers", "MaxViewers");
        ApplyMaxOnCommit(tbMaxViewers);
        chkAutoStop = Check(Loc.Get("gui.set.autostop"));
        tbStopViewers = Txt(50);
        tbStopMin = Txt(50);
        Row("", HPanel(chkAutoStop, Small(Loc.Get("gui.autostop.p1")), tbStopViewers, Small(Loc.Get("gui.autostop.p2")), tbStopMin, Small(Loc.Get("gui.autostop.p3"))), "gui.tip.autostop", "AutoStopEnabled,AutoStopViewers,AutoStopMinutes");
        tbViewPass = Txt(280);
        btnGenView = new Button { Content = Loc.Get("gui.set.gen"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        btnGenView.Click += (_, _) => tbViewPass.Text = PassphraseGenerator.Generate();
        Row("gui.set.viewpass", HPanel(tbViewPass, btnGenView), "gui.tip.viewpass", "ViewPassword", AppSettings.MinViewPasswordLength, AppSettings.RecommendedViewPasswordLength);
        Warn("gui.sec.weakview");
        btnTemplate = new Button { Content = Loc.Get("gui.set.template"), Padding = new Thickness(10, 2, 10, 2) };
        btnTemplate.Click += OnTemplate;
        Row("", btnTemplate, "gui.tip.template");

        Group("gui.grp.access");
        tbConnLimit = Txt(100);
        Row("gui.set.connlimit", tbConnLimit, "gui.tip.connlimit", "MaxConnPerClient");
        Warn("gui.sec.noconnlimit");
        tbRateWin = Txt(60); tbRateMax = Txt(60); tbRateBan = Txt(60);
        var ratePanel = HPanel(tbRateWin, Small(Loc.Get("gui.rate.p1")), tbRateMax, Small(Loc.Get("gui.rate.p2")), tbRateBan, Small(Loc.Get("gui.rate.p3")));
        Row("gui.set.rate", ratePanel, "gui.tip.rate", "RateWindowSec,RateMaxRequests,RateBanSec");
        Warn("gui.sec.norate");
        tbRecount = Txt(60);
        Row("gui.set.recount", HPanel(tbRecount, Small(Loc.Get("gui.recount.unit"))), "gui.tip.recount", "RejectRecountSec");
        chkProxy = Check(Loc.Get("gui.set.proxy"));
        Row("", chkProxy, "gui.tip.proxy");
        tbIdle = Txt(60);
        Row("gui.set.idle", HPanel(tbIdle, Small(Loc.Get("gui.idle.unit"))), "gui.tip.idle", "SourceIdleSec");
        tbQueue = Txt(60);
        Row("gui.set.queue", HPanel(tbQueue, Small(Loc.Get("gui.queue.unit"))), "gui.tip.queue", "ViewerQueue");
        Warn("gui.sec.noproxy");
        tbDeny = Txt(340);
        tbDeny.AcceptsReturn = true;
        tbDeny.TextWrapping = TextWrapping.NoWrap;
        tbDeny.Height = 110;
        tbDeny.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        tbDeny.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        tbDeny.VerticalContentAlignment = VerticalAlignment.Top;
        Row("gui.set.deny", tbDeny, "gui.tip.deny", "DenyRules");

        // このPCが「元」のとき、視聴ページが使うミラー
        Group("gui.grp.usemirrors");
        tbMirrorList = Txt(340);
        tbMirrorList.AcceptsReturn = true;
        tbMirrorList.TextWrapping = TextWrapping.NoWrap;
        tbMirrorList.Height = 70;
        tbMirrorList.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        tbMirrorList.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        tbMirrorList.VerticalContentAlignment = VerticalAlignment.Top;
        tbMirrorList.TextChanged += (_, _) => UpdateMirrorListWarn();
        tbMirrorListWarn = new TextBlock { TextWrapping = TextWrapping.Wrap, Width = 340, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        tbMirrorListWarn.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
        var listBox = new StackPanel();   // 注意書きは入力欄のすぐ下に（出ていない間は行を広げない）
        listBox.Children.Add(tbMirrorList);
        listBox.Children.Add(tbMirrorListWarn);
        Row("gui.set.mirrorlist", listBox, "gui.tip.mirrorlist", "AllowedMirrors", MirrorUrl.MaxListed);
        rbOrderOrigin = Segment(Loc.Get("gui.order.origin"), "morder");
        rbOrderMirrors = Segment(Loc.Get("gui.order.mirrors"), "morder");
        Row("gui.set.mirrororder", Segmented(rbOrderOrigin, rbOrderMirrors), "gui.tip.mirrororder");
        rbPolicyListed = Segment(Loc.Get("gui.policy.listed"), "mpolicy");
        rbPolicyAny = Segment(Loc.Get("gui.policy.any"), "mpolicy");
        Row("gui.set.mirrorpolicy", Segmented(rbPolicyListed, rbPolicyAny), "gui.tip.mirrorpolicy");
        Warn("gui.sec.anymirror");

        // ===== 鏡（分流）タブ（別のBatonE2Eから受けて中継する設定） =====
        UseForm(gMirror, 2);
        Group("gui.grp.mirror");
        rbModeRelay = Segment(Loc.Get("gui.mode.relay"), "mode");
        rbModeMirror = Segment(Loc.Get("gui.mode.mirror"), "mode");
        rbModeRelay.Checked += (_, _) => ApplyModeEnabled();
        rbModeMirror.Checked += (_, _) => ApplyModeEnabled();
        // 動作モードの切替は、右の欄の上の帯に置く（どのタブでも切り替えられる）
        var modeSwitch = Segmented(rbModeRelay, rbModeMirror);
        modeSwitch.ToolTip = Loc.Get("gui.tip.mode");
        hostMode.Child = modeSwitch;
        tbUpstream = Txt(340);
        Row("gui.set.upstream", tbUpstream, "gui.tip.upstream", "UpstreamUrl");
        tbMirrorNo = Txt(60);
        Row("gui.set.mirrorno", tbMirrorNo, "gui.tip.mirrorno", "MirrorNumber");
        tbRetry = Txt(50);
        tbRetryMax = Txt(50);
        Row("gui.set.retry", HPanel(tbRetry, Small(Loc.Get("gui.retry.p1")), tbRetryMax, Small(Loc.Get("gui.retry.p2"))), "gui.tip.retry", "UpstreamRetrySec,UpstreamRetryMaxSec");
        tbMirrorPreview = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 340, Foreground = (Brush)FindResource("MutedBrush"), VerticalAlignment = VerticalAlignment.Center };
        Row("gui.set.mirrorpath", tbMirrorPreview, "gui.tip.mirrorpath");
        chkMirrorPage = Check(Loc.Get("gui.set.mirrorpage"));
        Row("", chkMirrorPage, "gui.tip.mirrorpage");
        chkMirrorOrigin = Check(Loc.Get("gui.set.showorigin"));
        Row("", chkMirrorOrigin, "gui.tip.showorigin");
        Warn("gui.sec.showorigin");
        tbUpstream.TextChanged += (_, _) => UpdateMirrorPreview();
        tbMirrorNo.TextChanged += (_, _) => UpdateMirrorPreview();

        // 「本流」タブと共通の項目は、同じ値を連動して表示する（どちらで変えても両方が変わる）
        Group("gui.grp.mirrorshared");
        tbViewPort2 = Txt(100);
        LinkText(tbViewPort, tbViewPort2);
        Row("gui.set.viewport", tbViewPort2, "gui.tip.viewport", "ViewPort");
        tbMaxViewers2 = Txt(100);
        LinkText(tbMaxViewers, tbMaxViewers2);
        Row("gui.set.maxviewers", tbMaxViewers2, "gui.tip.maxviewers", "MaxViewers");
        ApplyMaxOnCommit(tbMaxViewers2);
        Note("gui.mirror.sharednote");

        // ===== 詳細設定（⚙。このPC・このアプリの設定。プロファイルには含めない） =====
        UseForm(gSys, 3);
        Group("gui.grp.lang");
        cbLang = new ComboBox { Width = 260 };
        cbLang.Items.Add(Loc.Get("gui.lang.system"));
        cbLang.Items.Add("日本語");
        cbLang.Items.Add("English");
        cbLang.SelectionChanged += (_, _) => UpdateDirty();
        Row("gui.set.language", cbLang, "gui.tip.language");

        Group("gui.grp.system");
        chkLogFile = Check(Loc.Get("gui.set.logfile"));
        Row("", chkLogFile, "gui.tip.logfile");
        chkTray = Check(Loc.Get("gui.set.tray"));
        Row("", chkTray, "gui.tip.tray");
        cbTheme = new ComboBox { Width = 260 };
        cbTheme.Items.Add(Loc.Get("gui.theme.auto"));
        cbTheme.Items.Add(Loc.Get("gui.theme.light"));
        cbTheme.Items.Add(Loc.Get("gui.theme.dark"));
        cbTheme.SelectionChanged += (_, _) => UpdateDirty();
        Row("gui.set.theme", cbTheme, "gui.tip.theme");

        Group("gui.grp.notify");
        chkSoundOn = Check(Loc.Get("gui.set.soundon"));
        chkSoundOn.Checked += (_, _) => ApplySoundEnabled();
        chkSoundOn.Unchecked += (_, _) => ApplySoundEnabled();
        Row("", chkSoundOn, "gui.tip.soundon");
        rbNotifyEvery = Segment(Loc.Get("gui.notify.every"), "notify");
        rbNotifyZero = Segment(Loc.Get("gui.notify.fromzero"), "notify");
        rbNotifyFirst = Segment(Loc.Get("gui.notify.first"), "notify");
        _notifyModeBox = Segmented(rbNotifyEvery, rbNotifyZero, rbNotifyFirst);
        Row("gui.set.notifymode", _notifyModeBox, "gui.tip.notifymode");
        tbNotifyClient = Txt(50);
        tbNotifyAll = Txt(50);
        Row("gui.set.notifythin", HPanel(Small(Loc.Get("gui.notifythin.p1")), tbNotifyClient, Small(Loc.Get("gui.notifythin.p2")), tbNotifyAll, Small(Loc.Get("gui.notifythin.p3"))), "gui.tip.notifythin", "NotifyPerClientSec,NotifyGlobalSec");
        tbSound = Txt(220);
        tbSound.TextChanged += (_, _) => UpdateBell();
        btnBrowseSound = new Button { Content = Loc.Get("gui.sound.browse"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        btnBrowseSound.Click += (_, _) => OnBrowseSound(tbSound);
        btnTestSound = new Button { Content = Loc.Get("gui.sound.test"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        btnTestSound.Click += (_, _) => OnTestSound(tbSound, "NotifySound");
        Row("gui.set.sound", HPanel(tbSound, btnBrowseSound, btnTestSound), "gui.tip.sound", "NotifySound");
        tbSrcOnSound = SoundRow("gui.set.srconsound", "SourceOnSound", out chkSrcOnSound);
        tbSrcOffSound = SoundRow("gui.set.srcoffsound", "SourceOffSound", out chkSrcOffSound);

        Group("gui.grp.files");
        btnOpenFolder = new Button { Content = Loc.Get("gui.set.openfolder"), Padding = new Thickness(10, 2, 10, 2) };
        btnOpenFolder.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppContext.BaseDirectory) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { SetMsg(ex.Message, Msg.Err); }
        };
        Row("", btnOpenFolder, null);
    }

    /// <summary>2つの入力欄の文字を連動させる（どちらを変えても、もう一方が同じになる）。</summary>
    private static void LinkText(TextBox a, TextBox b)
    {
        a.TextChanged += (_, _) => { if (b.Text != a.Text) b.Text = a.Text; };
        b.TextChanged += (_, _) => { if (a.Text != b.Text) a.Text = b.Text; };
    }

    /// <summary>ミラーの視聴ページのパスと題名（自動で決まる）の見本を出す。</summary>
    private void UpdateMirrorPreview()
    {
        if (tbMirrorPreview == null || tbUpstream == null || tbMirrorNo == null) return;
        if (MirrorUrl.ToWebSocketUri(tbUpstream.Text) == null) { tbMirrorPreview.Text = "—"; return; }
        var n = int.TryParse(tbMirrorNo.Text.Trim(), out var v) ? Math.Clamp(v, 1, 99) : 1;
        tbMirrorPreview.Text = Loc.Get("gui.mirror.preview", MirrorUrl.MirrorViewPath(tbUpstream.Text, n), Loc.Get("gui.mirror.suffix", n));
    }

    /// <summary>ミラー一覧に http / ws の行があれば、https の視聴ページからは使えないことを知らせる。</summary>
    private void UpdateMirrorListWarn()
    {
        var insecure = tbMirrorList.Text.Split('\n').Select(l => l.Trim())
            .Any(l => l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || l.StartsWith("ws://", StringComparison.OrdinalIgnoreCase));
        tbMirrorListWarn.Text = insecure ? Loc.Get("gui.warn.mirrorinsecure") : "";
        tbMirrorListWarn.Visibility = insecure ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>通知音がオフのときは、音のファイル欄を灰色にする。</summary>
    private void ApplySoundEnabled()
    {
        if (chkSoundOn == null || tbSound == null) return;
        var on = chkSoundOn.IsChecked == true;
        tbSound.IsEnabled = on;
        btnBrowseSound.IsEnabled = on;
        btnTestSound.IsEnabled = on;
        if (_notifyModeBox != null) _notifyModeBox.IsEnabled = on;
        UpdateBell();
    }

    private void SelectTab(int i)
    {
        if (i == 3) { OpenGear(GearTab.Settings); return; }
        (i == 2 ? rbMirror : rbRelay).IsChecked = true;
    }

    private void Note(string key)
    {
        _g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var t = new TextBlock
        {
            Text = Loc.Get(key), TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 10, 0, 0), MaxWidth = 480, HorizontalAlignment = HorizontalAlignment.Left,
        };
        Grid.SetRow(t, _g.RowDefinitions.Count - 1);
        Grid.SetColumnSpan(t, 2);
        _g.Children.Add(t);
    }

    /// <summary>プロファイルの欄。右の欄の上の帯に、見出し（青文字）と同じ1行で、名前の入力欄（▼で一覧）・ボタン・ⓘを置く。</summary>
    private void ProfileHeader()
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        tbProfileLabel = new TextBlock
        {
            Text = Loc.Get("gui.grp.profile"), FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
        };
        tbProfileLabel.SetResourceReference(TextBlock.ForegroundProperty, "AccentHoverBrush");
        row.Children.Add(tbProfileLabel);
        // 変更があるときは、見出しを黄文字にして、下の段で知らせる
        tbDirty = new TextBlock { Text = Loc.Get("gui.set.dirty"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
        tbDirty.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");

        // プロファイルが無い（なし）ときは、入力欄が空で薄く「（なし）」と出す。入力し始めると消える
        tbProfileName = new TextBox { Width = 150, Text = _curProfile };
        var hint = new TextBlock
        {
            Text = Loc.Get("gui.profile.none"), IsHitTestVisible = false, Opacity = 0.55, Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        void SyncHint() => hint.Visibility = tbProfileName.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        tbProfileName.TextChanged += (_, _) => { SyncHint(); UpdateDirty(); };
        SyncHint();
        var host = new Grid { Width = 150 };
        host.Children.Add(tbProfileName);
        host.Children.Add(hint);
        var drop = new Button { Content = "▼", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(2, 0, 0, 0), FontSize = 10 };
        var combo = HPanel(host, drop);
        lbProfiles = new ListBox
        {
            MinWidth = 230, MaxHeight = 170, Background = (Brush)FindResource("InputBrush"), Foreground = (Brush)FindResource("TextBrush"),
            BorderThickness = new Thickness(0),
        };
        popProfiles = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = tbProfileName, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = false,
            Child = new Border { Background = (Brush)FindResource("InputBrush"), BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1), Child = lbProfiles },
        };
        popProfiles.Closed += (_, _) => _profilePopupClosedAt = DateTime.UtcNow;
        lbProfiles.SelectionChanged += (_, _) =>
        {
            if (lbProfiles.SelectedItem is not string n) return;
            popProfiles.IsOpen = false;
            lbProfiles.SelectedItem = null;
            SwitchProfile(n);
        };
        drop.Click += (_, _) =>
        {
            if ((DateTime.UtcNow - _profilePopupClosedAt).TotalMilliseconds < 250) return; // ▼を押して閉じた直後の再オープンを防ぐ
            RefreshProfiles();
            if (lbProfiles.Items.Count > 0) popProfiles.IsOpen = true;   // プロファイルが何も無いときは開かない（入力するだけ）
        };
        combo.Children.Add(popProfiles);
        row.Children.Add(combo);

        btnSave = ProfileButton("gui.set.save", OnProfileSave);
        btnSave.SetResourceReference(StyleProperty, "PrimaryButton");
        btnProfileDelete = ProfileButton("gui.profile.delete", OnProfileDelete);
        btnReload = ProfileButton("gui.profile.reload", OnProfileReload);
        row.Children.Add(btnSave);
        row.Children.Add(btnProfileDelete);
        row.Children.Add(btnReload);
        _fields["Profile"] = new List<Control> { tbProfileName };
        var lines = new StackPanel();
        lines.Children.Add(row);
        lines.Children.Add(tbDirty);
        profileBar.Child = lines;
        RefreshProfiles();
    }

    private Button ProfileButton(string key, RoutedEventHandler onClick)
    {
        var b = new Button { Content = Loc.Get(key), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        b.Click += onClick;
        return b;
    }

    private void Group(string key)
    {
        _g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var b = new Border
        {
            BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, _g.RowDefinitions.Count == 1 ? 0 : 10, 0, 2), Padding = new Thickness(0, 0, 0, 4),
            Child = new TextBlock { Text = Loc.Get(key), FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentHoverBrush") },
        };
        Grid.SetRow(b, _g.RowDefinitions.Count - 1);
        Grid.SetColumnSpan(b, 2);
        _g.Children.Add(b);
    }

    /// <summary>見出し（右寄せ）：入力欄（左揃えで頭をそろえる）。解説は見出しと入力欄のツールチップ。</summary>
    private void Row(string labelKey, FrameworkElement input, string? tipKey, string? field = null, params object[] tipArgs)
    {
        _g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var r = _g.RowDefinitions.Count - 1;
        var lbl = new TextBlock
        {
            Text = labelKey.Length > 0 ? Loc.Get(labelKey) : "", TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 12, 3),
        };
        Grid.SetRow(lbl, r);
        _g.Children.Add(lbl);
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2), MinHeight = 26 };
        sp.Children.Add(input);
        if (tipKey != null)
        {
            // ⓘは置かない。項目名と入力欄にマウスを乗せると解説が出る（無効の欄でも出す）
            AddTip(lbl, tipKey, tipArgs);
            AddTip(sp, tipKey, tipArgs);
        }
        Grid.SetRow(sp, r);
        Grid.SetColumn(sp, 1);
        _g.Children.Add(sp);
        if (field != null)
        {
            var marks = new List<Control>();
            Collect(input, marks);
            foreach (var f in field.Split(','))
            {
                if (!_fields.TryGetValue(f, out var list)) _fields[f] = list = new List<Control>();
                list.AddRange(marks);
                if (!_fieldTabs.TryGetValue(f, out var tabs)) _fieldTabs[f] = tabs = new List<int>();
                tabs.Add(_curTab);
            }
        }
    }

    private static void Collect(DependencyObject o, List<Control> into)
    {
        if (o is TextBox t) into.Add(t);
        else if (o is Panel p) foreach (var c in p.Children.OfType<DependencyObject>()) Collect(c, into);
    }

    /// <summary>セキュリティを下げる値にしたときだけ、直前の項目の下に黄色で出す注意。</summary>
    private void Warn(string key)
    {
        _g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var t = new TextBlock
        {
            Text = "⚠ " + Loc.Get(key), TextWrapping = TextWrapping.Wrap, MaxWidth = 340,
            HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
        Grid.SetRow(t, _g.RowDefinitions.Count - 1);
        Grid.SetColumn(t, 1);
        _g.Children.Add(t);
        _warns[key] = t;
    }

    private void UpdateWarns(AppSettings s)
    {
        var active = s.SecurityWarnings();
        foreach (var (key, t) in _warns)
            t.Visibility = active.Contains(key) || (key == "gui.warn.domainscheme" && DomainLacksScheme(s.PublicUrl)) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>何か入っているのに「http://」「https://」で始まっていない。</summary>
    private static bool DomainLacksScheme(string domain)
    {
        var d = domain.Trim();
        return d.Length > 0 && !d.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !d.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    private static void AddTip(FrameworkElement e, string tipKey, object[] args)
    {
        e.ToolTip = new ToolTip { Content = new TextBlock { Text = Loc.Get(tipKey, args), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 } };
        ToolTipService.SetInitialShowDelay(e, 300);
        ToolTipService.SetShowDuration(e, 60000);
        ToolTipService.SetShowOnDisabled(e, true);
    }

    private TextBox Txt(double width)
    {
        var t = new TextBox { Width = width };
        t.TextChanged += (_, _) => UpdateDirty();
        return t;
    }

    private TextBlock Small(string text) => new() { Text = text, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };

    private RadioButton Choice(string text, string group)
    {
        var r = new RadioButton { Content = text, GroupName = group, Style = (Style)FindResource("ChoiceButton") };
        r.Checked += (_, _) => UpdateDirty();
        return r;
    }

    /// <summary>セグメントボタンの1区画。<see cref="Segmented"/> で並べる。</summary>
    private RadioButton Segment(string text, string group)
    {
        var r = Choice(text, group);
        r.Style = (Style)FindResource("SegmentButton");
        return r;
    }

    /// <summary>区画を1つの枠にまとめる。</summary>
    private static Border Segmented(params RadioButton[] items)
    {
        var b = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(1), Child = HPanel(items) };
        b.SetResourceReference(Border.BackgroundProperty, "InputBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        return b;
    }

    private CheckBox Check(string text)
    {
        var c = new CheckBox { Content = text, VerticalAlignment = VerticalAlignment.Center };
        c.Checked += (_, _) => UpdateDirty();
        c.Unchecked += (_, _) => UpdateDirty();
        return c;
    }

    private static StackPanel HPanel(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    // ---------- 値の出し入れ ----------

    private void LoadUi(AppSettings s)
    {
        _loading = true;
        cbLang.SelectedIndex = s.Language switch { "ja" => 1, "en" => 2, _ => 0 };
        cbTheme.SelectedIndex = s.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        tbMirrorNo.Text = s.MirrorNumber.ToString();
        tbRetry.Text = s.UpstreamRetrySec.ToString();
        tbRetryMax.Text = s.UpstreamRetryMaxSec.ToString();
        rbModeRelay.IsChecked = s.Mode != "mirror";
        rbModeMirror.IsChecked = s.Mode == "mirror";
        tbUpstream.Text = s.UpstreamUrl;
        tbSrcBind.Text = s.SourceBind;
        tbSrcPort.Text = s.SourcePort.ToString();
        tbViewPort.Text = s.ViewPort.ToString();
        tbViewPath.Text = s.ViewPath;
        tbMount.Text = s.Mount;
        tbPageTitle.Text = s.PageTitle;
        ShowTitleColor(s.TitleColor);
        tbPublicDomain.Text = s.PublicUrl;
        LoadInfoCard(s);
        tbMaxViewers.Text = s.MaxViewers.ToString();
        tbSrcPass.Text = s.SourcePassword;
        tbViewPass.Text = s.ViewPassword;
        rbTlsAuto.IsChecked = s.SourceTls == "auto";
        rbTlsOn.IsChecked = s.SourceTls == "on";
        rbTlsOff.IsChecked = s.SourceTls == "off";
        chkAnyUser.IsChecked = s.AcceptAnySourceUser;
        chkMirrorPage.IsChecked = s.MirrorServePage;
        chkMirrorOrigin.IsChecked = s.MirrorShowOrigin;
        tbMirrorList.Text = s.AllowedMirrors.Replace("\r", "").Replace("\n", "\r\n");
        rbOrderOrigin.IsChecked = s.MirrorOrder != "mirrors";
        rbOrderMirrors.IsChecked = s.MirrorOrder == "mirrors";
        rbPolicyListed.IsChecked = s.MirrorPolicy != "any";
        rbPolicyAny.IsChecked = s.MirrorPolicy == "any";
        rbConflictNew.IsChecked = !s.KeepFirstSource;
        rbConflictKeep.IsChecked = s.KeepFirstSource;
        tbConnLimit.Text = s.MaxConnPerClient.ToString();
        tbRateWin.Text = s.RateWindowSec.ToString();
        tbRateMax.Text = s.RateMaxRequests.ToString();
        tbRateBan.Text = s.RateBanSec.ToString();
        tbRecount.Text = s.RejectRecountSec.ToString();
        tbIdle.Text = s.SourceIdleSec.ToString();
        chkAutoStop.IsChecked = s.AutoStopEnabled;
        tbStopViewers.Text = s.AutoStopViewers.ToString();
        tbStopMin.Text = s.AutoStopMinutes.ToString();
        tbQueue.Text = s.ViewerQueue.ToString();
        chkProxy.IsChecked = s.UseProxyHeader;
        tbDeny.Text = s.DenyRules.Replace("\r", "").Replace("\n", "\r\n");
        chkLogFile.IsChecked = s.LogToFile;
        ApplyModeEnabled();
        UpdateMirrorPreview();
        chkTray.IsChecked = s.MinimizeToTray;
        tbSound.Text = s.NotifySound;
        tbSrcOnSound.Text = s.SourceOnSound;
        tbSrcOffSound.Text = s.SourceOffSound;
        chkSrcOnSound.IsChecked = s.SourceOnSoundEnabled;
        chkSrcOffSound.IsChecked = s.SourceOffSoundEnabled;
        chkSoundOn.IsChecked = s.NotifySoundEnabled;
        tbNotifyClient.Text = s.NotifyPerClientSec.ToString();
        tbNotifyAll.Text = s.NotifyGlobalSec.ToString();
        rbNotifyEvery.IsChecked = s.NotifyMode == JoinNotifier.Every;
        rbNotifyZero.IsChecked = s.NotifyMode == JoinNotifier.FromZero;
        rbNotifyFirst.IsChecked = s.NotifyMode == JoinNotifier.FirstOnly;
        ApplySoundEnabled();
        _loading = false;
        UpdateDirty();
        UpdatePublicUrl(ReadUi(out _));
    }

    /// <summary>画面の値から設定を作る。数値が不正なら issue を返す（黙って既定値にしない）。</summary>
    private AppSettings ReadUi(out AppSettings.Issue? issue)
    {
        AppSettings.Issue? iss = null;
        int Num(TextBox t, string field, string labelKey, int min, int max)
        {
            if (int.TryParse(t.Text.Trim(), out var v) && v >= min && v <= max) return v;
            iss ??= new AppSettings.Issue("gui.err.range", field, new object[] { Loc.Get(labelKey), min, max });
            return min;
        }
        var s = new AppSettings
        {
            Language = cbLang.SelectedIndex switch { 1 => "ja", 2 => "en", _ => "system" },
            MirrorNumber = Num(tbMirrorNo, "MirrorNumber", "gui.set.mirrorno", 1, 99),
            UpstreamRetrySec = Num(tbRetry, "UpstreamRetrySec", "gui.set.retry", 1, 60),
            UpstreamRetryMaxSec = Num(tbRetryMax, "UpstreamRetryMaxSec", "gui.set.retry", 1, 3600),
            Mode = rbModeMirror.IsChecked == true ? "mirror" : "relay",
            UpstreamUrl = tbUpstream.Text,
            MirrorServePage = chkMirrorPage.IsChecked == true,
            MirrorShowOrigin = chkMirrorOrigin.IsChecked == true,
            AllowedMirrors = tbMirrorList.Text.Replace("\r", ""),
            MirrorPolicy = rbPolicyAny.IsChecked == true ? "any" : "listed",
            MirrorOrder = rbOrderMirrors.IsChecked == true ? "mirrors" : "origin",
            SourceBind = tbSrcBind.Text,
            SourcePort = Num(tbSrcPort, "SourcePort", "gui.set.srcport", 1, 65535),
            ViewPort = Num(tbViewPort, "ViewPort", "gui.set.viewport", 1, 65535),
            ViewPath = tbViewPath.Text,
            Mount = tbMount.Text,
            PageTitle = tbPageTitle.Text,
            TitleColor = _titleColor,
            PublicUrl = tbPublicDomain.Text.Trim(),
            Note = _vNote.Text,
            HiddenInfo = HiddenFromUi(),
            MaxViewers = Num(tbMaxViewers, "MaxViewers", "gui.set.maxviewers", 1, 1000),
            SourcePassword = tbSrcPass.Text,
            ViewPassword = tbViewPass.Text,
            SourceTls = rbTlsOn.IsChecked == true ? "on" : rbTlsOff.IsChecked == true ? "off" : "auto",
            AcceptAnySourceUser = chkAnyUser.IsChecked == true,
            KeepFirstSource = rbConflictKeep.IsChecked == true,
            MaxConnPerClient = Num(tbConnLimit, "MaxConnPerClient", "gui.set.connlimit", 0, 1000),
            RateWindowSec = Num(tbRateWin, "RateWindowSec", "gui.set.rate", 0, 3600),
            RateMaxRequests = Num(tbRateMax, "RateMaxRequests", "gui.set.rate", 0, 100000),
            RateBanSec = Num(tbRateBan, "RateBanSec", "gui.set.rate", 0, 86400),
            RejectRecountSec = Num(tbRecount, "RejectRecountSec", "gui.set.recount", 10, 86400),
            SourceIdleSec = Num(tbIdle, "SourceIdleSec", "gui.set.idle", 5, 3600),
            AutoStopEnabled = chkAutoStop.IsChecked == true,
            AutoStopViewers = Num(tbStopViewers, "AutoStopViewers", "gui.set.autostop", 0, 1000),
            AutoStopMinutes = Num(tbStopMin, "AutoStopMinutes", "gui.set.autostop", 1, 1440),
            ViewerQueue = Num(tbQueue, "ViewerQueue", "gui.set.queue", 8, 4096),
            UseProxyHeader = chkProxy.IsChecked == true,
            DenyRules = tbDeny.Text.Replace("\r", ""),
            LogToFile = chkLogFile.IsChecked == true,
            MinimizeToTray = chkTray.IsChecked == true,
            NotifySound = tbSound.Text,
            SourceOnSound = tbSrcOnSound.Text.Trim(),
            SourceOffSound = tbSrcOffSound.Text.Trim(),
            SourceOnSoundEnabled = chkSrcOnSound.IsChecked == true,
            SourceOffSoundEnabled = chkSrcOffSound.IsChecked == true,
            NotifySoundEnabled = chkSoundOn.IsChecked == true,
            NotifyMode = rbNotifyFirst.IsChecked == true ? JoinNotifier.FirstOnly : rbNotifyZero.IsChecked == true ? JoinNotifier.FromZero : JoinNotifier.Every,
            NotifyPerClientSec = Num(tbNotifyClient, "NotifyPerClientSec", "gui.set.notifythin", 0, 3600),
            NotifyGlobalSec = Num(tbNotifyAll, "NotifyGlobalSec", "gui.set.notifythin", 0, 3600),
            CurrentProfile = _curProfile,
            Theme = cbTheme.SelectedIndex switch { 1 => "light", 2 => "dark", _ => "auto" },
        };
        s.Normalize();
        issue = iss;
        return s;
    }

    /// <summary>モードに合わない入力欄を灰色にする（ミラーは配信ソフトの受け口・パスワードを使わない）。</summary>
    private void ApplyModeEnabled()
    {
        if (tbUpstream == null || tbMirrorNo == null || chkAnyUser == null) return;
        var mirror = rbModeMirror.IsChecked == true;
        tbUpstream.IsEnabled = mirror;
        tbMirrorNo.IsEnabled = mirror;
        tbRetry.IsEnabled = mirror;
        tbRetryMax.IsEnabled = mirror;
        // ミラーでは視聴ページのパス・題名は自動で決まるので、これらも使わない
        foreach (var c in new Control[] { tbSrcBind, tbSrcPort, tbMount, tbSrcPass, btnGenSrc, tbViewPass, btnGenView, rbTlsAuto, rbTlsOn, rbTlsOff, chkAnyUser, tbViewPath, tbPageTitle, btnTitleColor, btnTitleColorReset, btnTemplate })
            c.IsEnabled = !mirror;
        // 選んでいる動作モードのタブは、枠を付けて目立たせる
        rbRelay.ClearValue(Control.BorderBrushProperty);
        rbMirror.ClearValue(Control.BorderBrushProperty);
        (mirror ? rbMirror : rbRelay).SetResourceReference(Control.BorderBrushProperty, "AccentHoverBrush");
        UpdateSourceCard();
    }

    private void UpdateDirty()
    {
        if (_loading || tbDirty == null || tbProfileLabel == null || _set == null) return;
        var ns = ReadUi(out var issue);
        if (issue == null) UpdateWarns(ns);   // 数値を入力している途中は、前の表示のまま
        ApplyGlobals(ns);
        UpdatePublicUrl(ns);
        var dirty = ns.ProfileJson() != _set.ProfileJson() || BoxName() != _curProfile;   // 入力欄に新しい名前を書いた状態も「未保存」
        tbDirty.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        tbProfileLabel.SetResourceReference(TextBlock.ForegroundProperty, dirty ? "WarnBrush" : "AccentHoverBrush");
        UpdatePending();
        _draftTimer.Stop();
        _draftTimer.Start();
    }

    private void UpdatePublicUrl(AppSettings s)
    {
        var url = PublicUrlOf(s);
        _vPublicUrl.Text = url.Length > 0 ? url : "—";
    }

    /// <summary>視聴者に知らせる公開URL（ドメイン＋視聴URLパス）。ドメインが正しいURLでなければ空。</summary>
    private static string PublicUrlOf(AppSettings s)
    {
        var domain = s.PublicUrl.Trim();
        if (domain.Length > 0 && !domain.Contains("://")) domain = "https://" + domain;   // https:// を省いて入れてもよい
        if (!Uri.TryCreate(domain, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return "";
        if (s.IsMirror && !s.MirrorServePage) return "";   // 鏡は視聴ページを配信しない設定のとき、視聴URLがない
        var path = s.IsMirror ? MirrorUrl.MirrorViewPath(s.UpstreamUrl, s.MirrorNumber) : s.ViewPath;
        if (!u.Host.Contains('.') && u.Host != "localhost") return "";   // 「https/…」のような打ち間違いは無効にする
        return u.GetLeftPart(UriPartial.Authority) + path;
    }

    private static bool IsBadSound(string path) =>
        path.Length > 0 && !AppSettings.SoundExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    private void KeepGoodSounds(AppSettings ns)
    {
        if (IsBadSound(ns.NotifySound)) ns.NotifySound = _set.NotifySound;
        if (IsBadSound(ns.SourceOnSound)) ns.SourceOnSound = _set.SourceOnSound;
        if (IsBadSound(ns.SourceOffSound)) ns.SourceOffSound = _set.SourceOffSound;
    }

    /// <summary>「設定」タブの項目（全体の設定）は、変えた時点で反映して保存する。</summary>
    private void ApplyGlobals(AppSettings ns)
    {
        // 通知音のファイル名は入力の途中なら前の値のまま（誤りは控えを書くときに知らせる）
        KeepGoodSounds(ns);
        if (ns.SameGlobals(_set)) return;
        var themeChanged = ns.Theme != _set.Theme;
        var langChanged = ns.Language != _set.Language && Loc.Resolve(ns.Language) != Loc.Language;
        _set.CopyGlobalsFrom(ns);
        if (themeChanged) AppTheme.Apply(_set.Theme);
        AppLog.Folder = _set.LogToFile ? Path.Combine(AppContext.BaseDirectory, "logs") : null;
        if (!WriteConfig(ns)) return;
        if (_fields.TryGetValue("NotifySound", out var marks))
            foreach (var c in marks) c.BorderBrush = (Brush)FindResource("LineBrush");
        var msg = Loc.Get("gui.set.saved", DateTime.Now.ToString("HH:mm:ss"));
        if (langChanged) msg += "\n" + Loc.Get("gui.set.restart");
        SetMsg(msg, Msg.Ok);
    }

    /// <summary>config.json へ書く（全体の設定と、未保存の控え）。失敗は画面に出す。</summary>
    private bool WriteConfig(AppSettings screen)
    {
        try
        {
            _set.SaveConfig(App.ConfigPath, screen);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetMsg(Loc.Get("gui.set.notsaved", ex.Message), Msg.Err);
            return false;
        }
    }

    /// <summary>画面の内容を、未保存の控えとして書く。数値が不正な間は前の控えを残す。</summary>
    private void FlushDraft()
    {
        _draftTimer.Stop();
        foreach (var (box, field) in new[] { (tbSound, "NotifySound"), (tbSrcOnSound, "SourceOnSound"), (tbSrcOffSound, "SourceOffSound") })
        {
            if (!IsBadSound(box.Text.Trim())) continue;
            SetMsg(Loc.Get("gui.set.notsaved", Loc.Get("gui.err.soundext")), Msg.Err);
            if (_fields.TryGetValue(field, out var arr)) foreach (var c in arr) c.BorderBrush = _errBrush;
        }
        var ns = ReadUi(out var issue);
        if (issue != null) return;
        KeepGoodSounds(ns);
        WriteConfig(ns);
    }

    // ---------- 表示 ----------

    private void SetMsg(string text, Msg kind = Msg.Muted)
    {
        // 詳細設定のウィンドウを開いているときは、そちらにも出す（原因の近くに表示する）
        foreach (var t in new[] { tbSetMsg, _gearMsg })
        {
            if (t == null) continue;
            t.Text = text;
            t.Foreground = kind switch
            {
                Msg.Ok => _okBrush,
                Msg.Err => _errBrush,
                Msg.Warn => (Brush)FindResource("WarnBrush"),
                _ => (Brush)FindResource("MutedBrush"),
            };
        }
    }

    private static string IssueText(AppSettings.Issue i) => Loc.Get(i.Key, i.Args);

    private void ClearMarks()
    {
        var line = (Brush)FindResource("LineBrush");
        foreach (var list in _fields.Values) foreach (var c in list) c.BorderBrush = line;
    }

    private void ShowIssue(AppSettings.Issue i)
    {
        SetMsg(Loc.Get("gui.set.notsaved", IssueText(i)), Msg.Err);
        var switched = false;
        foreach (var f in i.Field.Split(','))
        {
            if (!_fields.TryGetValue(f, out var list)) continue;
            foreach (var c in list) c.BorderBrush = _errBrush;
            if (switched) continue;
            // 問題のある項目があるタブへ切り替える（連動する項目は、いまの動作モードのタブを優先）
            if (_fieldTabs.TryGetValue(f, out var tabs))
            {
                var prefer = rbModeMirror.IsChecked == true ? 2 : 1;
                SelectTab(tabs.Contains(prefer) ? prefer : tabs[0]);
            }
            foreach (var c in list) c.BringIntoView();
            switched = true;
        }
    }

    /// <summary>保存済み（中継中は動作中）の設定にセキュリティを下げる項目があれば、中継画面に常に警告を出す。</summary>
    private void UpdateSecBanner()
    {
        var w = (_engine != null ? _running ?? _set : _set).SecurityWarnings();
        tbSecWarn.Text = w.Count == 0 ? "" : Loc.Get("gui.sec.banner") + "\n" + string.Join("\n", w.Select(k => "・" + Loc.Get(k)));
        UpdatePending();
    }

    /// <summary>最大視聴者数は、中継中でも入力を確定した時点（Enter・欄を離れる）で反映する。</summary>
    private void ApplyMaxOnCommit(TextBox box)
    {
        void Apply()
        {
            if (_engine == null || !int.TryParse(box.Text.Trim(), out var n) || n < 1 || n > 1000) return;
            _engine.SetMaxViewers(n);
            if (_running != null) _running.MaxViewers = n;
            UpdatePending();
        }
        box.LostKeyboardFocus += (_, _) => Apply();
        box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Apply(); };
    }

    /// <summary>中継中に、動作中の設定と画面の内容が違う間は、「中継を開始し直すまで反映されない」ことをプロファイル帯の下に表示する。</summary>
    private void UpdatePending()
    {
        if (tbPending == null) return;
        var pending = false;
        if (_engine != null && _running != null && !_loading)
        {
            var screen = ReadUi(out _);
            screen.Note = _running.Note;   // 備考は［反映］で送るので、「開始し直すまで反映されない」には数えない
            pending = screen.ProfileJson() != _running.ProfileJson();
        }
        UpdateNoteButton();
        tbPending.Text = pending ? Loc.Get("gui.pending") : "";
        tbPending.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- 操作 ----------

    /// <summary>セキュリティが下がる設定が、保存済みの内容より増える場合は必ず確認する。続けてよければ true。</summary>
    private bool ConfirmWeaker(AppSettings next, string textKey)
    {
        var before = _set.SecurityWarnings();
        var added = next.SecurityWarnings().Where(w => !before.Contains(w)).ToList();
        if (added.Count == 0) return true;
        var text = Loc.Get(textKey, string.Join("\n", added.Select(w => "・" + Loc.Get(w))));
        if (!ConfirmDialog.Ask(this, text, Loc.Get("gui.sec.title"), true)) return false;
        foreach (var w in added) AppLog.Warn(Loc.Get("gui.sec.log", Loc.Get(w)));
        return true;
    }

    /// <summary>画面の内容を、現在のプロファイル（と config.json）へ保存する。保存できたら true。</summary>
    private bool SaveSettings()
    {
        ClearMarks();
        var ns = ReadUi(out var issue);
        issue ??= ns.Check();
        if (issue != null) { ShowIssue(issue); return false; }

        if (!ConfirmWeaker(ns, "gui.sec.confirm"))
        {
            SetMsg(Loc.Get("gui.set.cancelled"), Msg.Warn);
            return false;
        }

        try { ns.Save(App.ConfigPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetMsg(Loc.Get("gui.set.notsaved", ex.Message), Msg.Err);
            return false;
        }
        var langChanged = Loc.Resolve(ns.Language) != Loc.Language;
        if (ns.Theme != _set.Theme) AppTheme.Apply(ns.Theme);
        _set = ns;
        _curProfile = ns.CurrentProfile;
        tbProfileName.Text = _curProfile;
        LoadUi(ns);
        UpdateSecBanner();
        UpdateSourceCard();
        AppLog.Folder = ns.LogToFile ? Path.Combine(AppContext.BaseDirectory, "logs") : null;
        AppLog.Info(Loc.Get("gui.set.saved.log"));
        var msg = Loc.Get("gui.set.saved", DateTime.Now.ToString("HH:mm:ss"));
        if (langChanged) msg += "\n" + Loc.Get("gui.set.restart");
        SetMsg(msg, Msg.Ok);
        return true;
    }

    /// <summary>ViewerPageフォルダを用意し（無ければ viewer.html / viewer.css を作成。既存は上書きしない）、そのフォルダを開く。</summary>
    private void OnTemplate(object sender, RoutedEventArgs e)
    {
        var dir = ViewerTemplate.Folder;
        var made = new List<string>();
        try
        {
            Directory.CreateDirectory(dir);
            var html = Path.Combine(dir, "viewer.html");
            var css = Path.Combine(dir, "viewer.css");
            if (!File.Exists(html)) { File.WriteAllText(html, ViewerTemplate.ReadEmbedded(), new UTF8Encoding(false)); made.Add("viewer.html"); }
            if (!File.Exists(css)) { File.WriteAllText(css, ViewerTemplate.CssSample, new UTF8Encoding(false)); made.Add("viewer.css"); }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            SetMsg(Loc.Get("gui.set.notsaved", ex.Message), Msg.Err);
            return;
        }
        var text = Loc.Get("gui.set.template.opened", dir);
        if (made.Count > 0) text = Loc.Get("gui.set.template.done", string.Join(", ", made)) + "\n" + text;
        SetMsg(text, Msg.Ok);
    }
}
