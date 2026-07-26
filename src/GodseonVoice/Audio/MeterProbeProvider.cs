using NAudio.Wave;

namespace GodseonVoice.Audio;

/// <summary>
/// 신호를 건드리지 않고 블록 피크만 <see cref="AudioDiagnostics"/> 에 흘리는 통과 프로브.
/// 진단이 켜져 있을 때만 파이프라인에 끼운다(<see cref="AudioDiagnostics.Enabled"/> 확인은 호출자 몫).
/// </summary>
public sealed class MeterProbeProvider(ISampleProvider source, string slot) : ISampleProvider
{
    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        var read = source.Read(buffer, offset, count);
        if (read > 0) AudioDiagnostics.Report(slot, buffer, offset, read);
        return read;
    }
}
