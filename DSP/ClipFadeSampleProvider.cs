using NAudio.Wave;

namespace Dr_Edit.DSP;

public sealed class ClipFadeSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly long _totalFrames;
    private readonly long _fadeInFrames;
    private readonly long _fadeOutFrames;
    private long _positionFrames;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public ClipFadeSampleProvider(ISampleProvider source, TimeSpan clipDuration, TimeSpan fadeIn, TimeSpan fadeOut)
    {
        _source = source;
        int sr = source.WaveFormat.SampleRate;
        _totalFrames = Math.Max(1, (long)(clipDuration.TotalSeconds * sr));
        _fadeInFrames = Math.Min(_totalFrames / 2, (long)(fadeIn.TotalSeconds * sr));
        _fadeOutFrames = Math.Min(_totalFrames / 2, (long)(fadeOut.TotalSeconds * sr));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        int channels = _source.WaveFormat.Channels;

        for (int i = 0; i < read; i += channels)
        {
            float gain = 1.0f;
            if (_fadeInFrames > 0 && _positionFrames < _fadeInFrames)
            {
                gain = _positionFrames / (float)_fadeInFrames;
            }
            else if (_fadeOutFrames > 0 && _positionFrames > _totalFrames - _fadeOutFrames)
            {
                long rem = Math.Max(0, _totalFrames - _positionFrames);
                gain = rem / (float)_fadeOutFrames;
            }

            for (int ch = 0; ch < channels && i + ch < read; ch++)
                buffer[offset + i + ch] *= gain;

            _positionFrames++;
        }

        return read;
    }
}