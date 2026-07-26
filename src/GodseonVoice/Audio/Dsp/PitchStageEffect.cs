using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 피치 · 포먼트 단계. 「보이스 엔진(딥보이스 / 성별 전환 / 헬륨)」의 이조와 「오토튠」의 음정 보정을
/// 하나의 위상 보코더에서 함께 처리한다 — 두 단계를 따로 두면 지연이 두 배가 되기 때문이다.
///
/// · 이조    : 반음 단위 pitch + 독립적인 formant
/// · 오토튠  : f0 를 검출해 선택한 키·스케일의 가장 가까운 음으로 끌어당긴다.
///             Correction Strength 가 보정량(cent 비율)과 글라이드 속도를 동시에 정한다.
/// · Formant 보존이 꺼져 있으면 보정량만큼 포먼트도 함께 움직인다(테이프 속도 느낌).
/// </summary>
/// <remarks>
/// <b>켜고 끌 때의 처리.</b> 위상 보코더는 <see cref="PhaseVocoder.LatencySamples"/>(2048 프레임,
/// 48 kHz 에서 42.7 ms) 만큼 늦게 나온다. 그래서 이 단계를 그냥 붙였다 떼면 그 소스의 시간축이
/// 42.7 ms 통째로 튀어 딱 소리와 드롭아웃이 난다(실측: 끌 때 인접 샘플 점프가 정상의 22배,
/// 켤 때 13 ms 무음).
///
/// 3단계로 넘긴다. <b>프라이밍 → 크로스페이드 → wet</b>.
/// <list type="number">
/// <item>프라이밍: <see cref="PhaseVocoder.Reset"/> 직후 2048 프레임 동안의 보코더 출력은
///   아직 못 쓴다(무음 → 창으로 잘린 저레벨 → 3/4 만 복원). 이 구간은 보코더에 먹이기만 하고
///   출력은 원음을 그대로 내보낸다. 이래야 드롭아웃이 안 생긴다.</item>
/// <item>크로스페이드: 원음과 보코더 출력을 등출력(sin/cos)으로 섞는다. 둘은 42.7 ms 떨어져 있고
///   음정도 달라 상관이 없으므로 선형으로 섞으면 중간에서 −3 dB 꺼진다.</item>
/// <item>끌 때는 반대로 돌리고, 다 내려간 뒤에야 보코더를 멈춘다(<see cref="NeedsTail"/>).</item>
/// </list>
/// 완전히 꺼진 정상 상태에서는 <see cref="Process"/> 가 아예 안 불리므로 CPU 도 지연도 정확히 0 이다.
/// </remarks>
public sealed class PitchStageEffect : EffectProvider
{
    private static readonly int[] MajorScale = [0, 2, 4, 5, 7, 9, 11];
    private static readonly int[] MinorScale = [0, 2, 3, 5, 7, 8, 10];

    /// <summary>원음 ↔ 보코더 출력 크로스페이드 길이(ms).
    /// 너무 짧으면 게인 램프 자체가 변조 잡음을 만들고, 너무 길면 두 소리가 따로 들린다.</summary>
    private const double FadeMs = 18;

    /// <summary>끄라는 신호가 와도 이만큼은 wet 을 유지한다.
    /// 반음 슬라이더가 0 을 스쳐 지나갈 때 매번 보코더를 리셋하고 다시 프라이밍하지 않게 하는 보험.</summary>
    private const double HoldMs = 60;

    /// <summary>한 번에 처리할 최대 프레임. 원음 복사 버퍼를 고정 크기로 두려고 블록을 잘라서 돈다
    /// (오디오 스레드에서 할당하면 안 된다).</summary>
    private const int MaxChunkFrames = 2048;

    private readonly PhaseVocoder[] _vocoders;
    private readonly PitchDetector _detector;

    /// <summary>보코더가 제자리에서 덮어쓰기 전에 원음을 담아 두는 곳.</summary>
    private readonly float[] _dry;

    /// <summary>등출력 페이드 테이블. wet = _fade[p], dry = _fade[_fadeFrames − p] = cos.</summary>
    private readonly float[] _fade;
    private readonly int _fadeFrames;
    private readonly int _holdFrames;

    /// <summary>Reset 직후 보코더 출력을 아직 못 쓰는 구간(= 이 단계의 지연과 같다).</summary>
    private static readonly int PrimeFrames = PhaseVocoder.LatencySamples;

