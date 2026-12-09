using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BatonE2E.Gui;

/// <summary>1行の文字。幅に収まらないときだけ、右から左へ繰り返し流す（末尾が左へ消えたら、先頭が右から出る）。</summary>
public sealed class Marquee : Canvas
{
    private const double PixelsPerSecond = 40;

    private readonly TextBlock _text = new();
    private readonly TranslateTransform _move = new();

    public Marquee()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;   // 文字の無い所でもツールチップを出す
        _text.RenderTransform = _move;
        _text.SetResourceReference(TextBlock.ForegroundProperty, "SongBrush");
        Children.Add(_text);
    }

    /// <summary>表示する文字。同じ文字を入れ直しても、流れは最初に戻らない。</summary>
    public string Text
    {
        get => _text.Text;
        set
        {
            if (_text.Text == value) return;
            _text.Text = value;
            InvalidateMeasure();
            Restart();
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        _text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new Size(0, _text.DesiredSize.Height);   // 幅は親の幅いっぱい（文字の長さで親を広げない）
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (sizeInfo.WidthChanged) Restart();
    }

    private void Restart()
    {
        _move.BeginAnimation(TranslateTransform.XProperty, null);
        _move.X = 0;
        _text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = ActualWidth;
        var length = _text.DesiredSize.Width;
        if (width <= 0 || length <= width) return;
        // 右端の外から左端の外までを繰り返す。開始時刻を前へずらして、最初は先頭が左端にある状態から始める
        _move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(width, -length, TimeSpan.FromSeconds((width + length) / PixelsPerSecond))
        {
            BeginTime = TimeSpan.FromSeconds(-width / PixelsPerSecond),
            RepeatBehavior = RepeatBehavior.Forever,
        });
    }
}
