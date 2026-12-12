using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatonE2E.Core;
using BatonE2E.Core.Config;
using BatonE2E.Core.Engine;
using BatonE2E.Core.Logging;
using Microsoft.Win32;

namespace BatonE2E.Gui;

/// <summary>視聴者が接続したときの通知音（wav/mp3/wma。WPF標準のMediaPlayerで再生）。</summary>
public partial class MainWindow
{
    private JoinNotifier? _joinNotifier;
    private MediaPlayer? _player;
    private string? _soundWarnedFor;

    /// <summary>別スレッドから呼ばれるため、画面スレッドへ渡してから判定・再生する。</summary>
    private void OnViewerJoined(string remote, int viewers)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_joinNotifier == null) return;
            // 音がオフでも判定は行う（「最初の一人」が過ぎたことを覚えるため）
            var notify = _joinNotifier.ShouldNotify(remote, DateTime.Now, viewers, _set.NotifyMode);
            var path = _set.NotifySound;
            if (notify && _set.NotifySoundEnabled && path.Length > 0) PlaySound(path);
        });
    }

    private void OnSourceChanged(bool connected)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var path = connected ? _set.SourceOnSound : _set.SourceOffSound;
            var on = connected ? _set.SourceOnSoundEnabled : _set.SourceOffSoundEnabled;
            if (_engine != null && on && path.Length > 0) PlaySound(path);
        });
    }

    /// <summary>送信元の接続音・切断音の欄（ファイル名＋参照＋試聴）。</summary>
    private TextBox SoundRow(string labelKey, string field, out CheckBox enable)
    {
        var box = Txt(220);
        var sw = Check("");
        sw.Margin = new Thickness(0, 0, 8, 0);
        sw.ToolTip = Loc.Get("gui.tip.sounduse");
        enable = sw;
        var browse = new Button { Content = Loc.Get("gui.sound.browse"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        browse.Click += (_, _) => OnBrowseSound(box);
        var test = new Button { Content = Loc.Get("gui.sound.test"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        test.Click += (_, _) => OnTestSound(box, field);
        sw.Checked += (_, _) => { box.IsEnabled = browse.IsEnabled = test.IsEnabled = true; };
        sw.Unchecked += (_, _) => { box.IsEnabled = browse.IsEnabled = test.IsEnabled = false; };
        Row(labelKey, HPanel(sw, box, browse, test), "gui.tip.srcsound", field);
        return box;
    }

    /// <summary>ステータス画面の🔔／🔕。詳細設定の「視聴者が接続したら音で知らせる」と同じものを切り替える。</summary>
    private void UpdateBell()
    {
        if (btnBell == null || chkSoundOn == null) return;
        var on = chkSoundOn.IsChecked == true;
        btnBell.Content = on ? "🔔" : "🔕";
        var tip = Loc.Get(on ? "gui.bell.on" : "gui.bell.off");
        if (on && tbSound.Text.Trim().Length == 0) tip += "\n" + Loc.Get("gui.bell.nofile");
        btnBell.ToolTip = tip;
    }

    private static string FullSoundPath(string path) => Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);

    private void PlaySound(string path)
    {
        var full = FullSoundPath(path);
        if (!File.Exists(full))
        {
            if (_soundWarnedFor != full) AppLog.Warn(Loc.Get("log.sound.missing", full));
            _soundWarnedFor = full;
            return;
        }
        _soundWarnedFor = null;
        try
        {
            if (_player == null)
            {
                _player = new MediaPlayer();
                _player.MediaFailed += (_, a) => AppLog.Warn(Loc.Get("log.sound.fail", a.ErrorException?.Message ?? "?"));
            }
            _player.Stop();
            _player.Open(new Uri(full));
            _player.Play();
        }
        catch (Exception ex) when (ex is InvalidOperationException or UriFormatException or NotSupportedException)
        {
            AppLog.Warn(Loc.Get("log.sound.fail", ex.Message));
        }
    }

    private void OnBrowseSound(TextBox box)
    {
        var dlg = new OpenFileDialog { Filter = Loc.Get("gui.sound.filter"), CheckFileExists = true };
        var samples = Path.Combine(AppContext.BaseDirectory, "sounds");
        if (box.Text.Trim().Length == 0 && Directory.Exists(samples)) dlg.InitialDirectory = samples;
        if (dlg.ShowDialog(this) == true) box.Text = dlg.FileName;
    }

    private void OnTestSound(TextBox box, string field)
    {
        ClearMarks();
        var path = box.Text.Trim();
        string? err = null;
        if (path.Length == 0) err = Loc.Get("gui.sound.err.empty");
        else if (!AppSettings.SoundExtensions.Contains(Path.GetExtension(path).ToLowerInvariant())) err = Loc.Get("gui.err.soundext");
        else if (!File.Exists(FullSoundPath(path))) err = Loc.Get("gui.sound.err.missing", FullSoundPath(path));
        if (err != null)
        {
            SetMsg(err, Msg.Err);
            if (_fields.TryGetValue(field, out var arr)) foreach (var c in arr) c.BorderBrush = _errBrush;
            return;
        }
        SetMsg("", Msg.Muted);
        PlaySound(path);
    }
}
