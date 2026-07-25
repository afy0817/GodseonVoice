// ─────────────────────────────────────────────────────────────────────────────
//  아래 이름 → 코드포인트 표는 Material Symbols 배포물의 .codepoints 파일에서
//  이 앱이 쓰는 항목만 추린 것이다.
//
//      Copyright Google LLC
//      Licensed under the Apache License, Version 2.0
//      https://github.com/google/material-design-icons
//      전문: licenses/MaterialSymbols-Apache-2.0.txt
// ─────────────────────────────────────────────────────────────────────────────

namespace GodseonVoice.Infrastructure;

/// <summary>
/// Material Symbols Outlined 아이콘 이름 → 코드포인트 매핑.
/// WPF 에서는 리거처(`graphic_eq` → 글리프) 대신 코드포인트를 직접 쓰는 편이 안정적이다.
/// 값은 google/material-design-icons 의 variablefont codepoints 파일에서 생성했다.
/// 새 아이콘을 임의로 추가하지 말 것 (README §11 목록 기준).
/// </summary>
public static class MaterialSymbols
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.Ordinal)
    {
        ["add_circle"]               = "\ue990",
        ["arrow_back"]               = "\ue5c4",
        ["arrow_forward"]            = "\ue5c8",
        ["auto_fix_high"]            = "\ue663",
        ["block"]                    = "\uf08c",
        ["bookmark_add"]             = "\ue598",
        ["bookmarks"]                = "\ue98b",
        ["brightness_auto"]          = "\ue1ab",
        ["cable"]                    = "\uefe6",
        ["call_split"]               = "\ue0b6",
        ["check"]                    = "\ue668",
        ["check_circle"]             = "\uf0be",
        ["chevron_right"]            = "\ue5cc",
        ["close"]                    = "\ue5cd",
        ["compress"]                 = "\ue94d",
        ["dark_mode"]                = "\ue51c",
        ["delete"]                   = "\ue92e",
        ["deployed_code"]            = "\uf720",
        ["description"]              = "\ue873",
        ["do_not_disturb_on"]        = "\uf08f",
        ["download"]                 = "\uf090",
        ["edit"]                     = "\uf097",
        ["equalizer"]                = "\ue01d",
        ["error"]                    = "\uf8b6",
        ["expand_less"]              = "\ue5ce",
        ["expand_more"]              = "\ue5cf",
        ["folder_open"]              = "\ue2c8",
        ["graphic_eq"]               = "\ue1b8",
        ["headphones"]               = "\uf01f",
        ["help"]                     = "\ue8fd",
        ["info"]                     = "\ue88e",
        ["keyboard"]                 = "\ue312",
        ["keyboard_command_key"]     = "\ueae7",
        ["light_mode"]               = "\ue518",
        ["memory"]                   = "\ue322",
        ["mic"]                      = "\ue31d",
        ["mic_external_on"]          = "\uef5a",
        ["mic_off"]                  = "\ue02b",
        ["music_note"]               = "\ue405",
        ["open_in_new"]              = "\ue89e",
        ["palette"]                  = "\ue40a",
        ["power_settings_new"]       = "\uf8c7",
        ["public"]                   = "\ue80b",
        ["record_voice_over"]        = "\ue91f",
        ["refresh"]                  = "\ue5d5",
        ["restart_alt"]              = "\uf053",
        ["save"]                     = "\ue161",
        ["settings"]                 = "\ue8b8",
        ["settings_applications"]    = "\ue8b9",
        ["shield"]                   = "\ue9e0",
        ["sports_esports"]           = "\uea28",
        ["surround_sound"]           = "\ue049",
        ["swap_horiz"]               = "\ue8d4",
        ["swap_vert"]                = "\ue8d5",
        ["sync"]                     = "\ue627",
        ["sync_saved_locally"]       = "\uf820",
        ["task_alt"]                 = "\ue2e6",
        ["timer"]                    = "\ue425",
        ["toys"]                     = "\ue332",
        ["tune"]                     = "\ue429",
        ["undo"]                     = "\ue166",
        ["upload_file"]              = "\ue9fc",
        ["volume_off"]               = "\ue04f",
        ["volume_up"]                = "\ue050",
        ["warning"]                  = "\uf083",
    };

    /// <summary>아이콘 이름에 해당하는 글리프. 미등록 이름은 빈 문자열을 돌려준다.</summary>
    public static string Glyph(string? name)
        => name is not null && Map.TryGetValue(name, out var g) ? g : string.Empty;

    public static bool Has(string? name) => name is not null && Map.ContainsKey(name);
}