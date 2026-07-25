namespace GodseonVoice.Models;

/// <summary>
/// 카드별 「빠른 프리셋 칩」이 적용하는 파라미터 조합.
/// effect-params.json 은 칩 이름만 정의하고 값은 DSP 튜닝 시 확정하기로 되어 있어 여기서 정한다.
/// 범위·step 은 항상 ParamDef 로 다시 스냅되므로 스펙을 벗어나지 않는다.
/// </summary>
public static class ChipPresets
{
    private static readonly Dictionary<(string Card, string Chip), Dictionary<string, double>> Table = new()
    {
        // ── 에코 · 리버브 ──────────────────────────────────────────────
        [("echo", "노래방")] = new()
        {
            ["delay"] = 320, ["feedback"] = 34, ["reverb"] = 58, ["wet"] = 42, ["damping"] = 60,
        },
        [("echo", "홀")] = new()
        {
            ["delay"] = 180, ["feedback"] = 22, ["reverb"] = 84, ["wet"] = 50, ["damping"] = 45,
        },
        [("echo", "라이브 클럽")] = new()
        {
            ["delay"] = 420, ["feedback"] = 52, ["reverb"] = 70, ["wet"] = 56, ["damping"] = 34,
        },

        // ── 딥보이스 ───────────────────────────────────────────────────
        [("deep", "깊은 저음")] = new()
        {
            ["dPitch"] = -7, ["dFormant"] = -55, ["dGrit"] = 44, ["dSend"] = 32, ["dSub"] = 26,
        },
        [("deep", "심연")] = new()
        {
            ["dPitch"] = -10, ["dFormant"] = -78, ["dGrit"] = 62, ["dSend"] = 48, ["dSub"] = 46,
        },
        [("deep", "거인")] = new()
        {
            ["dPitch"] = -12, ["dFormant"] = -100, ["dGrit"] = 38, ["dSend"] = 62, ["dSub"] = 72,
        },

        // ── 재미 이펙트 ────────────────────────────────────────────────
        [("fun", "로봇")] = new()
        {
            ["ringFreq"] = 220, ["bitCrush"] = 28, ["crackle"] = 18,
        },
        [("fun", "헬륨")] = new()
        {
            ["ringFreq"] = 800, ["bitCrush"] = 8, ["crackle"] = 6,
        },
        [("fun", "라디오")] = new()
        {
            ["ringFreq"] = 320, ["bitCrush"] = 22, ["crackle"] = 46,
        },
    };

    /// <summary>성별 전환 칩의 강도(부호는 현재 방향을 유지한다).</summary>
    private static readonly Dictionary<string, double> GenderIntensity = new()
    {
        ["약하게"] = 25,
        ["보통"] = 45,
        ["강하게"] = 80,
    };

    /// <summary>
    /// 칩을 적용한다. 성별 전환은 통합 슬라이더가 매크로라서 따로 계산한다.
    /// 값은 호출자가 ParamDef.Snap 으로 다시 정규화한다.
    /// </summary>
    public static IReadOnlyDictionary<string, double>? Values(string cardId, string chip, EffectState state)
    {
        if (cardId == "gender")
        {
            if (!GenderIntensity.TryGetValue(chip, out var magnitude)) return null;
            var sign = state.GetParam("gBlend") < 0 ? -1 : 1;
            var blend = magnitude * sign;
            return new Dictionary<string, double>
            {
                ["gBlend"] = blend,
                ["gPitch"] = GenderPitchFor(blend),
                ["gFormant"] = GenderFormantFor(blend),
            };
        }

        return Table.TryGetValue((cardId, chip), out var values) ? values : null;
    }

    /// <summary>
    /// 통합 슬라이더(gBlend) → 피치. 라벨·툴팁대로 왼쪽(음수)이 여성화(= 피치 상승),
    /// 오른쪽(양수)이 남성화(= 피치 하강)다. 최대 ±7 반음.
    /// </summary>
    public static double GenderPitchFor(double blend) => Math.Round(-blend * 7 / 100);

    /// <summary>통합 슬라이더 → 포먼트(피치와 같은 방향으로 ±100).</summary>
    public static double GenderFormantFor(double blend) => Math.Round(-blend);
}
