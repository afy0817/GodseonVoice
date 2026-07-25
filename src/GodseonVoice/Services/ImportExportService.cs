using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using GodseonVoice.Models;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.Services;

/// <summary>가져오기 결과 화면에 뿌릴 항목별 상태.</summary>
public enum ImportItemStatus { Added, Overwritten, Applied, Partial, Skipped, Error }

public sealed record ImportItem(string Name, string Detail, ImportItemStatus Status);

public sealed record ImportResult(
    bool Success,
    string FileName,
    string SchemaVersion,
    long FileSizeBytes,
    DateTime? ExportedAt,
    IReadOnlyList<ImportItem> Items,
    string? ErrorMessage = null)
{
    public int AddedCount => Items.Count(i => i.Status == ImportItemStatus.Added);
    public int OverwrittenCount => Items.Count(i => i.Status == ImportItemStatus.Overwritten);
    public int SkippedCount => Items.Count(i => i.Status == ImportItemStatus.Skipped);
    public int ErrorCount => Items.Count(i => i.Status == ImportItemStatus.Error);
}

/// <summary>내보내기 파일의 루트.</summary>
public sealed class ExportBundle
{
    public string SchemaVersion { get; set; } = AppSettings.CurrentSchema;
    public DateTime ExportedAt { get; set; } = DateTime.Now;
    public string Scope { get; set; } = "all";
    public List<Preset> Presets { get; set; } = [];
    public Dictionary<string, string?>? Hotkeys { get; set; }
    public SystemBlock? System { get; set; }
    public AppearanceBlock? Appearance { get; set; }

    public sealed class SystemBlock
    {
        public bool AutoStart { get; set; }
        public bool StartMinimized { get; set; }
        public bool TrayStatusIcon { get; set; }
        public ExitMode ExitMode { get; set; }
        public bool AskOnExit { get; set; }
        public int SampleRate { get; set; }
        public BufferMode Buffer { get; set; }
        public bool ShowAdvanced { get; set; }
        public bool ShowMeters { get; set; }
    }

    public sealed class AppearanceBlock
    {
        public ThemeMode Theme { get; set; }
        public string? AccentHex { get; set; }
        public bool FollowWindowsAccent { get; set; }
    }
}

/// <summary>
/// 설정 내보내기 · 불러오기.
/// 입출력 장치와 앱 라우팅(세션 설정)은 내보내지도, 가져오지도 않는다.
/// </summary>
public sealed class ImportExportService
{
    private static readonly JsonSerializerOptions Options = new(SettingsService.Json)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string SuggestFileName() => $"mic-mixer-settings-{DateTime.Now:yyyy-MM-dd}.json";

    public void Export(AppSettings settings, ExportScope scope, string path)
    {
        var bundle = new ExportBundle
        {
            Scope = scope == ExportScope.All ? "all" : "preset",
        };

        if (scope == ExportScope.All)
        {
            bundle.Presets = settings.Presets.Select(p => p.Clone()).ToList();
            bundle.Hotkeys = new Dictionary<string, string?>(settings.Hotkeys);
            bundle.System = new ExportBundle.SystemBlock
            {
                AutoStart = settings.AutoStart,
                StartMinimized = settings.StartMinimized,
                TrayStatusIcon = settings.TrayStatusIcon,
                ExitMode = settings.ExitMode,
                AskOnExit = settings.AskOnExit,
                SampleRate = settings.SampleRate,
                Buffer = settings.Buffer,
                ShowAdvanced = settings.ShowAdvanced,
                ShowMeters = settings.ShowMeters,
            };
            bundle.Appearance = new ExportBundle.AppearanceBlock
            {
                Theme = settings.Theme,
                AccentHex = settings.AccentHex,
                FollowWindowsAccent = settings.FollowWindowsAccent,
            };
        }
        else
        {
            var selected = settings.Presets.FirstOrDefault(p => p.Id == settings.SelectedPresetId);
            if (selected is not null) bundle.Presets = [selected.Clone()];
        }

        File.WriteAllText(path, JsonSerializer.Serialize(bundle, Options));
    }

