using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 노래방 이펙트 — 딜레이(에코) + 잔향(리버브).
/// 딜레이 피드백 경로에 1-pole 로우패스를 넣어 반복될수록 고음이 깎이게 하고(Damping),
/// 그 결과를 Freeverb 에 흘려 공간감을 만든다. 최종 출력은 Wet / Dry 비율로 섞는다.
/// </summary>
public sealed class EchoReverbEffect : EffectProvider
{
    private const double MaxDelayMs = 800;

    private readonly float[][] _delayLines;
    private readonly float[] _dampState;
    private readonly Freeverb[] _reverbs;
    private readonly int _maxDelaySamples;
    private int _writeIndex;
    private double _currentDelaySamples;

    public EchoReverbEffect(ISampleProvider source, DspSettingsHolder settings) : base(source, settings)
    {
        var ch = Channels;
        _maxDelaySamples = (int)(MaxDelayMs * 0.001 * SampleRate) + 2;
        _delayLines = new float[ch][];
        _reverbs = new Freeverb[ch];
        _dampState = new float[ch];
        for (var c = 0; c < ch; c++)
        {
            _delayLines[c] = new float[_maxDelaySamples];
            _reverbs[c] = new Freeverb(SampleRate, c);
        }
        _currentDelaySamples = 320 * 0.001 * SampleRate;
    }

    protected override bool IsActive(DspSettings s) => s.Echo.Enabled && s.Echo.Wet > 0.5;

    protected override void OnActivated()
    {
        foreach (var line in _delayLines) Array.Clear(line);
        foreach (var r in _reverbs) r.Reset();
        Array.Clear(_dampState);
        _writeIndex = 0;
    }

    protected override void Process(float[] buffer, int offset, int samples, DspSettings s)
    {
        var ch = Channels;
        var frames = samples / ch;

        var targetDelay = Math.Clamp(s.Echo.DelayMs, 1, MaxDelayMs) * 0.001 * SampleRate;
        var feedback = (float)Math.Clamp(s.Echo.Feedback / 100.0, 0, 0.9);
        var room = (float)Math.Clamp(s.Echo.ReverbAmount / 100.0, 0, 1);
        var wet = (float)Math.Clamp(s.Echo.Wet / 100.0, 0, 1);
        var damp = (float)Math.Clamp(s.Echo.Damping / 100.0, 0, 0.95);
        var reverbMix = room;

        // 딜레이 타임을 급격히 바꾸면 뚝 끊기므로 프레임마다 조금씩 따라가게 한다.
        var glide = 1.0 / (0.05 * SampleRate);

        for (var f = 0; f < frames; f++)
        {
            var baseIndex = offset + f * ch;

            var diff = targetDelay - _currentDelaySamples;
            _currentDelaySamples += Math.Clamp(diff, -glide * _maxDelaySamples, glide * _maxDelaySamples);

            var delaySamples = (int)Math.Clamp(_currentDelaySamples, 1, _maxDelaySamples - 1);
            var readIndex = _writeIndex - delaySamples;
            if (readIndex < 0) readIndex += _maxDelaySamples;

            for (var c = 0; c < ch; c++)
            {
                var dry = buffer[baseIndex + c];
                var line = _delayLines[c];

                var echo = line[readIndex];

                // 피드백 경로 damping (1-pole LPF)
                _dampState[c] = echo * (1 - damp) + _dampState[c] * damp;
                line[_writeIndex] = dry + _dampState[c] * feedback;

                var reverb = _reverbs[c].Process(dry + echo * 0.5f, room, damp);

                var wetSignal = echo * (1 - reverbMix * 0.5f) + reverb * reverbMix;
                buffer[baseIndex + c] = dry * (1 - wet) + wetSignal * wet;
            }

            _writeIndex++;
            if (_writeIndex >= _maxDelaySamples) _writeIndex = 0;
        }
    }
}
