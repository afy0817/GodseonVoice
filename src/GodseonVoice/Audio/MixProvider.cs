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
        // Array.Clear 금지: WasapiOut(NAudio SampleToWaveProvider)이 넘기는 버퍼는 byte[] 를
        // float[] 로 재해석한 WaveBuffer 라서 배열의 런타임 타입이 byte[] 다. Array.Clear 는
        // 런타임 타입 기준으로 동작해 count 「바이트」(= count/4 플로트)만 지워지고, 안 지워진
        // 3/4 구간에는 이전 블록의 샘플이 남아 아래 += 로 끝없이 누적된다 — VB-CABLE 설치 후
        // 「소리를 넣을 때마다 노이즈가 쌓이고 절대 안 내려오는」 버그의 원인이 이것이었다.
        // (케이블이 없을 때의 SilentClock 은 진짜 float[] 를 넘겨서 증상이 없었다.)
        // 인덱서 쓰기는 정적 타입(float[]) 기준이라 안전하다.
        for (var i = 0; i < count; i++) buffer[offset + i] = 0f;

        var sources = Volatile.Read(ref _sources);
        foreach (var s in sources)
            s.MixInto(buffer, offset, count);

        // 진단: 모든 소스 합산 직후(마스터 리미터 전).
        if (AudioDiagnostics.Enabled) AudioDiagnostics.Report("mix", buffer, offset, count);

        return count;
    }
}
