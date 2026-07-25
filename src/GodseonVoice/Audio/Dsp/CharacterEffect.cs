using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 공통 보이스 엔진의 「음색 가공」 부분 — 피치/포먼트를 뺀 나머지.
/// · Distortion / Grit  : tanh 소프트 클립으로 배음을 거칠게
/// · Sub-octave         : 한 옥타브 아래 레이어(옥타브 분주)로 저역 보강
/// · 재미 이펙트         : 로봇(Ring Modulation) · 라디오(밴드패스 + 크래클) · 헬륨(피치 단계에서 처리)
/// · Bit Crush          : 비트 수를 줄여 디지털 잡음
/// </summary>
public sealed class CharacterEffect : EffectProvider
{
    private const double RadioLowHz = 300;
    private const double RadioHighHz = 3400;

    private readonly Biquad[] _radioHp;
    private readonly Biquad[] _radioLp;
    private readonly double[] _ringPhase;
    private readonly float[] _subState;
    private readonly int[] _subSign;
    private readonly float[] _prevSample;
    private readonly Random _noise = new(20260725);
    private bool _radioConfigured;

    public CharacterEffect(ISampleProvider source, DspSettingsHolder settings) : base(source, settings)
    {
        var ch = Channels;
        _radioHp = new Biquad[ch];
        _radioLp = new Biquad[ch];
        for (var c = 0; c < ch; c++)
        {
            _radioHp[c] = new Biquad();
            _radioLp[c] = new Biquad();
        }
        _ringPhase = new double[ch];
        _subState = new float[ch];
        _subSign = new int[ch];
        _prevSample = new float[ch];
        for (var c = 0; c < ch; c++) _subSign[c] = 1;
    }

    protected override bool IsActive(DspSettings s) => s.Character.Enabled;

    protected override void OnActivated()
    {
        Array.Clear(_subState);
        Array.Clear(_prevSample);
        Array.Clear(_ringPhase);
        foreach (var b in _radioHp) b.Reset();
        foreach (var b in _radioLp) b.Reset();
    }

    protected override void Process(float[] buffer, int offset, int samples, DspSettings s)
    {
        var ch = Channels;
        var frames = samples / ch;
        var cfg = s.Character;

        var grit = cfg.Grit / 100.0;
        var sub = cfg.SubOctave / 100.0;
        var crackle = cfg.Fun == FunMode.None ? 0 : cfg.Crackle / 100.0;
        var crush = cfg.Fun == FunMode.None ? 0 : cfg.BitCrush / 100.0;
        var ring = cfg.Fun == FunMode.Robot ? 1.0 : 0.0;
        var radio = cfg.Fun == FunMode.Radio;

        if (radio && !_radioConfigured)
        {
            for (var c = 0; c < ch; c++)
            {
                _radioHp[c].SetHighPass(RadioLowHz, SampleRate, 0.8);
                _radioLp[c].SetLowPass(RadioHighHz, SampleRate, 0.8);
            }
            _radioConfigured = true;
        }
        if (!radio) _radioConfigured = false;

        // 비트 크러시 단계 수: 16bit → 4bit
        var bits = crush > 0 ? 16 - (int)(12 * crush) : 16;
        var levels = Math.Pow(2, bits - 1);

        var ringInc = 2 * Math.PI * cfg.RingHz / SampleRate;
        var driveGain = 1 + grit * 12;
        var gritMakeup = 1.0 / (1 + grit * 2.2);

        for (var f = 0; f < frames; f++)
        {
            var baseIndex = offset + f * ch;

            for (var c = 0; c < ch; c++)
            {
                var v = buffer[baseIndex + c];

                // 서브 옥타브: 입력의 영교차마다 부호를 뒤집어 절반 주파수를 만든다
                if (sub > 0.001)
                {
                    if (_prevSample[c] <= 0 && v > 0) _subSign[c] = -_subSign[c];
                    _prevSample[c] = v;
                    var subRaw = Math.Abs(v) * _subSign[c];
                    // 저역만 남기도록 살짝 적분
                    _subState[c] = (float)(_subState[c] * 0.85 + subRaw * 0.15);
                    v += (float)(_subState[c] * sub * 1.6);
                }

                // Grit: tanh 소프트 클립
                if (grit > 0.001)
                    v = (float)(Math.Tanh(v * driveGain) * gritMakeup);

                if (ring > 0)
                {
                    var mod = Math.Sin(_ringPhase[c]);
                    _ringPhase[c] += ringInc;
                    if (_ringPhase[c] > 2 * Math.PI) _ringPhase[c] -= 2 * Math.PI;
                    v = (float)(v * (0.25 + 0.75 * mod));
                }

                if (radio)
                {
                    v = _radioHp[c].Process(v);
                    v = _radioLp[c].Process(v);
                    v *= 1.4f;
                }

                if (crush > 0.001)
                    v = (float)(Math.Round(v * levels) / levels);

                if (crackle > 0.001)
                {
                    // 드문 임펄스 + 미세한 히스
                    if (_noise.NextDouble() < crackle * 0.004)
                        v += (float)((_noise.NextDouble() - 0.5) * crackle * 1.2);
                    v += (float)((_noise.NextDouble() - 0.5) * crackle * 0.02);
                }

                buffer[baseIndex + c] = Math.Clamp(v, -1.5f, 1.5f);
            }
        }
    }
}
