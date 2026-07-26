using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using GodseonVoice.Models;
using GodseonVoice.Services;
using NAudio.CoreAudioApi;

namespace GodseonVoice.ViewModels;

/// <summary>
/// 하단 도크 — 자기 청취 모니터링 + 레벨 미터.
/// 미터 값은 오디오 스레드가 계산한 것을 33~50ms 주기로 읽어 오고, 피크 홀드와 감쇠를 적용한다.
/// </summary>
public sealed class MonitorViewModel : ObservableObject
{
    private readonly AudioDeviceService _devices;
    private readonly AppSettings _settings;
    private readonly Action _onChanged;

    private bool _isEnabled;
    private AudioDeviceInfo? _selectedDevice;
    private double _volume;
    private double _inputLevel;
    private double _outputLevel;
    private double _inputDb = Services.AudioEngine.MeterFloorDb;
    private double _outputDb = Services.AudioEngine.MeterFloorDb;
    private bool _clipping;
    private double _latencyMs;
    private bool _loading;

    public MonitorViewModel(AudioDeviceService devices, AppSettings settings, Action onChanged)
    {
        _devices = devices;
        _settings = settings;
        _onChanged = onChanged;

        Devices = [];
        _isEnabled = settings.Session.MonitorEnabled;
        _volume = settings.Session.MonitorVolume;
        RefreshDevices();
    }

    public ObservableCollection<AudioDeviceInfo> Devices { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (!SetProperty(ref _isEnabled, value)) return;
            OnPropertyChanged(nameof(ContentOpacity));
            _settings.Session.MonitorEnabled = value;
            if (!_loading) _onChanged();
        }
    }

    public double ContentOpacity => _isEnabled ? 1.0 : 0.38;

    public AudioDeviceInfo? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (!SetProperty(ref _selectedDevice, value)) return;
            _settings.Session.MonitorDeviceId = value?.Id;
            if (!_loading) DeviceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>모니터 출력 장치가 바뀌면 모니터 스트림을 다시 열어야 한다.</summary>
    public event EventHandler? DeviceChanged;

    public double Volume
    {
        get => _volume;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), 0, 100);
            if (!SetProperty(ref _volume, clamped)) return;
            OnPropertyChanged(nameof(VolumeText));
            _settings.Session.MonitorVolume = clamped;
            if (!_loading) _onChanged();
        }
    }

    public string VolumeText => Math.Round(_volume).ToString("0") + "%";

    public double InputLevel { get => _inputLevel; private set => SetProperty(ref _inputLevel, value); }
    public double OutputLevel { get => _outputLevel; private set => SetProperty(ref _outputLevel, value); }

    public string InputDbText => FormatDb(_inputDb);
    public string OutputDbText => FormatDb(_outputDb);

    public bool Clipping
    {
        get => _clipping;
        private set
        {
            if (!SetProperty(ref _clipping, value)) return;
            OnPropertyChanged(nameof(ClipLabel));
        }
    }

    public string ClipLabel => Infrastructure.Loc.T(_clipping ? "Str.Dock.ClipOver" : "Str.Dock.ClipNormal");

    public double LatencyMs
    {
        get => _latencyMs;
        private set
        {
            if (!SetProperty(ref _latencyMs, value)) return;
            OnPropertyChanged(nameof(LatencyText));
        }
    }

    public string LatencyText => Infrastructure.Loc.T("Str.Dock.Latency", _latencyMs.ToString("0.0", CultureInfo.InvariantCulture));

    public void RefreshDevices()
    {
        _loading = true;
        try
        {
            var current = _selectedDevice?.Id ?? _settings.Session.MonitorDeviceId;
            Devices.Clear();
            foreach (var d in _devices.GetDevices(DataFlow.Render))
            {
                // 가상 케이블로 모니터링하면 자기 출력을 케이블에 한 번 더 밀어 넣는 셈이라 제외한다
                // (CABLE Input 뿐 아니라 CABLE In 16ch 처럼 같은 케이블의 다른 엔드포인트도 전부).
                if (AudioDeviceService.IsVirtualCable(d.Name)) continue;
                Devices.Add(d);
            }

            var match = Devices.FirstOrDefault(d => d.Id == current);
            if (match is null)
            {
                // 기본 재생 장치가 CABLE Input 이면 위에서 걸러져 목록에 없다.
                // 그대로 비워 두면 모니터링을 켜도 아무 장치가 안 잡혀 무음이 된다.
                using var fallback = _devices.GetDefaultDevice(DataFlow.Render);
                match = (fallback is not null ? Devices.FirstOrDefault(d => d.Id == fallback.ID) : null)
                        ?? Devices.FirstOrDefault();
            }
            _selectedDevice = match;
            _settings.Session.MonitorDeviceId = match?.Id;
            OnPropertyChanged(nameof(SelectedDevice));
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// 엔진의 피크 값을 반영한다(피크 홀드 + 감쇠).
    /// 레벨과 dB 를 같은 피크에서 함께 계산해야 "세그먼트는 켜졌는데 -60.0 dB" 같은 어긋남이 없다.
    /// </summary>
    public void UpdateMeters(float inputPeak, float outputPeak, bool clipping, double latencyMs)
    {
        var inputDb = Services.AudioEngine.PeakToDb(inputPeak);
        var outputDb = Services.AudioEngine.PeakToDb(outputPeak);

        InputLevel = Decay(_inputLevel, Services.AudioEngine.DbToLevel(inputDb));
        OutputLevel = Decay(_outputLevel, Services.AudioEngine.DbToLevel(outputDb));

        _inputDb = inputDb;
        _outputDb = outputDb;
        OnPropertyChanged(nameof(InputDbText));
        OnPropertyChanged(nameof(OutputDbText));

        Clipping = clipping;
        LatencyMs = latencyMs;
    }

    /// <summary>올라갈 때는 즉시, 내려갈 때는 천천히(피크 홀드 느낌).</summary>
    private static double Decay(double current, double target)
    {
        // 바닥(-60 dB) 근처는 무신호로 본다. 안 그러면 세그먼트 1칸이 영구히 켜져 있게 된다.
        if (target < 1) target = 0;
        if (target >= current) return target;

        var next = current * 0.72 + target * 0.28;
        return next < 0.6 ? target : next;
    }

    private static string FormatDb(double db)
        => db.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
}
