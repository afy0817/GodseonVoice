using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.Models;

/// <summary>파라미터 한 개의 정의. Assets/Spec/effect-params.json 이 단일 소스다.</summary>
public sealed class ParamDef
{
    public string Card { get; init; } = "";
    public string CardTitle { get; init; } = "";
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public double Min { get; init; }
    public double Max { get; init; }
    public double Step { get; init; } = 1;
    public string? Unit { get; init; }
    public double Default { get; init; }
    public bool Signed { get; init; }
    public bool Bipolar { get; init; }
    public int Decimals { get; init; }
    public bool Advanced { get; init; }
    public string Description { get; init; } = "";

    /// <summary>단위 앞 공백 규칙: % 와 :1 은 붙여 쓰고, ms·dB·st·Hz 는 한 칸 띄운다(목업과 동일).</summary>
    private string UnitSuffix => Unit switch
    {
        null or "" => "",
        "%" or ":1" => Unit,
        _ => " " + Unit,
    };

    /// <summary>목업 fmt() 와 동일한 값 표기. 부호 접두 + 소수 자리 + 단위.</summary>
    public string Format(double v)
    {
        var n = Decimals > 0
            ? v.ToString("F" + Decimals, CultureInfo.InvariantCulture)
            : Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
        var sign = Signed && v > 0 ? "+" : "";
        return sign + n + UnitSuffix;
    }

    public string RangeText => Format(Min) + " ~ " + Format(Max);

    /// <summary>step 단위로 스냅하고 범위로 자른다.</summary>
    public double Snap(double v)
    {
        var s = Step > 0 ? Step : 1;
        var snapped = Math.Round(v / s, MidpointRounding.AwayFromZero) * s;
        snapped = Math.Round(snapped, 4);
        return Math.Clamp(snapped, Min, Max);
    }

    /// <summary>0..1 정규화 위치.</summary>
    public double Normalize(double v) => Max > Min ? (v - Min) / (Max - Min) : 0;

    public double Denormalize(double t) => Min + t * (Max - Min);
}

public sealed class SelectDef
{
    public string Label { get; init; } = "";
    public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();
}

public sealed class SubToggleDef
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
}

/// <summary>이펙트 카드 한 개의 정의.</summary>
public sealed class CardDef
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Tag { get; init; } = "";
    public string Icon { get; init; } = "";
    public IReadOnlyList<string>? Chips { get; init; }
    public IReadOnlyList<SelectDef>? Selects { get; init; }
    public SubToggleDef? SubToggle { get; init; }
    public string Description { get; init; } = "";
    public IReadOnlyList<ParamDef> Params { get; set; } = Array.Empty<ParamDef>();
}

/// <summary>믹서 2차 탭 그룹.</summary>
public sealed record CardGroup(string Title, string Icon, string[] CardIds);

/// <summary>
/// 이펙트 명세 전체. 임베드된 effect-params.json / tooltips.json 에서 로드한다.
/// 파라미터 범위·기본값을 코드에서 임의로 바꾸지 말 것.
/// </summary>
public sealed class EffectSpec
{
    public static EffectSpec Instance { get; } = Load();

    public IReadOnlyList<CardDef> Cards { get; private init; } = Array.Empty<CardDef>();
    public IReadOnlyList<ParamDef> Params { get; private init; } = Array.Empty<ParamDef>();
    public IReadOnlyDictionary<string, string> Tooltips { get; private init; } = new Dictionary<string, string>();

    private Dictionary<string, ParamDef> _byId = new();
    private Dictionary<string, CardDef> _cardById = new();

    /// <summary>믹서 2차 탭 구성 (목업 GROUPS 와 동일).</summary>
    public static readonly CardGroup[] Groups =
    [
        new(Loc.T("Str.Mixer.GroupKaraoke"), "mic_external_on", ["echo", "autotune"]),
        new(Loc.T("Str.Mixer.GroupVoice"), "record_voice_over", ["deep", "gender", "fun"]),
        new(Loc.T("Str.Mixer.GroupDynamics"), "compress", ["gate", "comp", "limiter", "eq"]),
    ];

