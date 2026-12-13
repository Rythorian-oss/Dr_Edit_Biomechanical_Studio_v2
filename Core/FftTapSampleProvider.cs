using NAudio.Dsp;
using NAudio.Wave;

namespace Dr_Edit.Core;

public sealed class FftTapSampleProvider(ISampleProvider source, int fftLength = 1024) : ISampleProvider
{
    private readonly ISampleProvider _source = source;
    private readonly int _fftLength = fftLength;
    private readonly int _m = (int)Math.Log2(fftLength);
    private readonly Complex[] _fftBuffer = new Complex[fftLength];
    private readonly float[] _magnitudes = new float[fftLength / 2];
    private int _bufferPos;

    public event Action<float[]>? FftCalculated;
    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int samplesRead = _source.Read(buffer, offset, count);
        int channels = _source.WaveFormat.Channels;

        for (int i = 0; i < samplesRead; i += channels)
        {
            float sample = buffer[offset + i];
            if (channels > 1 && i + 1 < samplesRead)
                sample = 0.5f * (sample + buffer[offset + i + 1]);

            double window = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * _bufferPos / (_fftLength - 1)));
            _fftBuffer[_bufferPos].X = (float)(sample * window);
            _fftBuffer[_bufferPos].Y = 0f;
            _bufferPos++;

            if (_bufferPos >= _fftLength)
            {
                _bufferPos = 0;
                FastFourierTransform.FFT(true, _m, _fftBuffer);
                int half = _fftLength / 2;
                for (int b = 0; b < half; b++)
                {
                    float re = _fftBuffer[b].X;
                    float im = _fftBuffer[b].Y;
                    float mag = MathF.Sqrt(re * re + im * im);
                    float db = 20f * MathF.Log10(Math.Max(mag, 1e-6f));
                    _magnitudes[b] = Math.Clamp((db + 75f) / 75f, 0f, 1f);
                }
                FftCalculated?.Invoke((float[])_magnitudes.Clone());
            }
        }

        return samplesRead;
    }
}