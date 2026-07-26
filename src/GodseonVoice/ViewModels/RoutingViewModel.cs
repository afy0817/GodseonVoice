using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GodseonVoice.Models;
using GodseonVoice.Services;
using NAudio.CoreAudioApi;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.ViewModels;

/// <summary>라우팅 팝업의 소스 한 줄(마이크 1개 + 감지된 앱 N개).</summary>
public sealed class SourceItemViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private bool _isChecked;
    private bool _isMuted;
    private double _volume;

    public SourceItemViewModel(
        string key, string displayName, string meta, bool isMic,
        ImageSource? icon, string glyph, Action onChanged)
    {
        Key = key;
        DisplayName = displayName;
        Meta = meta;
        IsMic = isMic;
        Icon = icon;
        Glyph = glyph;
        _onChanged = onChanged;
    }

    public string Key { get; }
    public string DisplayName { get; }
    public string Meta { get; }
    public bool IsMic { get; }
    public ImageSource? Icon { get; }
    public string Glyph { get; }
    public int ProcessId { get; init; }

    public bool HasIconImage => Icon is not null;

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (!SetProperty(ref _isChecked, value)) return;
            NotifyVisualState();
            _onChanged();
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (!SetProperty(ref _isMuted, value)) return;
            NotifyVisualState();
            _onChanged();
        }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 0, 100);
            if (!SetProperty(ref _volume, clamped)) return;
            OnPropertyChanged(nameof(VolumeText));
            _onChanged();
        }
    }

    public string VolumeText => Math.Round(_volume).ToString("0") + "%";

    public string MuteGlyph => _isMuted ? "volume_off" : "volume_up";
    public double FaderOpacity => _isChecked && !_isMuted ? 1.0 : 0.38;

    public void InitializeSilently(bool isChecked, bool isMuted, double volume)
    {
        // 필드를 직접 넣고 알림만 보낸다 — 세터를 타면 저장·엔진 반영 콜백이 돌기 때문.
        _isChecked = isChecked;
        _isMuted = isMuted;
        _volume = Math.Clamp(volume, 0, 100);
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(Volume));
        OnPropertyChanged(nameof(VolumeText));
        NotifyVisualState();
    }

    private void NotifyVisualState()
    {
        OnPropertyChanged(nameof(MuteGlyph));
        OnPropertyChanged(nameof(FaderOpacity));
    }
}

/// <summary>
/// 오디오 라우팅 팝업 — 마이크 입력 장치 선택 + 믹싱할 소스 목록(체크·뮤트·볼륨).
/// 이 값들은 세션 설정이라 프리셋에 포함되지 않는다.
/// </summary>
public sealed class RoutingViewModel : ObservableObject
{
    private readonly AudioDeviceService _devices;
    private readonly AudioSessionService _sessions;
    private readonly AppSettings _settings;
    private readonly Action _onChanged;

    private bool _isOpen;
    private AudioDeviceInfo? _selectedMic;
    private bool _loading;

    public RoutingViewModel(
        AudioDeviceService devices, AudioSessionService sessions, AppSettings settings, Action onChanged)
    {
        _devices = devices;
        _sessions = sessions;
        _settings = settings;
        _onChanged = onChanged;

        MicDevices = [];
        Sources = [];

        CloseCommand = new RelayCommand(() => IsOpen = false);
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
        ToggleMuteCommand = new RelayCommand<SourceItemViewModel>(s =>
        {
            if (s is not null) s.IsMuted = !s.IsMuted;
        });

        Refresh();
    }

    public ObservableCollection<AudioDeviceInfo> MicDevices { get; }
    public ObservableCollection<SourceItemViewModel> Sources { get; }

