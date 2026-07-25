using System.Text.Json.Serialization;

namespace GodseonVoice.Models;

public enum ThemeMode { System, Light, Dark }

public enum BufferMode { LowLatency, Balanced, Stability }

public enum ExitMode { Tray, Quit }

public enum ExportScope { All, SelectedPreset }

/// <summary>전역 단축키 슬롯.</summary>
public enum HotkeyAction { Mute, EffectsToggle, NextPreset, PrevPreset }

/// <summary>믹싱 대상 앱 소스 하나의 세션 설정(프리셋에 포함되지 않음).</summary>
public sealed class AppSourceSetting
{
    /// <summary>프로세스 실행 파일 이름(확장자 포함, 소문자). 세션 간 식별자로 사용.</summary>
    public string ProcessName { get; set; } = "";
    public bool Checked { get; set; }
    public bool Muted { get; set; }
    public double Volume { get; set; } = 100;
}

/// <summary>장치·라우팅·모니터링 등 프리셋에 포함되지 않는 세션 설정.</summary>
public sealed class SessionSettings
{
    public string? MicDeviceId { get; set; }
    public double MicVolume { get; set; } = 82;
    public bool MicChecked { get; set; } = true;
    public bool MicMuted { get; set; }

    public string? MonitorDeviceId { get; set; }
    public bool MonitorEnabled { get; set; }
    public double MonitorVolume { get; set; } = 55;

    public List<AppSourceSetting> AppSources { get; set; } = [];
}

/// <summary>
/// %APPDATA%\GodseonVoice\settings.json 의 루트.
/// 스키마 버전이 올라가면 <see cref="Services.SettingsService"/> 에서 마이그레이션한다.
/// </summary>
public sealed class AppSettings
{
    public const string CurrentSchema = "1.4";

    public string SchemaVersion { get; set; } = CurrentSchema;

    // ── 모양 ──────────────────────────────────────────────────────────
    /// <summary>UI 언어(Assets/Strings 의 파일 이름). 지금은 한국어만 들어 있다.</summary>
    public string Culture { get; set; } = Services.LocalizationService.FallbackCulture;

    public ThemeMode Theme { get; set; } = ThemeMode.System;
    /// <summary>사용자 지정 강조색 HEX(#RRGGBB). null 이면 테마 기본값.</summary>
    public string? AccentHex { get; set; }
    public bool FollowWindowsAccent { get; set; }

    // ── 표시 옵션 ─────────────────────────────────────────────────────
    public bool ShowAdvanced { get; set; } = true;
    public bool ShowMeters { get; set; } = true;
    public bool DockOpen { get; set; } = true;

    // ── 오디오 ────────────────────────────────────────────────────────
    public int SampleRate { get; set; } = 48000;
    public BufferMode Buffer { get; set; } = BufferMode.Balanced;

    /// <summary>
    /// 소스별 지연을 서로 맞출지. 보이스 엔진을 일부 소스에만 걸면 그 소스만 42.7 ms 늦게 나가는데,
    /// 켜면 나머지 소스에도 같은 만큼 딜레이를 넣어 어긋남을 없앤다.
    /// 기본은 꺼짐 — 이펙트가 없는 앱 소리까지 늦어지기 때문이다.
    /// </summary>
    public bool AlignSourceLatency { get; set; }

    // ── 시스템 통합 ───────────────────────────────────────────────────
    public bool AutoStart { get; set; }
    public bool StartMinimized { get; set; }
    public bool TrayStatusIcon { get; set; } = true;
    public ExitMode ExitMode { get; set; } = ExitMode.Tray;
    public bool AskOnExit { get; set; } = true;
    public bool WizardCompleted { get; set; }

    // ── 단축키 ────────────────────────────────────────────────────────
    // 기본값은 전부 미지정이다. 다른 앱·게임과 충돌할 수 있어 사용자가 직접 지정할 때만 등록한다.
    public Dictionary<string, string?> Hotkeys { get; set; } = new(StringComparer.Ordinal)
    {
        [nameof(HotkeyAction.Mute)] = null,
        [nameof(HotkeyAction.EffectsToggle)] = null,
        [nameof(HotkeyAction.NextPreset)] = null,
        [nameof(HotkeyAction.PrevPreset)] = null,
    };

    // ── 프리셋 ────────────────────────────────────────────────────────
    public List<Preset> Presets { get; set; } = Preset.CreateBuiltIns();
    public string? SelectedPresetId { get; set; }

    /// <summary>
    /// 현재 편집 중(미저장 포함) 이펙트 상태. 재실행 시 그대로 복원한다.
    /// 처음 설치했을 때는 <b>모든 이펙트가 꺼져 있어</b> 마이크 소리가 손대지 않은 채로 나간다
    /// — 사용자가 켜기 전까지 아무것도 바꾸지 않는 것이 기본값으로 맞다.
    /// </summary>
    public EffectState Current { get; set; } = EffectState.CreateDefault();

    public bool MasterMute { get; set; }
    public bool EffectsOn { get; set; } = true;

    // ── 세션(프리셋 비포함) ───────────────────────────────────────────
    public SessionSettings Session { get; set; } = new();

    public string? Hotkey(HotkeyAction a) => Hotkeys.TryGetValue(a.ToString(), out var v) ? v : null;

    public void SetHotkey(HotkeyAction a, string? value) => Hotkeys[a.ToString()] = value;

    public static AppSettings CreateDefault() => new();
}
