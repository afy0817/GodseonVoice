using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace GodseonVoice.Audio.Interop;

/// <summary>
/// Windows 10 2004+ 의 프로세스 단위 루프백 캡처(AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK).
/// NAudio 는 이 활성화 경로를 공개 API 로 제공하지 않으므로 ActivateAudioInterfaceAsync 를 직접 호출하고,
/// 얻은 IAudioClient 를 NAudio 의 <see cref="AudioClient"/> 래퍼에 넘겨 재사용한다.
///
/// 주의(리스크 구간): 이 API 는 OS 버전·오디오 드라이버에 따라 실패할 수 있다.
/// 실패하면 <see cref="RecordingStopped"/> 에 예외가 담기므로 호출자는 시스템 전체 루프백으로 폴백해야 한다.
/// </summary>
public sealed class ProcessLoopbackCapture : IWaveIn
{
    private const string VirtualAudioDeviceProcessLoopback = "VAD\\Process_Loopback";

    private static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");

    /// <summary>100ns 단위 버퍼 길이(20ms). MS ApplicationLoopback 샘플과 동일.</summary>
    private const long BufferDuration100Ns = 200_000;

    private readonly uint _processId;
    private readonly bool _includeProcessTree;
    private readonly ManualResetEventSlim _stop = new(false);
    private Thread? _thread;
    private volatile CaptureState _state = CaptureState.Stopped;

    public ProcessLoopbackCapture(int processId, bool includeProcessTree = true)
    {
        _processId = (uint)processId;
        _includeProcessTree = includeProcessTree;
        // 이 의사 장치는 GetMixFormat 을 지원하지 않으므로 포맷을 명시해야 한다.
        WaveFormat = new WaveFormat(48000, 16, 2);
    }

    public WaveFormat WaveFormat { get; set; }

