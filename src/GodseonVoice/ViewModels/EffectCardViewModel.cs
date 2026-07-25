using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GodseonVoice.Models;

namespace GodseonVoice.ViewModels;

/// <summary>
/// 이펙트 카드의 「적용 대상」 체크박스 한 줄. 오디오 라우팅에서 체크한 소스마다 하나씩 생긴다.
/// </summary>
public sealed class EffectTargetViewModel : ObservableObject
{
    private readonly Action<EffectTargetViewModel, bool> _onChanged;
    private bool _isChecked;

    public EffectTargetViewModel(string key, string displayName, bool isMic, bool isChecked,
                                 Action<EffectTargetViewModel, bool> onChanged)
    {
        Key = key;
        DisplayName = displayName;
        IsMic = isMic;
        _isChecked = isChecked;
        _onChanged = onChanged;
    }

    public string Key { get; }
    public string DisplayName { get; }
    public bool IsMic { get; }
    public string Glyph => IsMic ? "mic" : "public";

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (!SetProperty(ref _isChecked, value)) return;
            _onChanged(this, value);
        }
    }
}

/// <summary>
/// 이펙트 카드 하나. 헤더(아이콘·제목·부제·스위치) + (오토튠만) 드롭다운 2개 +
/// 파라미터 슬라이더 + (오토튠만) 체크박스 + 빠른 프리셋 + 적용 대상으로 구성된다.
/// </summary>
public sealed class EffectCardViewModel : ObservableObject
{
    /// <summary>빠른 프리셋 그룹의 첫 항목. 파라미터를 직접 만지면 자동으로 여기로 옮겨진다.</summary>
    public static string CustomChipLabel => Infrastructure.Loc.T("Str.Mixer.CustomPreset");

    private readonly EffectsViewModel _owner;
    private bool _isEnabled;
    private bool _subToggle;
    private string _selectedKey = "C";
    private string _selectedScale = "Major";
    private bool _suppress;
    private bool _applyingChip;
    private bool _isSimpleMode = true;
    private bool _targetsExpanded;
    private double _simpleAmount = 45;
    private string _selectedChip = CustomChipLabel;

    public EffectCardViewModel(CardDef def, EffectsViewModel owner)
    {
        Def = def;
        _owner = owner;

        Params = new ObservableCollection<ParamViewModel>(
            def.Params.Select(p => new ParamViewModel(p, p.Default, OnParamChanged)));

        ChipOptions = new ObservableCollection<string>();
        if (def.Chips is { Count: > 0 })
        {
            ChipOptions.Add(CustomChipLabel);
            foreach (var label in def.Chips) ChipOptions.Add(label);
            _selectedChip = ChipOptions.Count > 1 ? ChipOptions[1] : CustomChipLabel;
        }

        Targets = [];
        ToggleTargetsCommand = new RelayCommand(() => TargetsExpanded = !TargetsExpanded);
    }

    public CardDef Def { get; }

    public string Id => Def.Id;
    public string Icon => Def.Icon;

    // 제목·부제·설명은 effect-params.json 이 원본이고, 번역 파일에 키가 있으면 그쪽이 이긴다.
    public string Title => Infrastructure.Loc.Or("Str.Card." + Def.Id + ".title", Def.Title);
    public string Tag => Infrastructure.Loc.Or("Str.Card." + Def.Id + ".tag", Def.Tag);

    public string Description => Infrastructure.Loc.Or(
        "Str.Card." + Def.Id + ".desc",
        EffectSpec.Instance.Tooltip(Def.Id) is { Length: > 0 } t ? t : Def.Description);

    /// <summary>도움말 다이얼로그가 상세 문구를 찾을 키.</summary>
    public string HelpKey => "card." + Def.Id;

    /// <summary>서브 토글(Formant 보존)의 도움말 키.</summary>
    public string SubToggleHelpKey => Def.SubToggle is null ? string.Empty : "toggle." + Def.SubToggle.Id;

    public string SubToggleDescription => Def.SubToggle is null
        ? string.Empty
        : Infrastructure.Loc.Or("Str.Toggle." + Def.SubToggle.Id + ".desc",
                                Infrastructure.Loc.T("Str.Help.toggle." + Def.SubToggle.Id + ".effect"));

    public ObservableCollection<ParamViewModel> Params { get; }

    /// <summary>빠른 프리셋 목록. 첫 항목은 항상 「사용자 설정」이다.</summary>
    public ObservableCollection<string> ChipOptions { get; }

    /// <summary>현재 선택된 빠른 프리셋. 파라미터를 직접 만지면 「사용자 설정」으로 옮겨진다.</summary>
    public string SelectedChip
    {
        get => _selectedChip;
        set
        {
            if (value is null || !SetProperty(ref _selectedChip, value)) return;
            if (!_suppress) ApplyChip(value);
        }
    }

