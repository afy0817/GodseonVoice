using GodseonVoice.Models;

namespace GodseonVoice.Audio.Dsp;

// 이펙트 파라미터 스냅샷.
// UI 스레드가 값을 바꿀 때마다 새 인스턴스를 만들고, 오디오 스레드는 Volatile.Read 로 원자적으로 집어 간다.
// (불변 객체 교체 방식이라 락도, 찢어진 읽기도 없다.)

public sealed record GateSettings(bool Enabled, double ThresholdDb, double AttackMs, double ReleaseMs);

public sealed record EqSettings(bool Enabled, double LowDb, double MidDb, double HighDb, double HighPassHz);

public sealed record CompSettings(
    bool Enabled, double ThresholdDb, double Ratio, double AttackMs, double ReleaseMs, double MakeupDb);

public sealed record LimiterSettings(bool Enabled, double CeilingDb, double ReleaseMs);

public sealed record EchoSettings(
    bool Enabled, double DelayMs, double Feedback, double ReverbAmount, double Wet, double Damping);

public sealed record PitchSettings(
    bool Enabled,
    double Semitones,
    double Formant,
    bool AutoTune,
    double AutoTuneStrength,
    int KeyIndex,
    ScaleKind Scale,
    bool PreserveFormant);

public enum ScaleKind { Major, Minor, Chromatic }

/// <summary>재미 이펙트 캐릭터. 칩 선택(로봇 / 헬륨 / 라디오)에 대응한다.</summary>
public enum FunMode { None, Robot, Helium, Radio }

public sealed record CharacterSettings(
    bool Enabled,
    double Grit,
    double SubOctave,
    FunMode Fun,
    double RingHz,
    double BitCrush,
    double Crackle);

