using System.Windows;
using System.Windows.Controls;
using BatonE2E.Core;

namespace BatonE2E.Gui;

/// <summary>メイン画面の配信情報の表（左右2組の「項目名・内容」を罫線で区切る）。</summary>
public partial class MainWindow
{
    private TextBlock[] _mainInfo = Array.Empty<TextBlock>();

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
            var lbl = new TextBlock { Text = Loc.Get(keys[n]), FontSize = 11, TextAlignment = TextAlignment.Right };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            AddInfoCell(lbl, row, col, true);
            _mainInfo[n] = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
            AddInfoCell(_mainInfo[n], row, col + 1, col == 0);
        }
    }

    /// <summary>右と下に罫線を引いた升目に入れる（表の外周は外側の枠が受け持つ）。</summary>
    private void AddInfoCell(TextBlock text, int row, int col, bool rightLine)
    {
        var lastRow = row == 2;
        var cell = new Border { Padding = new Thickness(8, 2, 8, 2), BorderThickness = new Thickness(0, 0, rightLine ? 1 : 0, lastRow ? 0 : 1), Child = text };
        cell.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Grid.SetRow(cell, row);
        Grid.SetColumn(cell, col);
        gMainInfo.Children.Add(cell);
    }

    /// <summary>何も届いていないとき（停止中・鏡・配信待ち）は表ごと隠す。</summary>
    private void ShowMainInfo(string[] values)
    {
        for (var n = 0; n < values.Length; n++)
        {
            var text = values[n].Length > 0 ? values[n] : "—";
            if (_mainInfo[n].Text == text) continue;
            _mainInfo[n].Text = text;
            _mainInfo[n].ToolTip = values[n].Length > 0 ? values[n] : null;
        }
        bdMainInfo.Visibility = values.Any(v => v.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
    }
}
