using System.Diagnostics;
using System.Threading;
using GodseonVoice.Audio;
using GodseonVoice.Audio.Dsp;
using GodseonVoice.Audio.Interop;
using GodseonVoice.Models;
using NAudio.CoreAudioApi;
using NAudio.Wave;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.Services;

public enum AudioEngineStatus
{
    Stopped,

    /// <summary>정상 동작 — CABLE Input 으로 전송 중.</summary>
    Running,

    /// <summary>CABLE Input 이 없어 미터·모니터링만 동작하는 상태.</summary>
    NoOutputDevice,

    Error,
}

public sealed record AppSourceRequest(string ProcessName, int ProcessId, bool Included, bool Muted, double Volume);

public sealed record AudioEngineConfig(
    string? MicDeviceId,
    double MicVolume,
    bool MicIncluded,
    bool MicMuted,
    int SampleRate,
    BufferMode Buffer,
    string? MonitorDeviceId,
    bool MonitorEnabled,
    double MonitorVolume,
    IReadOnlyList<AppSourceRequest> AppSources,
    bool AlignSourceLatency);

/// <summary>
/// 오디오 엔진 — 캡처 → (소스별 이펙트 체인) → 믹싱 → 마스터 리미터 → CABLE Input 출력 + 모니터링.
///
/// 이펙트는 소스마다 따로 걸린다. 카드의 「적용 대상」에서 고른 소스의 체인만 해당 단계를 켜고,
/// 나머지 소스의 체인은 그 단계를 통과시킨다(<see cref="DspSettings.For"/>).
/// 리미터만 예외로 마스터에 붙는다 — 소스를 다 합친 뒤에 클리핑을 막아야 의미가 있다.
///
/// 출력(WasapiOut)이 체인을 끌어당기는 구조다. CABLE Input 이 아직 없으면
/// 실시간 페이스로 도는 무음 클럭이 대신 체인을 돌려 레벨 미터와 모니터링은 계속 동작한다.
/// </summary>
public sealed class AudioEngine(AudioDeviceService devices) : IDisposable
{
    private const int Channels = 2;

    /// <summary>프로세스 단위 캡처가 안 될 때 쓰는 시스템 전체 루프백 소스의 키.</summary>
    private const string SystemSourceKey = "system";

    private readonly object _gate = new();
    private readonly List<CaptureSource> _sources = [];

    private MixProvider? _mixer;
    private EffectChain? _master;
    private OutputTapProvider? _tap;
    private CaptureSource? _mic;

    /// <summary>
    /// 소스 키 → 그 소스에 붙은 체인 + 지연 맞추기용 딜레이.
    /// UI 스레드에서 통째로 교체하고 읽기는 스냅샷으로 한다.
    /// </summary>
    private (string Key, CaptureSource Source, EffectChain Chain, AlignDelayProvider Align)[] _chains = [];

    private WasapiOut? _output;
    private WasapiOut? _monitorOut;

    /// <summary>지금 열려 있는 모니터 장치 id. 바뀌면 다시 열어야 한다(null = 시스템 기본 장치).</summary>
    private string? _monitorDeviceId;
    private BufferedWaveProvider? _monitorBuffer;
    private SilentClock? _clock;

    private EffectState _state = EffectState.CreateDefault();
    private bool _effectsOn = true;

    /// <summary>설정 › 오디오 › 「소스 간 지연 맞추기」. 켜지면 느린 소스에 나머지를 맞춘다.</summary>
    private bool _alignLatency;

    private AudioEngineConfig? _config;
    private double _outputLatencyMs;

    public event EventHandler? StatusChanged;

    public AudioEngineStatus Status { get; private set; } = AudioEngineStatus.Stopped;

    public string StatusMessage { get; private set; } = Loc.T("Str.Engine.Stopped");

    /// <summary>개별 앱 캡처가 불가능해 시스템 전체 루프백으로 대체했는지.</summary>
    public bool UsingSystemLoopbackFallback { get; private set; }

