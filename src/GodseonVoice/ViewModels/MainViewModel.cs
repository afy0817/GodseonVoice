using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GodseonVoice.Controls;
using GodseonVoice.Models;
using GodseonVoice.Services;
using Microsoft.Win32;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

/// <summary>
/// 앱 셸의 루트 ViewModel. 서비스와 하위 ViewModel 을 모두 들고 있으면서
/// 「값이 바뀌면 설정에 저장하고 오디오 엔진에 반영한다」는 흐름을 한곳에서 관리한다.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly ThemeService _theme;
    private readonly AudioDeviceService _devices;
    private readonly AudioSessionService _sessions;
    private readonly AudioEngine _engine;
    private readonly VbCableService _vbCable;
    private readonly HotkeyService _hotkeys;
    private readonly ImportExportService _importExport;
    private readonly TrayService _tray;

    private readonly DispatcherTimer _meterTimer;
    private readonly DispatcherTimer _saveTimer;
    private readonly Process _process = Process.GetCurrentProcess();

    private TimeSpan _lastCpuTime;
    private DateTime _lastCpuSample = DateTime.UtcNow;
    private double _cpuPercent;

    private string _mainTab = "mixer";
    private bool _masterMute;
    private bool _effectsOn = true;
    private bool _dockOpen = true;
    private bool _exitDialogOpen;
    private bool _deleteDialogOpen;
    private bool _loadDialogOpen;
    private bool _importDialogOpen;
    private bool _helpDialogOpen;
    private bool _documentDialogOpen;
    private bool _dontAskAgain;
    private ExitMode _pendingExitMode;
    private ImportResult? _importResult;
    private AppSettings? _importBackup;
    private HotkeyRowViewModel? _capturingRow;

    public MainViewModel(
        AppSettings settings,
        ThemeService theme,
        AudioDeviceService devices,
        AudioSessionService sessions,
        AudioEngine engine,
        VbCableService vbCable,
        HotkeyService hotkeys,
        TrayService tray)
    {
        _settings = settings;
        _theme = theme;
        _devices = devices;
        _sessions = sessions;
        _engine = engine;
        _vbCable = vbCable;
        _hotkeys = hotkeys;
        _tray = tray;
        _importExport = new ImportExportService();

        _masterMute = settings.MasterMute;
        _effectsOn = settings.EffectsOn;
        _dockOpen = settings.DockOpen;
        _pendingExitMode = settings.ExitMode;

        Effects = new EffectsViewModel(settings.Current);
        Effects.ShowAdvanced = settings.ShowAdvanced;
        Effects.Changed += OnEffectsChanged;

        Routing = new RoutingViewModel(devices, sessions, settings, OnRuntimeValuesChanged);
        Routing.MicDeviceChanged += (_, _) => RestartEngine();

        // 이펙트 카드의 「적용 대상」 목록은 라우팅에서 체크한 소스를 그대로 따라간다.
        Routing.SourcesChanged += (_, _) => Effects.SetAvailableSources(Routing.CheckedSources());
        Effects.SetAvailableSources(Routing.CheckedSources());

        Monitor = new MonitorViewModel(devices, settings, OnRuntimeValuesChanged);
        Monitor.DeviceChanged += (_, _) => OnRuntimeValuesChanged();

        Presets = new PresetsViewModel(
            settings,
            () => Effects.Snapshot(),
            ApplyPreset,
            PersistSoon,
            RegisterHotkeys,
            () => LoadDialogOpen = true,
            () => DeleteDialogOpen = true);

        Settings = new SettingsPageViewModel(
            settings, theme, PersistSoon, RestartEngine, OnRuntimeValuesChanged,
            ApplySystemIntegration, RestartEngine,
            OpenWizard, () => OpenExitDialog(preview: true), OnHotkeyCaptureToggled,
            ExportSettings, ImportSettings, Presets.Toast, ShowDocument);

        Wizard = new WizardViewModel(devices, vbCable, Routing, Monitor, Presets, settings,
            PersistSoon, RestartEngine, ApplySystemIntegration);

        CycleThemeCommand = new RelayCommand(() =>
        {
            _theme.CycleMode();
            _settings.Theme = _theme.Mode;
            Settings.NotifyThemeChanged();
            OnPropertyChanged(nameof(ThemeGlyph));
            OnPropertyChanged(nameof(ThemeTooltip));
            PersistSoon();
        });
        OpenWizardCommand = new RelayCommand(OpenWizard);
        StatusActionCommand = new RelayCommand(OnStatusAction);
        RequestCloseCommand = new RelayCommand(() => OpenExitDialog(preview: false));
        ToggleDockCommand = new RelayCommand(() => DockOpen = !DockOpen);
        ToggleMuteCommand = new RelayCommand(() => MasterMute = !MasterMute);
        ToggleEffectsCommand = new RelayCommand(() => EffectsOn = !EffectsOn);

        CloseExitDialogCommand = new RelayCommand(() => ExitDialogOpen = false);
        ConfirmExitCommand = new RelayCommand(ConfirmExit);
        CloseDeleteDialogCommand = new RelayCommand(() => DeleteDialogOpen = false);
        ConfirmDeleteCommand = new RelayCommand(() =>
        {
            DeleteDialogOpen = false;
            Presets.DeleteSelected();
            SyncTrayPresets();
        });
        CloseLoadDialogCommand = new RelayCommand(() => LoadDialogOpen = false);
        ConfirmLoadCommand = new RelayCommand(() =>
        {
            LoadDialogOpen = false;
            Presets.ApplySelected();
        });
        SaveThenLoadCommand = new RelayCommand(() =>
        {
            LoadDialogOpen = false;
            Presets.SaveThenApply();
        });
        CloseImportDialogCommand = new RelayCommand(() => ImportDialogOpen = false);
        CloseHelpDialogCommand = new RelayCommand(() => HelpDialogOpen = false);
        CloseDocumentDialogCommand = new RelayCommand(() => DocumentDialogOpen = false);
        UndoImportCommand = new RelayCommand(UndoImport);

        // 두 팝업은 서로 배타적이다(하나 열면 다른 하나가 닫힌다).
        Routing.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Routing.IsOpen) && Routing.IsOpen) Presets.IsOpen = false;
        };
        Presets.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(Presets.IsOpen)) return;
            if (Presets.IsOpen) Routing.IsOpen = false;
        };

        HelpTip.HelpRequested += OnHelpRequested;
        _devices.DevicesChanged += OnDevicesChanged;
        _engine.StatusChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(NotifyStatus);

        _meterTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
        _meterTimer.Tick += OnMeterTick;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            Routing.SaveToSettings();
            _settings.Current = Effects.Snapshot();
            _settings.MasterMute = _masterMute;
            _settings.EffectsOn = _effectsOn;
            _settings.DockOpen = _dockOpen;
            _settings.ShowAdvanced = Effects.ShowAdvanced;
            App.Current.SaveSettings();
        };

        Presets.RecalculateDirty();
        UpdateSelectedPresetHint();
    }

    // ── 하위 ViewModel ──────────────────────────────────────────────────
    public EffectsViewModel Effects { get; }
    public RoutingViewModel Routing { get; }
    public MonitorViewModel Monitor { get; }
    public PresetsViewModel Presets { get; }
    public SettingsPageViewModel Settings { get; }
    public WizardViewModel Wizard { get; }

    // ── 커맨드 ──────────────────────────────────────────────────────────
    public RelayCommand CycleThemeCommand { get; }
    public RelayCommand OpenWizardCommand { get; }
    public RelayCommand StatusActionCommand { get; }
    public RelayCommand RequestCloseCommand { get; }
    public RelayCommand ToggleDockCommand { get; }
    public RelayCommand ToggleMuteCommand { get; }
    public RelayCommand ToggleEffectsCommand { get; }
    public RelayCommand CloseExitDialogCommand { get; }
    public RelayCommand ConfirmExitCommand { get; }
    public RelayCommand CloseDeleteDialogCommand { get; }
    public RelayCommand ConfirmDeleteCommand { get; }
    public RelayCommand CloseLoadDialogCommand { get; }
    public RelayCommand ConfirmLoadCommand { get; }
    public RelayCommand SaveThenLoadCommand { get; }
    public RelayCommand CloseImportDialogCommand { get; }
    public RelayCommand CloseHelpDialogCommand { get; }
    public RelayCommand CloseDocumentDialogCommand { get; }
    public RelayCommand UndoImportCommand { get; }

    public event EventHandler? MinimizeToTrayRequested;
    public event EventHandler? ExitRequested;

    // ── 셸 상태 ─────────────────────────────────────────────────────────

    public string MainTab
    {
        get => _mainTab;
        set
        {
            if (!SetProperty(ref _mainTab, value)) return;
            OnPropertyChanged(nameof(IsMixerTab));
            OnPropertyChanged(nameof(IsSettingsTab));
            OnPropertyChanged(nameof(DockVisible));
        }
    }

    /// <summary>1차 탭 라디오와 양방향으로 묶는다(마우스·키보드 모두 같은 경로를 타게).</summary>
    public bool IsMixerTab
    {
        get => _mainTab == "mixer";
        set { if (value) MainTab = "mixer"; }
    }

    public bool IsSettingsTab
    {
        get => _mainTab == "settings";
        set { if (value) MainTab = "settings"; }
    }

    public bool DockOpen
    {
        get => _dockOpen;
        set
        {
            if (!SetProperty(ref _dockOpen, value)) return;
            OnPropertyChanged(nameof(DockVisible));
            OnPropertyChanged(nameof(DockGlyph));
            _settings.DockOpen = value;
            PersistSoon();
        }
    }

    public bool DockVisible => IsMixerTab && _dockOpen;
    public string DockGlyph => _dockOpen ? "expand_more" : "expand_less";

    /// <summary>레벨 미터 표시(하단 도크 오른쪽 블록).</summary>
    public bool ShowMeters
    {
        get => _settings.ShowMeters;
        set
        {
            if (_settings.ShowMeters == value) return;
            _settings.ShowMeters = value;
            OnPropertyChanged();
            PersistSoon();
        }
    }

    /// <summary>고급 파라미터 표시. 끄면 advanced 항목이 카드에서 숨는다(값은 유지).</summary>
    public bool ShowAdvancedParams
    {
        get => Effects.ShowAdvanced;
        set
        {
            if (Effects.ShowAdvanced == value) return;
            Effects.ShowAdvanced = value;
            _settings.ShowAdvanced = value;
            OnPropertyChanged();
            PersistSoon();
        }
    }

    public bool MasterMute
    {
        get => _masterMute;
        set
        {
            if (!SetProperty(ref _masterMute, value)) return;
            OnPropertyChanged(nameof(MuteLabel));
            OnPropertyChanged(nameof(MuteGlyph));
            _settings.MasterMute = value;
            _tray.SetMuted(value);
            OnRuntimeValuesChanged();
        }
    }

    /// <summary>하단 바에 표시할 단축키. 미지정이면 빈 문자열이라 아예 숨는다.</summary>
    public string MuteHotkeyText => HotkeyLabel(HotkeyAction.Mute);

    public string EffectsHotkeyText => HotkeyLabel(HotkeyAction.EffectsToggle);

    private string HotkeyLabel(HotkeyAction action)
        => HotkeyGesture.TryParse(_settings.Hotkey(action), out var g) ? g!.ToString() : string.Empty;

    public string MuteLabel => Loc.T(_masterMute ? "Str.Shell.Muted" : "Str.Shell.MicActive");
    public string MuteGlyph => _masterMute ? "mic_off" : "mic";

    public bool EffectsOn
    {
        get => _effectsOn;
        set
        {
            if (!SetProperty(ref _effectsOn, value)) return;
            _settings.EffectsOn = value;
            _engine.UpdateEffects(Effects.State, value);
            OnPropertyChanged(nameof(CpuText));
            PersistSoon();
        }
    }

    public string ThemeGlyph => _theme.Mode switch
    {
        ThemeMode.Light => "light_mode",
        ThemeMode.Dark => "dark_mode",
        _ => "brightness_auto",
    };

    public string ThemeTooltip
    {
        get
        {
            var name = _theme.Mode switch
            {
                ThemeMode.Light => Loc.T("Str.Theme.Light"),
                ThemeMode.Dark => Loc.T("Str.Theme.Dark"),
                _ => Loc.T("Str.Theme.System"),
            };
            return Loc.T("Str.Shell.ThemeTooltip", name);
        }
    }

    // ── 출력 상태 배지 · 상태 칩 ────────────────────────────────────────

    public string StatusText => _engine.Status switch
    {
        AudioEngineStatus.Running => Loc.T("Str.Shell.SendingToCable"),
        AudioEngineStatus.NoOutputDevice => Loc.T("Str.Shell.CableNotFound"),
        AudioEngineStatus.Error => Loc.T("Str.Shell.EngineError"),
        _ => Loc.T("Str.Shell.Stopped"),
    };

    public bool StatusOk => _engine.Status == AudioEngineStatus.Running;

    /// <summary>
    /// 상태 칩의 툴팁. 정상이 아니면 「눌러서 무엇을 하면 되는지」까지 알려 준다
    /// — 「CABLE Input 미감지」만 봐서는 뭘 해야 할지 알 수 없다.
    /// </summary>
    public string StatusTooltip => StatusOk
        ? _engine.StatusMessage
        : _engine.StatusMessage + "\n\n" + Loc.T("Str.Shell.StatusActionHint");

    /// <summary>상태 칩을 눌렀을 때. VB-CABLE 이 없으면 설정 마법사 1단계로 데려간다.</summary>
    private void OnStatusAction()
    {
        if (StatusOk) return;
        OpenWizard();
    }

    public string CpuText => _cpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    public string OutputChipText => StatusOk ? Loc.T("Str.Shell.CableOutputName") : Loc.T("Str.Shell.NoOutput");

    public string FallbackNotice => _engine.UsingSystemLoopbackFallback
        ? Loc.T("Str.Shell.LoopbackFallback")
        : string.Empty;

    // ── 다이얼로그 ──────────────────────────────────────────────────────

    public bool ExitDialogOpen
    {
        get => _exitDialogOpen;
        private set => SetProperty(ref _exitDialogOpen, value);
    }

    public bool DeleteDialogOpen
    {
        get => _deleteDialogOpen;
        set
        {
            if (!SetProperty(ref _deleteDialogOpen, value)) return;
            if (value) ClosePopups();
        }
    }

    public bool LoadDialogOpen
    {
        get => _loadDialogOpen;
        set
        {
            if (!SetProperty(ref _loadDialogOpen, value)) return;
            OnPropertyChanged(nameof(LoadWarn));
            OnPropertyChanged(nameof(LoadConfirmLabel));
            if (value) ClosePopups();
        }
    }

    public bool ImportDialogOpen
    {
        get => _importDialogOpen;
        private set
        {
            if (!SetProperty(ref _importDialogOpen, value)) return;
            if (value) ClosePopups();
        }
    }

    /// <summary>물음표를 눌러 여는 상세 도움말.</summary>
    public HelpDialogViewModel Help { get; } = new();

    public bool HelpDialogOpen
    {
        get => _helpDialogOpen;
        private set
        {
            if (!SetProperty(ref _helpDialogOpen, value)) return;
            if (value) ClosePopups();
        }
    }

    private void OnHelpRequested(object? sender, HelpRequest request)
    {
        Help.Load(request);
        HelpDialogOpen = true;
    }

    /// <summary>라이선스 전문 · 서드파티 고지처럼 긴 문서를 앱 안에서 띄운다.</summary>
    public DocumentDialogViewModel Document { get; } = new();

    public bool DocumentDialogOpen
    {
        get => _documentDialogOpen;
        private set
        {
            if (!SetProperty(ref _documentDialogOpen, value)) return;
            if (value) ClosePopups();
        }
    }

    private void ShowDocument(string resourceName, string title)
    {
        // 서드파티 고지에는 라이선스 전문을 이어 붙인다 — 배포물이 실행 파일 하나뿐이라
        // 원문이 파일로 따라가지 않으므로 이 화면이 유일한 열람 경로다.
        if (resourceName.EndsWith("THIRD-PARTY-NOTICES.md", StringComparison.Ordinal))
            Document.LoadNotices(resourceName, title);
        else
            Document.Load(resourceName, title);

        DocumentDialogOpen = true;
    }

    /// <summary>모달이 열리면 라우팅·프리셋 팝업은 모두 닫는다(README §9).</summary>
    private void ClosePopups()
    {
        Routing.IsOpen = false;
        Presets.IsOpen = false;
    }

    public ExitMode PendingExitMode
    {
        get => _pendingExitMode;
        set
        {
            if (!SetProperty(ref _pendingExitMode, value)) return;
            OnPropertyChanged(nameof(ExitConfirmLabel));
            OnPropertyChanged(nameof(ExitConfirmIsDanger));
        }
    }

    public string ExitConfirmLabel => Loc.T(_pendingExitMode == ExitMode.Tray ? "Str.Settings.CloseToTray" : "Str.Dialog.ExitQuit");
    public bool ExitConfirmIsDanger => _pendingExitMode == ExitMode.Quit;

    public bool DontAskAgain
    {
        get => _dontAskAgain;
        set => SetProperty(ref _dontAskAgain, value);
    }

    public bool LoadWarn => Presets.IsDirty;
    public string LoadConfirmLabel => Loc.T(Presets.IsDirty ? "Str.Dialog.LoadDiscard" : "Str.Common.Load");

    public ImportResult? ImportResult
    {
        get => _importResult;
        private set
        {
            if (!SetProperty(ref _importResult, value)) return;
            OnPropertyChanged(nameof(ImportFileSizeText));
            OnPropertyChanged(nameof(ImportMetaText));
        }
    }

    public string ImportMetaText => _importResult is null
        ? string.Empty
        : Loc.T("Str.Dialog.ImportMeta", _importResult.SchemaVersion, ImportFileSizeText)
          + (_importResult.ExportedAt is { } d ? Loc.T("Str.Dialog.ImportExported", d.ToString("yyyy-MM-dd")) : string.Empty);

    public string ImportFileSizeText => _importResult is null
        ? string.Empty
        : (_importResult.FileSizeBytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";

    // ── 시작 · 종료 ─────────────────────────────────────────────────────

    public void Startup()
    {
        ApplySystemIntegration();
        RegisterHotkeys();
        SyncTrayPresets();
        _tray.SetMuted(_masterMute);
        _engine.UpdateEffects(Effects.State, _effectsOn);
        StartEngine();

        if (!_settings.WizardCompleted) OpenWizard();
    }

    /// <summary>
    /// 미터·CPU 갱신(초당 25회)을 켜고 끈다. 창이 트레이로 숨거나 최소화되면 보이지도 않는 값을
    /// 계속 계산할 이유가 없다 — 오디오 처리에는 영향이 없고 UI 갱신만 멈춘다.
    /// <see cref="Views.MainWindow"/> 가 표시 상태가 바뀔 때마다 부른다.
    /// </summary>
    public void SetMetersActive(bool active)
    {
        if (active == _meterTimer.IsEnabled) return;
        if (active) _meterTimer.Start();
        else _meterTimer.Stop();
    }

    public void Dispose()
    {
        _meterTimer.Stop();
        _saveTimer.Stop();
        _devices.DevicesChanged -= OnDevicesChanged;
        HelpTip.HelpRequested -= OnHelpRequested;
        Effects.Changed -= OnEffectsChanged;
        _process.Dispose();
    }

    private void StartEngine() => _engine.Start(BuildConfig());

    private void RestartEngine() => _engine.Start(BuildConfig());

    private AudioEngineConfig BuildConfig()
    {
        var mic = Routing.Mic;
        return new AudioEngineConfig(
            Routing.SelectedMicDevice?.Id,
            mic?.Volume ?? _settings.Session.MicVolume,
            mic?.IsChecked ?? true,
            (mic?.IsMuted ?? false) || _masterMute,
            _settings.SampleRate,
            _settings.Buffer,
            Monitor.SelectedDevice?.Id,
            Monitor.IsEnabled,
            Monitor.Volume,
            Routing.BuildRequests(),
            _settings.AlignSourceLatency);
    }

    private void OnRuntimeValuesChanged()
    {
        _engine.ApplyRuntime(BuildConfig());
        PersistSoon();
    }

    private void OnEffectsChanged(object? sender, EventArgs e)
    {
        _engine.UpdateEffects(Effects.State, _effectsOn);
        Presets.RecalculateDirty();
        OnPropertyChanged(nameof(LoadWarn));
        OnPropertyChanged(nameof(LoadConfirmLabel));
        PersistSoon();
    }

    private void ApplyPreset(Preset preset)
    {
        Effects.LoadState(preset.State);
        _engine.UpdateEffects(Effects.State, _effectsOn);
        _settings.SelectedPresetId = preset.Id;
        UpdateSelectedPresetHint();
        PersistSoon();
    }

    private void OnDevicesChanged(object? sender, EventArgs e)
        => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            Routing.Refresh();
            Monitor.RefreshDevices();
            NotifyStatus();

            // CABLE 장치가 새로 잡히면(설치 직후·재부팅 후·제어판에서 다시 「사용」으로 되돌림) 엔진을 다시 띄운다.
            // IsInstalled(Input·Output 둘 다)가 아니라 출력에 실제로 필요한 CABLE Input 만 본다 —
            // 사용자가 Input 만 되살렸을 때도 복구되어야 한다.
            if (_engine.Status == AudioEngineStatus.NoOutputDevice
                && _devices.FindCableInput() is not null) RestartEngine();
        });

    private void OnMeterTick(object? sender, EventArgs e)
    {
        Monitor.UpdateMeters(_engine.MicPeak, _engine.OutputPeak, _engine.Clipping, _engine.LatencyMs);

        UpdateCpu();
    }

    private void UpdateCpu()
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - _lastCpuSample).TotalMilliseconds;
        if (elapsed < 700) return;

        _process.Refresh();
        var cpuTime = _process.TotalProcessorTime;
        var delta = (cpuTime - _lastCpuTime).TotalMilliseconds;
        _lastCpuTime = cpuTime;
        _lastCpuSample = now;

        var percent = delta / (elapsed * Environment.ProcessorCount) * 100;
        _cpuPercent = Math.Clamp(percent, 0, 100);
        OnPropertyChanged(nameof(CpuText));
    }

    private void NotifyStatus()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusOk));
        OnPropertyChanged(nameof(StatusTooltip));
        OnPropertyChanged(nameof(OutputChipText));
        OnPropertyChanged(nameof(FallbackNotice));
    }

    private void PersistSoon()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void UpdateSelectedPresetHint()
        => Settings.UpdateSelectedPresetHint(Presets.CurrentPresetName);

    // ── 시스템 통합 ─────────────────────────────────────────────────────

    private void ApplySystemIntegration()
    {
        StartupService.Apply(_settings.AutoStart, _settings.StartMinimized);
        _tray.SetStatusIconEnabled(_settings.TrayStatusIcon);
    }

    /// <summary>전역 단축키 4개 + 프리셋별 단축키를 다시 등록하고 충돌을 표시한다.</summary>
    public void RegisterHotkeys()
    {
        _hotkeys.UnregisterAll();

        foreach (var row in Settings.Hotkeys)
        {
            if (string.IsNullOrEmpty(row.Keys))
            {
                row.HasConflict = false;
                continue;
            }

            Action action = row.Action switch
            {
                HotkeyAction.Mute => () => MasterMute = !MasterMute,
                HotkeyAction.EffectsToggle => () => EffectsOn = !EffectsOn,
                HotkeyAction.NextPreset => () => Presets.Cycle(1),
                _ => () => Presets.Cycle(-1),
            };

            row.HasConflict = !_hotkeys.TryRegister(row.Keys, action);
        }

        foreach (var preset in _settings.Presets.Where(p => !string.IsNullOrEmpty(p.Hotkey)))
        {
            var target = preset;
            _hotkeys.TryRegister(target.Hotkey, () => Presets.ApplyPreset(target));
        }

        SyncTrayPresets();
    }

    private void SyncTrayPresets()
        => _tray.SetPresets(_settings.Presets.Select(p => (p.Id, p.Name, p.HotkeyDisplay)));

    public void ApplyPresetById(string id)
    {
        var preset = _settings.Presets.FirstOrDefault(p => p.Id == id);
        if (preset is not null) Presets.ApplyPreset(preset);
    }

    // ── 단축키 캡처 ─────────────────────────────────────────────────────

    private void OnHotkeyCaptureToggled(HotkeyRowViewModel row)
    {
        if (_capturingRow == row)
        {
            row.IsCapturing = false;
            _capturingRow = null;
            return;
        }

        if (_capturingRow is not null) _capturingRow.IsCapturing = false;
        _capturingRow = row;
        row.IsCapturing = true;
    }

    /// <summary>창에서 키를 눌렀을 때 호출된다. 캡처 중이면 true 를 돌려 이벤트를 소비한다.</summary>
    public bool HandleKeyCapture(HotkeyGesture? gesture, bool isEscape)
    {
        if (_capturingRow is null && !Presets.IsCapturingHotkey) return false;

        if (isEscape)
        {
            if (_capturingRow is not null) _capturingRow.IsCapturing = false;
            _capturingRow = null;
            Presets.IsCapturingHotkey = false;
            return true;
        }

        if (gesture is null || !gesture.IsValid()) return true;

        if (_capturingRow is not null)
        {
            _capturingRow.Keys = gesture.ToString();
            _settings.SetHotkey(_capturingRow.Action, gesture.ToString());
            _capturingRow.IsCapturing = false;
            _capturingRow = null;
            RegisterHotkeys();
            OnPropertyChanged(nameof(MuteHotkeyText));
            OnPropertyChanged(nameof(EffectsHotkeyText));
            PersistSoon();
            return true;
        }

        Presets.AssignHotkey(gesture);
        RegisterHotkeys();
        return true;
    }

    // ── 마법사 · 도움말 ─────────────────────────────────────────────────

    private void OpenWizard()
    {
        Routing.IsOpen = false;
        Presets.IsOpen = false;
        Wizard.Open();
    }

    // ── 종료 흐름 ───────────────────────────────────────────────────────

    private void OpenExitDialog(bool preview)
    {
        if (!preview && !_settings.AskOnExit)
        {
            PerformExitAction(_settings.ExitMode);
            return;
        }

        Routing.IsOpen = false;
        Presets.IsOpen = false;
        PendingExitMode = _settings.ExitMode;
        DontAskAgain = false;
        ExitDialogOpen = true;
    }

    private void ConfirmExit()
    {
        ExitDialogOpen = false;

        _settings.ExitMode = _pendingExitMode;
        if (_dontAskAgain)
        {
            _settings.AskOnExit = false;
            Settings.AskOnExit = false;
        }
        PersistSoon();
        PerformExitAction(_pendingExitMode);
    }

    private void PerformExitAction(ExitMode mode)
    {
        if (mode == ExitMode.Tray) MinimizeToTrayRequested?.Invoke(this, EventArgs.Empty);
        else ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    public void RequestExit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    // ── 내보내기 · 가져오기 ─────────────────────────────────────────────

    private void ExportSettings()
    {
        var dialog = new SaveFileDialog
        {
            Filter = Loc.T("Str.Settings.FileFilter"),
            FileName = _importExport.SuggestFileName(),
            AddExtension = true,
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            Routing.SaveToSettings();
            _settings.Current = Effects.Snapshot();
            _importExport.Export(_settings, Settings.ExportScope, dialog.FileName);
            Presets.Toast(Loc.T("Str.Settings.ToastExported"));
        }
        catch (Exception ex)
        {
            App.LogError("설정을 내보내지 못했습니다.", ex);
            MessageBox.Show(Loc.T("Str.Settings.ExportFailed", ex.Message),
                Loc.T("Str.App.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ImportSettings()
    {
        var dialog = new OpenFileDialog { Filter = Loc.T("Str.Settings.FileFilter") };
        if (dialog.ShowDialog() != true) return;

        var result = _importExport.Import(_settings, dialog.FileName, out var backup);
        if (!result.Success)
        {
            MessageBox.Show(result.ErrorMessage ?? Loc.T("Str.Settings.ImportFailed"),
                Loc.T("Str.App.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _importBackup = backup;
        ImportResult = result;
        ApplyImportedSettings();
        ImportDialogOpen = true;
    }

    private void UndoImport()
    {
        ImportDialogOpen = false;
        if (_importBackup is null) return;

        _settings.Presets = _importBackup.Presets;
        _settings.Hotkeys = _importBackup.Hotkeys;
        _settings.AutoStart = _importBackup.AutoStart;
        _settings.StartMinimized = _importBackup.StartMinimized;
        _settings.TrayStatusIcon = _importBackup.TrayStatusIcon;
        _settings.ExitMode = _importBackup.ExitMode;
        _settings.AskOnExit = _importBackup.AskOnExit;
        _settings.SampleRate = _importBackup.SampleRate;
        _settings.Buffer = _importBackup.Buffer;
        _settings.Theme = _importBackup.Theme;
        _settings.AccentHex = _importBackup.AccentHex;
        _settings.FollowWindowsAccent = _importBackup.FollowWindowsAccent;
        _settings.SelectedPresetId = _importBackup.SelectedPresetId;

        // 표시 옵션 2개도 가져오기가 덮어쓰므로 되돌릴 때 같이 복원해야 한다.
        // (나머지 항목 — AlignSourceLatency · Culture · DockOpen · Current · Session 등 — 은
        //  가져오기가 아예 건드리지 않으므로 여기 없는 게 맞다.)
        _settings.ShowAdvanced = _importBackup.ShowAdvanced;
        _settings.ShowMeters = _importBackup.ShowMeters;

        ApplyImportedSettings();
        Presets.Toast(Loc.T("Str.Settings.ToastImportUndone"));
        _importBackup = null;
    }

    private void ApplyImportedSettings()
    {
        _theme.SetMode(_settings.Theme);
        _theme.SetAccent(_settings.AccentHex);
        _theme.SetFollowWindowsAccent(_settings.FollowWindowsAccent);

        // 강조색은 테마 쪽에서 정규화된다(시스템 강조색 추종 · 축약 hex).
        // 되쓰지 않으면 실제 적용된 색과 화면에 보이는 색·스와치 체크가 어긋난다.
        _settings.AccentHex = _theme.AccentHex;

        // 「상세 파라미터 표시」는 값의 원본이 _settings 가 아니라 Effects.ShowAdvanced 다
        // (ShowAdvancedParams 가 그쪽을 읽는다). 역주입하지 않으면 화면이 안 바뀔 뿐 아니라
        // 저장 타이머가 Effects.ShowAdvanced 를 도로 _settings 에 덮어써서
        // 가져온 값이 조용히 사라진다. 세터 대신 필드에 직접 넣어 저장이 두 번 일어나지 않게 한다.
        Effects.ShowAdvanced = _settings.ShowAdvanced;

        Presets.ReloadFromSettings();
        Settings.ReloadFromSettings();
        foreach (var row in Settings.Hotkeys) row.Keys = _settings.Hotkey(row.Action);

        // 설정 화면 밖(셸 · 하단 도크)에 있는 것들은 SettingsPageViewModel 이 모르므로 여기서 알린다.
        OnPropertyChanged(nameof(ShowMeters));
        OnPropertyChanged(nameof(ShowAdvancedParams));
        OnPropertyChanged(nameof(MuteHotkeyText));
        OnPropertyChanged(nameof(EffectsHotkeyText));
        OnPropertyChanged(nameof(ThemeGlyph));
        OnPropertyChanged(nameof(ThemeTooltip));

        ApplySystemIntegration();
        RegisterHotkeys();
        UpdateSelectedPresetHint();
        RestartEngine();
        App.Current.SaveSettings();
    }
}
