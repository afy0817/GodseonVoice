using System.Threading;
using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>파라미터 스냅샷을 오디오 스레드에 원자적으로 전달하는 상자.</summary>
public sealed class DspSettingsHolder
{
    private DspSettings _current = DspSettings.Bypass;

    public DspSettings Current => Volatile.Read(ref _current);

    public void Set(DspSettings settings) => Volatile.Write(ref _current, settings);
}

/// <summary>
/// 이펙트 체인의 한 단계. ISampleProvider 데코레이터라서 생성 순서가 곧 처리 순서다.
/// 각 이펙트는 독립 클래스이고, 파라미터·On/Off 는 <see cref="DspSettingsHolder"/> 를 통해
/// 오디오 스레드를 멈추지 않고 런타임에 바뀐다.
/// </summary>
public abstract class EffectProvider(ISampleProvider source, DspSettingsHolder settings) : ISampleProvider
{
    protected ISampleProvider Source { get; } = source;
    protected DspSettingsHolder Settings { get; } = settings;

    protected int Channels => Source.WaveFormat.Channels;
    protected int SampleRate => Source.WaveFormat.SampleRate;

    public WaveFormat WaveFormat => Source.WaveFormat;

    /// <summary>이 단계가 더하는 지연(ms). 기본 0.</summary>
    public virtual double LatencyMs => 0;

    /// <summary>
    /// 끄라는 신호가 왔는데도 아직 <see cref="Process"/> 를 계속 불러야 하는지(크로스페이드 꼬리).
    /// 지연이 있는 단계는 그냥 끊으면 시간축이 지연만큼 튀어 딱 소리가 나므로,
    /// 자기 출력을 원음으로 서서히 넘기는 동안 true 를 돌려준다.
    ///
    /// <see cref="IsActive"/> 대신 별도 훅인 이유: 「이펙트 전체」 스위치(<c>s.EffectsOn</c>)로 꺼질 때도
    /// 똑같이 튀는데, 그 게이트는 <see cref="IsActive"/> 안에서 뚫을 수 없다.
    /// </summary>
    protected virtual bool NeedsTail => false;

    private bool _wasActive;

    public int Read(float[] buffer, int offset, int count)
    {
        var read = Source.Read(buffer, offset, count);
        if (read <= 0) return read;

        var s = Settings.Current;
        var active = (s.EffectsOn && IsActive(s)) || NeedsTail;

        if (active)
        {
            if (!_wasActive) OnActivated();
            Process(buffer, offset, read, s);
        }
        else if (_wasActive)
        {
            OnDeactivated();
        }

        _wasActive = active;
        return read;
    }

    protected abstract bool IsActive(DspSettings s);

    protected abstract void Process(float[] buffer, int offset, int samples, DspSettings s);

    /// <summary>꺼져 있다가 켜질 때 호출된다(내부 상태 초기화용).</summary>
    protected virtual void OnActivated() { }

    protected virtual void OnDeactivated() { }

    protected static double DbToLinear(double db) => Math.Pow(10, db / 20);

    protected static double LinearToDb(double linear) => 20 * Math.Log10(Math.Max(linear, 1e-9));

    /// <summary>시간 상수(ms) → 1차 스무딩 계수.</summary>
    protected static double TimeCoefficient(double ms, int sampleRate)
        => ms <= 0 ? 0 : Math.Exp(-1.0 / (ms * 0.001 * sampleRate));
}
