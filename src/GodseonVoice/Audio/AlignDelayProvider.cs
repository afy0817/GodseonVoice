using System.Threading;
using NAudio.Wave;

namespace GodseonVoice.Audio;

/// <summary>
/// 소스 체인 끝에 붙는 순수 딜레이. 소스마다 켜진 이펙트가 달라 지연이 다른데,
/// 지연이 짧은 쪽에 부족한 만큼을 채워 넣어 모든 소스가 같은 시점에 믹서에 도착하게 한다.
/// (설정 › 오디오 › 「소스 간 지연 맞추기」 가 꺼져 있으면 지연 0 = 완전 통과.)
///
/// 지연 길이가 바뀌는 순간은 링 버퍼의 읽기 위치가 점프하는 것이다. 무음으로 페이드했다가 점프하면
/// 딱 소리는 없어지지만 지연 차이만큼(최대 42.7 ms)의 소리가 통째로 다시 나오거나 사라진다.
/// 그래서 구 위치와 신 위치를 <see cref="FadeMs"/> 동안 <b>동시에 읽어 크로스페이드</b>한다 —
/// 끊김 없이 넘어가고, 겹치는 구간도 무음 대신 두 소리가 섞여 지나간다.
///
/// 지연 변경은 사용자가 이펙트나 라우팅을 바꿀 때만 일어나므로 이 정도로 충분하다.
/// </summary>
public sealed class AlignDelayProvider : ISampleProvider
{
    /// <summary>보정할 수 있는 최대 지연. 위상 보코더가 42.7 ms 라 넉넉하게 잡았다.</summary>
    public const double MaxDelayMs = 200;

    private const double FadeMs = 12;

    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly float[] _ring;
    private readonly int _capacityFrames;
    private readonly int _fadeFrames;

    /// <summary>UI 스레드가 쓰고 오디오 스레드가 읽는 목표 지연(프레임).</summary>
    private int _targetFrames;

    private int _delayFrames;
    private int _writeFrame;

    /// <summary>크로스페이드 중이면 넘어갈 목표. 페이드 도중 목표가 또 바뀌어도 현재 페이드는 끝까지 간다.</summary>
    private int _fadeTo;
    private int _fadePos = -1;   // -1 = 페이드 중 아님

    public AlignDelayProvider(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        _sampleRate = source.WaveFormat.SampleRate;

        // 지연 0 일 때도 링을 거치므로 용량은 최대 지연 + 여유 1프레임.
        _capacityFrames = (int)(MaxDelayMs * 0.001 * _sampleRate) + 1;
        _ring = new float[_capacityFrames * _channels];
        _fadeFrames = Math.Max(1, (int)(FadeMs * 0.001 * _sampleRate));
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>현재 실제로 적용 중인 지연(ms). 하단 도크의 지연 표시에 합산된다.</summary>
    public double DelayMs => _delayFrames * 1000.0 / _sampleRate;

    /// <summary>목표 지연(ms). 넘긴 값이 최대치를 넘으면 잘린다.</summary>
    public void SetDelayMs(double ms)
    {
        var frames = (int)Math.Round(Math.Clamp(ms, 0, MaxDelayMs) * 0.001 * _sampleRate);
        Volatile.Write(ref _targetFrames, Math.Clamp(frames, 0, _capacityFrames - 1));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var read = _source.Read(buffer, offset, count);
        if (read <= 0) return read;

        var target = Volatile.Read(ref _targetFrames);
        var frames = read / _channels;

        // 지연도 0, 목표도 0, 페이드도 없으면 링만 채우고 입력을 그대로 둔다(가장 흔한 경로).
        if (_delayFrames == 0 && target == 0 && _fadePos < 0)
        {
            for (var f = 0; f < frames; f++)
            {
                var src = offset + f * _channels;
                var w = _writeFrame * _channels;
                for (var c = 0; c < _channels; c++) _ring[w + c] = buffer[src + c];
                if (++_writeFrame >= _capacityFrames) _writeFrame = 0;
            }
            return read;
        }

        for (var f = 0; f < frames; f++)
        {
            var src = offset + f * _channels;

            // ① 쓰기: 들어온 샘플을 링에 남긴다.
            var w = _writeFrame * _channels;
            for (var c = 0; c < _channels; c++) _ring[w + c] = buffer[src + c];

            // ② 목표가 달라졌으면 크로스페이드를 시작한다(진행 중이면 끝까지 간 뒤 다음 프레임에서).
            if (_fadePos < 0 && _delayFrames != target)
            {
                _fadeTo = target;
                _fadePos = 0;
            }

            // ③ 읽기. 지연 0 이면 방금 쓴 프레임이라 원음 그대로다.
            if (_fadePos < 0)
            {
                var r = ReadIndex(_delayFrames);
                for (var c = 0; c < _channels; c++) buffer[src + c] = _ring[r + c];
            }
            else
            {
                // 구 위치 → 신 위치로 선형 크로스페이드. 무음 구간이 없어 끊기지 않는다.
                var t = (float)_fadePos / _fadeFrames;
                var rOld = ReadIndex(_delayFrames);
                var rNew = ReadIndex(_fadeTo);
                for (var c = 0; c < _channels; c++)
                    buffer[src + c] = _ring[rOld + c] * (1f - t) + _ring[rNew + c] * t;

                if (++_fadePos >= _fadeFrames)
                {
                    _delayFrames = _fadeTo;
                    _fadePos = -1;
                }
            }

            if (++_writeFrame >= _capacityFrames) _writeFrame = 0;
        }

        return read;
    }

    /// <summary><paramref name="delayFrames"/> 만큼 뒤처진 프레임의 링 인덱스(샘플 단위).</summary>
    private int ReadIndex(int delayFrames)
    {
        var frame = _writeFrame - delayFrames;
        if (frame < 0) frame += _capacityFrames;
        return frame * _channels;
    }
}
