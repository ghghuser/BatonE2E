using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatonE2E.Core;

namespace BatonE2E.Gui;

/// <summary>視聴ページの題名の色の選択（題名の入力欄の右の色の箱）。</summary>
public partial class MainWindow
{
    private string _titleColor = "";
    private Button btnTitleColor = null!, btnTitleColorReset = null!;
    private Border _titleSwatch = null!;

    private sealed class Owner(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private StackPanel BuildTitleColor()
    {
        _titleSwatch = new Border { Width = 28, Height = 14, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2) };
        _titleSwatch.SetResourceReference(Border.BorderBrushProperty, "MutedBrush");
        btnTitleColor = new Button { Content = _titleSwatch, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(6, 3, 6, 3), ToolTip = Loc.Get("gui.tip.titlecolor") };
        btnTitleColor.Click += (_, _) => PickTitleColor();
        btnTitleColorReset = new Button { Content = "×", Margin = new Thickness(2, 0, 0, 0), Padding = new Thickness(6, 0, 6, 0), ToolTip = Loc.Get("gui.tip.titlecolor.reset") };
        btnTitleColorReset.Click += (_, _) =>
        {
            ShowTitleColor("");
            UpdateDirty();
        };
        ShowTitleColor("");
        return HPanel(btnTitleColor, btnTitleColorReset);
    }

    private void PickTitleColor()
    {
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true };
        if (_titleColor.Length == 7) dlg.Color = System.Drawing.ColorTranslator.FromHtml(_titleColor);
        if (dlg.ShowDialog(new Owner(new System.Windows.Interop.WindowInteropHelper(this).Handle)) != System.Windows.Forms.DialogResult.OK) return;
        ShowTitleColor($"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}");
        UpdateDirty();
    }

    /// <summary>空は「ページの既定の色」。箱は空のまま、戻すボタンは隠す。</summary>
    private void ShowTitleColor(string color)
    {
        _titleColor = color;
        _titleSwatch.Background = color.Length == 7 ? (Brush)new BrushConverter().ConvertFromString(color)! : Brushes.Transparent;
        btnTitleColorReset.Visibility = color.Length == 7 ? Visibility.Visible : Visibility.Collapsed;
    }
}
