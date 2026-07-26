using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

using GodseonVoice.Infrastructure;

namespace GodseonVoice.Services;

/// <summary>믹싱 후보로 보여 줄 「소리를 내고 있는 앱」 하나.</summary>
public sealed record AppAudioSource(
    int ProcessId,
    string ProcessName,
    string DisplayName,
    string Meta,
    bool IsPlaying,
    ImageSource? Icon);

/// <summary>
/// IAudioSessionManager2(NAudio 의 AudioSessionManager) 로 재생 중인 프로세스를 열거하고,
/// 실행 파일에서 아이콘을 추출한다. 자기 자신과 CABLE 장치의 세션은 제외한다.
/// </summary>
public sealed class AudioSessionService(AudioDeviceService devices)
{
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _iconGate = new();
    private readonly int _ownProcessId = Environment.ProcessId;

    public IReadOnlyList<AppAudioSource> GetSources()
    {
        var byProcess = new Dictionary<int, (string Name, bool Playing, float Peak)>();

        // 여기서는 장치 이름·ID 만 쓰므로 MixFormat 조회(장치마다 IAudioClient 활성화)는 건너뛴다.
        foreach (var info in devices.GetDevices(DataFlow.Render, includeFormat: false))
        {
            // 가상 케이블에 붙은 세션은 우리가 내보낸 소리(또는 그 케이블을 쓰는 다른 앱)라 건너뛴다.
            // CABLE Input 뿐 아니라 같은 케이블의 다른 엔드포인트(CABLE In 16ch 등)도 마찬가지다.
            if (AudioDeviceService.IsVirtualCable(info.Name))
                continue;

            using var device = devices.GetDevice(info.Id);
            if (device is null) continue;

            try
            {
                var sessions = device.AudioSessionManager.Sessions;
                if (sessions is null) continue;

                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    if (session.IsSystemSoundsSession) continue;

                    var pid = (int)session.GetProcessID;
                    if (pid <= 0 || pid == _ownProcessId) continue;
                    if (session.State == AudioSessionState.AudioSessionStateExpired) continue;

                    var peak = 0f;
                    try { peak = session.AudioMeterInformation.MasterPeakValue; } catch { /* 무시 */ }
                    var playing = session.State == AudioSessionState.AudioSessionStateActive;

                    if (byProcess.TryGetValue(pid, out var existing))
                    {
                        byProcess[pid] = (existing.Name,
                            existing.Playing || playing,
                            Math.Max(existing.Peak, peak));
                    }
                    else
                    {
                        byProcess[pid] = (string.Empty, playing, peak);
                    }
                }
            }
            catch (Exception ex)
            {
                App.LogError($"오디오 세션을 열거하지 못했습니다: {info.Name}", ex);
            }
        }

        var result = new List<AppAudioSource>();
        foreach (var (pid, data) in byProcess)
        {
            var (processName, displayName, path) = DescribeProcess(pid);
            if (processName is null) continue;

            var meta = Loc.T(data.Playing
                ? data.Peak > 0.0005f ? "Str.Routing.AppPlaying" : "Str.Routing.AppSilent"
                : "Str.Routing.AppIdle");

            result.Add(new AppAudioSource(pid, processName, displayName, meta, data.Playing, LoadIcon(path)));
        }

        return result
            .OrderByDescending(s => s.IsPlaying)
            .ThenBy(s => s.DisplayName, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>
    /// pid → 설명 캐시. MainModule 과 FileVersionInfo 는 디스크를 타는 비싼 호출인데
    /// 라우팅 팝업을 열 때마다 UI 스레드에서 프로세스 수만큼 반복된다.
    /// pid 는 재사용될 수 있으므로 값싼 ProcessName 을 함께 키로 삼아 검증한다
    /// — 이름까지 같으면 결과도 어차피 같다.
    /// </summary>
    private readonly Dictionary<int, (string Name, string? ProcessName, string DisplayName, string? Path)> _describeCache = [];

    private (string? ProcessName, string DisplayName, string? Path) DescribeProcess(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var name = process.ProcessName;

            if (_describeCache.TryGetValue(pid, out var hit) && hit.Name == name)
                return (hit.ProcessName, hit.DisplayName, hit.Path);

            var exeName = name + ".exe";
            string? path = null;
            var display = name;

            try
            {
                path = process.MainModule?.FileName;
                if (path is not null)
                {
                    var version = FileVersionInfo.GetVersionInfo(path);
                    if (!string.IsNullOrWhiteSpace(version.FileDescription))
                        display = version.FileDescription!;
                }
            }
            catch { /* 권한 부족 시 프로세스 이름만 사용 */ }

            var result = (exeName.ToLowerInvariant(), display, path);

            // 죽은 프로세스 항목이 쌓이지 않게 가끔 통째로 비운다(다음 열거에서 다시 채워진다).
            if (_describeCache.Count > 256) _describeCache.Clear();
            _describeCache[pid] = (name, result.Item1, display, path);

            return result;
        }
        catch
        {
            return (null, string.Empty, null);
        }
    }

    private ImageSource? LoadIcon(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

        lock (_iconGate)
        {
            if (_iconCache.TryGetValue(path, out var cached)) return cached;
        }

        ImageSource? image = null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is not null)
            {
                image = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
            }
        }
        catch (Exception ex)
        {
            App.LogError($"아이콘을 추출하지 못했습니다: {path}", ex);
        }

        lock (_iconGate)
        {
            _iconCache[path] = image;
        }
        return image;
    }
}
