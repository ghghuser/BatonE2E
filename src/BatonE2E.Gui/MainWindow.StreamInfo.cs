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
    private readonly Dictionary<string, CheckBox> _onPage = new();

    // ---------- 「ステータス」タブの枠 ----------

    private void BuildInfoCard()
    {
        // 右端の列は、視聴ページに載せるかのスイッチ（ビットレートは視聴ページに出さないので付けない）
        gInfo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new TextBlock { Text = Loc.Get("gui.info.onpage"), FontSize = 11, Margin = new Thickness(8, 0, 0, 2), HorizontalAlignment = HorizontalAlignment.Center };
        head.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Grid.SetColumn(head, 3);
        gInfo.Children.Add(head);

        var rows = new (string Label, string? Item)[]
        {
            ("gui.lbl.progname", "name"), ("gui.lbl.dj", "dj"), ("gui.lbl.genre", "genre"),
            ("gui.lbl.progdesc", "desc"), ("gui.lbl.progurl", "url"), ("gui.lbl.bitrate", null),
        };
        _vInfo = rows.Select(r =>
        {
            var row = gInfo.RowDefinitions.Count;
            var box = AddRow(gInfo, r.Label);
            if (r.Item != null) AddPageSwitch(row, r.Item);
            return box;
        }).ToArray();

        var noteRow = gInfo.RowDefinitions.Count;
        _vNote = AddRow(gInfo, "gui.lbl.note");
        _vNote.IsReadOnly = false;
        _vNote.MaxLength = StreamInfo.MaxNote;
        _vNote.ToolTip = Loc.Get("gui.tip.note");
        _vNote.TextChanged += (_, _) => UpdateDirty();
        _vNote.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) ApplyNote(); };
        // 備考の行は、コピーの代わりに［反映］を置く
        gInfo.Children.Remove(gInfo.Children.OfType<Button>().Last());
        _btnNote = new Button { Content = Loc.Get("gui.btn.apply"), Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(10, 2, 10, 2) };
        _btnNote.Click += (_, _) => ApplyNote();
        Grid.SetRow(_btnNote, noteRow);
        Grid.SetColumn(_btnNote, 2);
        gInfo.Children.Add(_btnNote);
        AddPageSwitch(noteRow, "note");
    }

    private void AddPageSwitch(int row, string item)
    {
        var c = new CheckBox
        {
            IsChecked = true, Margin = new Thickness(8, 0, 0, 0), ToolTip = Loc.Get("gui.tip.onpage"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        c.Checked += (_, _) => OnPageChanged();
        c.Unchecked += (_, _) => OnPageChanged();
        Grid.SetRow(c, row);
        Grid.SetColumn(c, 3);
        gInfo.Children.Add(c);
        _onPage[item] = c;
    }

    private string HiddenFromUi() =>
        string.Join(",", StreamInfo.PageItems.Where(i => _onPage.TryGetValue(i, out var c) && c.IsChecked != true));

    private void LoadInfoCard(AppSettings s)
    {
        _vNote.Text = s.Note;
        var hidden = s.HiddenInfo.Split(',');
        foreach (var (item, c) in _onPage) c.IsChecked = !hidden.Contains(item);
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
            var lbl = new TextBlock { Text = Loc.Get(keys[n]), FontSize = 11, TextAlignment = TextAlignment.Center };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            AddInfoCell(lbl, row, col, true);
            _mainInfo[n] = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Background = Brushes.Transparent };
            WithCopyMenu(_mainInfo[n]);
            AddInfoCell(_mainInfo[n], row, col + 1, col == 0);
        }
        // 備考は、書いてあるときだけ下に1行足す（横いっぱい）
        gMainInfo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var noteLabel = new TextBlock { Text = Loc.Get("gui.lbl.note"), FontSize = 11, TextAlignment = TextAlignment.Center };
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