    public CaptureState CaptureState => _state;

    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    public void StartRecording()
    {
        if (_state != CaptureState.Stopped) return;
        _stop.Reset();
        _state = CaptureState.Starting;

        // 활성화 · 초기화 · 캡처 루프를 모두 한 MTA 스레드에서 수행한다(IAudioClient 는 agile 하지 않다).
        _thread = new Thread(CaptureThread)
        {
            IsBackground = true,
            Name = "ProcessLoopbackCapture",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void StopRecording()
    {
        if (_state == CaptureState.Stopped) return;
        _state = CaptureState.Stopped;
        _stop.Set();
        if (_thread is { IsAlive: true } && _thread != Thread.CurrentThread)
            _thread.Join(1500);
        _thread = null;
    }

    public void Dispose()
    {
        StopRecording();
        _stop.Dispose();
    }

    private void CaptureThread()
    {
        Exception? error = null;
        AudioClient? client = null;
        var eventHandle = IntPtr.Zero;

        try
        {
            client = Activate();

            client.Initialize(
                AudioClientShareMode.Shared,
                AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback,
                BufferDuration100Ns,
                0,
                WaveFormat,
                Guid.Empty);

            using var waitHandle = new AutoResetEvent(false);
            eventHandle = waitHandle.SafeWaitHandle.DangerousGetHandle();
            client.SetEventHandle(eventHandle);

            var capture = client.AudioCaptureClient;
            var bytesPerFrame = WaveFormat.Channels * WaveFormat.BitsPerSample / 8;
            var scratch = new byte[WaveFormat.AverageBytesPerSecond / 4];

            client.Start();
            _state = CaptureState.Capturing;

            while (!_stop.IsSet)
            {
                if (!waitHandle.WaitOne(100)) continue;

                int packet;
                while ((packet = capture.GetNextPacketSize()) > 0)
                {
                    var ptr = capture.GetBuffer(out var frames, out var flags);
                    var bytes = frames * bytesPerFrame;
                    if (bytes > 0)
                    {
                        if (scratch.Length < bytes) scratch = new byte[bytes];
                        if (flags.HasFlag(AudioClientBufferFlags.Silent)) Array.Clear(scratch, 0, bytes);
                        else Marshal.Copy(ptr, scratch, 0, bytes);

                        DataAvailable?.Invoke(this, new WaveInEventArgs(scratch, bytes));
                    }
                    capture.ReleaseBuffer(frames);
                }
            }

        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            _state = CaptureState.Stopped;

            // WASAPI 규약: SetEventHandle 로 넘긴 핸들은 스트림을 멈추고 클라이언트를 놓을 때까지
            // 살아 있어야 한다. 그래서 waitHandle(using) 이 풀리기 전인 여기서 Stop → Dispose 를 끝낸다.
            // 루프 안에서 예외가 나도 이 순서가 지켜진다.
            try { client?.Stop(); } catch { /* 이미 멈췄거나 초기화 전이면 무시 */ }
            try { client?.Dispose(); } catch { /* 무시 */ }

            RecordingStopped?.Invoke(this, new StoppedEventArgs(error));
        }
    }

    /// <summary>프로세스 루프백 의사 장치를 활성화해 IAudioClient 를 얻는다.</summary>
    private AudioClient Activate()
    {
        var activationParams = new AudioClientActivationParams
        {
            ActivationType = 1, // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            TargetProcessId = _processId,
            LoopbackMode = _includeProcessTree ? 0 : 1,
        };

        var blobSize = Marshal.SizeOf<AudioClientActivationParams>();
        var blob = Marshal.AllocHGlobal(blobSize);
        var variant = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariantBlob>());
        try
        {
            Marshal.StructureToPtr(activationParams, blob, false);
            Marshal.StructureToPtr(new PropVariantBlob
            {
                Vt = 0x0041, // VT_BLOB
                CbSize = (uint)blobSize,
                PBlobData = blob,
            }, variant, false);

            var handler = new ActivationHandler();
            ActivateAudioInterfaceAsync(
                VirtualAudioDeviceProcessLoopback, IID_IAudioClient, variant, handler, out _);

            if (!handler.Completed.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("프로세스 루프백 오디오 인터페이스 활성화가 시간 내에 끝나지 않았습니다.");

            if (handler.HResult != 0)
                Marshal.ThrowExceptionForHR(handler.HResult);

            if (handler.Interface is not NAudio.CoreAudioApi.Interfaces.IAudioClient iface)
                throw new InvalidOperationException("프로세스 루프백용 IAudioClient 를 얻지 못했습니다.");

            return new AudioClient(iface);
        }
        finally
        {
            Marshal.FreeHGlobal(variant);
            Marshal.FreeHGlobal(blob);
        }
    }

    // ── COM interop ─────────────────────────────────────────────────────

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync(
        [In, MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [In] IntPtr activationParams,
        [In] IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    /// <summary>AUDIOCLIENT_ACTIVATION_PARAMS (프로세스 루프백 변형) — 4바이트 정수 3개.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct AudioClientActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int LoopbackMode;
    }

    /// <summary>PROPVARIANT 의 VT_BLOB 형태. x64 에서 24바이트(12번 오프셋은 패딩).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariantBlob
    {
        public ushort Vt;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public uint CbSize;
        public uint Padding;
        public IntPtr PBlobData;
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(
            [MarshalAs(UnmanagedType.Error)] out int activateResult,
            [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    /// <summary>agile 표시용 마커 인터페이스(핸들러가 아무 아파트먼트에서나 호출될 수 있게 한다).</summary>
    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject
    {
    }

    private sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public ManualResetEventSlim Completed { get; } = new(false);
        public int HResult { get; private set; }
        public object? Interface { get; private set; }

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
        {
            try
            {
                activateOperation.GetActivateResult(out var hr, out var iface);
                HResult = hr;
                Interface = iface;
            }
            catch (Exception ex)
            {
                HResult = Marshal.GetHRForException(ex);
            }
            finally
            {
                Completed.Set();
            }
        }
    }
}
