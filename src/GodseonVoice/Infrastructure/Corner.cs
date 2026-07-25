using System.Windows;

namespace GodseonVoice.Infrastructure;

/// <summary>
/// 컨트롤 템플릿 안의 Border 에 라운드 값을 전달하기 위한 상속형 첨부 속성.
/// 버튼마다 radius 가 달라(20 / 22 / 24 / 8 …) 템플릿을 재작성하지 않도록 쓴다.
/// </summary>
public static class Corner
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(CornerRadius), typeof(Corner),
        new FrameworkPropertyMetadata(new CornerRadius(20), FrameworkPropertyMetadataOptions.Inherits));

    public static void SetRadius(DependencyObject element, CornerRadius value)
        => element.SetValue(RadiusProperty, value);

    public static CornerRadius GetRadius(DependencyObject element)
        => (CornerRadius)element.GetValue(RadiusProperty);
}