    /// <summary>
    /// 가져오기. 같은 이름의 프리셋은 내용이 다르면 덮어쓰고, 같으면 건너뛴다.
    /// 알 수 없는(상위 버전) 파라미터는 오류로 보고하고 무시한다.
    /// </summary>
    public ImportResult Import(AppSettings settings, string path, out AppSettings? backup)
    {
        backup = null;
        var info = new FileInfo(path);
        var items = new List<ImportItem>();

        ExportBundle? bundle;
        try
        {
            bundle = JsonSerializer.Deserialize<ExportBundle>(File.ReadAllText(path), Options);
        }
        catch (Exception ex)
        {
            App.LogError("설정 파일을 읽을 수 없습니다.", ex);
            return new ImportResult(false, info.Name, "?", info.Length, null, items,
                Loc.T("Str.Import.BadFormat", ex.Message));
        }

        if (bundle is null)
            return new ImportResult(false, info.Name, "?", info.Length, null, items,
                Loc.T("Str.Import.Empty"));

        // 되돌리기용 스냅샷
        backup = Clone(settings);

        var spec = EffectSpec.Instance;
        var knownParams = spec.Params.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var incoming in bundle.Presets)
        {
            var unknown = incoming.State.Params.Keys.Where(k => !knownParams.Contains(k)).ToList();
            foreach (var key in unknown) incoming.State.Params.Remove(key);

            var existing = settings.Presets.FirstOrDefault(p =>
                string.Equals(p.Name, incoming.Name, StringComparison.CurrentCulture));

            if (existing is null)
            {
                incoming.Id = Guid.NewGuid().ToString("N")[..8];
                settings.Presets.Add(incoming);
                items.Add(new ImportItem(incoming.Name, Loc.T("Str.Import.PresetAdded"), ImportItemStatus.Added));
            }
            else if (existing.State.ValueEquals(incoming.State)
                     && string.Equals(existing.Hotkey, incoming.Hotkey, StringComparison.Ordinal))
            {
                items.Add(new ImportItem(incoming.Name, Loc.T("Str.Import.PresetSame"), ImportItemStatus.Skipped));
            }
            else
            {
                existing.State = incoming.State;
                existing.Color = incoming.Color;
                existing.Hotkey = incoming.Hotkey;
                var detail = Loc.T("Str.Import.PresetParams")
                             + (string.IsNullOrEmpty(incoming.Hotkey) ? "" : Loc.T("Str.Import.PresetHotkey", incoming.Hotkey!));
                items.Add(new ImportItem(incoming.Name, detail, ImportItemStatus.Overwritten));
            }

            if (unknown.Count > 0)
                items.Add(new ImportItem(
                    Loc.T("Str.Import.UnknownParams", string.Join(", ", unknown)),
                    Loc.T("Str.Import.UnknownParamsDetail", bundle.SchemaVersion),
                    ImportItemStatus.Error));
        }

        if (bundle.Hotkeys is { Count: > 0 })
        {
            var conflicts = new List<string>();
            foreach (var (key, value) in bundle.Hotkeys)
            {
                if (value is not null && !HotkeyGesture.TryParse(value, out _))
                {
                    conflicts.Add(value);
                    continue;
                }
                settings.Hotkeys[key] = value;
            }

            items.Add(conflicts.Count > 0
                ? new ImportItem(Loc.T("Str.Import.Hotkeys", bundle.Hotkeys.Count),
                    Loc.T("Str.Import.HotkeyConflicts", string.Join(", ", conflicts)), ImportItemStatus.Partial)
                : new ImportItem(Loc.T("Str.Import.Hotkeys", bundle.Hotkeys.Count), Loc.T("Str.Import.HotkeysAllApplied"), ImportItemStatus.Applied));
        }

        if (bundle.System is { } sys)
        {
            settings.AutoStart = sys.AutoStart;
            settings.StartMinimized = sys.StartMinimized;
            settings.TrayStatusIcon = sys.TrayStatusIcon;
            settings.ExitMode = sys.ExitMode;
            settings.AskOnExit = sys.AskOnExit;
            settings.SampleRate = sys.SampleRate is 44100 or 48000 ? sys.SampleRate : settings.SampleRate;
            settings.Buffer = sys.Buffer;
            settings.ShowAdvanced = sys.ShowAdvanced;
            settings.ShowMeters = sys.ShowMeters;
            items.Add(new ImportItem(Loc.T("Str.Import.SystemSettings"), Loc.T("Str.Import.SystemSettingsDetail"), ImportItemStatus.Applied));
        }

        if (bundle.Appearance is { } look)
        {
            settings.Theme = look.Theme;
            settings.AccentHex = look.AccentHex;
            settings.FollowWindowsAccent = look.FollowWindowsAccent;
            items.Add(new ImportItem(Loc.T("Str.Import.Appearance"), Loc.T("Str.Import.AppearanceDetail"), ImportItemStatus.Applied));
        }

        return new ImportResult(true, info.Name, bundle.SchemaVersion, info.Length, bundle.ExportedAt, items);
    }

    /// <summary>되돌리기용 딥 카피.</summary>
    public static AppSettings Clone(AppSettings settings)
        => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, Options), Options)!;
}
