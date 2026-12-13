using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatonE2E.Core;
using BatonE2E.Core.Config;
using BatonE2E.Core.Engine;

namespace BatonE2E.Gui;

/// <summary>配信情報: 「ステータス」タブの枠（備考と、視聴ページに載せる項目の選択）と、メイン画面の表。</summary>
public partial class MainWindow
{
    private TextBlock[] _mainInfo = Array.Empty<TextBlock>();
    private TextBlock _mainNote = null!;
    private Border[] _mainNoteCells = Array.Empty<Border>();
    private TextBox _vNote = null!;
    private Button _btnNote = null!;
    private string[] _hiddenInfo = Array.Empty<string>();   // 視聴ページに載せない項目
    private UIElement[] _relayOnly = Array.Empty<UIElement>();   // 鏡では隠す行

    // ---------- 「ステータス」タブ（視聴用公開情報）の備考と表示設定 ----------

    /// <summary>視聴用公開情報の枠の下に、「配信情報の表示設定」（小窓）と「備考」を置く。鏡では使わない。</summary>
    private void BuildInfoCard()
    {
        var settingsRow = gView.RowDefinitions.Count;
        gView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var lbl = new TextBlock
        {
            Text = Loc.Get("gui.lbl.infoshow"), Margin = new Thickness(0, 2, 12, 2), TextAlignment = TextAlignment.Right,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Grid.SetRow(lbl, settingsRow);
        var open = new Button { Content = Loc.Get("gui.btn.open"), Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = Loc.Get("gui.tip.onpage") };
        open.Click += (_, _) => OpenInfoShowDialog();
        Grid.SetRow(open, settingsRow);
        Grid.SetColumn(open, 1);
        gView.Children.Add(lbl);
        gView.Children.Add(open);

        var noteRow = gView.RowDefinitions.Count;
        _vNote = AddRow(gView, "gui.lbl.note");
        _vNote.IsReadOnly = false;
        _vNote.MaxLength = StreamInfo.MaxNote;
        _vNote.ToolTip = Loc.Get("gui.tip.note");
        _vNote.TextChanged += (_, _) => UpdateDirty();
        _vNote.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) ApplyNote(); };
        // 備考の行は、コピーの代わりに［反映］を置く
        gView.Children.Remove(gView.Children.OfType<Button>().Last());
        _btnNote = new Button { Content = Loc.Get("gui.btn.apply"), Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(10, 2, 10, 2) };
        _btnNote.Click += (_, _) => ApplyNote();
        Grid.SetRow(_btnNote, noteRow);
        Grid.SetColumn(_btnNote, 2);
        gView.Children.Add(_btnNote);
        _relayOnly = new UIElement[] { lbl, open }.Concat(gView.Children.Cast<UIElement>().Where(c => Grid.GetRow(c) == noteRow)).ToArray();
    }

    /// <summary>どの項目を視聴ページに載せるかを、スイッチで選ぶ小窓。変えたらすぐ反映する。</summary>
    private void OpenInfoShowDialog()
    {
        var win = new Window
        {
            Title = Loc.Get("gui.lbl.infoshow"), SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (Brush)FindResource("PanelBrush"),
            FontFamily = (FontFamily)FindResource("UiFont"), FontSize = 13,
        };
        var root = new StackPanel { Margin = new Thickness(24, 16, 24, 16) };
        var rowsBox = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        rowsBox.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowsBox.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.Children.Add(rowsBox);
        var items = new (string Item, string Label)[]
        {
            ("name", "gui.lbl.progname"), ("dj", "gui.lbl.dj"), ("genre", "gui.lbl.genre"),
            ("desc", "gui.lbl.progdesc"), ("url", "gui.lbl.progurl"), ("note", "gui.lbl.note"),
        };
        // 項目名を左、スイッチを右に並べる。［決定］を押すまで反映しない
        var boxes = new Dictionary<string, CheckBox>();
        foreach (var (item, label) in items)
        {
            var r = rowsBox.RowDefinitions.Count;
            rowsBox.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var c = new CheckBox { IsChecked = !_hiddenInfo.Contains(item), VerticalAlignment = VerticalAlignment.Center };
            c.Margin = new Thickness(0, 3, 0, 3);
            // 項目名を左、スイッチはそのすぐ右（半角1文字分あける）。全体は窓の中央
            var name = new TextBlock { Text = Loc.Get(label), Margin = new Thickness(0, 3, 21, 3), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(name, r);
            Grid.SetRow(c, r);
            Grid.SetColumn(c, 1);
            rowsBox.Children.Add(name);
            rowsBox.Children.Add(c);
            boxes[item] = c;
        }
        var ok = new Button { Content = Loc.Get("gui.dlg.ok"), MinWidth = 84, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = Loc.Get("gui.dlg.cancel"), MinWidth = 84, IsCancel = true };
        ok.Click += (_, _) =>
        {
            var hidden = items.Where(i => boxes[i.Item].IsChecked != true).Select(i => i.Item);
            _hiddenInfo = StreamInfo.NormalizeHidden(string.Join(",", hidden)).Split(',', StringSplitOptions.RemoveEmptyEntries);
            OnPageChanged();
            win.Close();
        };
        cancel.Click += (_, _) => win.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        win.Content = root;
        win.SourceInitialized += (_, _) => AppTheme.SetTitleBar(win);
        win.ShowDialog();
    }

    private string HiddenFromUi() => string.Join(",", _hiddenInfo);

    private void LoadInfoCard(AppSettings s)
    {
        _vNote.Text = s.Note;
        _hiddenInfo = s.HiddenInfo.Split(',', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>スイッチは中継中でもすぐに反映する。</summary>
    private void OnPageChanged()
    {
        if (_loading) return;
        if (_engine != null && _running != null)
        {
            _running.HiddenInfo = HiddenFromUi();
            _engine.SetPageInfo(_running.Note, _running.HiddenInfo);
        }
        UpdateDirty();
    }

    private void ApplyNote()
    {
        if (_engine == null || _running == null) return;
        _running.Note = StreamInfo.Clean(_vNote.Text, StreamInfo.MaxNote);
        _engine.SetPageInfo(_running.Note, _running.HiddenInfo);
        UpdatePending();
    }

    /// <summary>［反映］は、中継中で、まだ送っていない内容があるときだけ押せる。</summary>
    private void UpdateNoteButton() =>
        _btnNote.IsEnabled = _engine != null && _running != null && StreamInfo.Clean(_vNote.Text, StreamInfo.MaxNote) != _running.Note;

    // ---------- メイン画面の表 ----------

    /// <summary>並びは「ステータス」タブの配信情報と同じ（番組名・DJ名・ジャンル・番組説明・関連URL・ビットレート）。</summary>
    private void BuildMainInfo()
    {
        var keys = new[] { "gui.lbl.progname", "gui.lbl.dj", "gui.lbl.genre", "gui.lbl.progdesc", "gui.lbl.progurl", "gui.lbl.bitrate" };
        _mainInfo = new TextBlock[keys.Length];
        for (var n = 0; n < keys.Length; n++)
        {
            var row = n / 2;
            var col = n % 2 * 2;
            if (col == 0) gMainInfo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = new TextBlock { Text = Loc.Get(keys[n]), FontSize = 11, TextAlignment = TextAlignment.Left };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            AddInfoCell(lbl, row, col, true);
            _mainInfo[n] = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Background = Brushes.Transparent };
            WithCopyMenu(_mainInfo[n]);
            AddInfoCell(_mainInfo[n], row, col + 1, col == 0);
        }
        // 備考は、書いてあるときだけ下に1行足す（横いっぱい）
        gMainInfo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var noteLabel = new TextBlock { Text = Loc.Get("gui.lbl.note"), FontSize = 11, TextAlignment = TextAlignment.Left };
        noteLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _mainNote = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Background = Brushes.Transparent };
        WithCopyMenu(_mainNote);
        _mainNoteCells = new[] { AddInfoCell(noteLabel, 3, 0, true), AddInfoCell(_mainNote, 3, 1, false) };
        Grid.SetColumnSpan(_mainNoteCells[1], 3);
        foreach (var c in _mainNoteCells) c.BorderThickness = new Thickness(0, 1, c.BorderThickness.Right, 0);
    }

    /// <summary>右クリックで、その欄の内容をコピーできる。</summary>
    private void WithCopyMenu(TextBlock t)
    {
        var item = new MenuItem { Header = Loc.Get("gui.info.copy") };
        item.Click += (_, _) => { if (t.Text.Length > 0 && t.Text != "—") CopyText(t.Text); };
        t.ContextMenu = new ContextMenu { Items = { item } };
    }

    /// <summary>右と下に罫線を引いた升目に入れる（表の外周は外側の枠が受け持つ）。</summary>
    private Border AddInfoCell(TextBlock text, int row, int col, bool rightLine)
    {
        var lastRow = row >= 2;
        var cell = new Border { Padding = new Thickness(8, 2, 8, 2), BorderThickness = new Thickness(0, 0, rightLine ? 1 : 0, lastRow ? 0 : 1), Child = text };
        cell.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Grid.SetRow(cell, row);
        Grid.SetColumn(cell, col);
        gMainInfo.Children.Add(cell);
        return cell;
    }

    /// <summary>何も届いていないとき（停止中・鏡・配信待ち）は表ごと隠す。</summary>
    private void ShowMainInfo(string[] values, string note)
    {
        for (var n = 0; n < values.Length; n++)
        {
            var text = values[n].Length > 0 ? values[n] : "—";
            if (_mainInfo[n].Text == text) continue;
            _mainInfo[n].Text = text;
            _mainInfo[n].ToolTip = values[n].Length > 0 ? values[n] : null;
        }
        if (_mainNote.Text != note) { _mainNote.Text = note; _mainNote.ToolTip = note.Length > 0 ? note : null; }
        foreach (var c in _mainNoteCells) c.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        bdMainInfo.Visibility = note.Length > 0 || values.Any(v => v.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
    }
}
