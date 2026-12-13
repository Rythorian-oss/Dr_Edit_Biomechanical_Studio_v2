using NAudio.Dsp;
using NAudio.Wave;

namespace Dr_Edit.DSP;

public sealed class BiQuadEqSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly BiQuadFilter[] _lowFilters;
    private readonly BiQuadFilter[] _midFilters;
    private readonly BiQuadFilter[] _highFilters;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public BiQuadEqSampleProvider(ISampleProvider source, float lowDb, float midDb, float highDb)
    {
        _source = source;
        int channels = source.WaveFormat.Channels;
        int sr = source.WaveFormat.SampleRate;

        _lowFilters = new BiQuadFilter[channels];
        _midFilters = new BiQuadFilter[channels];
        _highFilters = new BiQuadFilter[channels];

        for (int ch = 0; ch < channels; ch++)
        {
            _lowFilters[ch] = BiQuadFilter.LowShelf(sr, 120f, 0.8f, lowDb);
            _midFilters[ch] = BiQuadFilter.PeakingEQ(sr, 1200f, 1.1f, midDb);
            _highFilters[ch] = BiQuadFilter.HighShelf(sr, 8000f, 0.8f, highDb);
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        int channels = _source.WaveFormat.Channels;

        for (int i = 0; i < read; i++)
        {
            int ch = i % channels;
            float s = buffer[offset + i];
            s = _lowFilters[ch].Transform(s);
            s = _midFilters[ch].Transform(s);
            s = _highFilters[ch].Transform(s);
            buffer[offset + i] = s;
        }

        return read;
    }
}