    /// <summary>
    /// 프로세스 단위 캡처가 이 PC 에서 실패한다고 판명나 폴백으로 고정된 상태.
    /// OS · 드라이버 문제라 앱을 바꿔도 결과가 같으므로 세션 동안 유지하고,
    /// <see cref="Start"/>(앱 시작 · 「오디오 엔진 재시작」)에서만 풀어 다시 시도한다.
    /// </summary>
    private bool _forceSystemLoopback;

    /// <summary>
    /// 마지막 <see cref="StartInternal"/> 에서 캡처를 시도한 앱 프로세스 id 집합.
    /// 「지금 살아 있는 소스」가 아니라 이 값과 비교해야 캡처 생성이 실패했을 때
    /// 재시작이 무한 반복되지 않는다.
    /// </summary>
    private HashSet<int> _startedAppPids = [];

    public int SampleRate { get; private set; } = 48000;

    // ── 미터 ────────────────────────────────────────────────────────────
    // 원시 피크만 노출하고 레벨·dB 변환은 UI 쪽에서 한 번에 한다
    // (두 값을 따로 읽으면 오디오 스레드가 그 사이에 갱신해 표시가 어긋난다).
    public float MicPeak => _mic?.Peak ?? 0;
    public float OutputPeak => _tap?.Peak ?? 0;
    public bool Clipping => _tap?.Clipping ?? false;

    /// <summary>
    /// 출력 지연 + 이펙트 지연(ms). 소스마다 체인이 달라 지연도 다르므로,
    /// 모니터링으로 듣는 자기 목소리 기준인 마이크 경로(체인 + 지연 보정)를 쓴다.
    /// </summary>
    public double LatencyMs
    {
        get
        {
            var chains = Volatile.Read(ref _chains);
            var mic = chains.FirstOrDefault(c => c.Key == EffectState.MicSourceKey);
            var micPath = (mic.Chain?.LatencyMs ?? 0) + (mic.Align?.DelayMs ?? 0);
            return _outputLatencyMs + micPath + (_master?.LatencyMs ?? 0);
        }
    }

    public IReadOnlyList<CaptureSource> Sources
    {
        get { lock (_gate) return _sources.ToArray(); }
    }

    /// <summary>
    /// 미터의 바닥값(dBFS). 목업은 -45 였지만 실제 마이크의 암소음이 -50 ~ -60 대라
    /// -45 로 자르면 조용할 때 미터가 아예 안 움직인다. 음성 미터 관례대로 -60 을 쓴다.
    /// </summary>
    public const double MeterFloorDb = -60;

    /// <summary>미터 0~100 스케일: MeterFloorDb ~ 0 dBFS 를 선형 매핑.</summary>
    public static double DbToLevel(double db)
        => Math.Clamp((db - MeterFloorDb) / -MeterFloorDb * 100, 0, 100);

    /// <summary>dBFS 는 정의상 0 이하다(0 = 풀스케일 = 클립 직전).</summary>
    public static double PeakToDb(float peak)
        => peak <= 0 ? MeterFloorDb
            : Math.Clamp(20 * Math.Log10(peak), MeterFloorDb, 0);

    public void UpdateEffects(EffectState state, bool effectsOn)
    {
        lock (_gate)
        {
            _state = state.Clone();
            _effectsOn = effectsOn;
            PushEffects();
        }
    }

    /// <summary>현재 상태를 소스별 체인 + 마스터 체인에 뿌린다. 반드시 <see cref="_gate"/> 안에서 호출한다.</summary>
    private void PushEffects()
    {
        var chains = _chains;

        foreach (var (key, _, chain, _) in chains)
            chain.Update(DspSettings.For(_state, _effectsOn, key));

        _master?.Update(DspSettings.Master(_state, _effectsOn));
        PushAlignment(chains);
    }

