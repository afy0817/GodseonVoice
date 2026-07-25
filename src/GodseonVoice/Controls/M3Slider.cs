using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace GodseonVoice.Controls;

/// <summary>
/// M3 슬라이더. 트랙 4px + 4×20 세로 pill 핸들.
/// - 트랙 아무 곳을 눌러도 그 위치로 점프하고 그대로 드래그된다(pointer capture).
/// - <see cref="Step"/> 단위로 스냅한다.
/// - <see cref="Bipolar"/> 면 0 지점을 기준으로 양방향으로 채워진다.
/// 채움/핸들 위치는 읽기 전용 DP 로 계산해 두고 템플릿이 그대로 바인딩한다.
/// </summary>
public class M3Slider : Slider
{
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step), typeof(double), typeof(M3Slider),
        new PropertyMetadata(1.0, OnStepChanged));

    public static readonly DependencyProperty BipolarProperty = DependencyProperty.Register(
        nameof(Bipolar), typeof(bool), typeof(M3Slider),
        new PropertyMetadata(false, OnGeometryAffectingChanged));

    private static readonly DependencyPropertyKey FillOffsetKey = DependencyProperty.RegisterReadOnly(
        nameof(FillOffset), typeof(double), typeof(M3Slider), new PropertyMetadata(0.0));

    private static readonly DependencyPropertyKey FillWidthKey = DependencyProperty.RegisterReadOnly(
        nameof(FillWidth), typeof(double), typeof(M3Slider), new PropertyMetadata(0.0));

    private static readonly DependencyPropertyKey ThumbOffsetKey = DependencyProperty.RegisterReadOnly(
        nameof(ThumbOffset), typeof(double), typeof(M3Slider), new PropertyMetadata(0.0));

    public static readonly DependencyProperty FillOffsetProperty = FillOffsetKey.DependencyProperty;
    public static readonly DependencyProperty FillWidthProperty = FillWidthKey.DependencyProperty;
    public static readonly DependencyProperty ThumbOffsetProperty = ThumbOffsetKey.DependencyProperty;

    /// <summary>핸들 폭(4px). 위치 계산에 쓰는 상수.</summary>
    private const double ThumbWidth = 4;

    static M3Slider()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(M3Slider),
            new FrameworkPropertyMetadata(typeof(M3Slider)));
    }

    public M3Slider()
    {
        Focusable = true;
        IsMoveToPointEnabled = false; // 마우스 처리를 직접 한다
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public bool Bipolar
    {
        get => (bool)GetValue(BipolarProperty);
        set => SetValue(BipolarProperty, value);
    }

    public double FillOffset => (double)GetValue(FillOffsetProperty);
    public double FillWidth => (double)GetValue(FillWidthProperty);
    public double ThumbOffset => (double)GetValue(ThumbOffsetProperty);

    private static void OnStepChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var s = (M3Slider)d;
        var step = (double)e.NewValue;
        if (step > 0)
        {
            s.SmallChange = step;
            s.LargeChange = step * 10;
        }
        s.UpdateGeometry();
    }

    private static void OnGeometryAffectingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((M3Slider)d).UpdateGeometry();

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        UpdateGeometry();
    }

    protected override void OnMinimumChanged(double oldMinimum, double newMinimum)
    {
        base.OnMinimumChanged(oldMinimum, newMinimum);
        UpdateGeometry();
    }

    protected override void OnMaximumChanged(double oldMaximum, double newMaximum)
    {
        base.OnMaximumChanged(oldMaximum, newMaximum);
        UpdateGeometry();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        UpdateGeometry();
    }

    private void UpdateGeometry()
    {
        var w = ActualWidth;
        if (w <= 0 || Maximum <= Minimum)
        {
            SetValue(FillOffsetKey, 0.0);
            SetValue(FillWidthKey, 0.0);
            SetValue(ThumbOffsetKey, 0.0);
            return;
        }

        var t = (Value - Minimum) / (Maximum - Minimum);
        var zero = Bipolar ? (0 - Minimum) / (Maximum - Minimum) : 0;
        zero = Math.Clamp(zero, 0, 1);

        var x = Math.Clamp(t, 0, 1) * w;
        var z = zero * w;

        SetValue(FillOffsetKey, Math.Min(x, z));
        SetValue(FillWidthKey, Math.Abs(x - z));
        SetValue(ThumbOffsetKey, Math.Clamp(x - ThumbWidth / 2, 0, Math.Max(0, w - ThumbWidth)));
    }

    // ── 마우스: 트랙 클릭 점프 + 드래그 ─────────────────────────────────

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled) return;
        Focus();
        CaptureMouse();
        SetFromPoint(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
            SetFromPoint(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // 포커스가 있을 때만 휠로 값을 바꾼다. 그냥 위에 커서만 올라간 상태에서 받으면
        // 믹서를 스크롤하다 슬라이더를 지나칠 때 값이 몰래 바뀐다.
        // 포커스가 없으면 e.Handled 를 두지 않아 스크롤이 그대로 위로 전달된다.
        if (!IsEnabled || !IsKeyboardFocusWithin) return;
        var step = Step > 0 ? Step : 1;
        Value = Snap(Value + (e.Delta > 0 ? step : -step));
        e.Handled = true;
    }

    private void SetFromPoint(double x)
    {
        var w = ActualWidth;
        if (w <= 0) return;
        var t = Math.Clamp(x / w, 0, 1);
        Value = Snap(Minimum + t * (Maximum - Minimum));
    }

    private double Snap(double v)
    {
        var step = Step > 0 ? Step : 1;
        var snapped = Math.Round(v / step, MidpointRounding.AwayFromZero) * step;
        snapped = Math.Round(snapped, 4);
        return Math.Clamp(snapped, Minimum, Maximum);
    }
}
