using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GodseonVoice.Models;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

public sealed class PresetItemViewModel(Preset preset) : ObservableObject
{
    private bool _isSelected;

    public Preset Model { get; } = preset;

    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Summary => Model.Summary;
    public string HotkeyDisplay => Model.HotkeyDisplay;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(HotkeyDisplay));
        OnPropertyChanged(nameof(Model));
    }
}

/// <summary>
/// 프리셋 팝업 — 즉시 저장 블록 + 목록 + 액션 3개 + 단축키 캡처.
/// 프리셋에는 이펙트 On/Off·파라미터·칩 선택만 담기고 장치·라우팅·모니터링은 제외된다.
/// </summary>
public sealed class PresetsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Func<EffectState> _captureState;
    private readonly Action<Preset> _applyPreset;
    private readonly Action _persist;
    private readonly Action _hotkeysChanged;
    private readonly DispatcherTimer _toastTimer;

    private bool _isOpen;
    private bool _isDirty;
    private string _newName = string.Empty;
    private string _toastMessage = string.Empty;
    private bool _isCapturingHotkey;
    private PresetItemViewModel? _selected;

    public PresetsViewModel(
        AppSettings settings,
        Func<EffectState> captureState,
        Action<Preset> applyPreset,
        Action persist,
        Action hotkeysChanged,
        Action requestLoadConfirm,
        Action requestDeleteConfirm)
    {
        _settings = settings;
        _captureState = captureState;
        _applyPreset = applyPreset;
        _persist = persist;
        _hotkeysChanged = hotkeysChanged;

        Items = new ObservableCollection<PresetItemViewModel>(
            settings.Presets.Select(p => new PresetItemViewModel(p)));

        _selected = Items.FirstOrDefault(i => i.Id == settings.SelectedPresetId) ?? Items.FirstOrDefault();
        if (_selected is not null) _selected.IsSelected = true;

        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
        CloseCommand = new RelayCommand(() => IsOpen = false);
        SelectCommand = new RelayCommand<PresetItemViewModel>(Select);
        SaveNewCommand = new RelayCommand(SaveNew);
        OverwriteCommand = new RelayCommand(Overwrite, () => Selected is not null);
        LoadCommand = new RelayCommand(requestLoadConfirm, () => Selected is not null);
        RenameCommand = new RelayCommand(BeginRename, () => Selected is not null);
        DeleteCommand = new RelayCommand(requestDeleteConfirm, () => Selected is not null);
        ToggleCaptureCommand = new RelayCommand(() => IsCapturingHotkey = !IsCapturingHotkey,
            () => Selected is not null);

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastMessage = string.Empty;
        };
    }

    public ObservableCollection<PresetItemViewModel> Items { get; }

    public RelayCommand ToggleCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand<PresetItemViewModel> SelectCommand { get; }
    public RelayCommand SaveNewCommand { get; }
    public RelayCommand OverwriteCommand { get; }
    public RelayCommand LoadCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand ToggleCaptureCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (!SetProperty(ref _isOpen, value)) return;
            OnPropertyChanged(nameof(ToggleGlyph));
            if (!value) IsCapturingHotkey = false;
        }
    }

    public string ToggleGlyph => _isOpen ? "expand_less" : "expand_more";

    public PresetItemViewModel? Selected
    {
        get => _selected;
        private set
        {
            if (!SetProperty(ref _selected, value)) return;
            NotifySelectionDependents();
        }
    }

    public string CurrentPresetName => Selected?.Name ?? Loc.T("Str.Preset.None");

    public string OverwriteLabel => Loc.T("Str.Preset.Overwrite", CurrentPresetName);

    public string PlaceholderName => Loc.T("Str.Preset.NewNamePlaceholder", Items.Count + 1);

    public string NewName
    {
        get => _newName;
        set => SetProperty(ref _newName, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (!SetProperty(ref _isDirty, value)) return;
            OnPropertyChanged(nameof(BadgeText));
            OnPropertyChanged(nameof(DirtyText));
        }
    }

    public string BadgeText => Loc.T(_isDirty ? "Str.Preset.BadgeDirty" : "Str.Preset.BadgeSaved");
    public string DirtyText => Loc.T(_isDirty ? "Str.Preset.DirtyYes" : "Str.Preset.DirtyNo");

    public string ToastMessage
    {
        get => _toastMessage;
        private set
        {
            if (!SetProperty(ref _toastMessage, value)) return;
            OnPropertyChanged(nameof(HasToast));
        }
    }

    public bool HasToast => !string.IsNullOrEmpty(_toastMessage);

    public bool IsCapturingHotkey
    {
        get => _isCapturingHotkey;
        set
        {
            if (!SetProperty(ref _isCapturingHotkey, value)) return;
            OnPropertyChanged(nameof(CaptureText));
        }
    }

    public string CaptureText => _isCapturingHotkey
        ? Loc.T("Str.Preset.PressKey")
        : Selected is null ? Loc.T("Str.Preset.SelectFirst")
            : Loc.T("Str.Preset.CaptureText", Selected.HotkeyDisplay, Selected.Name);

    public void Select(PresetItemViewModel? item)
    {
        if (item is null) return;
        foreach (var i in Items) i.IsSelected = i == item;
        Selected = item;
        _settings.SelectedPresetId = item.Id;
        IsCapturingHotkey = false;
        RecalculateDirty();
    }

    /// <summary>현재 이펙트 상태가 선택된 프리셋과 다른지 다시 계산한다.</summary>
    public void RecalculateDirty()
    {
        var current = _captureState();
        IsDirty = Selected is not null && !current.ValueEquals(Selected.Model.State);
    }

    private void SaveNew()
    {
        var name = string.IsNullOrWhiteSpace(NewName) ? PlaceholderName : NewName.Trim();
        var preset = new Preset
        {
            Name = name,
            Color = PresetColor.Accent,
            Hotkey = null,
            State = _captureState(),
        };

        _settings.Presets.Add(preset);
        var vm = new PresetItemViewModel(preset);
        Items.Add(vm);
        Select(vm);
        NewName = string.Empty;
        OnPropertyChanged(nameof(PlaceholderName));
        _persist();
        Toast(Loc.T("Str.Preset.ToastSaved", name));
    }

    private void Overwrite()
    {
        if (Selected is null) return;
        Selected.Model.State = _captureState();
        Selected.Refresh();
        RecalculateDirty();
        _persist();
        Toast(Loc.T("Str.Preset.ToastOverwritten", Selected.Name));
    }

    private void BeginRename()
    {
        if (Selected is null) return;
        NewName = Selected.Name;
        Toast(Loc.T("Str.Preset.ToastRenameHint"));
    }

    /// <summary>확인 다이얼로그에서 「불러오기」를 누르면 호출된다.</summary>
    public void ApplySelected()
    {
        if (Selected is null) return;
        _applyPreset(Selected.Model);
        RecalculateDirty();
        Toast(Loc.T("Str.Preset.ToastLoaded", Selected.Name));
    }

    /// <summary>「저장 후 불러오기」.</summary>
    public void SaveThenApply()
    {
        if (Selected is null) return;
        var name = Selected.Name;
        Selected.Model.State = _captureState();
        Selected.Refresh();
        _applyPreset(Selected.Model);
        RecalculateDirty();
        _persist();
        Toast(Loc.T("Str.Preset.ToastSavedThenLoaded", name));
    }

    /// <summary>확인 다이얼로그에서 「삭제」를 누르면 호출된다.</summary>
    public void DeleteSelected()
    {
        if (Selected is null) return;

        var name = Selected.Name;
        var index = Items.IndexOf(Selected);
        _settings.Presets.Remove(Selected.Model);
        Items.Remove(Selected);

        var next = Items.ElementAtOrDefault(Math.Min(index, Items.Count - 1));
        if (next is not null) Select(next);
        else
        {
            Selected = null;
            _settings.SelectedPresetId = null;
            NotifySelectionDependents();
        }

        OnPropertyChanged(nameof(PlaceholderName));
        _hotkeysChanged();
        _persist();
        Toast(Loc.T("Str.Preset.ToastDeleted", name));
    }

    /// <summary>단축키 캡처 필드에서 키 조합을 받았을 때.</summary>
    public void AssignHotkey(HotkeyGesture? gesture)
    {
        if (Selected is null) return;
        Selected.Model.Hotkey = gesture?.ToString();
        Selected.Refresh();
        IsCapturingHotkey = false;
        OnPropertyChanged(nameof(CaptureText));
        _hotkeysChanged();
        _persist();
        Toast(gesture is null
            ? Loc.T("Str.Preset.ToastHotkeyCleared", Selected.Name)
            : Loc.T("Str.Preset.ToastHotkeySet", Selected.Name, gesture));
    }

    /// <summary>전역 단축키로 프리셋을 순환 전환한다.</summary>
    public Preset? Cycle(int direction)
    {
        if (Items.Count == 0) return null;
        var index = Selected is null ? 0 : Items.IndexOf(Selected);
        index = (index + direction + Items.Count) % Items.Count;
        var target = Items[index];
        Select(target);
        _applyPreset(target.Model);
        RecalculateDirty();
        return target.Model;
    }

    public void ApplyPreset(Preset preset)
    {
        var item = Items.FirstOrDefault(i => i.Id == preset.Id);
        if (item is not null) Select(item);
        _applyPreset(preset);
        RecalculateDirty();
        Toast(Loc.T("Str.Preset.ToastLoaded", preset.Name));
    }

    /// <summary>Import 후처럼 목록을 통째로 다시 만들어야 할 때.</summary>
    public void ReloadFromSettings()
    {
        Items.Clear();
        foreach (var p in _settings.Presets) Items.Add(new PresetItemViewModel(p));

        var target = Items.FirstOrDefault(i => i.Id == _settings.SelectedPresetId) ?? Items.FirstOrDefault();
        if (target is not null) Select(target);
        else
        {
            Selected = null;
            NotifySelectionDependents();
        }
        OnPropertyChanged(nameof(PlaceholderName));
    }

    public void Toast(string message)
    {
        ToastMessage = message;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void NotifySelectionDependents()
    {
        OnPropertyChanged(nameof(CurrentPresetName));
        OnPropertyChanged(nameof(OverwriteLabel));
        OnPropertyChanged(nameof(CaptureText));
        OverwriteCommand.NotifyCanExecuteChanged();
        LoadCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        ToggleCaptureCommand.NotifyCanExecuteChanged();
    }
}
