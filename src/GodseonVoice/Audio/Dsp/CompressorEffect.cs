using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 소프트 니(3 dB) 피크 컴프레서. 검출은 채널 최대값으로 링크해 스테레오 이미지를 유지한다.
/// 게인 리덕션을 dB 영역에서 attack/release 로 스무딩하고 마지막에 makeup gain 을 더한다.
/// </summary>
public sealed class CompressorEffect(ISampleProvider source, DspSettingsHolder settings)
    : EffectProvider(source, settings)
{
    private const double KneeDb = 3;

    private double _gainReductionDb;

    /// <summary>현재 게인 리덕션(dB, 0 이상). UI 표시에 쓸 수 있다.</summary>
    public double GainReductionDb => _gainReductionDb;

    protected override bool IsActive(DspSettings s) => s.Comp.Enabled;

    protected override void OnActivated() => _gainReductionDb = 0;

    protected override void Process(float[] buffer, int offset, int samples, DspSettings s)
    {
        var ch = Channels;
        var frames = samples / ch;

        var thresholdDb = s.Comp.ThresholdDb;
        var ratio = Math.Max(1, s.Comp.Ratio);
        var attack = TimeCoefficient(Math.Max(0.1, s.Comp.AttackMs), SampleRate);
        var release = TimeCoefficient(Math.Max(5, s.Comp.ReleaseMs), SampleRate);
        var makeup = DbToLinear(s.Comp.MakeupDb);

        for (var f = 0; f < frames; f++)
        {
            var baseIndex = offset + f * ch;

            var peak = 0.0;
            for (var c = 0; c < ch; c++)
            {
                var a = Math.Abs(buffer[baseIndex + c]);
                if (a > peak) peak = a;
            }

            var levelDb = LinearToDb(peak);
            var over = levelDb - thresholdDb;

            // 소프트 니
            double targetReduction;
            if (over <= -KneeDb / 2) targetReduction = 0;
            else if (over >= KneeDb / 2) targetReduction = over - over / ratio;
            else
            {
                var x = over + KneeDb / 2;
                var compressed = x * x / (2 * KneeDb) * (1 - 1 / ratio);
                targetReduction = compressed;
            }

            var coef = targetReduction > _gainReductionDb ? attack : release;
            _gainReductionDb = targetReduction + (_gainReductionDb - targetReduction) * coef;

            var gain = (float)(DbToLinear(-_gainReductionDb) * makeup);
            for (var c = 0; c < ch; c++) buffer[baseIndex + c] *= gain;
        }
    }
}
