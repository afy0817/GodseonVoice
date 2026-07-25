using System.Windows;
using System.Windows.Controls;

namespace GodseonVoice.Controls;

/// <summary>
/// CSS `columns: 330px; column-gap: 16px` 와 같은 메이슨리 배치.
/// 열 개수는 폭에 따라 자동으로 정하고, 각 카드는 그 시점에 가장 짧은 열에 넣는다
/// (→ 마지막 카드가 한 줄을 혼자 차지하지 않는다).
/// </summary>
public class MasonryPanel : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(
        nameof(MinColumnWidth), typeof(double), typeof(MasonryPanel),
        new FrameworkPropertyMetadata(330.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap), typeof(double), typeof(MasonryPanel),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinColumnWidth
    {
        get => (double)GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    private int ColumnCount(double available)
    {
        if (double.IsInfinity(available) || available <= 0) return 1;
        var n = (int)Math.Floor((available + Gap) / (MinColumnWidth + Gap));
        return Math.Max(1, n);
    }

    private double ColumnWidth(double available, int columns)
        => Math.Max(1, (available - Gap * (columns - 1)) / columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = ColumnCount(availableSize.Width);
        var colWidth = ColumnWidth(availableSize.Width, columns);
        var heights = new double[columns];

        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            child.Measure(new Size(colWidth, double.PositiveInfinity));
            var col = ShortestColumn(heights);
            heights[col] += child.DesiredSize.Height + Gap;
        }

        var height = heights.Length == 0 ? 0 : heights.Max();
        if (height > 0) height -= Gap; // 마지막 간격 제거
        var width = double.IsInfinity(availableSize.Width) ? colWidth * columns + Gap * (columns - 1) : availableSize.Width;
        return new Size(width, Math.Max(0, height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = ColumnCount(finalSize.Width);
        var colWidth = ColumnWidth(finalSize.Width, columns);
        var heights = new double[columns];

        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var col = ShortestColumn(heights);
            var x = col * (colWidth + Gap);
            var y = heights[col];
            child.Arrange(new Rect(x, y, colWidth, child.DesiredSize.Height));
            heights[col] += child.DesiredSize.Height + Gap;
        }

        return finalSize;
    }

    private static int ShortestColumn(double[] heights)
    {
        var best = 0;
        for (var i = 1; i < heights.Length; i++)
            if (heights[i] < heights[best] - 0.5) best = i;
        return best;
    }
}
