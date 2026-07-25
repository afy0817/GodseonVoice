using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 최종 안전장치. 2ms 룩어헤드로 피크를 미리 보고 게인을 내려 ceiling 을 절대 넘기지 않는다.
/// 상대방에게 튀는 피크를 막는 것이 목적이라 attack 은 즉시, release 만 파라미터로 받는다.
/// </summary>
public sealed class LimiterEffect : EffectProvider
{
    private const double LookaheadMs = 2.0;

    private readonly float[] _delay;
    private readonly int _lookaheadFrames;
    private int _writeIndex;
    private double _gain = 1;

    public LimiterEffect(ISampleProvider source, DspSettingsHolder settings) : base(source, settings)
    {
        _lookaheadFrames = Math.Max(1, (int)(LookaheadMs * 0.001 * SampleRate));
        _delay = new float[_lookaheadFrames * Channels];
    }

    public override double LatencyMs => LookaheadMs;

    protected override bool IsActive(DspSettings s) => s.Limiter.Enabled;

    protected override void OnActivated()
    {
        Array.Clear(_delay);
        _writeIndex = 0;
        _gain = 1;
    }

    protected override void Process(float[] buffer, int offset, int samples, DspSettings s)
    {
        var ch = Channels;
        var frames = samples / ch;

        var ceiling = DbToLinear(s.Limiter.CeilingDb);
        var release = TimeCoefficient(Math.Max(5, s.Limiter.ReleaseMs), SampleRate);

        for (var f = 0; f < frames; f++)
        {
            var baseIndex = offset + f * ch;

            var peak = 0.0;
            for (var c = 0; c < ch; c++)
            {
                var a = Math.Abs(buffer[baseIndex + c]);
                if (a > peak) peak = a;
            }

            var target = peak > ceiling ? ceiling / peak : 1.0;
            // 내려갈 때는 즉시, 올라갈 때만 release 로 천천히
            _gain = target < _gain ? target : target + (_gain - target) * release;

            var slot = _writeIndex * ch;
            for (var c = 0; c < ch; c++)
            {
                var delayed = _delay[slot + c];
                _delay[slot + c] = buffer[baseIndex + c];

                var v = delayed * (float)_gain;
                // 룩어헤드로도 못 잡은 잔여 피크는 하드 클립으로 막는다.
                if (v > ceiling) v = (float)ceiling;
                else if (v < -ceiling) v = (float)-ceiling;
                buffer[baseIndex + c] = v;
            }

            _writeIndex = (_writeIndex + 1) % _lookaheadFrames;
        }
    }
}
