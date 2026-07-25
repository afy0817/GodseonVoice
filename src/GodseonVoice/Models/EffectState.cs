using System.Text.Json.Serialization;

namespace GodseonVoice.Models;

/// <summary>
/// 이펙트 체인 파라미터 전체 스냅샷 = 프리셋의 내용.
/// 입출력 장치 · 앱 라우팅 · 모니터링은 여기 포함하지 않는다(세션 설정).
/// </summary>
public sealed class EffectState
{
    /// <summary>파라미터 id → 값 (effect-params.json 의 34개).</summary>
    public Dictionary<string, double> Params { get; set; } = new(StringComparer.Ordinal);

    /// <summary>카드 id → On/Off. `formantKeep` 같은 서브 토글도 같은 딕셔너리에 담는다.</summary>
    public Dictionary<string, bool> Enabled { get; set; } = new(StringComparer.Ordinal);

    /// <summary>카드 id → 선택된 빠른 프리셋 칩 라벨(없으면 null).</summary>
    public Dictionary<string, string?> Chips { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 카드 id → 「사용자 설정」 여부. 칩 프리셋을 적용한 뒤 파라미터를 직접 만지면 true 가 되고
    /// UI 의 빠른 프리셋 그룹에서 「사용자 설정」이 선택된다. <see cref="Chips"/> 는 직전에 고른
    /// 프리셋 이름을 그대로 유지하므로 재미 이펙트의 캐릭터(로봇/헬륨/라디오)는 흔들리지 않는다.
    /// </summary>
    public Dictionary<string, bool> CustomChips { get; set; } = new(StringComparer.Ordinal);

    public string AutotuneKey { get; set; } = "C";
    public string AutotuneScale { get; set; } = "Major";

    /// <summary>
    /// 에코 · 리버브의 「간단」 모드. 켜져 있으면 <see cref="EchoAmount"/> 슬라이더 하나로만 조절하고,
    /// 끄면(상세 모드) Delay·Feedback·Reverb·Wet·Damping 을 직접 만진다. 기본은 간단 모드.
    /// </summary>
    public bool EchoSimpleMode { get; set; } = true;

    /// <summary>간단 모드의 에코 양(0~100%). 0 이면 원음 그대로 나가고, 100 에 가까울수록 에코가 커진다.</summary>
    public double EchoAmount { get; set; } = 45;

    /// <summary>
    /// 카드 id → 이 이펙트를 걸 소스 키 목록. 소스 키는 마이크가 <see cref="MicSourceKey"/>,
    /// 앱은 오디오 라우팅에서 쓰는 프로세스 이름(예: "chrome.exe")이다.
    /// 키가 없거나 목록이 비면 마이크에만 적용한다(= 기본값).
    /// </summary>
    public Dictionary<string, List<string>> EffectSources
    {
        get => _effectSources;
        // 예전 설정 파일에 이 키가 null 로 들어 있어도 오디오 스레드가 죽지 않게 빈 딕셔너리로 받는다.
        set => _effectSources = value ?? new Dictionary<string, List<string>>(StringComparer.Ordinal);
    }

    private Dictionary<string, List<string>> _effectSources = new(StringComparer.Ordinal);

    /// <summary>기본 입력 장치(마이크)의 소스 키.</summary>
    public const string MicSourceKey = "mic";

    /// <summary>
    /// 소스를 고르지 않고 항상 최종 믹스에 걸리는 카드. 리미터는 마이크와 앱을 다 합친 뒤
    /// 클리핑을 막는 안전장치라서 소스별로 켜고 끄는 의미가 없다.
    /// </summary>
    public static bool IsMasterCard(string cardId) => cardId is "limiter";

    /// <summary>
    /// 이 카드가 적용될 소스 키 목록. 항목이 아예 없으면(옛 설정 파일이나 새로 생긴 카드)
    /// 기본값인 마이크만으로 본다. 빈 목록은 「전부 해제」라는 뜻이므로 그대로 둔다.
    /// </summary>
    public IReadOnlyList<string> Targets(string cardId)
        => EffectSources.TryGetValue(cardId, out var list) ? list : [MicSourceKey];

    /// <summary>이 카드의 이펙트를 <paramref name="sourceKey"/> 에 걸어야 하는지.</summary>
    public bool AppliesTo(string cardId, string sourceKey)
        => IsMasterCard(cardId)
           || Targets(cardId).Contains(sourceKey, StringComparer.OrdinalIgnoreCase);

    /// <summary>적용 대상 체크박스 한 개를 켜고 끈다.</summary>
    public void SetTarget(string cardId, string sourceKey, bool on)
    {
        if (IsMasterCard(cardId)) return;

        if (!EffectSources.TryGetValue(cardId, out var list))
        {
            // 저장된 목록이 없으면 기본값(마이크만)에서 출발한다.
            list = [MicSourceKey];
            EffectSources[cardId] = list;
        }

        var index = list.FindIndex(k => string.Equals(k, sourceKey, StringComparison.OrdinalIgnoreCase));
        if (on && index < 0) list.Add(sourceKey);
        else if (!on && index >= 0) list.RemoveAt(index);
    }

    public double GetParam(string id)
        => Params.TryGetValue(id, out var v) ? v : EffectSpec.Instance.Param(id).Default;

    public bool IsEnabled(string id) => Enabled.TryGetValue(id, out var v) && v;

    public string? Chip(string cardId) => Chips.TryGetValue(cardId, out var v) ? v : null;

    public bool IsCustomChip(string cardId) => CustomChips.TryGetValue(cardId, out var v) && v;

    /// <summary>파라미터는 spec 기본값, 토글은 전부 Off 인 상태.</summary>
    public static EffectState CreateDefault(params string[] enabledCards)
    {
        var spec = EffectSpec.Instance;
        var st = new EffectState();
        foreach (var p in spec.Params) st.Params[p.Id] = p.Default;
        foreach (var c in spec.Cards)
        {
            st.Enabled[c.Id] = enabledCards.Contains(c.Id, StringComparer.Ordinal);
            st.Chips[c.Id] = c.Chips is { Count: > 0 } ? c.Chips[0] : null;
            if (c.Chips is { Count: > 0 }) st.CustomChips[c.Id] = false;
            if (c.SubToggle is not null) st.Enabled[c.SubToggle.Id] = true; // formantKeep 기본 on
        }
        // 이펙트는 기본적으로 마이크에만 걸린다. 앱 소리는 사용자가 카드마다 직접 켜야 한다.
        foreach (var c in spec.Cards)
        {
            if (IsMasterCard(c.Id)) continue;
            st.EffectSources[c.Id] = [MicSourceKey];
        }

        // 목업 기본 칩 선택 (state.chip)
        st.Chips["echo"] = "노래방";
        st.Chips["deep"] = "깊은 저음";
        st.Chips["gender"] = "보통";
        st.Chips["fun"] = "로봇";
        return st;
    }

    public EffectState Clone() => new()
    {
        Params = new Dictionary<string, double>(Params, StringComparer.Ordinal),
        Enabled = new Dictionary<string, bool>(Enabled, StringComparer.Ordinal),
        Chips = new Dictionary<string, string?>(Chips, StringComparer.Ordinal),
        CustomChips = new Dictionary<string, bool>(CustomChips, StringComparer.Ordinal),
        EffectSources = EffectSources.ToDictionary(kv => kv.Key, kv => new List<string>(kv.Value),
                                                  StringComparer.Ordinal),
        AutotuneKey = AutotuneKey,
        AutotuneScale = AutotuneScale,
        EchoSimpleMode = EchoSimpleMode,
        EchoAmount = EchoAmount,
    };

    /// <summary>dirty 판정용 값 비교. 누락된 키는 기본값으로 간주한다.</summary>
    public bool ValueEquals(EffectState? other)
    {
        if (other is null) return false;
        if (!string.Equals(AutotuneKey, other.AutotuneKey, StringComparison.Ordinal)) return false;
        if (!string.Equals(AutotuneScale, other.AutotuneScale, StringComparison.Ordinal)) return false;
        if (EchoSimpleMode != other.EchoSimpleMode) return false;
        if (Math.Abs(EchoAmount - other.EchoAmount) > 1e-6) return false;

        var spec = EffectSpec.Instance;
        foreach (var p in spec.Params)
            if (Math.Abs(GetParam(p.Id) - other.GetParam(p.Id)) > 1e-6) return false;

        foreach (var c in spec.Cards)
        {
            if (IsEnabled(c.Id) != other.IsEnabled(c.Id)) return false;
            if (!string.Equals(Chip(c.Id), other.Chip(c.Id), StringComparison.Ordinal)) return false;
            if (IsCustomChip(c.Id) != other.IsCustomChip(c.Id)) return false;
            if (c.SubToggle is not null && IsEnabled(c.SubToggle.Id) != other.IsEnabled(c.SubToggle.Id)) return false;
            if (!Targets(c.Id).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                    .SequenceEqual(other.Targets(c.Id).OrderBy(k => k, StringComparer.OrdinalIgnoreCase),
                                   StringComparer.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>켜져 있는 이펙트 카드 제목을 ' · ' 로 이어 붙인 요약(목업 activeSummary).</summary>
    [JsonIgnore]
    public string Summary
    {
        get
        {
            var on = EffectSpec.Instance.Cards.Where(c => IsEnabled(c.Id)).Select(c => c.Title).ToArray();
            return on.Length > 0 ? string.Join(" · ", on) : Services.LocalizationService.Instance.Get("Str.Mixer.AllEffectsOff");
        }
    }
}
