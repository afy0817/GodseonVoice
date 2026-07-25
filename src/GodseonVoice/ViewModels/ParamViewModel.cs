using CommunityToolkit.Mvvm.ComponentModel;
using GodseonVoice.Models;

namespace GodseonVoice.ViewModels;

/// <summary>슬라이더 한 줄. 값 표기·범위·툴팁 문구는 모두 effect-params.json 정의에서 나온다.</summary>
public sealed class ParamViewModel : ObservableObject
{
    private readonly Action<ParamViewModel, double> _onValueChanged;
    private double _value;
    private bool _isVisible = true;
    private bool _suppress;

    public ParamViewModel(ParamDef def, double value, Action<ParamViewModel, double> onValueChanged)
    {
        Def = def;
        _value = value;
        _onValueChanged = onValueChanged;
    }

    public ParamDef Def { get; }

    public string Id => Def.Id;

    /// <summary>라벨은 effect-params.json 이 원본이고, 번역 파일에 키가 있으면 그쪽이 이긴다.</summary>
    public string Label => Infrastructure.Loc.Or("Str.Param." + Def.Id + ".label", Def.Label);

    public double Min => Def.Min;
    public double Max => Def.Max;
    public double Step => Def.Step;
    public bool Bipolar => Def.Bipolar;
    public bool IsAdvanced => Def.Advanced;

    public string Description => Infrastructure.Loc.Or(
        "Str.Param." + Def.Id + ".desc",
        EffectSpec.Instance.Tooltip(Def.Id) is { Length: > 0 } t ? t : Def.Description);

    public string RangeText => Infrastructure.Loc.T("Str.Common.Range", Def.RangeText);

    /// <summary>도움말 다이얼로그가 상세 문구를 찾을 키.</summary>
    public string HelpKey => "param." + Def.Id;

    public double Value
    {
        get => _value;
        set
        {
            var snapped = Def.Snap(value);
            if (Math.Abs(snapped - _value) < 1e-9) return;
            _value = snapped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ValueText));
            if (!_suppress) _onValueChanged(this, snapped);
        }
    }

    public string ValueText => Def.Format(_value);

    /// <summary>「고급 파라미터 표시」가 꺼지면 advanced 항목을 숨긴다(값은 유지).</summary>
    public bool IsVisible
    {
        get => _isVisible;
        set => SetProperty(ref _isVisible, value);
    }

    /// <summary>프리셋 로드·칩 적용처럼 콜백을 다시 타지 않아야 할 때 쓴다.</summary>
    public void SetSilently(double value)
    {
        _suppress = true;
        try { Value = value; }
        finally { _suppress = false; }
    }
}
