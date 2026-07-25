namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 정규화 자기상관 기반 기본주파수(f0) 검출기 — 오토튠용.
/// 비용을 줄이려고 8kHz 로 데시메이션한 뒤 lag 8~114(≈70~1000Hz)만 훑고,
/// 포물선 보간으로 정수 lag 사이를 메운다. 링 버퍼를 써서 hop 마다 한 번만 분석한다.
/// </summary>
public sealed class PitchDetector
{
    private const int TargetRate = 8000;
    private const int WindowSize = 512;
    private const int HopSize = 128;
    private const double MinHz = 70;
    private const double MaxHz = 1000;

    /// <summary>이 값 미만이면 무성음으로 보고 보정하지 않는다.</summary>
    private const double ClarityThreshold = 0.35;

    private readonly Biquad _antiAlias = new();
    private readonly float[] _ring = new float[WindowSize];
    private readonly float[] _work = new float[WindowSize];
    private readonly double[] _correlation;
    private readonly double _effectiveRate;
    private readonly int _decimation;
    private readonly int _minLag;
    private readonly int _maxLag;

    private int _ringPos;
    private int _decimationCounter;
    private int _hopCounter;
    private int _primed;

    /// <summary>검출된 f0(Hz). 0 이면 무성음/판정 실패.</summary>
    public double Frequency { get; private set; }

    /// <summary>0~1 — 검출 신뢰도.</summary>
    public double Clarity { get; private set; }

    public PitchDetector(int sampleRate)
    {
        _decimation = Math.Max(1, sampleRate / TargetRate);
        _effectiveRate = (double)sampleRate / _decimation;
        _antiAlias.SetLowPass(Math.Min(3200, _effectiveRate * 0.4), sampleRate, 0.707);
        _minLag = Math.Max(2, (int)(_effectiveRate / MaxHz));
        _maxLag = Math.Min(WindowSize / 2 - 1, (int)(_effectiveRate / MinHz) + 1);
        _correlation = new double[_maxLag + 2];
    }

    public void Reset()
    {
        Array.Clear(_ring);
        _ringPos = 0;
        _primed = 0;
        _decimationCounter = 0;
        _hopCounter = 0;
        Frequency = 0;
        Clarity = 0;
        _antiAlias.Reset();
    }

    /// <summary>모노 샘플 한 개를 넣는다. hop 마다 f0 가 갱신된다.</summary>
    public void Push(float mono)
    {
        var filtered = _antiAlias.Process(mono);
        if (++_decimationCounter < _decimation) return;
        _decimationCounter = 0;

        _ring[_ringPos] = filtered;
        _ringPos = (_ringPos + 1) % WindowSize;
        if (_primed < WindowSize) _primed++;

        if (++_hopCounter < HopSize) return;
        _hopCounter = 0;
        if (_primed < WindowSize) return;

        // 링 버퍼를 시간 순서대로 펼친다
        var tail = WindowSize - _ringPos;
        Array.Copy(_ring, _ringPos, _work, 0, tail);
        Array.Copy(_ring, 0, _work, tail, _ringPos);
        Analyze();
    }

    private void Analyze()
    {
        double energy = 0;
        for (var i = 0; i < WindowSize; i++) energy += _work[i] * _work[i];
        if (energy < 1e-6)
        {
            Frequency = 0;
            Clarity = 0;
            return;
        }

        for (var lag = _minLag; lag <= _maxLag; lag++)
        {
            double sum = 0, normA = 0, normB = 0;
            var n = WindowSize - lag;
            for (var i = 0; i < n; i++)
            {
                var a = _work[i];
                var b = _work[i + lag];
                sum += a * b;
                normA += a * a;
                normB += b * b;
            }
            var norm = Math.Sqrt(normA * normB);
            _correlation[lag] = norm > 1e-12 ? sum / norm : 0;
        }

        // 첫 하강 구간 이후의 최대값을 고른다 — lag 가 작은 쪽의 자명한 peak(옥타브 오류)를 피한다.
        var descending = false;
        var bestLag = -1;
        var bestValue = 0.0;
        for (var lag = _minLag + 1; lag <= _maxLag; lag++)
        {
            if (!descending && _correlation[lag] < _correlation[lag - 1]) descending = true;
            if (descending && _correlation[lag] > bestValue)
            {
                bestValue = _correlation[lag];
                bestLag = lag;
            }
        }

        if (bestLag <= _minLag || bestLag >= _maxLag || bestValue < ClarityThreshold)
        {
            Frequency = 0;
            Clarity = bestValue;
            return;
        }

        // 포물선 보간
        var y0 = _correlation[bestLag - 1];
        var y1 = _correlation[bestLag];
        var y2 = _correlation[bestLag + 1];
        var denom = 2 * (2 * y1 - y0 - y2);
        double refined = bestLag;
        if (Math.Abs(denom) > 1e-12)
            refined += Math.Clamp((y2 - y0) / denom, -0.5, 0.5);

        Frequency = _effectiveRate / refined;
        Clarity = bestValue;
    }
}
