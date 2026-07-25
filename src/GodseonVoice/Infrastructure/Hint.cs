using System.Windows;

namespace GodseonVoice.Infrastructure;

/// <summary>TextBox 에 placeholder 문구를 달기 위한 첨부 속성 (WPF 기본 제공이 없다).</summary>
public static class Hint
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Hint), new PropertyMetadata(string.Empty));

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);
    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);
}
