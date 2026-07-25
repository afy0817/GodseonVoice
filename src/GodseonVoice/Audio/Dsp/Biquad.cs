namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// RBJ Audio-EQ-Cookbook 형태의 2차 IIR 필터. 채널마다 하나씩 둔다(상태가 있으므로 공유 금지).
/// </summary>
public sealed class Biquad
{
    private double _a0 = 1, _a1, _a2, _b0 = 1, _b1, _b2;
    private double _x1, _x2, _y1, _y2;

    public void Reset() => _x1 = _x2 = _y1 = _y2 = 0;

    public float Process(float input)
    {
        var x = input;
        var y = (_b0 / _a0) * x + (_b1 / _a0) * _x1 + (_b2 / _a0) * _x2
                - (_a1 / _a0) * _y1 - (_a2 / _a0) * _y2;
        _x2 = _x1; _x1 = x;
        _y2 = _y1; _y1 = y;
        return (float)y;
    }

    public void SetLowShelf(double freq, double sampleRate, double gainDb, double slope = 0.9)
    {
        var a = Math.Pow(10, gainDb / 40);
        var w0 = 2 * Math.PI * freq / sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2);
        var twoSqrtAAlpha = 2 * Math.Sqrt(a) * alpha;

        _b0 = a * ((a + 1) - (a - 1) * cos + twoSqrtAAlpha);
        _b1 = 2 * a * ((a - 1) - (a + 1) * cos);
        _b2 = a * ((a + 1) - (a - 1) * cos - twoSqrtAAlpha);
        _a0 = (a + 1) + (a - 1) * cos + twoSqrtAAlpha;
        _a1 = -2 * ((a - 1) + (a + 1) * cos);
        _a2 = (a + 1) + (a - 1) * cos - twoSqrtAAlpha;
    }

    public void SetHighShelf(double freq, double sampleRate, double gainDb, double slope = 0.9)
    {
        var a = Math.Pow(10, gainDb / 40);
        var w0 = 2 * Math.PI * freq / sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / 2 * Math.Sqrt((a + 1 / a) * (1 / slope - 1) + 2);
        var twoSqrtAAlpha = 2 * Math.Sqrt(a) * alpha;

        _b0 = a * ((a + 1) + (a - 1) * cos + twoSqrtAAlpha);
        _b1 = -2 * a * ((a - 1) + (a + 1) * cos);
        _b2 = a * ((a + 1) + (a - 1) * cos - twoSqrtAAlpha);
        _a0 = (a + 1) - (a - 1) * cos + twoSqrtAAlpha;
        _a1 = 2 * ((a - 1) - (a + 1) * cos);
        _a2 = (a + 1) - (a - 1) * cos - twoSqrtAAlpha;
    }

    public void SetPeaking(double freq, double sampleRate, double gainDb, double q = 0.9)
    {
        var a = Math.Pow(10, gainDb / 40);
        var w0 = 2 * Math.PI * freq / sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / (2 * q);

        _b0 = 1 + alpha * a;
        _b1 = -2 * cos;
        _b2 = 1 - alpha * a;
        _a0 = 1 + alpha / a;
        _a1 = -2 * cos;
        _a2 = 1 - alpha / a;
    }

    public void SetHighPass(double freq, double sampleRate, double q = 0.707)
    {
        var w0 = 2 * Math.PI * freq / sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / (2 * q);

        _b0 = (1 + cos) / 2;
        _b1 = -(1 + cos);
        _b2 = (1 + cos) / 2;
        _a0 = 1 + alpha;
        _a1 = -2 * cos;
        _a2 = 1 - alpha;
    }

    public void SetLowPass(double freq, double sampleRate, double q = 0.707)
    {
        var w0 = 2 * Math.PI * freq / sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / (2 * q);

        _b0 = (1 - cos) / 2;
        _b1 = 1 - cos;
        _b2 = (1 - cos) / 2;
        _a0 = 1 + alpha;
        _a1 = -2 * cos;
        _a2 = 1 - alpha;
    }

    public void SetBandPass(double freq, double sampleRate, double q = 0.707)
    {
        var w0 = 2 * Math.PI * freq / sampleRate;
        var cos = Math.Cos(w0);
        var sin = Math.Sin(w0);
        var alpha = sin / (2 * q);

        _b0 = alpha;
        _b1 = 0;
        _b2 = -alpha;
        _a0 = 1 + alpha;
        _a1 = -2 * cos;
        _a2 = 1 - alpha;
    }
}
