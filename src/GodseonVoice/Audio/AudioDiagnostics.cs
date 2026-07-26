using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using GodseonVoice.Services;

namespace GodseonVoice.Audio;

/// <summary>
/// 신호 경로 진단 로거 — 「노이즈가 누적되고 안 내려온다」 류의 문제를 잡기 위한 것.
///
/// 신호가 지나가는 각 지점(cap → in → post → mix → out)의 블록 피크를 모아
/// 0.5초마다 <c>%APPDATA%\GodseonVoice\diag.log</c> 에 한 줄씩 남긴다.
/// 어느 열에서 지속 신호가 처음 나타나는지 보면 발원지를 특정할 수 있다:
///
///   cap  : 장치 캡처 원본(포맷 변환 직후, 리샘플 전) — 여기부터 올라가 있으면 장치·드라이버·Windows 쪽
///   in   : 리샘플·채널 변환 뒤(이펙트 전)           — cap 은 조용한데 여기만 올라가면 변환 파이프라인
///   post : 이펙트 체인 + 지연 보정 뒤(볼륨 곱하기 전) — in 은 조용한데 여기만 올라가면 DSP
///   mix  : 모든 소스 합산 직후                       — post 는 조용한데 여기만 올라가면 믹서(유령 소스)
///   out  : 마스터 리미터 + 출력 탭                   — 장치로 나가는 최종 값
///
/// Debug 빌드에서는 항상 켜지고, Release 에서는 환경 변수 GODSEON_DIAG=1 로 켠다.
/// 꺼져 있으면 모든 호출이 bool 체크 한 번으로 끝난다(오디오 스레드 부담 없음).
/// </summary>
public static class AudioDiagnostics
{
    public static readonly bool Enabled;

    private const long MaxFileBytes = 8 * 1024 * 1024;
    private const int FlushIntervalMs = 500;

    private static readonly ConcurrentDictionary<string, float> Peaks = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, long> Counts = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<string> Events = new();
    private static Func<string>? _snapshot;

    static AudioDiagnostics()
    {
#if DEBUG
        Enabled = true;
#else
        Enabled = Environment.GetEnvironmentVariable("GODSEON_DIAG") == "1";
#endif
        if (!Enabled) return;

        try
        {
            Directory.CreateDirectory(SettingsService.Folder);
            var path = FilePath;
            if (File.Exists(path) && new FileInfo(path).Length > MaxFileBytes) File.Delete(path);
        }
        catch { /* 진단이 앱을 막으면 안 된다 */ }

        Event($"===== 진단 세션 시작 · v{typeof(AudioDiagnostics).Assembly.GetName().Version?.ToString(3)} =====");

        var thread = new Thread(WriterLoop)
        {
            IsBackground = true,
            Name = "AudioDiagWriter",
            Priority = ThreadPriority.BelowNormal,
        };
        thread.Start();
    }

    private static string FilePath => Path.Combine(SettingsService.Folder, "diag.log");

    /// <summary>블록을 훑어 피크를 슬롯에 기록한다. NaN·∞ 는 개수만 센다(<c>슬롯.nan</c>).</summary>
    public static void Report(string slot, float[] buffer, int offset, int count)
    {
        if (!Enabled) return;

        var peak = 0f;
        var bad = 0;
        for (var i = 0; i < count; i++)
        {
            var a = Math.Abs(buffer[offset + i]);
            if (!float.IsFinite(a)) { bad++; continue; }
            if (a > peak) peak = a;
        }

        Peak(slot, peak);
        if (bad > 0) Count(slot + ".nan", bad);
    }

    /// <summary>이번 플러시 구간의 최댓값만 유지한다.</summary>
    public static void Peak(string slot, float value)
    {
        if (!Enabled) return;
        while (true)
        {
            if (!Peaks.TryGetValue(slot, out var old))
            {
                if (Peaks.TryAdd(slot, value)) return;
                continue;
            }
            if (value <= old || Peaks.TryUpdate(slot, value, old)) return;
        }
    }

    /// <summary>누적 카운터(드롭된 샘플 수 등).</summary>
    public static void Count(string slot, long delta)
    {
        if (!Enabled || delta == 0) return;
        while (true)
        {
            if (!Counts.TryGetValue(slot, out var old))
            {
                if (Counts.TryAdd(slot, delta)) return;
                continue;
            }
            if (Counts.TryUpdate(slot, old + delta, old)) return;
        }
    }

    /// <summary>단발 사건(장치 열림·정지·폴백·상태 전환). 다음 플러시 때 자기 줄로 나간다.</summary>
    public static void Event(string message)
    {
        if (!Enabled) return;
        Events.Enqueue($"{DateTime.Now:HH:mm:ss.fff} EV  {message}");
    }

    /// <summary>
    /// 엔진이 매 플러시마다 덧붙일 상태 한 줄(소스 목록·버퍼 길이·출력 경로)을 제공한다.
    /// 엔진 시작 시 등록하고 정지 시 null 로 되돌린다. 쓰기 스레드에서 호출되므로 짧고 안전해야 한다.
    /// </summary>
    public static void SetSnapshotProvider(Func<string>? provider) => Volatile.Write(ref _snapshot, provider);

    // ── 쓰기 스레드 ─────────────────────────────────────────────────────

    private static void WriterLoop()
    {
        var sb = new StringBuilder(512);
        var keys = new List<string>();

        while (true)
        {
            Thread.Sleep(FlushIntervalMs);

            sb.Clear();
            while (Events.TryDequeue(out var ev)) sb.AppendLine(ev);

            var snapshot = Volatile.Read(ref _snapshot);
            if (snapshot is not null)
            {
                sb.Append(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(" | ");

                keys.Clear();
                keys.AddRange(Peaks.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (var key in keys)
                {
                    if (!Peaks.TryGetValue(key, out var v)) continue;
                    Peaks[key] = 0; // 다음 구간을 위해 리셋
                    sb.Append(key).Append('=').Append(Db(v)).Append(' ');
                }

                if (!Counts.IsEmpty)
                {
                    keys.Clear();
                    keys.AddRange(Counts.Keys);
                    keys.Sort(StringComparer.Ordinal);
                    foreach (var key in keys)
                        if (Counts.TryGetValue(key, out var c) && c > 0)
                            sb.Append(key).Append('=').Append(c).Append(' ');
                }

                sb.Append("| ");
                try { sb.Append(snapshot()); }
                catch (Exception ex) { sb.Append("snapshot-error: ").Append(ex.Message); }
                sb.AppendLine();
            }

            if (sb.Length == 0) continue;

            try { File.AppendAllText(FilePath, sb.ToString()); }
            catch { /* 다음 주기에 다시 시도 */ }
        }
    }

    private static string Db(float v)
        => v <= 1e-6f ? "-inf" : (20 * Math.Log10(v)).ToString("0.0", CultureInfo.InvariantCulture);
}