    public ParamDef Param(string id) => _byId[id];
    public bool TryParam(string id, out ParamDef def) => _byId.TryGetValue(id, out def!);
    public CardDef Card(string id) => _cardById[id];
    public string Tooltip(string id) => Tooltips.TryGetValue(id, out var t) ? t : "";

    private static EffectSpec Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        using var paramsStream = asm.GetManifestResourceStream("GodseonVoice.effect-params.json")
            ?? throw new InvalidOperationException("effect-params.json 리소스를 찾을 수 없습니다.");
        var raw = JsonSerializer.Deserialize<RawSpec>(paramsStream, opts)
            ?? throw new InvalidOperationException("effect-params.json 파싱 실패");

        using var tipStream = asm.GetManifestResourceStream("GodseonVoice.tooltips.json")
            ?? throw new InvalidOperationException("tooltips.json 리소스를 찾을 수 없습니다.");
        var tips = JsonSerializer.Deserialize<Dictionary<string, string>>(tipStream, opts)
                   ?? new Dictionary<string, string>();

        var paramDefs = raw.Params.Select(p => new ParamDef
        {
            Card = p.Card, CardTitle = p.CardTitle, Id = p.Id, Label = p.Label,
            Min = p.Min, Max = p.Max, Step = p.Step, Unit = p.Unit, Default = p.Default,
            Signed = p.Signed, Bipolar = p.Bipolar, Decimals = p.Decimals,
            Advanced = p.Advanced, Description = p.Description ?? "",
        }).ToList();

        var cards = raw.Cards.Select(c => new CardDef
        {
            Id = c.Id, Title = c.Title, Tag = c.Tag, Icon = c.Icon,
            Chips = c.Chips,
            Selects = c.Selects?.Select(s => new SelectDef { Label = s.Label, Options = s.Options }).ToList(),
            SubToggle = c.SubToggle is null ? null : new SubToggleDef { Id = c.SubToggle.Id, Label = c.SubToggle.Label },
            Description = c.Description ?? "",
        }).ToList();

        foreach (var card in cards)
            card.Params = paramDefs.Where(p => p.Card == card.Id).ToList();

        return new EffectSpec
        {
            Cards = cards,
            Params = paramDefs,
            Tooltips = tips,
            _byId = paramDefs.ToDictionary(p => p.Id, StringComparer.Ordinal),
            _cardById = cards.ToDictionary(c => c.Id, StringComparer.Ordinal),
        };
    }

    // ── JSON 매핑용 내부 타입 ────────────────────────────────────────────
    private sealed class RawSpec
    {
        [JsonPropertyName("cards")] public List<RawCard> Cards { get; set; } = [];
        [JsonPropertyName("params")] public List<RawParam> Params { get; set; } = [];
    }

    private sealed class RawCard
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Tag { get; set; } = "";
        public string Icon { get; set; } = "";
        public List<string>? Chips { get; set; }
        public List<RawSelect>? Selects { get; set; }
        public RawSubToggle? SubToggle { get; set; }
        public string? Description { get; set; }
    }

    private sealed class RawSelect
    {
        public string Label { get; set; } = "";
        public List<string> Options { get; set; } = [];
    }

    private sealed class RawSubToggle
    {
        public string Id { get; set; } = "";
        public string Label { get; set; } = "";
    }

    private sealed class RawParam
    {
        public string Card { get; set; } = "";
        public string CardTitle { get; set; } = "";
        public string Id { get; set; } = "";
        public string Label { get; set; } = "";
        public double Min { get; set; }
        public double Max { get; set; }
        public double Step { get; set; } = 1;
        public string? Unit { get; set; }
        public double Default { get; set; }
        public bool Signed { get; set; }
        public bool Bipolar { get; set; }
        public int Decimals { get; set; }
        public bool Advanced { get; set; }
        public string? Description { get; set; }
    }
}