    /// <summary>
    /// 소스별 지연을 맞춘다. 켜진 이펙트가 달라 체인 지연이 다르므로(사실상 보이스 엔진 42.7 ms 하나),
    /// 가장 느린 소스에 나머지를 맞춰 부족한 만큼을 딜레이로 채운다.
    /// 설정이 꺼져 있으면 전부 0 — 각 소스는 자기 지연 그대로 나간다.
    ///
    /// 「가장 느린」을 고를 때 <b>실제로 믹스에 들어가는 소스만</b> 본다.
    /// 체크가 풀렸거나 뮤트된 소스까지 세면 아무도 못 듣는 소리 때문에 나머지 전부가 늦어진다.
    /// </summary>
    private void PushAlignment((string Key, CaptureSource Source, EffectChain Chain, AlignDelayProvider Align)[] chains)
    {
        if (chains.Length == 0) return;

        if (!_alignLatency)
        {
            foreach (var (_, _, _, align) in chains) align.SetDelayMs(0);
            return;
        }

        var slowest = 0.0;
        foreach (var (_, source, chain, _) in chains)
            if (IsAudible(source)) slowest = Math.Max(slowest, chain.LatencyMs);

        // 안 들리는 소스는 보정하지 않는다(다시 체크되면 그때 계산된다).
        foreach (var (_, source, chain, align) in chains)
            align.SetDelayMs(IsAudible(source) ? slowest - chain.LatencyMs : 0);
    }

    /// <summary>
    /// 이 소스가 지금 믹스에 실제로 들어가는지.
    /// 키(exe 이름)가 아니라 소스 인스턴스로 판정해야 한다 — 같은 이름의 프로세스가 둘이면
    /// 이름으로 찾을 때 항상 첫 번째 것의 상태가 나와서, 두 번째 소스의 지연 보정이
    /// 첫 번째의 체크·뮤트 상태에 좌우된다.
    /// </summary>
    private static bool IsAudible(CaptureSource source) => source is { Included: true, Muted: false };

    /// <summary>
    /// 장치·샘플레이트를 건드리지 않는 값(볼륨·뮤트·체크·모니터링)만 즉시 반영한다.
    ///
    /// 단, 라우팅에서 앱을 새로 체크하면 캡처 자체를 만들어야 하는데 그건 여기서 못 한다
    /// (<see cref="CaptureSource"/> · 체인 · 딜레이는 <see cref="Start"/> 에서만 만들어진다).
    /// 그래서 필요한 소스 집합이 달라졌으면 조용히 넘기지 말고 엔진을 다시 시작한다.
    /// </summary>
    public void ApplyRuntime(AudioEngineConfig config)
    {
        var restarted = false;
        lock (_gate)
        {
            if (NeedsRestartFor(config))
            {
                StartInternal(config);
                restarted = true;
            }
            else
            {
                _config = config;

                if (_mic is not null)
                {
                    _mic.Volume = (float)(config.MicVolume / 100.0);
                    _mic.Included = config.MicIncluded;
                    _mic.Muted = config.MicMuted;
                }

                // 프로세스 단위 캡처가 안 돼서 시스템 전체 루프백으로 폴백한 경우, 소스 키가 "system" 이라
                // 어떤 request.ProcessName 과도 안 맞는다. 체크한 앱들의 값을 대표로 적용한다.
                if (UsingSystemLoopbackFallback)
                {
                    var wanted = config.AppSources.FirstOrDefault(s => s.Included);
                    var system = _sources.FirstOrDefault(s => s.Key == SystemSourceKey);
                    if (system is not null)
                    {
                        system.Volume = (float)((wanted?.Volume ?? 100) / 100.0);
                        system.Included = wanted is not null;
                        system.Muted = wanted?.Muted ?? false;
                    }
                }

                // 프로세스 id 로 짝짓는다. exe 이름으로 찾으면 같은 이름의 프로세스가 둘일 때
                // 두 요청이 모두 첫 번째 소스만 건드려서 두 번째 인스턴스의 볼륨·뮤트가 안 먹고,
                // 하나만 체크한 상태에서는 체크 안 한 쪽 요청이 켜진 소스를 꺼 버린다.
                // 체크 안 된 요청은 대응하는 소스가 아예 없으므로(NeedsRestartFor 가 재시작시킨다) 건너뛴다.
                foreach (var request in config.AppSources)
                {
                    if (!request.Included || request.ProcessId <= 0) continue;

                    var source = _sources.FirstOrDefault(s => s.ProcessId == request.ProcessId);
                    if (source is null) continue;
                    source.Volume = (float)(request.Volume / 100.0);
                    source.Included = true;
                    source.Muted = request.Muted;
                }

                // 체크·뮤트가 바뀌면 「가장 느린 소스」가 달라지므로 스위치 변화와 무관하게 매번 다시 계산한다.
                // (SetDelayMs 는 값이 같으면 아무 일도 하지 않으므로 매번 불러도 무해하다.)
                _alignLatency = config.AlignSourceLatency;
                PushAlignment(_chains);

                if (_tap is not null)
                {
                    _tap.MonitorVolume = (float)(config.MonitorVolume / 100.0);
                    SetMonitoring(config.MonitorEnabled, config.MonitorDeviceId);
                }
            }
        }

        // 재시작했으면 상태(CABLE 연결 여부 등)가 달라졌을 수 있다. 락 밖에서 알린다.
        if (restarted) RaiseStatusChanged();
    }