    public RelayCommand CloseCommand { get; }
    public RelayCommand ToggleCommand { get; }
    public RelayCommand<SourceItemViewModel> ToggleMuteCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (!SetProperty(ref _isOpen, value)) return;
            OnPropertyChanged(nameof(ToggleGlyph));
            if (value) Refresh();
        }
    }

    public string ToggleGlyph => _isOpen ? "expand_less" : "expand_more";

    public AudioDeviceInfo? SelectedMicDevice
    {
        get => _selectedMic;
        set
        {
            if (!SetProperty(ref _selectedMic, value)) return;
            _settings.Session.MicDeviceId = value?.Id;
            if (!_loading) MicDeviceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>마이크 장치가 바뀌면 엔진을 재시작해야 한다.</summary>
    public event EventHandler? MicDeviceChanged;

    /// <summary>소스 목록이나 체크 상태가 바뀌었다 — 이펙트 카드의 「적용 대상」을 다시 만들어야 한다.</summary>
    public event EventHandler? SourcesChanged;

    /// <summary>이펙트 「적용 대상」에 나열할 소스 — 라우팅에서 체크한 것만 대상이 될 수 있다.</summary>
    public IReadOnlyList<(string Key, string DisplayName, bool IsMic)> CheckedSources() => Sources
        .Where(s => s.IsChecked)
        .Select(s => (s.Key, s.DisplayName, s.IsMic))
        .ToList();

    /// <summary>활성 소스 수 / 전체 수 (탭 바 배지).</summary>
    public string CountText => $"{Sources.Count(s => s.IsChecked)} / {Sources.Count}";

    /// <summary>재생 중인 앱 목록과 저장된 설정을 합쳐 소스 목록을 다시 만든다.</summary>
    public void Refresh()
    {
        _loading = true;
        try
        {
            RefreshMicDevices();
            RefreshSources();
        }
        finally
        {
            _loading = false;
        }
        OnPropertyChanged(nameof(CountText));
        SourcesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshMicDevices()
    {
        var current = _selectedMic?.Id ?? _settings.Session.MicDeviceId;
        MicDevices.Clear();
        foreach (var d in _devices.GetDevices(DataFlow.Capture))
        {
            // 가상 케이블을 우리 입력으로 고르면 루프가 생긴다.
            // 「CABLE Output」 뿐 아니라 같은 케이블의 다른 엔드포인트(CABLE Out 16ch 등)도 전부 뺀다.
            if (AudioDeviceService.IsVirtualCable(d.Name)) continue;
            MicDevices.Add(d);
        }

        var match = MicDevices.FirstOrDefault(d => d.Id == current);
        if (match is null)
        {
            // 기본 장치가 CABLE Output 이면 위에서 걸러져 목록에 없다. 그때 선택을 비워 두면
            // 엔진이 「기본 장치」로 떨어져 CABLE Output 을 잡고 피드백 루프가 생기므로,
            // 실제로 쓸 수 있는 첫 마이크로라도 반드시 채운다.
            using var fallback = _devices.GetDefaultDevice(DataFlow.Capture, Role.Communications);
            match = (fallback is not null ? MicDevices.FirstOrDefault(d => d.Id == fallback.ID) : null)
                    ?? MicDevices.FirstOrDefault();
        }

        _selectedMic = match;
        _settings.Session.MicDeviceId = match?.Id;
        OnPropertyChanged(nameof(SelectedMicDevice));
    }

    private void RefreshSources()
    {
        // 프로세스 id 로 색인한다. exe 이름으로 하면 같은 이름의 프로세스가 둘일 때
        // ToDictionary 가 중복 키로 예외를 던져 라우팅 팝업을 열다가 앱이 죽는다.
        var previous = Sources
            .Where(s => !s.IsMic)
            .GroupBy(s => s.ProcessId)
            .ToDictionary(g => g.Key, g => g.First());
        Sources.Clear();

        var micName = _selectedMic?.Name ?? Loc.T("Str.Routing.DefaultMic");
        var micMeta = _selectedMic is not null
            ? Loc.T("Str.Routing.MicMeta", (_selectedMic.SampleRate / 1000.0).ToString("0.#"))
            : Loc.T("Str.Routing.MicMetaPlain");
        var mic = new SourceItemViewModel("mic", micName, micMeta, isMic: true, null, "mic", OnSourceChanged);
        mic.InitializeSilently(_settings.Session.MicChecked, _settings.Session.MicMuted, _settings.Session.MicVolume);
        Sources.Add(mic);

        foreach (var app in _sessions.GetSources())
        {
            var saved = _settings.Session.AppSources
                .FirstOrDefault(s => string.Equals(s.ProcessName, app.ProcessName, StringComparison.OrdinalIgnoreCase));

            var item = new SourceItemViewModel(
                app.ProcessName, app.DisplayName, app.Meta, isMic: false,
                app.Icon, "public", OnSourceChanged)
            {
                ProcessId = app.ProcessId,
            };

            // 이번 새로고침 전에 같은 프로세스가 있었으면 그때의 체크·뮤트·볼륨을 그대로 잇고,
            // 처음 보는 프로세스면 설정에 저장된 같은 이름의 값을 기본값으로 쓴다
            // (설정은 exe 이름 단위라 같은 이름의 두 인스턴스는 같은 기본값에서 출발한다).
            if (previous.TryGetValue(app.ProcessId, out var old))
                item.InitializeSilently(old.IsChecked, old.IsMuted, old.Volume);
            else
                item.InitializeSilently(saved?.Checked ?? false, saved?.Muted ?? false, saved?.Volume ?? 70);

            Sources.Add(item);
        }
    }

    private void OnSourceChanged()
    {
        SaveToSettings();
        OnPropertyChanged(nameof(CountText));
        SourcesChanged?.Invoke(this, EventArgs.Empty);
        if (!_loading) _onChanged();
    }

    public void SaveToSettings()
    {
        var mic = Sources.FirstOrDefault(s => s.IsMic);
        if (mic is not null)
        {
            _settings.Session.MicChecked = mic.IsChecked;
            _settings.Session.MicMuted = mic.IsMuted;
            _settings.Session.MicVolume = mic.Volume;
        }

        // 설정은 exe 이름 단위다. 같은 이름의 프로세스가 여럿이면 하나만 저장한다
        // — 안 그러면 설정 파일에 같은 이름이 계속 쌓이고, 읽을 때 어차피 첫 항목만 쓰인다.
        // 하나라도 체크돼 있으면 체크된 것을 대표로 남긴다.
        _settings.Session.AppSources = Sources
            .Where(s => !s.IsMic)
            .GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.FirstOrDefault(s => s.IsChecked) ?? g.First())
            .Select(s => new AppSourceSetting
            {
                ProcessName = s.Key,
                Checked = s.IsChecked,
                Muted = s.IsMuted,
                Volume = s.Volume,
            })
            .ToList();
    }

    /// <summary>엔진에 넘길 앱 소스 요청 목록.</summary>
    public IReadOnlyList<AppSourceRequest> BuildRequests() => Sources
        .Where(s => !s.IsMic)
        .Select(s => new AppSourceRequest(s.Key, s.ProcessId, s.IsChecked, s.IsMuted, s.Volume))
        .ToList();

    public SourceItemViewModel? Mic => Sources.FirstOrDefault(s => s.IsMic);
}
