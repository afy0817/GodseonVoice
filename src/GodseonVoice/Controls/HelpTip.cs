using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace GodseonVoice.Controls;

/// <summary>물음표를 눌렀을 때 도움말 다이얼로그에 넘길 내용.</summary>
/// <param name="Title">항목 이름(카드 제목 또는 파라미터 라벨).</param>
/// <param name="Description">한 줄 요약 — effect-params.json / tooltips.json 에서 온다.</param>
/// <param name="Range">"범위 50 ms ~ 800 ms" 같은 보조 줄. 카드에는 없다.</param>
/// <param name="Key">상세 문구를 찾을 키. <c>card.echo</c> / <c>param.delay</c> / <c>toggle.formantKeep</c>.</param>
public sealed record HelpRequest(string Title, string Description, string Range, string Key);

/// <summary>
/// 물음표 아이콘(Material Symbols `help` — 원 안의 물음표). 누르면 상세 도움말 다이얼로그가 열린다.
///
/// 처음에는 hover 툴팁이었지만 마우스가 스쳐도 안 뜨거나 금방 사라져서 클릭식 풍선으로 바꿨고,
/// 지금은 기본 설명 + 「이 값을 바꾸면」 + 「이럴 때 씁니다」 + 팁까지 담기 위해 다이얼로그로 열린다.
/// 열기 요청은 <see cref="HelpRequested"/> 로 올라가고 MainViewModel 이 다이얼로그를 띄운다.
/// </summary>
public class HelpTip : Control
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(HelpTip), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(HelpTip), new PropertyMetadata(string.Empty));

    /// <summary>"범위 50 ms ~ 800 ms" 같은 보조 줄. 비어 있으면 숨는다.</summary>
    public static readonly DependencyProperty RangeProperty = DependencyProperty.Register(
        nameof(Range), typeof(string), typeof(HelpTip), new PropertyMetadata(string.Empty));

    /// <summary>상세 문구를 찾을 키. 비면 기본 설명만 보여 준다.</summary>
    public static readonly DependencyProperty HelpKeyProperty = DependencyProperty.Register(
        nameof(HelpKey), typeof(string), typeof(HelpTip), new PropertyMetadata(string.Empty));

    static HelpTip()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(HelpTip),
            new FrameworkPropertyMetadata(typeof(HelpTip)));
    }

    /// <summary>물음표를 눌렀다. 구독자는 MainViewModel 하나뿐이다.</summary>
    public static event EventHandler<HelpRequest>? HelpRequested;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Range
    {
        get => (string)GetValue(RangeProperty);
        set => SetValue(RangeProperty, value);
    }

    public string HelpKey
    {
        get => (string)GetValue(HelpKeyProperty);
        set => SetValue(HelpKeyProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (GetTemplateChild("PART_Button") is not ButtonBase button) return;
        button.Click -= OnClick;
        button.Click += OnClick;
    }

    private void OnClick(object sender, RoutedEventArgs e)
        => HelpRequested?.Invoke(this, new HelpRequest(Title ?? string.Empty, Text ?? string.Empty,
                                                      Range ?? string.Empty, HelpKey ?? string.Empty));
}