    /// <summary>
    /// 캡처 소스를 새로 만들거나 없애야 하는 변경인지. 볼륨·뮤트는 여기 해당하지 않는다.
    /// <see cref="_gate"/> 안에서만 호출한다.
    /// </summary>
    private bool NeedsRestartFor(AudioEngineConfig config)
    {
        // 아직 시작 전이면 ApplyRuntime 이 할 일이 없다(Start 가 곧 불린다).
        if (_mixer is null) return false;

        // 시스템 루프백 폴백 중에는 소스 집합을 프로세스 이름으로 비교할 수 없다.
        // 체크한 앱이 하나라도 있으면 폴백 소스를 그대로 쓰고, 전부 풀렸으면 다시 시작해 정리한다.
        if (UsingSystemLoopbackFallback)
            return !config.AppSources.Any(s => s.Included);

        // exe 이름이 아니라 프로세스 id 로 비교한다. 이름으로 비교하면 같은 이름의 프로세스 둘이
        // 하나로 뭉개져서, 두 번째 인스턴스를 체크해도 재시작이 안 되고 소스가 아예 안 생긴다.
        //
        // 살아 있는 소스가 아니라 「마지막으로 시작을 시도한 id 집합」과 비교하는 이유:
        // 캡처 생성이 실패해 소스가 없으면 매번 다시 시작해야 한다고 판단해 재시작이 무한 반복된다
        // (ApplyRuntime 은 볼륨 슬라이더를 움직일 때마다 불린다).
        var wanted = config.AppSources
            .Where(s => s.Included && s.ProcessId > 0)
            .Select(s => s.ProcessId)
            .ToHashSet();

        return !wanted.SetEquals(_startedAppPids);
    }

    public void Start(AudioEngineConfig config)
    {
        lock (_gate)
        {
            // 사용자가 직접 시작 · 재시작한 것이므로 프로세스 단위 캡처를 다시 시도한다.
            _forceSystemLoopback = false;
            StartInternal(config);
        }
        RaiseStatusChanged();
    }

