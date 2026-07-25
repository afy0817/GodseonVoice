using System.Diagnostics;
using Microsoft.Win32;

namespace GodseonVoice.Services;

public enum VbCableStatus
{
    /// <summary>CABLE Input / Output 두 장치가 모두 감지됨.</summary>
    Installed,

    /// <summary>감지되지 않음 — 사용자가 직접 설치해야 한다.</summary>
    NotInstalled,

    /// <summary>설치는 끝난 것 같지만 장치가 아직 안 잡힘 — 재부팅이 필요하다.</summary>
    RebootRequired,
}

/// <summary>
/// VB-Cable 가상 장치 감지와 설치 안내.
///
/// 이 앱은 VB-Cable 을 <b>함께 배포하지 않는다.</b> VB-Audio 의 배포 정책은 도네이션웨어 조건
/// (최종 사용자가 VB-Audio 제품으로 인식하고 기부할 수 있어야 함)을 지키면 번들과 사일런트 설치를
/// 허용하지만, 대신 설치하면 VB-Audio 의 사용 조건 화면을 건너뛰고 그 고지 의무를 이 앱이 지게 된다.
/// 그래서 설치 파일을 넣거나 대신 내려받지 않고 <see cref="OpenDownloadPage"/> 로
/// 공식 페이지를 열어 사용자가 직접 받아 설치하게 한다.
///
/// 재부팅은 절대 자동으로 하지 않는다 — 사용자가 「지금 재시작」을 누를 때만 <see cref="ScheduleRestart"/> 를 호출한다.
/// </summary>
public sealed class VbCableService(AudioDeviceService devices)
{
    /// <summary>VB-Audio 공식 배포 페이지. 설치 파일 직링크가 아니라 안내 페이지를 연다.</summary>
    public const string DownloadPageUrl = "https://vb-audio.com/Cable/";

    private const string RunOnceKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    private const string RunOnceValueName = "GodseonVoiceSetupResume";

    public bool IsInstalled => devices.IsCableInstalled();

    public VbCableStatus GetStatus()
        => IsInstalled ? VbCableStatus.Installed : VbCableStatus.NotInstalled;

    /// <summary>기본 브라우저로 VB-Audio 공식 다운로드 페이지를 연다.</summary>
    public static bool OpenDownloadPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(DownloadPageUrl) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            App.LogError("VB-Cable 다운로드 페이지를 열지 못했습니다.", ex);
            return false;
        }
    }

    /// <summary>
    /// 사용자가 직접 설치한 뒤 「다시 검사」를 눌렀을 때. 장치 재검색을 한 번 시도하고
    /// 잠깐 기다렸다 다시 조회한다(운이 좋으면 재부팅 없이 잡힌다).
    /// </summary>
    public async Task<VbCableStatus> RecheckAsync(CancellationToken ct = default)
    {
        if (await WaitForDeviceAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false))
            return VbCableStatus.Installed;

        TryScanDevices();
        if (await WaitForDeviceAsync(TimeSpan.FromSeconds(4), ct).ConfigureAwait(false))
            return VbCableStatus.Installed;

        return VbCableStatus.NotInstalled;
    }

    private async Task<bool> WaitForDeviceAsync(TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (devices.IsCableInstalled()) return true;
            await Task.Delay(500, ct).ConfigureAwait(false);
        }
        return devices.IsCableInstalled();
    }

    /// <summary>pnputil /scan-devices — 재부팅 없이 새 장치가 인식되는 경우가 있다.</summary>
    private static void TryScanDevices()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "pnputil.exe",
                Arguments = "/scan-devices",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(8000);
        }
        catch (Exception ex)
        {
            // 실패해도 무해하다 — 재부팅 안내로 넘어간다.
            App.LogError("pnputil /scan-devices 실행 실패(무시)", ex);
        }
    }

    /// <summary>
    /// 재부팅 후 앱이 다시 뜨도록 RunOnce 에 등록하고 5초 뒤 재시작한다.
    /// 반드시 사용자가 「지금 재시작」을 눌렀을 때만 호출할 것.
    /// </summary>
    public bool ScheduleRestart()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunOnceKey, writable: true);
                key?.SetValue(RunOnceValueName, $"\"{exe}\"");
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/r /t 5",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            return true;
        }
        catch (Exception ex)
        {
            App.LogError("재시작을 예약하지 못했습니다.", ex);
            return false;
        }
    }

    /// <summary>RunOnce 예약을 취소한다(사용자가 재시작을 미뤘을 때).</summary>
    public static void CancelScheduledRestart()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunOnceKey, writable: true);
            key?.DeleteValue(RunOnceValueName, throwOnMissingValue: false);
            Process.Start(new ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/a",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
        catch { /* 예약이 없으면 무시 */ }
    }
}
