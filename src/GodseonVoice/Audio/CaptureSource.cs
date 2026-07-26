using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GodseonVoice.Audio;

/// <summary>
/// 캡처 장치 하나(마이크 또는 앱 루프백)를 내부 포맷(float, 지정 샘플레이트·채널)으로 맞춰 주는 소스.
///
/// 캡처는 푸시(DataAvailable), 믹싱은 풀(Read) 이라 사이에 링 버퍼를 둔다.
/// 두 클럭이 완전히 같지는 않아 버퍼가 서서히 늘거나 마르므로,
/// 목표치를 넘으면 오래된 샘플을 버려(<see cref="TrimLatency"/>) 지연이 누적되지 않게 한다.
/// </summary>
public sealed class CaptureSource : IDisposable
{
    /// <summary>링 버퍼가 이 길이를 넘으면 초과분을 버린다.</summary>
    private const int MaxBufferedMs = 120;
    private const int TrimTargetMs = 50;

    private readonly IWaveIn _capture;
    private readonly BufferedWaveProvider _buffer;
    private readonly ISampleProvider _pipeline;
    private float[] _scratch = [];
    private float[] _trash = [];

    private volatile bool _running;
    private float _peak;

    private readonly string _slotPost;

    public CaptureSource(string key, IWaveIn capture, int targetSampleRate, int targetChannels)
    {
        Key = key;
        _capture = capture;
        _slotPost = "post:" + key;

        _buffer = new BufferedWaveProvider(capture.WaveFormat)
        {
            BufferDuration = TimeSpan.FromMilliseconds(400),
            DiscardOnBufferOverflow = true,
            ReadFully = true,
        };

        ISampleProvider p = _buffer.ToSampleProvider();
        // 진단 프로브: cap = 장치 원본(포맷 변환 직후), in = 리샘플·채널 변환 뒤(이펙트 전).
        if (AudioDiagnostics.Enabled) p = new MeterProbeProvider(p, "cap:" + key);
        if (p.WaveFormat.Channels > 2) p = new MultiChannelToStereoProvider(p);
        if (p.WaveFormat.SampleRate != targetSampleRate) p = new WdlResamplingSampleProvider(p, targetSampleRate);
        if (p.WaveFormat.Channels == 1 && targetChannels == 2) p = new MonoToStereoSampleProvider(p);
        else if (p.WaveFormat.Channels == 2 && targetChannels == 1) p = new StereoToMonoSampleProvider(p);
        if (AudioDiagnostics.Enabled) p = new MeterProbeProvider(p, "in:" + key);
        _pipeline = p;
        Input = new InputProvider(this);

        _capture.DataAvailable += OnDataAvailable;
        _capture.RecordingStopped += OnRecordingStopped;
    }

    public string Key { get; }

    /// <summary>
    /// 앱 소스면 캡처 대상 프로세스 id, 마이크·시스템 루프백이면 0.
    /// <see cref="Key"/>(exe 이름)는 「적용 대상」과 함께 설정에 저장돼야 해서 이름을 유지하는데,
    /// 같은 이름의 프로세스가 둘일 수 있으므로 볼륨·뮤트를 짝지을 때는 이 값을 쓴다.
    /// </summary>
    public int ProcessId { get; init; }

    /// <summary>
    /// 이 소스의 이펙트 체인 입력. Read 할 때 링 버퍼 지연 보정과 피크 측정을 함께 한다.
    /// 볼륨·뮤트는 여기서 적용하지 않는다 — 이펙트를 거친 뒤 <see cref="MixInto"/> 에서 곱한다.
    /// </summary>
    public ISampleProvider Input { get; }

    /// <summary>
    /// 이 소스에 걸린 이펙트 체인의 끝. null 이면 <see cref="Input"/> 을 그대로 믹스한다
    /// (「적용 대상」에서 이 소스를 아무 카드도 고르지 않았을 때는 체인이 통과 모드로 돌아간다).
    /// </summary>
    public ISampleProvider? Effects { get; set; }

    /// <summary>0~1 선형 게인.</summary>
    public volatile float Volume = 1f;

    public volatile bool Muted;

    /// <summary>믹스에 포함할지 여부(라우팅 체크박스).</summary>
    public volatile bool Included = true;

    /// <summary>캡처가 실패해 멈춘 경우의 사유. 정상이면 null.</summary>
    public string? Error { get; private set; }

    /// <summary>
    /// 캡처가 예외로 죽었을 때. <b>캡처 스레드에서</b> 발생하므로 핸들러는 오래 걸리는 일을 하면 안 된다.
    /// 프로세스 단위 루프백은 활성화가 캡처 스레드에서 일어나 <see cref="Start"/> 가 성공해도
    /// 나중에 실패할 수 있어서, 폴백 판단은 이 이벤트로만 할 수 있다.
    /// </summary>
    public event Action<CaptureSource, Exception>? Failed;

    public bool IsRunning => _running;