    /// <summary>실제 시작 로직. 반드시 <see cref="_gate"/> 안에서 호출한다.</summary>
    private void StartInternal(AudioEngineConfig config)
    {
        {
            StopInternal();
            _config = config;
            SampleRate = config.SampleRate;
            _alignLatency = config.AlignSourceLatency;

            try
            {
                _mixer = new MixProvider(SampleRate, Channels);
                _master = new EffectChain(_mixer, EffectChainRole.Master);
                _tap = new OutputTapProvider(_master.Output)
                {
                    MonitorVolume = (float)(config.MonitorVolume / 100.0),
                };

                CreateMicSource(config);
                CreateAppSources(config);
                AttachChains();
                _mixer.SetSources(_sources);

                StartOutput(config);
                SetMonitoring(config.MonitorEnabled, config.MonitorDeviceId);

                foreach (var s in _sources) s.Start();
            }
            catch (Exception ex)
            {
                App.LogError("오디오 엔진을 시작하지 못했습니다.", ex);

                // 중간까지 열린 출력·캡처를 그대로 두면 장치가 붙잡힌 채 남는다.
                // StopInternal 이 상태를 「정지됨」으로 덮으므로 정리한 뒤에 오류 상태를 쓴다.
                StopInternal();
                SetStatus(AudioEngineStatus.Error, Loc.T("Str.Engine.StartFailed", ex.Message));
            }
        }
    }

    public void Stop()
    {
        lock (_gate) StopInternal();
        RaiseStatusChanged();
    }

    public void Restart()
    {
        var config = _config;
        if (config is not null) Start(config);
    }

    /// <summary>소스마다 체인 + 지연 보정 딜레이를 만들어 끼우고 현재 이펙트 상태를 뿌린다.</summary>
    private void AttachChains()
    {
        var chains = new (string Key, CaptureSource Source, EffectChain Chain, AlignDelayProvider Align)[_sources.Count];
        for (var i = 0; i < _sources.Count; i++)
        {
            var source = _sources[i];
            var chain = new EffectChain(source.Input);
            var align = new AlignDelayProvider(chain.Output);
            source.Effects = align;
            chains[i] = (source.Key, source, chain, align);
        }

        Volatile.Write(ref _chains, chains);
        PushEffects();
    }

    private void CreateMicSource(AudioEngineConfig config)
    {
        using var device = devices.GetDevice(config.MicDeviceId)
                           ?? devices.GetDefaultDevice(DataFlow.Capture, Role.Communications);
        if (device is null)
        {
            App.LogError("마이크 장치를 찾을 수 없습니다.");
            return;
        }

        var capture = new WasapiCapture(device, useEventSync: true, audioBufferMillisecondsLength: 20);
        _mic = new CaptureSource("mic", capture, SampleRate, Channels)
        {
            Volume = (float)(config.MicVolume / 100.0),
            Included = config.MicIncluded,
            Muted = config.MicMuted,
        };
        _sources.Add(_mic);
    }

    private void CreateAppSources(AudioEngineConfig config)
    {
        UsingSystemLoopbackFallback = false;

        var wanted = config.AppSources.Where(s => s.Included && s.ProcessId > 0).ToList();

        // 성공 여부와 무관하게 「이번에 시도한 집합」을 기록한다 — NeedsRestartFor 가 이걸 기준으로 판단한다.
        _startedAppPids = wanted.Select(s => s.ProcessId).ToHashSet();

        if (wanted.Count == 0) return;

        // 프로세스 단위 캡처가 이 PC 에서 안 된다고 이미 판명났으면(이번 세션 한정) 바로 시스템 루프백으로 간다.
        if (_forceSystemLoopback)
        {
            CreateSystemLoopbackSource(wanted);
            return;
        }

        foreach (var request in wanted)
        {
            // ProcessLoopbackCapture 는 생성자에서 COM 을 건드리지 않는다 — 실제 활성화는
            // StartRecording 이 띄우는 캡처 스레드에서 일어난다. 그래서 여기서는 실패를 알 수 없고,
            // 폴백 판단은 CaptureSource.Failed(→ OnAppCaptureFailed) 로만 할 수 있다.
            var capture = new ProcessLoopbackCapture(request.ProcessId);
            var source = new CaptureSource(request.ProcessName, capture, SampleRate, Channels)
            {
                ProcessId = request.ProcessId,
                Volume = (float)(request.Volume / 100.0),
                Included = true,
                Muted = request.Muted,
            };
            source.Failed += OnAppCaptureFailed;
            _sources.Add(source);
        }
    }

