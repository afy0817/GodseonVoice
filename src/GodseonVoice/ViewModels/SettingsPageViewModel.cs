using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GodseonVoice.Models;
using GodseonVoice.Services;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

/// <summary>글로벌 단축키 한 줄.</summary>
public sealed class HotkeyRowViewModel : ObservableObject
{
    private readonly Action<HotkeyRowViewModel> _onCaptureToggled;
    private string? _keys;
    private bool _isCapturing;
    private bool _hasConflict;

    public HotkeyRowViewModel(HotkeyAction action, string label, string? keys,
                              Action<HotkeyRowViewModel> onCaptureToggled)
    {
        Action = action;
        Label = label;
        _keys = keys;
        _onCaptureToggled = onCaptureToggled;
        CaptureCommand = new RelayCommand(() => _onCaptureToggled(this));
    }

    public HotkeyAction Action { get; }
    public string Label { get; }
    public RelayCommand CaptureCommand { get; }

    public string? Keys
    {
        get => _keys;
        set
        {
            if (!SetProperty(ref _keys, value)) return;
            OnPropertyChanged(nameof(KeysText));
        }
    }

    public string KeysText
    {
        get
        {
            if (_isCapturing) return Infrastructure.Loc.T("Str.Preset.PressKey");
            if (string.IsNullOrEmpty(_keys)) return Infrastructure.Loc.T("Str.Common.Unassigned");
            return HotkeyGesture.TryParse(_keys, out var g) ? g!.DisplaySpaced : _keys!;
        }
    }

    public bool IsCapturing
    {
        get => _isCapturing;
        set
        {
            if (!SetProperty(ref _isCapturing, value)) return;
            OnPropertyChanged(nameof(KeysText));
        }
    }

    public bool HasConflict
    {
        get => _hasConflict;
        set => SetProperty(ref _hasConflict, value);
    }
}

/// <summary>「정보」 탭의 필요 프로그램 한 줄.</summary>
public sealed record RequirementItem(string Name, string Detail, string Url);

/// <summary>「정보」 탭의 서드파티 고지 한 줄.</summary>
public sealed record ThirdPartyItem(string Name, string Copyright, string License);

/// <summary>강조색 스와치 하나.</summary>
public sealed class AccentSwatchViewModel(string name, string? hex, string swatchHex, Action<string?> onPick)
    : ObservableObject
{
    private bool _isSelected;

    public string Name { get; } = name;

    /// <summary>null 이면 「테마 기본값」.</summary>
    public string? Hex { get; } = hex;

    public string SwatchHex { get; } = swatchHex;

    public RelayCommand PickCommand { get; } = new(() => onPick(hex));

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetProperty(ref _isSelected, value)) return;
            OnPropertyChanged(nameof(CheckOpacity));
        }
    }

    public double CheckOpacity => _isSelected ? 1 : 0;
}

