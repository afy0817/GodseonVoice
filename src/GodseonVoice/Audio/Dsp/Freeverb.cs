// ─────────────────────────────────────────────────────────────────────────────
//  comb · allpass 필터와 튜닝 상수는 Freeverb 를 C# 으로 이식한 것이다.
//  원본 소스(Components/comb.hpp · allpass.hpp · tuning.h) 헤더의 저작자 선언:
//
//      Written by Jezar at Dreampoint, June 2000
//      http://www.dreampoint.co.uk
//      This code is public domain
//
//  퍼블릭 도메인이라 법적 고지 의무는 없지만 출처를 밝혀 둔다.
// ─────────────────────────────────────────────────────────────────────────────

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// Freeverb(Schroeder) 구조의 리버브 — 채널당 comb 8개 + allpass 4개.
/// 원본 상수는 44.1kHz 기준이라 실제 샘플레이트에 맞춰 길이를 비례 조정한다.
/// </summary>
public sealed class Freeverb
{
    private static readonly int[] CombTuning = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];
    private static readonly int[] AllpassTuning = [556, 441, 341, 225];
    private const int StereoSpread = 23;

    private readonly Comb[] _combs;
    private readonly Allpass[] _allpasses;

    public Freeverb(int sampleRate, int channelIndex)
    {
        var scale = sampleRate / 44100.0;
        var spread = channelIndex == 0 ? 0 : StereoSpread;

        _combs = new Comb[CombTuning.Length];
        for (var i = 0; i < CombTuning.Length; i++)
            _combs[i] = new Comb((int)((CombTuning[i] + spread) * scale));

        _allpasses = new Allpass[AllpassTuning.Length];
        for (var i = 0; i < AllpassTuning.Length; i++)
            _allpasses[i] = new Allpass((int)((AllpassTuning[i] + spread) * scale), 0.5f);
    }

    public void Reset()
    {
        foreach (var c in _combs) c.Reset();
        foreach (var a in _allpasses) a.Reset();
    }

    /// <param name="room">0~1 — 잔향 길이(공간 크기).</param>
    /// <param name="damp">0~1 — 반복될수록 고음을 깎는 양.</param>
    public float Process(float input, float room, float damp)
    {
        var feedback = 0.7f + 0.28f * room;
        var sum = 0f;
        // comb 들은 병렬
        foreach (var c in _combs) sum += c.Process(input, feedback, damp);
        sum /= _combs.Length;
        // allpass 는 직렬
        foreach (var a in _allpasses) sum = a.Process(sum);
        return sum;
    }

    private sealed class Comb(int size)
    {
        private readonly float[] _buffer = new float[Math.Max(1, size)];
        private int _index;
        private float _filterStore;

        public void Reset()
        {
            Array.Clear(_buffer);
            _filterStore = 0;
        }

        public float Process(float input, float feedback, float damp)
        {
            var output = _buffer[_index];
            _filterStore = output * (1 - damp) + _filterStore * damp;
            _buffer[_index] = input + _filterStore * feedback;
            if (++_index >= _buffer.Length) _index = 0;
            return output;
        }
    }

    private sealed class Allpass(int size, float feedback)
    {
        private readonly float[] _buffer = new float[Math.Max(1, size)];
        private int _index;

        public void Reset() => Array.Clear(_buffer);

        public float Process(float input)
        {
            var buffered = _buffer[_index];
            var output = -input + buffered;
            _buffer[_index] = input + buffered * feedback;
            if (++_index >= _buffer.Length) _index = 0;
            return output;
        }
    }
}
