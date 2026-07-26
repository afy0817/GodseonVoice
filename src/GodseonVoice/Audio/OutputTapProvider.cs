using NAudio.Wave;

namespace GodseonVoice.Audio;

/// <summary>
/// 체인 마지막에 붙어 (1) 출력 레벨·클립을 재고 (2) 모니터링 버퍼로 복사하는 계측 단계.
/// 레벨 값은 오디오 스레드에서 계산해 두고 UI 는 타이머로 읽어 간다.
/// </summary>
public sealed class OutputTapProvider(ISampleProvider source) : ISampleProvider
{
    private byte[] _monitorBytes = [];
    private float _peak;
    private int _clipHoldFrames;

    public WaveFormat WaveFormat => source.WaveFormat;

    /// <summary>모니터링 대상 버퍼(없으면 복사하지 않는다).</summary>
    public BufferedWaveProvider? MonitorBuffer { get; set; }

    public bool MonitorEnabled { get; set; }

    /// <summary>0~1 선형 모니터 볼륨.</summary>
    public float MonitorVolume { get; set; } = 0.55f;

    /// <summary>마지막 블록 피크(0~1).</summary>
    public float Peak => _peak;

    /// <summary>최근에 0 dBFS 를 찍었는지(약 1.5초 홀드).</summary>
    public bool Clipping => _clipHoldFrames > 0;

    public int Read(float[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, count);
        if (read <= 0) return read;

        // 최종 안전망. 여기까지 온 NaN · ±∞ 는 장치로 내보내지 않고 무음으로 바꾼다.
        // 피크에 ∞ 가 한 번 들어가면 아래 감쇠식(∞ > ∞ = false, ∞*0.75 = ∞)으로는 영영 못 내려와
        // 미터가 가득 찬 채로 굳는다 — 엔진을 다시 시작하기 전까지.
        var peak = 0f;
        var fixedCount = 0;
        for (var i = 0; i < read; i++)
        {
            var v = buffer[offset + i];
            if (!float.IsFinite(v))
            {
                v = 0;
                buffer[offset + i] = 0;
                fixedCount++;
            }

            var a = Math.Abs(v);
            if (a > peak) peak = a;
        }
        _peak = peak > _peak ? peak : _peak * 0.75f + peak * 0.25f;

        // 진단: 장치로 나가는 최종 값.
        if (AudioDiagnostics.Enabled)
        {
            AudioDiagnostics.Peak("out", peak);
            if (fixedCount > 0) AudioDiagnostics.Count("out.nanFixed", fixedCount);
        }

        if (peak >= 0.999f) _clipHoldFrames = WaveFormat.SampleRate * 3 / 2;
        else if (_clipHoldFrames > 0) _clipHoldFrames = Math.Max(0, _clipHoldFrames - read / WaveFormat.Channels);

        var monitor = MonitorBuffer;
        if (MonitorEnabled && monitor is not null)
        {
            var bytes = read * 4;
            if (_monitorBytes.Length < bytes) _monitorBytes = new byte[bytes];

            var volume = MonitorVolume;
            for (var i = 0; i < read; i++)
            {
                var v = buffer[offset + i] * volume;
                var bits = BitConverter.SingleToInt32Bits(v);
                var b = i * 4;
                _monitorBytes[b] = (byte)bits;
                _monitorBytes[b + 1] = (byte)(bits >> 8);
                _monitorBytes[b + 2] = (byte)(bits >> 16);
                _monitorBytes[b + 3] = (byte)(bits >> 24);
            }
            monitor.AddSamples(_monitorBytes, 0, bytes);
        }

        return read;
    }
}
