using System.Windows;
using System.Windows.Controls;
using GodseonVoice.Infrastructure;

namespace GodseonVoice.Controls;

/// <summary>
/// Material Symbols Outlined 글리프 하나를 그리는 TextBlock.
/// 사용: &lt;c:Icon Glyph="mic" FontSize="22" Foreground="{DynamicResource MdAccentBrush}" /&gt;
/// 기본 스타일(폰트·정렬)은 Themes/Shared.xaml 의 암시적 스타일에 있다.
/// </summary>
public class Icon : TextBlock
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(Icon),
        new PropertyMetadata(null, OnGlyphChanged));

    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    private static void OnGlyphChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((Icon)d).Text = MaterialSymbols.Glyph(e.NewValue as string);
}
