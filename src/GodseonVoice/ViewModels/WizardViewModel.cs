using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GodseonVoice.Models;
using GodseonVoice.Services;
using NAudio.CoreAudioApi;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

/// <summary>마법사 안내 문구 한 줄(번호 + 본문).</summary>
public sealed record WizardStepLine(string Number, string Text);

public sealed class WizardMicViewModel(AudioDeviceInfo device, string hint, Action<WizardMicViewModel> onSelected)
    : ObservableObject
{
    private bool _isSelected;

    public AudioDeviceInfo Device { get; } = device;
    public string Label => Device.Name;
    public string Hint { get; } = hint;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetProperty(ref _isSelected, value)) return;
            if (value) onSelected(this);
        }
    }

    public void SetSelectedSilently(bool value)
    {
        // SetProperty 는 [CallerMemberName] 으로 속성명을 추론하므로 헬퍼에서는 반드시 이름을 넘겨야 한다.
        if (!SetProperty(ref _isSelected, value, nameof(IsSelected))) return;
    }
}

/// <summary>첫 실행 설정 마법사(5단계 모달).</summary>
public sealed class WizardViewModel : ObservableObject
{
    private static readonly string[] Titles =
    [
        Loc.T("Str.Wizard.Title0"),
        Loc.T("Str.Wizard.Title1"),
        Loc.T("Str.Wizard.Title2"),
        Loc.T("Str.Wizard.Title3"),
        Loc.T("Str.Wizard.Title4"),
    ];

    private static readonly string[] Subtitles =
    [
        Loc.T("Str.Wizard.Sub0"),
        Loc.T("Str.Wizard.Sub1"),
        Loc.T("Str.Wizard.Sub2"),
        Loc.T("Str.Wizard.Sub3"),
        Loc.T("Str.Wizard.Sub4"),
    ];

    private readonly AudioDeviceService _devices;
    private readonly VbCableService _vbCable;
    private readonly RoutingViewModel _routing;
    private readonly AppSettings _settings;
    private readonly Action _persist;
    private readonly Action _engineConfigChanged;
    private readonly Action _systemIntegrationChanged;

    private bool _isOpen;
    private int _step;
    private bool _cableFound;
    private bool _installing;
    private string _installMessage = string.Empty;
    private bool _rebootRequired;

    public WizardViewModel(
        AudioDeviceService devices,
        VbCableService vbCable,
        RoutingViewModel routing,
        MonitorViewModel monitor,
        PresetsViewModel presets,
        AppSettings settings,
        Action persist,
        Action engineConfigChanged,
        Action systemIntegrationChanged)
    {
        _devices = devices;
        _vbCable = vbCable;
        _routing = routing;
        Monitor = monitor;
        Presets = presets;
        _settings = settings;
        _persist = persist;
        _engineConfigChanged = engineConfigChanged;
        _systemIntegrationChanged = systemIntegrationChanged;

        Mics = [];
        Progress = [false, false, false, false, false];

        SkipCommand = new RelayCommand(Close);
        BackCommand = new RelayCommand(() => Step = Math.Max(0, Step - 1), () => Step > 0);
        NextCommand = new RelayCommand(Next);
        RecheckCommand = new AsyncRelayCommand(RecheckAsync, () => !_installing);
        OpenDownloadPageCommand = new RelayCommand(OpenDownloadPage);
        RestartNowCommand = new RelayCommand(() => _vbCable.ScheduleRestart());
    }

    public MonitorViewModel Monitor { get; }
    public PresetsViewModel Presets { get; }

    public ObservableCollection<WizardMicViewModel> Mics { get; }
    public ObservableCollection<bool> Progress { get; }

    /// <summary>3단계에서 쓰는 앱 소스 목록(라우팅과 같은 객체를 공유한다).</summary>
    public ObservableCollection<SourceItemViewModel> AppSources => _routing.Sources;