    public bool HasChips => ChipOptions.Count > 0;
    public bool HasSelects => Def.Selects is { Count: > 0 };

    // ── 적용 대상 ────────────────────────────────────────────────────────

    /// <summary>오디오 라우팅에서 체크한 소스 목록. 여기서 켠 소스에만 이 이펙트가 걸린다.</summary>
    public ObservableCollection<EffectTargetViewModel> Targets { get; }

    public RelayCommand ToggleTargetsCommand { get; }

    /// <summary>리미터처럼 최종 믹스에만 걸리는 카드는 대상을 고를 수 없다.</summary>
    public bool IsMasterCard => EffectState.IsMasterCard(Id);

    public bool ShowTargets => !IsMasterCard;

    public bool TargetsExpanded
    {
        get => _targetsExpanded;
        set
        {
            if (!SetProperty(ref _targetsExpanded, value)) return;
            OnPropertyChanged(nameof(TargetsGlyph));
        }
    }

    public string TargetsGlyph => _targetsExpanded ? "expand_less" : "expand_more";

    /// <summary>접힌 상태에서 보여 주는 요약 — 「적용 대상 · 2개 소스」.</summary>
    public string TargetsSummary
        => Infrastructure.Loc.T("Str.Mixer.TargetsSummary", Targets.Count(t => t.IsChecked));

    /// <summary>라우팅에서 체크한 소스가 하나도 없을 때 목록 대신 보여 줄 안내.</summary>
    public bool HasNoTargets => Targets.Count == 0;

    /// <summary>라우팅 소스 목록이 바뀔 때 체크박스 줄을 다시 만든다.</summary>
    internal void RebuildTargets(IReadOnlyList<(string Key, string DisplayName, bool IsMic)> sources,
                                 EffectState state)
    {
        Targets.Clear();
        if (!IsMasterCard)
        {
            foreach (var (key, name, isMic) in sources)
                Targets.Add(new EffectTargetViewModel(
                    key, name, isMic, state.AppliesTo(Id, key), OnTargetChanged));
        }

        OnPropertyChanged(nameof(TargetsSummary));
        OnPropertyChanged(nameof(HasNoTargets));
    }

    private void OnTargetChanged(EffectTargetViewModel target, bool on)
    {
        _owner.OnTargetChanged(this, target.Key, on);
        OnPropertyChanged(nameof(TargetsSummary));
    }

    // ── 간단 / 상세 모드 (에코 · 리버브 전용) ──────────────────────────

    /// <summary>이 카드가 간단 모드를 지원하는지. 지금은 에코 · 리버브만 해당한다.</summary>
    public bool SupportsSimpleMode => Id == "echo";

    /// <summary>모드 라디오 그룹 이름(카드마다 달라야 한다).</summary>
    public string ModeGroupName => "mode_" + Id;

    public bool IsSimpleMode
    {
        get => _isSimpleMode;
        set
        {
            if (!SetProperty(ref _isSimpleMode, value)) return;
            OnPropertyChanged(nameof(IsAdvancedMode));
            OnPropertyChanged(nameof(ShowSimpleControls));
            OnPropertyChanged(nameof(ShowAdvancedParams));
            OnPropertyChanged(nameof(ShowChips));
            if (!_suppress) _owner.OnEchoModeChanged(value);
        }
    }

    public bool IsAdvancedMode
    {
        get => !_isSimpleMode;
        set { if (value) IsSimpleMode = false; }
    }

