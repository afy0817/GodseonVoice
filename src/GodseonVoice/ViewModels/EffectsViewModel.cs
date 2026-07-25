using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GodseonVoice.Models;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

/// <summary>믹서 2차 탭 하나(노래방 / 보이스 체인저 / 다이나믹스 · 톤).</summary>
public sealed class CardGroupViewModel(CardGroup group, Action<CardGroupViewModel> onSelected) : ObservableObject
{
    private bool _isSelected;

    public string Title { get; } = group.Title;
    public string Icon { get; } = group.Icon;
    public string[] CardIds { get; } = group.CardIds;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetProperty(ref _isSelected, value)) return;
            if (value) onSelected(this);
        }
    }

    public void SetSelectedSilently(bool value) => SetProperty(ref _isSelected, value, nameof(IsSelected));
}

/// <summary>
/// 이펙트 카드 9개와 현재 이펙트 상태(= 프리셋 내용)를 들고 있다.
/// 값이 바뀌면 <see cref="Changed"/> 로 알리고, 상위(MainViewModel)가 dirty 표시와 엔진 반영을 맡는다.
/// </summary>
public sealed class EffectsViewModel : ObservableObject
{
    private bool _showAdvanced = true;

    /// <summary>오디오 라우팅에서 체크한 소스 목록. 카드마다 이 목록으로 「적용 대상」을 만든다.</summary>
    private IReadOnlyList<(string Key, string DisplayName, bool IsMic)> _sources = [];

    public EffectsViewModel(EffectState state)
    {
        State = state.Clone();

        AllCards = new ObservableCollection<EffectCardViewModel>(
            EffectSpec.Instance.Cards.Select(c => new EffectCardViewModel(c, this)));

        Groups = new ObservableCollection<CardGroupViewModel>(
            EffectSpec.Groups.Select(g => new CardGroupViewModel(g, SelectGroup)));

        VisibleCards = [];

        foreach (var card in AllCards) card.LoadFrom(State);
        Groups[0].SetSelectedSilently(true);
        ActiveGroup = Groups[0];
        RefreshVisibleCards();
        ApplyAdvancedVisibility();
    }

    /// <summary>파라미터·토글·칩이 바뀔 때마다 발생한다.</summary>
    public event EventHandler? Changed;

    public EffectState State { get; private set; }

    public ObservableCollection<EffectCardViewModel> AllCards { get; }
    public ObservableCollection<EffectCardViewModel> VisibleCards { get; }
    public ObservableCollection<CardGroupViewModel> Groups { get; }

    public CardGroupViewModel ActiveGroup { get; private set; }

    public bool ShowAdvanced
    {
        get => _showAdvanced;
        set
        {
            if (!SetProperty(ref _showAdvanced, value)) return;
            ApplyAdvancedVisibility();
        }
    }

    public void SelectGroup(CardGroupViewModel group)
    {
        foreach (var g in Groups) g.SetSelectedSilently(g == group);
        ActiveGroup = group;
        OnPropertyChanged(nameof(ActiveGroup));
        RefreshVisibleCards();
    }

    private void RefreshVisibleCards()
    {
        VisibleCards.Clear();
        foreach (var id in ActiveGroup.CardIds)
        {
            var card = AllCards.FirstOrDefault(c => c.Id == id);
            if (card is not null) VisibleCards.Add(card);
        }
    }

    private void ApplyAdvancedVisibility()
    {
        foreach (var card in AllCards) card.ApplyAdvancedVisibility(_showAdvanced);
    }

    /// <summary>프리셋을 불러올 때 전체 상태를 교체한다.</summary>
    public void LoadState(EffectState state)
    {
        State = state.Clone();
        foreach (var card in AllCards) card.LoadFrom(State);
        ApplyAdvancedVisibility();
        RebuildTargets();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 오디오 라우팅에서 체크한 소스 목록을 갱신한다. 카드의 「적용 대상」 체크박스가 이 목록을 따른다.
    /// </summary>
    public void SetAvailableSources(IReadOnlyList<(string Key, string DisplayName, bool IsMic)> sources)
    {
        _sources = sources;
        RebuildTargets();
    }

    private void RebuildTargets()
    {
        foreach (var card in AllCards) card.RebuildTargets(_sources, State);
    }

    public EffectState Snapshot() => State.Clone();

    // ── 카드에서 올라오는 변경 알림 ─────────────────────────────────────

    internal void OnParamChanged(EffectCardViewModel card, ParamViewModel param, double value)
    {
        State.Params[param.Id] = value;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void OnCardToggled(EffectCardViewModel card, bool enabled)
    {
        State.Enabled[card.Id] = enabled;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void OnToggleChanged(string id, bool value)
    {
        State.Enabled[id] = value;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void OnChipChanged(EffectCardViewModel card, string chip)
    {
        State.Chips[card.Id] = chip;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>파라미터를 직접 만졌는지(= 빠른 프리셋에서 벗어났는지) 기록한다.</summary>
    internal void OnCustomChipChanged(EffectCardViewModel card, bool custom)
    {
        if (State.IsCustomChip(card.Id) == custom) return;
        State.CustomChips[card.Id] = custom;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>에코 카드의 간단/상세 모드 전환.</summary>
    internal void OnEchoModeChanged(bool simple)
    {
        State.EchoSimpleMode = simple;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>간단 모드의 에코 양(0~100%).</summary>
    internal void OnEchoAmountChanged(double amount)
    {
        State.EchoAmount = amount;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>카드의 「적용 대상」 체크박스 하나가 바뀌었다.</summary>
    internal void OnTargetChanged(EffectCardViewModel card, string sourceKey, bool on)
    {
        State.SetTarget(card.Id, sourceKey, on);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void OnAutotuneKeyChanged(string key)
    {
        State.AutotuneKey = key;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void OnAutotuneScaleChanged(string scale)
    {
        State.AutotuneScale = scale;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
