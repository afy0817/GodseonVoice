using NAudio.Wave;

namespace GodseonVoice.Audio;

/// <summary>3채널 이상 입력을 앞쪽 두 채널만 남긴 스테레오로 줄인다.</summary>
public sealed class MultiChannelToStereoProvider(ISampleProvider source) : ISampleProvider
{
    private readonly int _sourceChannels = source.WaveFormat.Channels;
    private float[] _buffer = [];

    public WaveFormat WaveFormat { get; } =
        WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);

    public int Read(float[] buffer, int offset, int count)
    {
        var frames = count / 2;
        var needed = frames * _sourceChannels;
        if (_buffer.Length < needed) _buffer = new float[needed];

        var read = source.Read(_buffer, 0, needed);
        var readFrames = read / _sourceChannels;

        for (var f = 0; f < readFrames; f++)
        {
            buffer[offset + f * 2] = _buffer[f * _sourceChannels];
            buffer[offset + f * 2 + 1] = _buffer[f * _sourceChannels + 1];
        }
        return readFrames * 2;
    }
}