    /// <summary>간단 모드의 에코 양(0~100%).</summary>
    public double SimpleAmount
    {
        get => _simpleAmount;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 0, 100);
            if (!SetProperty(ref _simpleAmount, clamped)) return;
            OnPropertyChanged(nameof(SimpleAmountText));
            if (!_suppress) _owner.OnEchoAmountChanged(clamped);
        }
    }

    public string SimpleAmountText => Math.Round(_simpleAmount).ToString("0") + "%";

    public bool ShowSimpleControls => SupportsSimpleMode && _isSimpleMode;

    /// <summary>상세 파라미터 목록을 보일지. 간단 모드를 지원하지 않는 카드는 항상 보인다.</summary>
    public bool ShowAdvancedParams => !SupportsSimpleMode || !_isSimpleMode;

    public bool ShowChips => HasChips && ShowAdvancedParams;
    public bool HasSubToggle => Def.SubToggle is not null;
    public string SubToggleLabel => Def.SubToggle is null
        ? string.Empty
        : Infrastructure.Loc.Or("Str.Toggle." + Def.SubToggle.Id + ".label", Def.SubToggle.Label);

    public IReadOnlyList<string> KeyOptions => Def.Selects?.ElementAtOrDefault(0)?.Options ?? [];
    public IReadOnlyList<string> ScaleOptions => Def.Selects?.ElementAtOrDefault(1)?.Options ?? [];
    public string KeyLabel => Def.Selects?.ElementAtOrDefault(0)?.Label ?? string.Empty;
    public string ScaleLabel => Def.Selects?.ElementAtOrDefault(1)?.Label ?? string.Empty;

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (!SetProperty(ref _isEnabled, value)) return;
            OnPropertyChanged(nameof(ContentOpacity));
            if (!_suppress) _owner.OnCardToggled(this, value);
        }
    }

    public bool SubToggleValue
    {
        get => _subToggle;
        set
        {
            if (!SetProperty(ref _subToggle, value)) return;
            if (!_suppress && Def.SubToggle is not null) _owner.OnToggleChanged(Def.SubToggle.Id, value);
        }
    }

    public string SelectedKey
    {
        get => _selectedKey;
        set
        {
            if (!SetProperty(ref _selectedKey, value)) return;
            if (!_suppress) _owner.OnAutotuneKeyChanged(value);
        }
    }

    public string SelectedScale
    {
        get => _selectedScale;
        set
        {
            if (!SetProperty(ref _selectedScale, value)) return;
            if (!_suppress) _owner.OnAutotuneScaleChanged(value);
        }
    }

    /// <summary>카드가 Off 면 파라미터 영역을 0.38 로 흐리게 한다.</summary>
    public double ContentOpacity => _isEnabled ? 1.0 : 0.38;

    /// <summary>헤더 아이콘 색: 켜지면 accent, 꺼지면 outline.</summary>

    private void OnParamChanged(ParamViewModel param, double value)
    {
        _owner.OnParamChanged(this, param, value);

        // 칩 프리셋을 적용하는 중이 아니라면 사용자가 직접 만진 것 → 「사용자 설정」으로 옮긴다.
        if (!_applyingChip && HasChips) MarkCustom();

        // 성별 전환의 통합 슬라이더는 매크로 — 피치·포먼트를 함께 끌고 간다.
        if (Id != "gender" || param.Id != "gBlend") return;
        SetParamSilently("gPitch", ChipPresets.GenderPitchFor(value));
        SetParamSilently("gFormant", ChipPresets.GenderFormantFor(value));
        _owner.OnParamChanged(this, Params.First(p => p.Id == "gPitch"), Param("gPitch"));
        _owner.OnParamChanged(this, Params.First(p => p.Id == "gFormant"), Param("gFormant"));
    }

    private double Param(string id) => Params.First(p => p.Id == id).Value;

    private void SetParamSilently(string id, double value)
        => Params.FirstOrDefault(p => p.Id == id)?.SetSilently(value);

    /// <summary>빠른 프리셋을 골랐을 때 해당 파라미터 조합을 적용한다.</summary>
    private void ApplyChip(string label)
    {
        // 「사용자 설정」은 상태 표시용이라 값을 건드리지 않는다.
        if (label == CustomChipLabel)
        {
            _owner.OnCustomChipChanged(this, true);
            return;
        }

        _applyingChip = true;
        try
        {
            var values = ChipPresets.Values(Id, label, _owner.State);
            if (values is not null)
            {
                foreach (var (id, value) in values)
                {
                    var vm = Params.FirstOrDefault(p => p.Id == id);
                    if (vm is null) continue;
                    vm.SetSilently(value);
                    _owner.OnParamChanged(this, vm, vm.Value);
                }
            }
        }
        finally
        {
            _applyingChip = false;
        }

        _owner.OnChipChanged(this, label);
        _owner.OnCustomChipChanged(this, false);
    }

    private void MarkCustom()
    {
        _owner.OnCustomChipChanged(this, true);
        SetSelectedChipSilently(CustomChipLabel);
    }

    private void SetSelectedChipSilently(string? label)
    {
        _suppress = true;
        try { SelectedChip = label ?? CustomChipLabel; }
        finally { _suppress = false; }
    }

    /// <summary>프리셋 로드 등 외부에서 상태를 통째로 밀어 넣을 때 사용(콜백 억제).</summary>
    public void LoadFrom(EffectState state)
    {
        _suppress = true;
        try
        {
            IsEnabled = state.IsEnabled(Id);
            foreach (var p in Params) p.SetSilently(state.GetParam(p.Id));

            if (Def.SubToggle is not null) SubToggleValue = state.IsEnabled(Def.SubToggle.Id);
            if (HasSelects)
            {
                SelectedKey = state.AutotuneKey;
                SelectedScale = state.AutotuneScale;
            }

            if (HasChips)
                SelectedChip = state.IsCustomChip(Id) ? CustomChipLabel : state.Chip(Id) ?? CustomChipLabel;

            if (SupportsSimpleMode)
            {
                IsSimpleMode = state.EchoSimpleMode;
                SimpleAmount = state.EchoAmount;
            }
        }
        finally
        {
            _suppress = false;
        }
    }

    public void ApplyAdvancedVisibility(bool showAdvanced)
    {
        foreach (var p in Params) p.IsVisible = showAdvanced || !p.IsAdvanced;
    }
}
