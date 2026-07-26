using System.Text.Json.Serialization;

namespace GodseonVoice.Models;

/// <summary>프리셋 색 태그. 목업의 dot 색과 1:1 대응.</summary>
public enum PresetColor
{
    Accent,
    Tertiary,
    Ok,
    Info,
}

public sealed class Preset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public PresetColor Color { get; set; } = PresetColor.Accent;

    /// <summary>단축키 문자열(예: "Ctrl+1"). 미지정이면 null.</summary>
    public string? Hotkey { get; set; }

    public EffectState State { get; set; } = EffectState.CreateDefault();

    [JsonIgnore] public string HotkeyDisplay => string.IsNullOrEmpty(Hotkey)
        ? Services.LocalizationService.Instance.Get("Str.Common.Unassigned")
        : Hotkey!;
    [JsonIgnore] public string Summary => State.Summary;

    public Preset Clone() => new()
    {
        Id = Id, Name = Name, Color = Color, Hotkey = Hotkey, State = State.Clone(),
    };

    /// <summary>
    /// 처음 실행했을 때 들어 있는 프리셋 2개.
    ///
    /// 프리셋이 하나도 없으면 「프리셋이 뭘 하는 건지」 감이 안 잡히므로, 바로 눌러 볼 수 있는
    /// 대표 조합만 둘 남긴다. 어떤 카드가 켜지는지는 목록의 요약 줄에 그대로 보인다.
    /// 이미 쓰던 사용자에게는 주입되지 않는다 — 설정 파일에 프리셋 항목이 있으면 그쪽이 쓰인다.
    /// </summary>
    public static List<Preset> CreateBuiltIns() =>
    [
        new()
        {
            Id = "echo",
            Name = "에코",
            Color = PresetColor.Accent,
            State = EffectState.CreateDefault("echo", "autotune", "comp", "limiter"),
        },
        new()
        {
            Id = "clean",
            Name = "방송용 클린",
            Color = PresetColor.Ok,
            State = EffectState.CreateDefault("gate", "comp", "limiter", "eq"),
        },
    ];
}
