using System.Threading;
using NAudio.Wave;

namespace GodseonVoice.Audio;

/// <summary>여러 캡처 소스를 더해 하나의 스트림으로 만든다. 소스 목록은 원자적으로 교체된다.</summary>
public sealed class MixProvider(int sampleRate, int channels) : ISampleProvider
{
    private CaptureSource[] _sources = [];

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);

    public void SetSources(IEnumerable<CaptureSource> sources)
        => Volatile.Write(ref _sources, sources.ToArray());

    public int Read(float[] buffer, int offset, int count)
    {
        Array.Clear(buffer, offset, count);

        var sources = Volatile.Read(ref _sources);
        foreach (var s in sources)
            s.MixInto(buffer, offset, count);

        return count;
    }
}