/// <summary>설정 화면(오디오 / 시스템 / 단축키 / 모양 / 백업) 전체 상태.</summary>
public sealed class SettingsPageViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly ThemeService _theme;
    private readonly Action _persist;
    private readonly Action _engineConfigChanged;
    private readonly Action _runtimeValuesChanged;
    private readonly Action<string> _toast;
    private readonly Action _systemIntegrationChanged;
    private readonly DispatcherTimer _restartTimer;

    private string _selectedTab = "audio";
    private bool _restarting;

    public SettingsPageViewModel(
        AppSettings settings,
        ThemeService theme,
        Action persist,
        Action engineConfigChanged,
        Action runtimeValuesChanged,
        Action systemIntegrationChanged,
        Action restartEngine,
        Action runWizard,
        Action previewExitDialog,
        Action<HotkeyRowViewModel> onHotkeyCaptureToggled,
        Action exportSettings,
        Action importSettings,
        Action<string> toast,
        Action<string, string> showDocument)
    {
        _settings = settings;
        _theme = theme;
        _persist = persist;
        _engineConfigChanged = engineConfigChanged;
        _runtimeValuesChanged = runtimeValuesChanged;
        _toast = toast;
        _systemIntegrationChanged = systemIntegrationChanged;

        Tabs =
        [
            new SettingsTabViewModel("audio", "Str.Settings.TabAudio", "graphic_eq", SelectTab),
            new SettingsTabViewModel("system", "Str.Settings.TabSystem", "settings_applications", SelectTab),
            new SettingsTabViewModel("hotkeys", "Str.Settings.TabHotkeys", "keyboard_command_key", SelectTab),
            new SettingsTabViewModel("appearance", "Str.Settings.TabAppearance", "palette", SelectTab),
            new SettingsTabViewModel("backup", "Str.Settings.TabBackup", "swap_vert", SelectTab),
            new SettingsTabViewModel("faq", "Str.Settings.TabFaq", "help", SelectTab),
            new SettingsTabViewModel("about", "Str.Settings.TabAbout", "info", SelectTab),
        ];
        Tabs[0].SetSelectedSilently(true);

        Hotkeys =
        [
            new HotkeyRowViewModel(HotkeyAction.Mute, Loc.T("Str.Settings.HotkeyMute"),
                settings.Hotkey(HotkeyAction.Mute), onHotkeyCaptureToggled),
            new HotkeyRowViewModel(HotkeyAction.EffectsToggle, Loc.T("Str.Settings.HotkeyEffects"),
                settings.Hotkey(HotkeyAction.EffectsToggle), onHotkeyCaptureToggled),
            new HotkeyRowViewModel(HotkeyAction.NextPreset, Loc.T("Str.Settings.HotkeyNextPreset"),
                settings.Hotkey(HotkeyAction.NextPreset), onHotkeyCaptureToggled),
            new HotkeyRowViewModel(HotkeyAction.PrevPreset, Loc.T("Str.Settings.HotkeyPrevPreset"),
                settings.Hotkey(HotkeyAction.PrevPreset), onHotkeyCaptureToggled),
        ];

        Accents =
        [
            new AccentSwatchViewModel(Loc.T("Str.Settings.AccentDefaultName"), null, ThemeService.DefaultAccentHex, PickAccent),
            new AccentSwatchViewModel(Loc.T("Str.Settings.AccentBlue"), "#0067C0", "#0067C0", PickAccent),
            new AccentSwatchViewModel(Loc.T("Str.Settings.AccentTeal"), "#0F7A78", "#0F7A78", PickAccent),
            new AccentSwatchViewModel(Loc.T("Str.Settings.AccentGreen"), "#107C10", "#107C10", PickAccent),
            new AccentSwatchViewModel(Loc.T("Str.Settings.AccentOrange"), "#C4600F", "#C4600F", PickAccent),
            new AccentSwatchViewModel(Loc.T("Str.Settings.AccentRed"), "#C42B1C", "#C42B1C", PickAccent),
            new AccentSwatchViewModel(Loc.T("Str.Settings.AccentMagenta"), "#B4257A", "#B4257A", PickAccent),
        ];
        SyncAccentSelection();

        _restartTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _restartTimer.Tick += (_, _) =>
        {
            _restartTimer.Stop();
            Restarting = false;
        };

        RestartEngineCommand = new RelayCommand(() =>
        {
            restartEngine();
            Restarting = true;
            _restartTimer.Stop();
            _restartTimer.Start();
        });
        // ── 정보 탭 ─────────────────────────────────────────────────────
        Requirements =
        [
            new RequirementItem(
                Loc.T("Str.About.ReqCableName"),
                Loc.T("Str.About.ReqCableDetail"),
                VbCableService.DownloadPageUrl),
        ];

        // 라이선스 고지는 THIRD-PARTY-NOTICES.md 와 같은 내용이어야 한다(둘 다 손으로 유지).
        ThirdParty =
        [
            new ThirdPartyItem("NAudio 2.3.0", "Copyright 2020 Mark Heath", "MIT"),
            new ThirdPartyItem("CommunityToolkit.Mvvm 8.4.2",
                "Copyright © .NET Foundation and Contributors", "MIT"),
            new ThirdPartyItem("Pretendard",
                "Copyright (c) 2021 Kil Hyung-jin · Reserved Font Name 'Pretendard'", "SIL OFL 1.1"),
            new ThirdPartyItem("Material Symbols Outlined (폰트 + 코드포인트 표 · 사용 글리프만 추림)",
                "Copyright Google LLC", "Apache-2.0"),
            new ThirdPartyItem("smbPitchShift (위상 보코더 이식)",
                "COPYRIGHT 1999-2009 Stephan M. Bernsee", "Wide Open License"),
            new ThirdPartyItem("Freeverb (comb·allpass 이식)",
                "Written by Jezar at Dreampoint, June 2000", Loc.T("Str.About.PublicDomain")),
            new ThirdPartyItem("VB-CABLE", "© V. Burel, VB-Audio Software", Loc.T("Str.About.NotBundled")),
        ];

        OpenLinkCommand = new RelayCommand<string>(OpenLink);
        ShowLicenseCommand = new RelayCommand(() => showDocument(
            "GodseonVoice.LICENSE.txt", Loc.T("Str.About.ViewLicense")));
        ShowNoticesCommand = new RelayCommand(() => showDocument(
            "GodseonVoice.THIRD-PARTY-NOTICES.md", Loc.T("Str.About.ViewNotices")));
        CopyContactCommand = new RelayCommand(CopyContact);
        OpenReleasesCommand = new RelayCommand(UpdateService.OpenReleasesPage);
        CheckUpdateCommand = new AsyncRelayCommand(CheckUpdateAsync, () => !_checkingUpdate && ShowManualUpdate);

        RunWizardCommand = new RelayCommand(runWizard);
        PreviewExitDialogCommand = new RelayCommand(previewExitDialog);
        ResetAccentCommand = new RelayCommand(() => PickAccent(null));
        ExportCommand = new RelayCommand(exportSettings);
        ImportCommand = new RelayCommand(importSettings);
    }

    public ObservableCollection<SettingsTabViewModel> Tabs { get; }
    public ObservableCollection<HotkeyRowViewModel> Hotkeys { get; }
    public ObservableCollection<AccentSwatchViewModel> Accents { get; }

    /// <summary>「자주 묻는 질문」 탭. 문구만 들어 있어 설정 상태와 무관하다.</summary>
    public FaqViewModel Faq { get; } = new();

    public RelayCommand RestartEngineCommand { get; }
    public RelayCommand RunWizardCommand { get; }
    public RelayCommand PreviewExitDialogCommand { get; }
    public RelayCommand ResetAccentCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand ImportCommand { get; }

    // ── 정보 탭 ─────────────────────────────────────────────────────────

    public IReadOnlyList<RequirementItem> Requirements { get; }
    public IReadOnlyList<ThirdPartyItem> ThirdParty { get; }

    public RelayCommand<string> OpenLinkCommand { get; }
    public RelayCommand ShowLicenseCommand { get; }
    public RelayCommand ShowNoticesCommand { get; }
    public RelayCommand CopyContactCommand { get; }
    public RelayCommand OpenReleasesCommand { get; }
    public AsyncRelayCommand CheckUpdateCommand { get; }

    // ── 업데이트 확인 (사용자가 누를 때만 네트워크에 접속한다) ──────────

    private bool _checkingUpdate;
    private string _updateStatus = string.Empty;
    private bool _updateAvailable;

    /// <summary>확인 결과 문구. 비어 있으면 아직 확인하지 않은 상태.</summary>
    public string UpdateStatus
    {
        get => _updateStatus;
        private set
        {
            if (!SetProperty(ref _updateStatus, value)) return;
            OnPropertyChanged(nameof(HasUpdateStatus));
        }
    }

    public bool HasUpdateStatus => _updateStatus.Length > 0;

    /// <summary>새 버전이 있으면 릴리스 페이지로 가는 버튼을 강조한다.</summary>
    public bool UpdateAvailable
    {
        get => _updateAvailable;
        private set => SetProperty(ref _updateAvailable, value);
    }

    public bool ShowManualUpdate => !PackageIdentity.IsPackaged;

    public string CheckUpdateLabel =>
        Loc.T(_checkingUpdate ? "Str.About.UpdateChecking" : "Str.About.CheckUpdate");

    private async Task CheckUpdateAsync()
    {
        if (!ShowManualUpdate) return;
        _checkingUpdate = true;
        OnPropertyChanged(nameof(CheckUpdateLabel));
        CheckUpdateCommand.NotifyCanExecuteChanged();

        try
        {
            var result = await new UpdateService().CheckAsync();
            UpdateAvailable = result.Status == UpdateCheckStatus.UpdateAvailable;
            UpdateStatus = result.Status switch
            {
                UpdateCheckStatus.UpdateAvailable => Loc.T("Str.About.UpdateFound", result.LatestVersion ?? "?"),
                UpdateCheckStatus.UpToDate => Loc.T("Str.About.UpdateNone", UpdateService.CurrentVersion),
                UpdateCheckStatus.NoRelease => Loc.T("Str.About.UpdateNoRelease"),
                _ => Loc.T("Str.About.UpdateFailed"),
            };
        }
        finally
        {
            _checkingUpdate = false;
            OnPropertyChanged(nameof(CheckUpdateLabel));
            CheckUpdateCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>어셈블리 버전. csproj 의 &lt;Version&gt; 이 그대로 들어온다.</summary>
    public string VersionText => Loc.T("Str.About.Version",
        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");

    private static void OpenLink(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            App.LogError($"링크를 열지 못했습니다: {url}", ex);
        }
    }

    private void CopyContact()
    {
        try
        {
            System.Windows.Clipboard.SetText(Loc.T("Str.About.ContactHandle"));
            _toast(Loc.T("Str.About.HandleCopied"));
        }
        catch (Exception ex)
        {
            App.LogError("클립보드에 복사하지 못했습니다.", ex);
        }
    }

    public string SelectedTab
    {
        get => _selectedTab;
        private set
        {
            if (!SetProperty(ref _selectedTab, value)) return;
            OnPropertyChanged(nameof(IsAudioTab));
            OnPropertyChanged(nameof(IsSystemTab));
            OnPropertyChanged(nameof(IsHotkeysTab));
            OnPropertyChanged(nameof(IsAppearanceTab));
            OnPropertyChanged(nameof(IsBackupTab));
            OnPropertyChanged(nameof(IsFaqTab));
            OnPropertyChanged(nameof(IsAboutTab));
        }
    }

    public bool IsAudioTab => _selectedTab == "audio";
    public bool IsSystemTab => _selectedTab == "system";
    public bool IsHotkeysTab => _selectedTab == "hotkeys";
    public bool IsAppearanceTab => _selectedTab == "appearance";
    public bool IsBackupTab => _selectedTab == "backup";
    public bool IsFaqTab => _selectedTab == "faq";
    public bool IsAboutTab => _selectedTab == "about";

    private void SelectTab(SettingsTabViewModel tab)
    {
        foreach (var t in Tabs) t.SetSelectedSilently(t == tab);
        SelectedTab = tab.Id;
    }

    // ── 오디오 ──────────────────────────────────────────────────────────

    public bool Is48kHz
    {
        get => _settings.SampleRate == 48000;
        set
        {
            var rate = value ? 48000 : 44100;
            if (_settings.SampleRate == rate) return;
            _settings.SampleRate = rate;
            OnPropertyChanged();
            _persist();
            _engineConfigChanged();
        }
    }

    public BufferMode Buffer
    {
        get => _settings.Buffer;
        set
        {
            if (_settings.Buffer == value) return;
            _settings.Buffer = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(BufferHint));
            _persist();
            _engineConfigChanged();
        }
    }

    /// <summary>
    /// 소스 간 지연 맞추기. 엔진 재시작 없이 즉시 반영된다(딜레이 길이만 바뀐다).
    /// </summary>
    public bool AlignSourceLatency
    {
        get => _settings.AlignSourceLatency;
        set
        {
            if (_settings.AlignSourceLatency == value) return;
            _settings.AlignSourceLatency = value;
            OnPropertyChanged();
            _persist();
            _runtimeValuesChanged();
        }
    }

    public string BufferHint => _settings.Buffer switch
    {
        BufferMode.LowLatency => Loc.T("Str.Settings.BufferHintLow"),
        BufferMode.Stability => Loc.T("Str.Settings.BufferHintStable"),
        _ => Loc.T("Str.Settings.BufferHintBalanced"),
    };

    public bool Restarting
    {
        get => _restarting;
        private set
        {
            if (!SetProperty(ref _restarting, value)) return;
            OnPropertyChanged(nameof(RestartLabel));
        }
    }

    public string RestartLabel => Loc.T(_restarting ? "Str.Settings.RestartingEngine" : "Str.Settings.RestartEngine");

    // ── 시스템 ──────────────────────────────────────────────────────────

    public bool AutoStart
    {
        get => _settings.AutoStart;
        set
        {
            if (_settings.AutoStart == value) return;
            _settings.AutoStart = value;
            OnPropertyChanged();
            _systemIntegrationChanged();
            _persist();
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
            _persist();
        }
    }

    public bool TrayStatusIcon
    {
        get => _settings.TrayStatusIcon;
        set
        {
            if (_settings.TrayStatusIcon == value) return;
            _settings.TrayStatusIcon = value;
            OnPropertyChanged();
            _systemIntegrationChanged();
            _persist();
        }
    }

    public ExitMode ExitMode
    {
        get => _settings.ExitMode;
        set
        {
            if (_settings.ExitMode == value) return;
            _settings.ExitMode = value;
            OnPropertyChanged();
            _persist();
        }
    }

    public bool AskOnExit
    {
        get => _settings.AskOnExit;
        set
        {
            if (_settings.AskOnExit == value) return;
            _settings.AskOnExit = value;
            OnPropertyChanged();
            _persist();
        }
    }

    // ── 모양 ────────────────────────────────────────────────────────────

    public ThemeMode Theme
    {
        get => _settings.Theme;
        set
        {
            if (_settings.Theme == value) return;
            _settings.Theme = value;
            _theme.SetMode(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThemeHint));
            _persist();
        }
    }

    public string ThemeHint => _settings.Theme == ThemeMode.System
        ? Loc.T("Str.Settings.ThemeHintSystem", Loc.T(_theme.IsDark ? "Str.Theme.Dark" : "Str.Theme.Light"))
        : Loc.T("Str.Settings.ThemeHintFixed");

    public string AccentHex => _settings.AccentHex ?? ThemeService.DefaultAccentHex;

    public string AccentLabel => _settings.AccentHex is { } hex
        ? Loc.T("Str.Settings.AccentCustom", hex.ToUpperInvariant())
        : Loc.T("Str.Settings.AccentDefault");

    public bool FollowWindowsAccent
    {
        get => _settings.FollowWindowsAccent;
        set
        {
            if (_settings.FollowWindowsAccent == value) return;
            _settings.FollowWindowsAccent = value;
            _theme.SetFollowWindowsAccent(value);
            _settings.AccentHex = _theme.AccentHex;
            OnPropertyChanged();
            NotifyAccentChanged();
            _persist();
        }
    }

    public void PickAccent(string? hex)
    {
        _theme.SetAccent(hex);
        _settings.AccentHex = _theme.AccentHex;
        NotifyAccentChanged();
        _persist();
    }

    public void NotifyThemeChanged()
    {
        OnPropertyChanged(nameof(Theme));
        OnPropertyChanged(nameof(ThemeHint));
    }

    /// <summary>
    /// 설정 개체를 바깥에서 통째로 갈아끼웠을 때(가져오기 · 되돌리기) 화면 전체를 다시 읽는다.
    /// 이 프로퍼티들은 전부 <c>_settings</c> 를 직접 읽는 계산 프로퍼티라, 알려 주지 않으면
    /// 가져오기 전 값이 그대로 남는다. 세터를 쓰지 않고 통지만 하므로
    /// 저장 · 엔진 재시작 같은 부작용이 두 번 일어나지 않는다
    /// (그건 호출자인 MainViewModel.ApplyImportedSettings 가 한 번만 한다).
    ///
    /// 새 설정 프로퍼티를 추가하면 여기에도 반드시 넣어야 한다.
    /// </summary>
    public void ReloadFromSettings()
    {
        // 오디오
        OnPropertyChanged(nameof(Is48kHz));
        OnPropertyChanged(nameof(Buffer));
        OnPropertyChanged(nameof(BufferHint));
        OnPropertyChanged(nameof(AlignSourceLatency));

        // 시스템
        OnPropertyChanged(nameof(AutoStart));
        OnPropertyChanged(nameof(StartMinimized));
        OnPropertyChanged(nameof(TrayStatusIcon));
        OnPropertyChanged(nameof(ExitMode));
        OnPropertyChanged(nameof(AskOnExit));

        // 모양
        NotifyThemeChanged();
        OnPropertyChanged(nameof(FollowWindowsAccent));
        NotifyAccentChanged();
    }

    private void NotifyAccentChanged()
    {
        OnPropertyChanged(nameof(AccentHex));
        OnPropertyChanged(nameof(AccentLabel));
        SyncAccentSelection();
    }

    private void SyncAccentSelection()
    {
        foreach (var a in Accents)
            a.IsSelected = string.Equals(a.Hex, _settings.AccentHex, StringComparison.OrdinalIgnoreCase)
                           || (a.Hex is null && _settings.AccentHex is null);
    }

    // ── 백업 ────────────────────────────────────────────────────────────

    public ExportScope ExportScope
    {
        get => _exportScope;
        set => SetProperty(ref _exportScope, value);
    }

    private ExportScope _exportScope = ExportScope.All;

    public string SelectedPresetHint { get; private set; } = "";

    public void UpdateSelectedPresetHint(string presetName)
    {
        SelectedPresetHint = Loc.T("Str.Settings.ExportPresetHint", presetName);
        OnPropertyChanged(nameof(SelectedPresetHint));
    }
}

/// <summary>
/// 설정 화면 2차 탭. <paramref name="id"/> 는 번역과 무관한 고정 식별자이고
/// <see cref="Title"/> 만 다국어 파일에서 가져온다.
/// </summary>
public sealed class SettingsTabViewModel(string id, string titleKey, string icon,
                                        Action<SettingsTabViewModel> onSelected)
    : ObservableObject
{
    private bool _isSelected;

    public string Id { get; } = id;
    public string Title { get; } = Infrastructure.Loc.T(titleKey);
    public string Icon { get; } = icon;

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
