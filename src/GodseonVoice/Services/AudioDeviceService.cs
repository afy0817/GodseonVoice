using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace GodseonVoice.Services;

public sealed record AudioDeviceInfo(string Id, string Name, DataFlow Flow, int SampleRate, int Channels)
{
    public override string ToString() => Name;
}

/// <summary>
/// WASAPI 장치 열거 + VB-Cable 장치 감지 + 장치 변경 알림.
/// 장치 추가/제거/기본 장치 변경 시 <see cref="DevicesChanged"/> 가 (UI 스레드가 아닌 곳에서) 발생한다.
/// </summary>
public sealed class AudioDeviceService : IDisposable, IMMNotificationClient
{
    public const string CableRenderName = "CABLE Input";
    public const string CableCaptureName = "CABLE Output";

    private readonly MMDeviceEnumerator _enumerator = new();
    private bool _registered;

    public event EventHandler? DevicesChanged;

    public AudioDeviceService()
    {
        try
        {
            _enumerator.RegisterEndpointNotificationCallback(this);
            _registered = true;
        }
        catch (Exception ex)
        {
            App.LogError("장치 변경 알림을 등록하지 못했습니다.", ex);
        }
    }

    /// <summary>
    /// 활성 장치 목록. <paramref name="includeFormat"/> 가 true 면 장치마다 MixFormat 을 읽어
    /// 샘플레이트·채널을 채운다 — 이건 장치마다 IAudioClient 를 하나씩 활성화하는 비싼 호출이라,
    /// 이름·ID 만 필요한 곳(CABLE 감지 · 세션 열거)에서는 false 로 건너뛴다.
    /// </summary>
    public IReadOnlyList<AudioDeviceInfo> GetDevices(DataFlow flow, bool includeFormat = true)
    {
        var list = new List<AudioDeviceInfo>();
        try
        {
            foreach (var d in _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                using (d)
                {
                    int rate = 48000, channels = 2;
                    if (includeFormat)
                    {
                        try
                        {
                            var fmt = d.AudioClient.MixFormat;
                            rate = fmt.SampleRate;
                            channels = fmt.Channels;
                        }
                        catch { /* 일부 장치는 MixFormat 조회가 실패한다 */ }
                    }

                    list.Add(new AudioDeviceInfo(d.ID, d.FriendlyName, flow, rate, channels));
                }
            }
        }
        catch (Exception ex)
        {
            App.LogError("오디오 장치를 열거하지 못했습니다.", ex);
        }
        return list;
    }

    /// <summary>ID 로 장치를 얻는다. 없으면 null. 반환된 MMDevice 는 호출자가 Dispose 한다.</summary>
    public MMDevice? GetDevice(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        try { return _enumerator.GetDevice(id); }
        catch { return null; }
    }

    public MMDevice? GetDefaultDevice(DataFlow flow, Role role = Role.Multimedia)
    {
        try
        {
            return _enumerator.HasDefaultAudioEndpoint(flow, role)
                ? _enumerator.GetDefaultAudioEndpoint(flow, role)
                : null;
        }
        catch { return null; }
    }

    /// <summary>이름에 "CABLE Input" 이 들어간 재생 장치(= 앱이 최종 믹스를 보내는 곳).</summary>
    public AudioDeviceInfo? FindCableInput()
        => GetDevices(DataFlow.Render, includeFormat: false).FirstOrDefault(d => Contains(d.Name, CableRenderName));

    /// <summary>이름에 "CABLE Output" 이 들어간 녹음 장치(= 통화 앱이 마이크로 고르는 것).</summary>
    public AudioDeviceInfo? FindCableOutput()
        => GetDevices(DataFlow.Capture, includeFormat: false).FirstOrDefault(d => Contains(d.Name, CableCaptureName));

    /// <summary>CABLE Input / Output 두 장치가 모두 있으면 true.</summary>
    public bool IsCableInstalled() => FindCableInput() is not null && FindCableOutput() is not null;

    private static bool Contains(string haystack, string needle)
        => haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        if (_registered)
        {
            try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { /* 무시 */ }
            _registered = false;
        }
        _enumerator.Dispose();
    }

    // ── IMMNotificationClient ───────────────────────────────────────────
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Raise();
    public void OnDeviceAdded(string pwstrDeviceId) => Raise();
    public void OnDeviceRemoved(string deviceId) => Raise();
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => Raise();
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    private void Raise() => DevicesChanged?.Invoke(this, EventArgs.Empty);
}