    private double _correctionRatio = 1;

    // ── 아래는 오디오 스레드 전용. UI 는 DspSettingsHolder 로만 개입하므로 동기화가 필요 없다. ──
    private int _primed;
    private int _fadePos;
    private int _hold;

    /// <summary>페이드아웃 동안 붙잡아 두는 마지막 비율. 아래 <see cref="ProcessChunk"/> 주석 참고.</summary>
    private double _heldPitch = 1;
    private double _heldFormant = 1;

    public PitchStageEffect(ISampleProvider source, DspSettingsHolder settings) : base(source, settings)
    {
        _vocoders = new PhaseVocoder[Channels];
        for (var c = 0; c < Channels; c++) _vocoders[c] = new PhaseVocoder();
        _detector = new PitchDetector(SampleRate);

        _dry = new float[MaxChunkFrames * Channels];

        _fadeFrames = Math.Max(1, (int)(FadeMs * 0.001 * SampleRate));
        _holdFrames = (int)(HoldMs * 0.001 * SampleRate);
        _fade = new float[_fadeFrames + 1];
        for (var i = 0; i <= _fadeFrames; i++)
            _fade[i] = (float)Math.Sin(Math.PI * 0.5 * i / _fadeFrames);
    }

    public override double LatencyMs => PhaseVocoder.LatencySamples * 1000.0 / SampleRate;

    protected override bool IsActive(DspSettings s) => s.Pitch.Enabled;

    /// <summary>꺼진 뒤에도 홀드·페이드아웃이 남아 있으면 계속 돌아야 한다.</summary>
    protected override bool NeedsTail => _fadePos > 0 || _hold > 0;

    protected override void OnActivated() => ResetState();

    protected override void OnDeactivated() => ResetState();

    private void ResetState()
    {
        foreach (var v in _vocoders) v.Reset();
        _detector.Reset();
        _correctionRatio = 1;
        _primed = 0;
        _fadePos = 0;
        _hold = 0;
    }

    protected override void Process(float[] buffer, int offset, int samples, DspSettings s)
    {
        var max = MaxChunkFrames * Channels;
        for (var done = 0; done < samples; done += max)
            ProcessChunk(buffer, offset + done, Math.Min(max, samples - done), s);
    }

    private void ProcessChunk(float[] buffer, int offset, int samples, DspSettings s)
    {
        var ch = Channels;
        var frames = samples / ch;
        var p = s.Pitch;

        // 꼬리(NeedsTail) 때문에 「이미 꺼진 상태」로도 불려 온다. 여기서 직접 판단한다.
        var wantWet = s.EffectsOn && p.Enabled;

        double pitchRatio, formantRatio;
        if (wantWet)
        {
            // 오토튠: 원음(이조 전)에서 f0 를 뽑는다.
            if (p.AutoTune)
            {
                for (var f = 0; f < frames; f++)
                {
                    var baseIndex = offset + f * ch;
                    var mono = 0f;
                    for (var c = 0; c < ch; c++) mono += buffer[baseIndex + c];
                    _detector.Push(mono / ch);
                }
                UpdateCorrection(p, frames);
            }
            else
            {
                _correctionRatio = 1;
            }

            var transpose = Math.Pow(2, p.Semitones / 12.0);
            pitchRatio = Math.Clamp(transpose * _correctionRatio, 0.25, 4.0);

            // 포먼트는 파라미터로 독립 지정. ±100 → 0.5배 ~ 2배.
            formantRatio = Math.Pow(2, p.Formant / 100.0);
            if (p.AutoTune && !p.PreserveFormant) formantRatio *= _correctionRatio;
            formantRatio = Math.Clamp(formantRatio, 0.25, 4.0);

            _heldPitch = pitchRatio;
            _heldFormant = formantRatio;
        }
        else
        {
            // 이 단계가 꺼지는 조건은 DspSettings.For 의 `|semis| > 0.01 || |formant| > 0.01` 이다.
            // 즉 꺼지는 순간 s.Pitch.Semitones 는 이미 0 이라, 페이드아웃 중에 지금 s 를 읽으면
            // wet 쪽 음정이 풀 레벨에서 원래 음정 → 0 으로 튄다. 마지막 값을 그대로 이어 쓴다.
            pitchRatio = _heldPitch;
            formantRatio = _heldFormant;
        }

        // 완전 wet 이 확정된 구간에서는 복사도 믹스도 하지 않는다(예전 코드와 같은 경로).
        // Array.Copy 금지 — 이 버퍼는 NAudio WaveBuffer(런타임 타입 byte[])일 수 있어
        // byte[] → float[] 복사로 ArrayTypeMismatchException 이 난다(MixProvider 주석 참고).
        var steady = wantWet && _primed >= PrimeFrames && _fadePos == _fadeFrames;
        if (!steady)
            for (var i = 0; i < samples; i++) _dry[i] = buffer[offset + i];

        for (var c = 0; c < ch; c++)
            _vocoders[c].Process(buffer, offset, frames, ch, c, pitchRatio, formantRatio, SampleRate);

        if (steady)
        {
            _hold = _holdFrames;
            return;
        }

        MixFrames(buffer, offset, frames, ch, wantWet, s.EffectsOn);
    }

