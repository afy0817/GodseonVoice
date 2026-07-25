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
    /// 처음 실행했을 때의 프리셋 목록 — <b>비어 있다.</b>
    /// 미리 만들어 둔 프리셋을 넣으면 사용자가 지우는 것부터 해야 하고, 각 프리셋이
    /// 어떤 이펙트를 켜 두었는지 알기 어려워 오히려 헷갈린다.
    /// 직접 조절해 보고 마음에 드는 조합을 저장하는 편이 낫다.
    /// </summary>
    public static List<Preset> CreateBuiltIns() => [];
}
