using System.Windows;
using System.Windows.Media;

namespace GodseonVoice.Controls;

/// <summary>
/// 24 세그먼트 레벨 미터. 높이 12 · 간격 2.
/// 색 구간은 목업 segColors 와 동일: 0~15 ok · 16~20 warn · 21~23 error.
/// 현재 레벨 미만 세그먼트는 divider 색.
/// 값 갱신은 오디오 스레드가 계산한 결과를 33~50ms 주기로 넣어 주면 된다(애니메이션 없음).
/// </summary>
public class LevelMeter : FrameworkElement
{
    public const int SegmentCount = 24;
    private const double Gap = 2;

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OkBrushProperty = DependencyProperty.Register(
        nameof(OkBrush), typeof(Brush), typeof(LevelMeter),
        new FrameworkPropertyMetadata(Brushes.Green, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WarnBrushProperty = DependencyProperty.Register(
        nameof(WarnBrush), typeof(Brush), typeof(LevelMeter),
        new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ErrorBrushProperty = DependencyProperty.Register(
        nameof(ErrorBrush), typeof(Brush), typeof(LevelMeter),
        new FrameworkPropertyMetadata(Brushes.IndianRed, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EmptyBrushProperty = DependencyProperty.Register(
        nameof(EmptyBrush), typeof(Brush), typeof(LevelMeter),
        new FrameworkPropertyMetadata(Brushes.Gainsboro, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0~100.</summary>
    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public Brush OkBrush { get => (Brush)GetValue(OkBrushProperty); set => SetValue(OkBrushProperty, value); }
    public Brush WarnBrush { get => (Brush)GetValue(WarnBrushProperty); set => SetValue(WarnBrushProperty, value); }
    public Brush ErrorBrush { get => (Brush)GetValue(ErrorBrushProperty); set => SetValue(ErrorBrushProperty, value); }
    public Brush EmptyBrush { get => (Brush)GetValue(EmptyBrushProperty); set => SetValue(EmptyBrushProperty, value); }

    public LevelMeter() => Height = 12;

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var segW = (w - Gap * (SegmentCount - 1)) / SegmentCount;
        if (segW <= 0) return;

        var level = Math.Clamp(Level, 0, 100);
        var radius = 1.0;

        for (var i = 0; i < SegmentCount; i++)
        {
            var lit = (double)i / SegmentCount * 100 < level;
            var brush = lit ? ColorFor(i) : EmptyBrush;
            var x = i * (segW + Gap);
            dc.DrawRoundedRectangle(brush, null, new Rect(x, 0, segW, h), radius, radius);
        }
    }

    private Brush ColorFor(int index) => index switch
    {
        <= 15 => OkBrush,
        <= 20 => WarnBrush,
        _ => ErrorBrush,
    };
}