public sealed record DspSettings(
    bool EffectsOn,
    GateSettings Gate,
    EqSettings Eq,
    CompSettings Comp,
    PitchSettings Pitch,
    CharacterSettings Character,
    EchoSettings Echo,
    LimiterSettings Limiter)
{
    private static readonly string[] KeyNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    public static DspSettings Bypass { get; } = new(
        false,
        new GateSettings(false, -42, 5, 120),
        new EqSettings(false, 0, 0, 0, 85),
        new CompSettings(false, -18, 4, 12, 180, 6),
        new PitchSettings(false, 0, 0, false, 0, 0, ScaleKind.Major, true),
        new CharacterSettings(false, 0, 0, FunMode.None, 220, 0, 0),
        new EchoSettings(false, 320, 34, 58, 42, 60),
        new LimiterSettings(false, -3, 80));

    /// <summary>
    /// 이펙트 상태(프리셋 스냅샷) → DSP 설정.
    ///
    /// 「딥보이스 · 성별 전환 · 재미」는 공통 보이스 엔진(Pitch / Formant / Distortion / Reverb Send)의
    /// 프리셋이므로 각 카드가 켜져 있으면 값을 합산한다(반음은 ±24, 포먼트는 ±100 으로 클램프).
    /// 성별 전환의 「통합 슬라이더(gBlend)」는 매크로라서 DSP 에는 gPitch / gFormant 만 들어간다
    /// (UI 에서 gBlend 를 움직이면 두 값이 따라 움직인다).
    /// </summary>
    /// <summary>
    /// 소스 하나에 걸 설정. <paramref name="sourceKey"/> 를 「적용 대상」으로 고른 카드만
    /// 살아남고 나머지는 꺼진 것으로 취급한다(null 이면 대상을 무시하고 카드 On/Off 만 본다).
    /// 리미터는 최종 믹스 전용이라 여기서 항상 꺼지고 <see cref="Master"/> 가 담당한다.
    /// </summary>
    public static DspSettings For(EffectState st, bool effectsOn, string? sourceKey)
    {
        double P(string id) => st.GetParam(id);

        bool On(string cardId)
            => st.IsEnabled(cardId)
               && !EffectState.IsMasterCard(cardId)
               && (sourceKey is null || st.AppliesTo(cardId, sourceKey));

        var deepOn = On("deep");
        var genderOn = On("gender");
        var funOn = On("fun");
        var autotuneOn = On("autotune");

        var fun = funOn
            ? st.Chip("fun") switch
            {
                "헬륨" => FunMode.Helium,
                "라디오" => FunMode.Radio,
                _ => FunMode.Robot,
            }
            : FunMode.None;

        var semis = 0.0;
        var formant = 0.0;
        if (deepOn) { semis += P("dPitch"); formant += P("dFormant"); }
        if (genderOn) { semis += P("gPitch"); formant += P("gFormant"); }
        if (fun == FunMode.Helium) { semis += 7; formant += 45; }

        semis = Math.Clamp(semis, -24, 24);
        formant = Math.Clamp(formant, -100, 100);

        var pitchNeeded = Math.Abs(semis) > 0.01 || Math.Abs(formant) > 0.01;

        // 리버브 센드: 보이스 엔진(딥보이스)이 켜져 있을 때만 유효하다.
        var send = deepOn ? P("dSend") : 0;
        var echoOn = On("echo");

        double delayMs, feedback, reverbAmount, wet, damping;
        if (st.EchoSimpleMode)
        {
            // 간단 모드: 슬라이더 하나(0~100)에서 다섯 값을 만든다. 0 이면 wet 이 0 이라 원음 그대로 지나간다.
            var amount = Math.Clamp(st.EchoAmount, 0, 100);
            delayMs = 320;
            damping = 60;
            feedback = amount * 0.5;
            reverbAmount = amount * 0.9;
            wet = amount * 0.7;
        }
        else
        {
            delayMs = P("delay");
            feedback = P("feedback");
            reverbAmount = P("reverb");
            wet = P("wet");
            damping = P("damping");
        }
        if (!echoOn) wet = 0;

        // 에코 카드가 꺼져 있어도 딥보이스 센드가 있으면 잔향만 걸린다.
        var effectiveWet = Math.Clamp(wet + send * 0.6, 0, 100);
        var echoActive = effectiveWet > 0.5;

        var grit = deepOn ? P("dGrit") : 0;
        var sub = deepOn ? P("dSub") : 0;
        var characterNeeded = grit > 0.5 || sub > 0.5 || fun != FunMode.None;

        return new DspSettings(
            effectsOn,
            new GateSettings(On("gate"), P("gateTh"), P("gateAtk"), P("gateRel")),
            new EqSettings(On("eq"), P("eqLow"), P("eqMid"), P("eqHigh"), P("eqHpf")),
            new CompSettings(On("comp"), P("cTh"), P("cRatio"), P("cAtk"), P("cRel"), P("cGain")),
            new PitchSettings(
                pitchNeeded || autotuneOn,
                semis,
                formant,
                autotuneOn,
                P("atStrength"),
                Math.Max(0, Array.IndexOf(KeyNames, st.AutotuneKey)),
                st.AutotuneScale switch
                {
                    "Minor" => ScaleKind.Minor,
                    "Chromatic" => ScaleKind.Chromatic,
                    _ => ScaleKind.Major,
                },
                st.IsEnabled("formantKeep")),
            new CharacterSettings(characterNeeded, grit, sub, fun, P("ringFreq"), P("bitCrush"), P("crackle")),
            new EchoSettings(echoActive, delayMs, feedback, reverbAmount, effectiveWet, damping),
            new LimiterSettings(sourceKey is null && st.IsEnabled("limiter"), P("lCeil"), P("lRel")));
    }

    /// <summary>
    /// 최종 믹스(마이크 + 앱 전부)에 걸 설정. 리미터만 살아 있고 나머지 단계는 전부 꺼져 있다.
    /// </summary>
    public static DspSettings Master(EffectState st, bool effectsOn) => Bypass with
    {
        EffectsOn = effectsOn,
        Limiter = new LimiterSettings(st.IsEnabled("limiter"), st.GetParam("lCeil"), st.GetParam("lRel")),
    };
}