    /// <summary>
    /// 개별 앱 캡처 대신 시스템 전체 루프백 소스를 하나 만든다.
    /// 기본 재생 장치가 CABLE Input 이면 피드백 루프가 생기므로 만들지 않는다.
    /// </summary>
    private void CreateSystemLoopbackSource(List<AppSourceRequest> wanted)
    {
        using var defaultRender = devices.GetDefaultDevice(DataFlow.Render);
        if (defaultRender is null) return;
        if (defaultRender.FriendlyName.Contains(AudioDeviceService.CableRenderName, StringComparison.OrdinalIgnoreCase))
        {
            App.LogError("기본 재생 장치가 CABLE Input 이라 시스템 루프백 폴백을 건너뜁니다(피드백 루프).");
            return;
        }

        try
        {
            var loopback = new WasapiLoopbackCapture(defaultRender);
            var source = new CaptureSource(SystemSourceKey, loopback, SampleRate, Channels)
            {
                Volume = (float)(wanted[0].Volume / 100.0),
                Included = true,
                Muted = wanted[0].Muted,
            };
            _sources.Add(source);
            UsingSystemLoopbackFallback = true;
        }
        catch (Exception ex)
        {
            App.LogError("시스템 루프백 폴백도 실패했습니다.", ex);
        }
    }

    /// <summary>
    /// 앱 캡처가 죽었을 때. <b>캡처 스레드에서</b> 불리므로 여기서는 아무것도 잠그지 않고 넘긴다.
    /// </summary>
    private void OnAppCaptureFailed(CaptureSource source, Exception error)
        => Task.Run(TryFallbackToSystemLoopback);

    /// <summary>
    /// 프로세스 단위 캡처가 <b>전부</b> 죽었으면 시스템 전체 루프백으로 갈아탄다.
    /// 하나라도 살아 있으면 그 앱만 못 잡은 것이므로 그대로 둔다.
    /// </summary>
    private void TryFallbackToSystemLoopback()
    {
        lock (_gate)
        {
            if (_config is null || _forceSystemLoopback || UsingSystemLoopbackFallback) return;

            var appSources = _sources.Where(s => s.Key != EffectState.MicSourceKey).ToList();
            if (appSources.Count == 0 || appSources.Any(s => s.IsRunning)) return;

            App.LogError("프로세스 단위 캡처가 모두 실패해 시스템 전체 루프백으로 전환합니다.");
            var config = _config;
            _forceSystemLoopback = true;
            StartInternal(config);
        }

        RaiseStatusChanged();
    }