    /// <summary>프레임 단위로 상태를 굴리면서 원음과 보코더 출력을 등출력으로 섞는다.</summary>
    private void MixFrames(float[] buffer, int offset, int frames, int ch, bool wantWet, bool effectsOn)
    {
        for (var f = 0; f < frames; f++)
        {
            if (wantWet) _hold = _holdFrames;
            else if (!effectsOn) _hold = 0;     // 「이펙트 전체」로 끈 것은 기다리지 않는다
            else if (_hold > 0) _hold--;

            // 프라이밍은 완전히 꺼진 상태에서만 시작되므로 이때 _fadePos 는 항상 0 이다.
            if (_primed < PrimeFrames) _primed++;
            else if (wantWet) { if (_fadePos < _fadeFrames) _fadePos++; }
            else if (_hold == 0 && _fadePos > 0) _fadePos--;

            var b = offset + f * ch;
            var d = f * ch;

            if (_fadePos == 0)
            {
                // 원음 그대로. 곱셈이 아니라 대입이라 비트 단위로 원음과 같다.
                for (var c = 0; c < ch; c++) buffer[b + c] = _dry[d + c];
            }
            else if (_fadePos < _fadeFrames)
            {
                var wet = _fade[_fadePos];
                var dry = _fade[_fadeFrames - _fadePos];
                for (var c = 0; c < ch; c++)
                    buffer[b + c] = _dry[d + c] * dry + buffer[b + c] * wet;
            }
            // _fadePos == _fadeFrames 면 buffer 가 이미 wet 이라 그대로 둔다.
        }
    }

    /// <summary>검출된 f0 를 스케일에 맞는 가장 가까운 음으로 끌어당기는 비율을 갱신한다.</summary>
    private void UpdateCorrection(PitchSettings p, int frames)
    {
        var strength = Math.Clamp(p.AutoTuneStrength / 100.0, 0, 1);
        var target = 1.0;

        var f0 = _detector.Frequency;
        if (f0 > 0 && strength > 0.001)
        {
            var midi = 69 + 12 * Math.Log2(f0 / 440.0);
            var quantized = QuantizeToScale(midi, p.KeyIndex, p.Scale);
            var cents = (quantized - midi) * 100 * strength;
            target = Math.Pow(2, cents / 1200.0);
        }

        // strength 가 높을수록 빠르게 붙는다(100 → 약 8ms, 0 → 약 70ms).
        var glideMs = 70 - 62 * strength;
        var coef = TimeCoefficient(Math.Max(4, glideMs), SampleRate);
        var blockCoef = Math.Pow(coef, frames);
        _correctionRatio = target + (_correctionRatio - target) * blockCoef;
    }

    private static double QuantizeToScale(double midi, int keyIndex, ScaleKind scale)
    {
        if (scale == ScaleKind.Chromatic) return Math.Round(midi);

        var degrees = scale == ScaleKind.Minor ? MinorScale : MajorScale;
        var best = Math.Round(midi);
        var bestDistance = double.MaxValue;

        // 후보는 반음 ±2 범위에서 찾으면 충분하다.
        var center = (int)Math.Round(midi);
        for (var candidate = center - 2; candidate <= center + 2; candidate++)
        {
            var pitchClass = ((candidate - keyIndex) % 12 + 12) % 12;
            if (Array.IndexOf(degrees, pitchClass) < 0) continue;

            var distance = Math.Abs(candidate - midi);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }
        return best;
    }
}
