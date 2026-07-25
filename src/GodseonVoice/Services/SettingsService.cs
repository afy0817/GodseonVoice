using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using GodseonVoice.Models;

namespace GodseonVoice.Services;

/// <summary>%APPDATA%\GodseonVoice\settings.json 의 로드 · 저장 · 마이그레이션.</summary>
public sealed class SettingsService
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 한글을 \uXXXX 로 escape 하지 않음
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GodseonVoice");

    public static string FilePath { get; } = Path.Combine(Folder, "settings.json");

    private readonly object _gate = new();

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return AppSettings.CreateDefault();
            var text = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(text, Json);
            if (loaded is null) return AppSettings.CreateDefault();
            Migrate(loaded);
            Normalize(loaded);
            return loaded;
        }
        catch (Exception ex)
        {
            // 손상된 파일은 옆에 백업만 남기고 기본값으로 시작한다.
            App.LogError("설정 파일을 읽을 수 없어 기본값으로 시작합니다.", ex);
            TryBackupCorrupt();
            return AppSettings.CreateDefault();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(Folder);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
                // 원자적 교체: 쓰다가 죽어도 기존 파일이 살아 있다.
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
        }
        catch (Exception ex)
        {
            App.LogError("설정을 저장하지 못했습니다.", ex);
        }
    }

    private static void TryBackupCorrupt()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var bak = FilePath + ".corrupt";
            File.Copy(FilePath, bak, overwrite: true);
        }
        catch { /* 백업 실패는 무시 */ }
    }

    /// <summary>구 스키마 → 현재 스키마. 알 수 없는 상위 버전은 값 그대로 두고 무시한다.</summary>
    private static void Migrate(AppSettings s)
    {
        if (string.IsNullOrEmpty(s.SchemaVersion)) s.SchemaVersion = AppSettings.CurrentSchema;
        // 1.4 가 첫 배포 스키마다. 이후 버전 추가 시 여기서 단계별 변환.
        s.SchemaVersion = AppSettings.CurrentSchema;
    }

    /// <summary>누락된 파라미터·토글 키를 spec 기본값으로 채운다.</summary>
    private static void Normalize(AppSettings s)
    {
        var spec = EffectSpec.Instance;

        void Fill(EffectState st)
        {
            foreach (var p in spec.Params)
                if (!st.Params.ContainsKey(p.Id)) st.Params[p.Id] = p.Default;
                else st.Params[p.Id] = Math.Clamp(st.Params[p.Id], p.Min, p.Max);

            foreach (var c in spec.Cards)
            {
                st.Enabled.TryAdd(c.Id, false);
                if (!st.Chips.ContainsKey(c.Id))
                    st.Chips[c.Id] = c.Chips is { Count: > 0 } ? c.Chips[0] : null;
                if (c.Chips is { Count: > 0 }) st.CustomChips.TryAdd(c.Id, false);
                if (c.SubToggle is not null) st.Enabled.TryAdd(c.SubToggle.Id, true);
            }
        }

        Fill(s.Current);
        foreach (var p in s.Presets) Fill(p.State);

        // 프리셋은 비어 있는 게 정상이다(기본 제공 프리셋 없음). 선택 id 는 목록에 있을 때만 유지한다.
        if (s.Presets.All(p => p.Id != s.SelectedPresetId))
            s.SelectedPresetId = s.Presets.Count > 0 ? s.Presets[0].Id : null;

        if (s.SampleRate is not (44100 or 48000)) s.SampleRate = 48000;
        s.Session.MonitorVolume = Math.Clamp(s.Session.MonitorVolume, 0, 100);
        s.Session.MicVolume = Math.Clamp(s.Session.MicVolume, 0, 100);
    }
}