    private void StartOutput(AudioEngineConfig config)
    {
        var latency = config.Buffer switch
        {
            BufferMode.LowLatency => 5,
            BufferMode.Stability => 22,
            _ => 11,
        };
        _outputLatencyMs = latency;

        var cable = devices.FindCableInput();
        if (cable is null)
        {
            // CABLE Input 이 없으면 무음 클럭으로 체인을 돌려 미터·모니터링만 살린다.
            _clock = new SilentClock(_tap!, SampleRate, Channels);
            _clock.Start();
            SetStatus(AudioEngineStatus.NoOutputDevice, Loc.T("Str.Engine.CableMissing"));
            return;
        }

        var device = devices.GetDevice(cable.Id);
        if (device is null)
        {
            _clock = new SilentClock(_tap!, SampleRate, Channels);
            _clock.Start();
            SetStatus(AudioEngineStatus.NoOutputDevice, Loc.T("Str.Engine.CableOpenFailed"));
            return;
        }

        _output = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, latency);
        _output.Init(_tap!);
        _output.Play();
        SetStatus(AudioEngineStatus.Running, Loc.T("Str.Shell.SendingToCable"));
    }

    private void SetMonitoring(bool enabled, string? deviceId)
    {
        if (_tap is null) return;

        if (!enabled)
        {
            _tap.MonitorEnabled = false;
            DisposeMonitor();
            return;
        }

        // 이미 열려 있어도 「어떤 장치로」 가 바뀌었으면 다시 열어야 한다.
        // 안 그러면 헤드폰을 바꿔도 소리가 이전 장치로 계속 나간다.
        if (_monitorOut is not null)
        {
            if (string.Equals(_monitorDeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                _tap.MonitorEnabled = true;
                return;
            }
            DisposeMonitor();
        }

        try
        {
            var device = devices.GetDevice(deviceId) ?? devices.GetDefaultDevice(DataFlow.Render);
            if (device is null) return;

            _monitorBuffer = new BufferedWaveProvider(
                WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels))
            {
                BufferDuration = TimeSpan.FromMilliseconds(400),
                DiscardOnBufferOverflow = true,
                ReadFully = true,
            };

            _monitorOut = new WasapiOut(device, AudioClientShareMode.Shared, true, 30);
            _monitorOut.Init(_monitorBuffer);
            _monitorOut.Play();
            _monitorDeviceId = deviceId;

            _tap.MonitorBuffer = _monitorBuffer;
            _tap.MonitorEnabled = true;
        }
        catch (Exception ex)
        {
            App.LogError("모니터링 출력을 열지 못했습니다.", ex);
            DisposeMonitor();
            _tap.MonitorEnabled = false;
        }
    }

    private void DisposeMonitor()
    {
        if (_tap is not null) _tap.MonitorBuffer = null;
        try { _monitorOut?.Stop(); } catch { /* 무시 */ }
        _monitorOut?.Dispose();
        _monitorOut = null;
        _monitorBuffer = null;
        _monitorDeviceId = null;
    }

    private void StopInternal()
    {
        _clock?.Dispose();
        _clock = null;

        try { _output?.Stop(); } catch { /* 무시 */ }
        _output?.Dispose();
        _output = null;

        DisposeMonitor();

        foreach (var s in _sources) s.Dispose();
        _sources.Clear();
        _mic = null;

        Volatile.Write(ref _chains, []);
        _mixer = null;
        _master = null;
        _tap = null;

        SetStatus(AudioEngineStatus.Stopped, Loc.T("Str.Engine.Stopped"));
    }

    private void SetStatus(AudioEngineStatus status, string message)
    {
        Status = status;
        StatusMessage = message;
    }

    private void RaiseStatusChanged() => StatusChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        lock (_gate) StopInternal();
    }

    /// <summary>
    /// 출력 장치가 없을 때 체인을 실시간 페이스로 끌어당기는 대체 클럭.
    /// 읽은 샘플은 버린다 — 레벨 미터와 모니터링만 살리는 용도다.
    /// </summary>
    private sealed class SilentClock(ISampleProvider source, int sampleRate, int channels) : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private Thread? _thread;

        public void Start()
        {
            _thread = new Thread(Loop)
            {
                IsBackground = true,
                Name = "AudioEngineSilentClock",
            };
            _thread.Start();
        }

        private void Loop()
        {
            const int blockMs = 10;
            var blockSamples = sampleRate * channels * blockMs / 1000;
            var buffer = new float[blockSamples];
            var sw = Stopwatch.StartNew();
            long produced = 0;

            while (!_cts.IsCancellationRequested)
            {
                var due = produced * 1000.0 / (sampleRate * channels);
                var wait = (int)(due - sw.Elapsed.TotalMilliseconds);
                if (wait > 1) Thread.Sleep(Math.Min(wait, 50));

                try { source.Read(buffer, 0, blockSamples); }
                catch (Exception ex)
                {
                    App.LogError("무음 클럭에서 예외", ex);
                    return;
                }
                produced += blockSamples;
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            if (_thread is { IsAlive: true }) _thread.Join(500);
            _cts.Dispose();
        }
    }
}
