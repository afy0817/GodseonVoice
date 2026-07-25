using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 노이즈 게이트. 설정 레벨보다 작은 소리를 닫아 팬 소음·키보드 소리가 뒤쪽 에코에 실리지 않게 한다.
/// 검출은 채널 최대값으로 하고 게인은 모든 채널에 같은 값을 적용한다(스테레오 이미지 유지).
/// 열림/닫힘 임계에 6 dB 히스테리시스와 25ms 홀드를 둬 말 끝이 덜덜거리지 않게 한다.
/// </summary>
public sealed class NoiseGateEffect(ISampleProvider source, DspSettingsHolder settings)
    : EffectProvider(source, settings)
{
    private const double HysteresisDb = 6;
    private const double HoldMs = 25;

    private double _envelope;
    private double _gain = 1;
    private bool _open;
    private int _holdCounter;

    protected override bool IsActive(DspSettings s) => s.Gate.Enabled;

    protected override void OnActivated()
    {
        _envelope = 0;
        _gain = 1;
        _open = true;
        _holdCounter = 0;
    }

    protected override void Process(float[] buffer, int offset, int samples, DspSettings s)
    {
        var ch = Channels;
        var frames = samples / ch;

        var openThreshold = DbToLinear(s.Gate.ThresholdDb);
        var closeThreshold = DbToLinear(s.Gate.ThresholdDb - HysteresisDb);
        var attack = TimeCoefficient(Math.Max(0.5, s.Gate.AttackMs), SampleRate);
        var release = TimeCoefficient(Math.Max(5, s.Gate.ReleaseMs), SampleRate);
        var detectorRelease = TimeCoefficient(30, SampleRate);
        var holdFrames = (int)(HoldMs * 0.001 * SampleRate);

        for (var f = 0; f < frames; f++)
        {
            var baseIndex = offset + f * ch;

            var peak = 0.0;
            for (var c = 0; c < ch; c++)
            {
                var a = Math.Abs(buffer[baseIndex + c]);
                if (a > peak) peak = a;
            }

            // 검출기: 즉시 올라가고 천천히 내려간다
            _envelope = peak > _envelope ? peak : _envelope * detectorRelease + peak * (1 - detectorRelease);

            if (_open)
            {
                if (_envelope < closeThreshold)
                {
                    if (++_holdCounter > holdFrames) _open = false;
                }
                else _holdCounter = 0;
            }
            else if (_envelope > openThreshold)
            {
                _open = true;
                _holdCounter = 0;
            }

            var target = _open ? 1.0 : 0.0;
            var coef = target > _gain ? attack : release;
            _gain = target + (_gain - target) * coef;

            var g = (float)_gain;
            for (var c = 0; c < ch; c++) buffer[baseIndex + c] *= g;
        }
    }
}
