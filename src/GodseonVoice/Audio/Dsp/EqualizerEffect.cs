using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 3-band EQ (Low shelf 200Hz · Mid peaking 1.2kHz · High shelf 5kHz) + Low-cut(High-pass).
/// 계수는 파라미터가 실제로 바뀔 때만 다시 계산한다.
/// </summary>
public sealed class EqualizerEffect : EffectProvider
{
    private const double LowFreq = 200;
    private const double MidFreq = 1200;
    private const double HighFreq = 5000;

    private readonly Biquad[] _low;
    private readonly Biquad[] _mid;
    private readonly Biquad[] _high;
    private readonly Biquad[] _hpf;

    private double _cachedLow = double.NaN;
    private double _cachedMid = double.NaN;
    private double _cachedHigh = double.NaN;
    private double _cachedHpf = double.NaN;

    public EqualizerEffect(ISampleProvider source, DspSettingsHolder settings) : base(source, settings)
    {
        var ch = Channels;
        _low = Create(ch);
        _mid = Create(ch);
        _high = Create(ch);
        _hpf = Create(ch);
    }

    private static Biquad[] Create(int channels)
    {
        var arr = new Biquad[channels];
        for (var i = 0; i < channels; i++) arr[i] = new Biquad();
        return arr;
    }

    protected override bool IsActive(DspSettings s) => s.Eq.Enabled;

    protected override void OnActivated()
    {
        foreach (var b in _low) b.Reset();
        foreach (var b in _mid) b.Reset();
        foreach (var b in _high) b.Reset();
        foreach (var b in _hpf) b.Reset();
    }

    protected override void Process(float[] buffer, int offset, int samples, DspSettings s)
    {
        var ch = Channels;
        UpdateCoefficients(s.Eq);

        var useLow = Math.Abs(s.Eq.LowDb) > 0.01;
        var useMid = Math.Abs(s.Eq.MidDb) > 0.01;
        var useHigh = Math.Abs(s.Eq.HighDb) > 0.01;
        var useHpf = s.Eq.HighPassHz > 20.5;

        for (var i = 0; i < samples; i++)
        {
            var c = i % ch;
            var v = buffer[offset + i];
            if (useHpf) v = _hpf[c].Process(v);
            if (useLow) v = _low[c].Process(v);
            if (useMid) v = _mid[c].Process(v);
            if (useHigh) v = _high[c].Process(v);
            buffer[offset + i] = v;
        }
    }

    private void UpdateCoefficients(EqSettings eq)
    {
        if (!_cachedLow.Equals(eq.LowDb))
        {
            foreach (var b in _low) b.SetLowShelf(LowFreq, SampleRate, eq.LowDb);
            _cachedLow = eq.LowDb;
        }
        if (!_cachedMid.Equals(eq.MidDb))
        {
            foreach (var b in _mid) b.SetPeaking(MidFreq, SampleRate, eq.MidDb);
            _cachedMid = eq.MidDb;
        }
        if (!_cachedHigh.Equals(eq.HighDb))
        {
            foreach (var b in _high) b.SetHighShelf(HighFreq, SampleRate, eq.HighDb);
            _cachedHigh = eq.HighDb;
        }
        if (!_cachedHpf.Equals(eq.HighPassHz))
        {
            foreach (var b in _hpf) b.SetHighPass(eq.HighPassHz, SampleRate);
            _cachedHpf = eq.HighPassHz;
        }
    }
}
