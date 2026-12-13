using System;
using NAudio.Wave;

namespace Dr_Edit.DSP;

public sealed class DynamicsCompressorSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly float _thresholdLinear;
    private readonly float _ratio;
    private readonly float _makeupGain;
    private readonly float _attackCoeff;
    private readonly float _releaseCoeff;
    private float _envelope;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public DynamicsCompressorSampleProvider(ISampleProvider source, float amount0To1)
    {
        _source = source;
        float amt = Math.Clamp(amount0To1, 0f, 1f);

        float thresholdDb = -6f - (amt * 24f);
        _thresholdLinear = MathF.Pow(10f, thresholdDb / 20f);
        _ratio = 1.5f + (amt * 6.5f);
        float makeupDb = amt * 6.5f;
        _makeupGain = MathF.Pow(10f, makeupDb / 20f);

        float sr = source.WaveFormat.SampleRate;
        _attackCoeff = MathF.Exp(-1f / (0.008f * sr));
        _releaseCoeff = MathF.Exp(-1f / (0.120f * sr));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        int channels = _source.WaveFormat.Channels;

        for (int i = 0; i < read; i += channels)
        {
            float peak = MathF.Abs(buffer[offset + i]);
            if (channels > 1 && i + 1 < read)
                peak = MathF.Max(peak, MathF.Abs(buffer[offset + i + 1]));

            float coeff = peak > _envelope ? _attackCoeff : _releaseCoeff;
            _envelope = coeff * _envelope + (1f - coeff) * peak;

            float gain = 1f;
            if (_envelope > _thresholdLinear && _envelope > 1e-6f)
            {
                float overRatio = _envelope / _thresholdLinear;
                float compressedRatio = MathF.Pow(overRatio, 1f / _ratio);
                gain = (compressedRatio / overRatio);
            }

            float finalGain = gain * _makeupGain;
            for (int ch = 0; ch < channels && i + ch < read; ch++)
                buffer[offset + i + ch] *= finalGain;
        }

        return read;
    }
}

public sealed class SidechainEnvelopeBus
{
    private volatile float _currentEnvelope;
    public float CurrentEnvelope => _currentEnvelope;
    public void UpdateEnvelope(float env) => _currentEnvelope = env;
}

public sealed class SidechainSenderSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly SidechainEnvelopeBus _bus;
    private readonly float _attack;
    private readonly float _release;
    private float _env;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public SidechainSenderSampleProvider(ISampleProvider source, SidechainEnvelopeBus bus)
    {
        _source = source;
        _bus = bus;
        float sr = source.WaveFormat.SampleRate;
        _attack = MathF.Exp(-1f / (0.015f * sr));
        _release = MathF.Exp(-1f / (0.280f * sr));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        for (int i = 0; i < read; i++)
        {
            float abs = MathF.Abs(buffer[offset + i]);
            float c = abs > _env ? _attack : _release;
            _env = c * _env + (1f - c) * abs;
        }
        _bus.UpdateEnvelope(_env);
        return read;
    }
}

public sealed class SidechainDuckerSampleProvider(ISampleProvider source, SidechainEnvelopeBus bus) : ISampleProvider
{
    private readonly ISampleProvider _source = source;
    private readonly SidechainEnvelopeBus _bus = bus;
    private float _smoothedGain = 1.0f;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        float keyEnv = _bus.CurrentEnvelope;

        float targetGain = keyEnv > 0.025f
            ? Math.Clamp(1.0f - (keyEnv * 4.5f), 0.30f, 1.0f)
            : 1.0f;

        for (int i = 0; i < read; i++)
        {
            _smoothedGain = 0.995f * _smoothedGain + 0.005f * targetGain;
            buffer[offset + i] *= _smoothedGain;
        }
        return read;
    }
}