    public RelayCommand SkipCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand NextCommand { get; }
    public AsyncRelayCommand RecheckCommand { get; }
    public RelayCommand OpenDownloadPageCommand { get; }
    public RelayCommand RestartNowCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    public int Step
    {
        get => _step;
        private set
        {
            if (!SetProperty(ref _step, value)) return;
            OnPropertyChanged(nameof(StepText));
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(Subtitle));
            OnPropertyChanged(nameof(IsStep0));
            OnPropertyChanged(nameof(IsStep1));
            OnPropertyChanged(nameof(IsStep2));
            OnPropertyChanged(nameof(IsStep3));
            OnPropertyChanged(nameof(IsStep4));
            OnPropertyChanged(nameof(NextLabel));
            OnPropertyChanged(nameof(NextGlyph));
            OnPropertyChanged(nameof(CanGoBack));
            BackCommand.NotifyCanExecuteChanged();
            UpdateProgress();
        }
    }

    public string StepText => Loc.T("Str.Wizard.StepText", Step + 1);

    /// <summary>헤더의 「첫 실행 설정 · n / 5 단계」 한 줄.</summary>
    public string HeaderText => Loc.T("Str.Wizard.Header", StepText);
    public string Title => Titles[Step];
    public string Subtitle => Subtitles[Step];

    public bool IsStep0 => Step == 0;
    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool IsStep4 => Step == 4;

    public bool CanGoBack => Step > 0;
    public string NextLabel => Loc.T(Step == 4 ? "Str.Wizard.Finish" : "Str.Common.Next");
    public string NextGlyph => Step == 4 ? "check" : "arrow_forward";

    // ── 1단계: VB-Cable ─────────────────────────────────────────────────

    public bool CableFound
    {
        get => _cableFound;
        private set
        {
            if (!SetProperty(ref _cableFound, value)) return;
            OnPropertyChanged(nameof(CableGlyph));
            OnPropertyChanged(nameof(CableTitle));
            OnPropertyChanged(nameof(CableHint));
            OnPropertyChanged(nameof(ShowInstallButton));
        }
    }

    public string CableGlyph => _cableFound ? "check_circle" : "error";

    public string CableTitle => _cableFound
        ? Loc.T("Str.Wizard.CableFound")
        : Loc.T("Str.Wizard.CableMissing");

    public string CableHint
    {
        get
        {
            if (!string.IsNullOrEmpty(_installMessage)) return _installMessage;
            return _cableFound
                ? Loc.T("Str.Wizard.CableFoundHint")
                : Loc.T("Str.Wizard.CableMissingHint");
        }
    }

    public bool ShowInstallButton => !_cableFound;
    public bool RebootRequired
    {
        get => _rebootRequired;
        private set => SetProperty(ref _rebootRequired, value);
    }

    public IReadOnlyList<WizardStepLine> IntroSteps { get; } =
    [
        new("1", Loc.T("Str.Wizard.Intro1")),
        new("2", Loc.T("Str.Wizard.Intro2")),
        new("3", Loc.T("Str.Wizard.Intro3")),
    ];

    public IReadOnlyList<WizardStepLine> GuideSteps { get; } =
    [
        new("1", Loc.T("Str.Wizard.Guide1")),
        new("2", Loc.T("Str.Wizard.Guide2")),
        new("3", Loc.T("Str.Wizard.Guide3")),
    ];

    // ── 5단계: 실행 옵션 ────────────────────────────────────────────────

    public bool AutoStart
    {
        get => _settings.AutoStart;
        set
        {
            if (_settings.AutoStart == value) return;
            _settings.AutoStart = value;
            OnPropertyChanged();
            _systemIntegrationChanged();
        }
    }

    public bool StartMinimized
    {
        get => _settings.StartMinimized;
        set
        {
            if (_settings.StartMinimized == value) return;
            _settings.StartMinimized = value;
            OnPropertyChanged();
            _systemIntegrationChanged();
        }
    }

    public void Open()
    {
        Step = 0;
        UpdateProgress();
        _installMessage = string.Empty;
        RefreshMics();
        CableFound = _vbCable.IsInstalled;
        RebootRequired = false;
        IsOpen = true;
    }

    public void Close()
    {
        IsOpen = false;
        _settings.WizardCompleted = true;
        _persist();
    }

    private void Next()
    {
        if (Step == 4)
        {
            Close();
            return;
        }
        Step++;
        if (Step == 2) _routing.Refresh();
    }

    /// <summary>
    /// 사용자가 직접 설치한 뒤 「다시 검사」를 눌렀을 때. 장치 재검색까지 한 번 시도한다.
    /// </summary>
    private async Task RecheckAsync()
    {
        _installing = true;
        RecheckCommand.NotifyCanExecuteChanged();

        try
        {
            _installMessage = Loc.T("Str.VbCable.CheckingDevice");
            OnPropertyChanged(nameof(CableHint));

            var status = await _vbCable.RecheckAsync();
            CableFound = status == VbCableStatus.Installed;
            RebootRequired = !CableFound;
            _installMessage = CableFound ? string.Empty : Loc.T("Str.VbCable.StillNotFound");
            OnPropertyChanged(nameof(CableHint));

            if (CableFound)
            {
                _routing.Refresh();
                Monitor.RefreshDevices();
                _engineConfigChanged();
            }
        }
        finally
        {
            _installing = false;
            RecheckCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>공식 다운로드 페이지를 브라우저로 연다. 앱은 VB-Cable 을 함께 배포하지 않는다.</summary>
    private void OpenDownloadPage()
    {
        VbCableService.OpenDownloadPage();
        _installMessage = Loc.T("Str.VbCable.AfterDownloadHint");
        OnPropertyChanged(nameof(CableHint));
    }

    private void RefreshMics()
    {
        Mics.Clear();
        var devices = _devices.GetDevices(DataFlow.Capture)
            .Where(d => !d.Name.Contains(AudioDeviceService.CableCaptureName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var selectedId = _settings.Session.MicDeviceId;
        for (var i = 0; i < devices.Count; i++)
        {
            var hint = Loc.T(i == 0 ? "Str.Wizard.MicHintFirst" : "Str.Wizard.MicHintOther");
            var vm = new WizardMicViewModel(devices[i], hint, OnMicSelected);
            Mics.Add(vm);
        }

        var match = Mics.FirstOrDefault(m => m.Device.Id == selectedId) ?? Mics.FirstOrDefault();
        match?.SetSelectedSilently(true);
    }

    private void OnMicSelected(WizardMicViewModel mic)
    {
        foreach (var m in Mics) m.SetSelectedSilently(m == mic);
        _routing.SelectedMicDevice = _routing.MicDevices.FirstOrDefault(d => d.Id == mic.Device.Id);
    }

    private void UpdateProgress()
    {
        for (var i = 0; i < Progress.Count; i++) Progress[i] = i <= Step;
    }
}