    /// <summary>마지막으로 읽은 블록의 피크(볼륨 적용 전, 0~1). 미터 표시용.</summary>
    public float Peak => _peak;

    public void Start()
    {
        try
        {
            _capture.StartRecording();
            _running = true;
            Error = null;
        }
        catch (Exception ex)
        {
            _running = false;
            Error = ex.Message;
            App.LogError($"캡처를 시작하지 못했습니다: {Key}", ex);
            Failed?.Invoke(this, ex);
        }
    }

    public void Stop()
    {
        _running = false;
        try { _capture.StopRecording(); }
        catch (Exception ex) { App.LogError($"캡처를 정지하지 못했습니다: {Key}", ex); }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded > 0) _buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        _running = false;
        if (e.Exception is not null)
        {
            Error = e.Exception.Message;
            App.LogError($"캡처가 예외로 중단되었습니다: {Key}", e.Exception);
            Failed?.Invoke(this, e.Exception);
        }
    }

    /// <summary>
    /// 이펙트를 거친 샘플을 <paramref name="destination"/> 에 더한다(믹싱).
    /// 뮤트/미포함 상태여도 계속 읽어서 버퍼를 비워야 지연이 쌓이지 않는다.
    /// </summary>
    public void MixInto(float[] destination, int offset, int count)
    {
        if (_scratch.Length < count) _scratch = new float[count];

        var read = (Effects ?? Input).Read(_scratch, 0, count);
        if (read <= 0) return;

        // 진단: 이펙트 체인 + 지연 보정을 거친 뒤, 볼륨을 곱하기 전.
        // 체크가 풀렸거나 뮤트된 소스도 기록한다 — 믹스에 안 들어가는 소스가
        // 신호를 들고 있는지(유령 소스) 보는 것이 목적이라서다.
        if (AudioDiagnostics.Enabled) AudioDiagnostics.Report(_slotPost, _scratch, 0, read);

        if (!Included || Muted) return;

        var gain = Volume;
        if (gain <= 0.0001f) return;

        for (var i = 0; i < read; i++)
            destination[offset + i] += _scratch[i] * gain;
    }

    /// <summary>변환 파이프라인 + 지연 보정 + 피크 측정. 이펙트 체인이 이걸 감싼다.</summary>
    private sealed class InputProvider(CaptureSource owner) : ISampleProvider
    {
        public WaveFormat WaveFormat => owner._pipeline.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            owner.TrimLatency();
            var read = owner._pipeline.Read(buffer, offset, count);
            owner.MeasurePeak(buffer, offset, read);
            return read;
        }
    }

    /// <summary>미터용 피크. 이펙트 전 값이라 「입력 · 마이크」 미터가 실제 마이크 레벨을 그대로 보여 준다.</summary>
    private void MeasurePeak(float[] buffer, int offset, int read)
    {
        if (read <= 0)
        {
            _peak = 0;
            return;
        }

        // 드라이버가 비정상 샘플을 주는 경우가 있다. ∞ 를 한 번 담으면 아래 감쇠식으로는
        // 되돌아오지 못해 미터가 굳으므로 여기서 걸러 낸다(신호 자체는 이펙트 단계와 출력 탭이 정리한다).
        var peak = 0f;
        for (var i = 0; i < read; i++)
        {
            var a = Math.Abs(buffer[offset + i]);
            if (float.IsFinite(a) && a > peak) peak = a;
        }
        // 미터는 살짝 감쇠시켜 깜빡임을 줄인다(피크 홀드는 상위에서 처리).
        _peak = peak > _peak ? peak : _peak * 0.7f + peak * 0.3f;
    }

    /// <summary>진단용 — 캡처 링 버퍼에 쌓여 있는 길이(ms). 쓰기 스레드에서 읽는다.</summary>
    public double BufferedMs => _buffer.BufferedDuration.TotalMilliseconds;

    /// <summary>링 버퍼가 너무 길어지면 오래된 샘플을 버려 지연을 되돌린다.</summary>
    private void TrimLatency()
    {
        var buffered = _buffer.BufferedDuration.TotalMilliseconds;
        if (buffered <= MaxBufferedMs) return;

        var excessMs = buffered - TrimTargetMs;
        var format = _pipeline.WaveFormat;
        var samplesToDrop = (int)(excessMs * 0.001 * format.SampleRate) * format.Channels;
        if (samplesToDrop <= 0) return;

        AudioDiagnostics.Count("trim:" + Key, samplesToDrop);

        if (_trash.Length < 4096) _trash = new float[4096];
        while (samplesToDrop > 0)
        {
            var chunk = Math.Min(samplesToDrop, _trash.Length);
            var read = _pipeline.Read(_trash, 0, chunk);
            if (read <= 0) break;
            samplesToDrop -= read;
        }
    }

    public void Dispose()
    {
        Failed = null;
        _capture.DataAvailable -= OnDataAvailable;
        _capture.RecordingStopped -= OnRecordingStopped;
        try { _capture.StopRecording(); } catch { /* 무시 */ }
        _capture.Dispose();
    }
}
