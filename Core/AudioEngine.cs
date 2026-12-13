using Dr_Edit.DSP;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Dr_Edit.Core;

public sealed class AudioEngine : IDisposable
{
    private WasapiOut? _outputDevice;
    private WasapiCapture? _liveCapture;
    private List<IDisposable> _playbackDisposables = [];
    private TimeSpan _playbackStartOffset = TimeSpan.Zero;
    private TimeSpan _playbackTotalDuration;

    public float CurrentPeakLeft { get; private set; }
    public float CurrentPeakRight { get; private set; }
    public bool IsPlaying => _outputDevice?.PlaybackState == PlaybackState.Playing;
    public bool IsLiveInputActive => _liveCapture != null;

    public TimeSpan CurrentPlayheadPosition
    {
        get
        {
            if (_outputDevice == null) return _playbackStartOffset;
            double sec = _outputDevice.GetPosition() / (double)_outputDevice.OutputWaveFormat.AverageBytesPerSecond;
            return _playbackStartOffset + TimeSpan.FromSeconds(sec);
        }
    }

    public event Action<float[]>? LiveSpectrumUpdated;

    public (ISampleProvider MasterProvider, List<IDisposable> Disposables, TimeSpan MaxDuration) BuildMixGraph(
        IReadOnlyList<AudioTrackModel> tracks,
        int targetSampleRate = 44100,
        float masterVolume = 1.0f,
        TimeSpan startAt = default,
        bool attachSpectrumTap = true)
    {
        var disposables = new List<IDisposable>();
        try
        {
            bool anySolo = tracks.Any(t => t.IsSolo && !string.IsNullOrEmpty(t.FilePath));
            var activeTracks = tracks
                .Where(t => !string.IsNullOrEmpty(t.FilePath) && (anySolo ? t.IsSolo : !t.IsMuted))
                .ToList();

            var trackMixInputs = new List<ISampleProvider>();
            TimeSpan maxDuration = TimeSpan.Zero;
            var sidechainBus = new SidechainEnvelopeBus();

            for (int tIdx = 0; tIdx < activeTracks.Count; tIdx++)
            {
                var track = activeTracks[tIdx];
                var clipProviders = new List<ISampleProvider>();

                var regions = track.Clips.Count > 0
                    ? track.Clips
                    :
                    [
                        new() { SourceStart = TimeSpan.Zero, Duration = track.TotalDuration, TimelineOffset = TimeSpan.Zero }
                    ];

                foreach (var clip in regions)
                {
                    if (clip.Duration <= TimeSpan.Zero) continue;
                    var clipEnd = clip.TimelineOffset + clip.Duration;
                    if (clipEnd > maxDuration) maxDuration = clipEnd;

                    if (clipEnd <= startAt) continue;

                    var reader = new AudioFileReader(track.FilePath!);
                    disposables.Add(reader);

                    TimeSpan extraSkip = startAt > clip.TimelineOffset ? startAt - clip.TimelineOffset : TimeSpan.Zero;
                    TimeSpan effectiveSkip = clip.SourceStart + extraSkip;
                    TimeSpan effectiveTake = clip.Duration - extraSkip;
                    TimeSpan effectiveDelay = clip.TimelineOffset > startAt ? clip.TimelineOffset - startAt : TimeSpan.Zero;

                    if (effectiveTake <= TimeSpan.Zero || effectiveSkip >= reader.TotalTime)
                        continue;

                    if (effectiveSkip + effectiveTake > reader.TotalTime)
                        effectiveTake = reader.TotalTime - effectiveSkip;

                    ISampleProvider clipChain = new OffsetSampleProvider(reader)
                    {
                        SkipOver = effectiveSkip,
                        Take = effectiveTake,
                        DelayBy = effectiveDelay
                    };

                    if (clipChain.WaveFormat.SampleRate != targetSampleRate)
                        clipChain = new WdlResamplingSampleProvider(clipChain, targetSampleRate);

                    if (clipChain.WaveFormat.Channels == 1)
                        clipChain = new MonoToStereoSampleProvider(clipChain);

                    clipChain = new ClipFadeSampleProvider(clipChain, effectiveTake, clip.FadeIn, clip.FadeOut);
                    clipProviders.Add(clipChain);
                }

                if (clipProviders.Count == 0) continue;

                ISampleProvider trackChain = clipProviders.Count == 1
                    ? clipProviders[0]
                    : new MixingSampleProvider(clipProviders);

                if (MathF.Abs(track.EqLowDb) > 0.1f || MathF.Abs(track.EqMidDb) > 0.1f || MathF.Abs(track.EqHighDb) > 0.1f)
                    trackChain = new BiQuadEqSampleProvider(trackChain, track.EqLowDb, track.EqMidDb, track.EqHighDb);

                if (track.CompressorAmount > 0.02f)
                    trackChain = new DynamicsCompressorSampleProvider(trackChain, track.CompressorAmount);

                if (tracks.Count > 0 && track.Id == tracks[0].Id)
                    trackChain = new SidechainSenderSampleProvider(trackChain, sidechainBus);
                else if (track.DuckToTrackOne)
                    trackChain = new SidechainDuckerSampleProvider(trackChain, sidechainBus);

                if (MathF.Abs(track.Volume - 1.0f) > 0.001f)
                    trackChain = new VolumeSampleProvider(trackChain) { Volume = track.Volume };

                if (MathF.Abs(track.Pan) > 0.001f)
                {
                    var mono = new StereoToMonoSampleProvider(trackChain);
                    trackChain = new PanningSampleProvider(mono) { Pan = Math.Clamp(track.Pan, -1f, 1f) };
                }

                trackMixInputs.Add(trackChain);
            }

            if (trackMixInputs.Count == 0)
            {
                var silence = new SilenceProvider(WaveFormat.CreateIeeeFloatWaveFormat(targetSampleRate, 2)).ToSampleProvider();
                return (silence, disposables, TimeSpan.Zero);
            }

            ISampleProvider mixer = new MixingSampleProvider(trackMixInputs);

            if (MathF.Abs(masterVolume - 1.0f) > 0.001f)
                mixer = new VolumeSampleProvider(mixer) { Volume = masterVolume };

            var meter = new MeteringSampleProvider(mixer, targetSampleRate / 25);
            meter.StreamVolume += (_, e) =>
            {
                if (e.MaxSampleValues.Length >= 2)
                {
                    CurrentPeakLeft = e.MaxSampleValues[0];
                    CurrentPeakRight = e.MaxSampleValues[1];
                }
                else if (e.MaxSampleValues.Length == 1)
                {
                    CurrentPeakLeft = CurrentPeakRight = e.MaxSampleValues[0];
                }
            };

            ISampleProvider tail = meter;
            if (attachSpectrumTap)
            {
                var fftTap = new FftTapSampleProvider(meter, 1024);
                fftTap.FftCalculated += bins => LiveSpectrumUpdated?.Invoke(bins);
                tail = fftTap;
            }

            return (tail, disposables, maxDuration);
        }
        catch
        {
            foreach (var d in disposables) d.Dispose();
            throw;
        }
    }

    public void StartPlayback(IReadOnlyList<AudioTrackModel> tracks, float masterVolume, TimeSpan startAt, Action onPlaybackStopped)
    {
        StopLiveInput();
        StopPlayback();

        var (master, disposables, maxDuration) = BuildMixGraph(tracks, 44100, masterVolume, startAt, attachSpectrumTap: true);
        if (maxDuration <= TimeSpan.Zero || startAt >= maxDuration)
        {
            foreach (var d in disposables) d.Dispose();
            return;
        }

        _playbackStartOffset = startAt;
        _playbackTotalDuration = maxDuration;
        _playbackDisposables = disposables;

        _outputDevice = new WasapiOut(AudioClientShareMode.Shared, 50);
        _outputDevice.PlaybackStopped += (_, _) =>
        {
            CurrentPeakLeft = 0f;
            CurrentPeakRight = 0f;
            onPlaybackStopped();
        };
        _outputDevice.Init(master);
        _outputDevice.Play();
    }

    public void PausePlayback() => _outputDevice?.Pause();

    public void StopPlayback()
    {
        if (_outputDevice != null)
        {
            _outputDevice.Stop();
            _outputDevice.Dispose();
            _outputDevice = null;
        }
        foreach (var d in _playbackDisposables)
            d.Dispose();
        _playbackDisposables.Clear();
        CurrentPeakLeft = 0f;
        CurrentPeakRight = 0f;
    }

    public void StartLiveInput(bool useSystemLoopback = false)
    {
        StopPlayback();
        StopLiveInput();

        _liveCapture = useSystemLoopback ? new WasapiLoopbackCapture() : new WasapiCapture();
        const int fftLength = 1024;
        int m = (int)Math.Log2(fftLength);
        var fftBuffer = new Complex[fftLength];
        var magnitudes = new float[fftLength / 2];
        int bufferPos = 0;

        _liveCapture.DataAvailable += (_, e) =>
        {
            if (e.BytesRecorded == 0) return;
            var wf = _liveCapture.WaveFormat;
            int bytesPerSample = wf.BitsPerSample / 8;
            int channels = wf.Channels;
            int step = bytesPerSample * channels;

            float peakL = 0f, peakR = 0f;

            for (int offset = 0; offset + step <= e.BytesRecorded; offset += step)
            {
                float left = ReadNormalizedSample(e.Buffer, offset, wf);
                float right = channels > 1 ? ReadNormalizedSample(e.Buffer, offset + bytesPerSample, wf) : left;

                if (MathF.Abs(left) > peakL) peakL = MathF.Abs(left);
                if (MathF.Abs(right) > peakR) peakR = MathF.Abs(right);

                float mono = 0.5f * (left + right);
                double window = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * bufferPos / (fftLength - 1)));
                fftBuffer[bufferPos].X = (float)(mono * window);
                fftBuffer[bufferPos].Y = 0f;
                bufferPos++;

                if (bufferPos >= fftLength)
                {
                    bufferPos = 0;
                    FastFourierTransform.FFT(true, m, fftBuffer);
                    int half = fftLength / 2;
                    for (int i = 0; i < half; i++)
                    {
                        float re = fftBuffer[i].X;
                        float im = fftBuffer[i].Y;
                        float mag = MathF.Sqrt(re * re + im * im);
                        float db = 20f * MathF.Log10(Math.Max(mag, 1e-6f));
                        magnitudes[i] = Math.Clamp((db + 75f) / 75f, 0f, 1f);
                    }
                    LiveSpectrumUpdated?.Invoke((float[])magnitudes.Clone());
                }
            }

            CurrentPeakLeft = peakL;
            CurrentPeakRight = peakR;
        };

        _liveCapture.StartRecording();
    }

    private static float ReadNormalizedSample(byte[] buffer, int offset, WaveFormat wf)
    {
        if (wf.Encoding == WaveFormatEncoding.IeeeFloat && wf.BitsPerSample == 32)
            return BitConverter.ToSingle(buffer, offset);
        if (wf.BitsPerSample == 16)
            return BitConverter.ToInt16(buffer, offset) / 32768f;
        if (wf.BitsPerSample == 32)
            return BitConverter.ToInt32(buffer, offset) / (float)int.MaxValue;
        return 0f;
    }

    public void StopLiveInput()
    {
        if (_liveCapture != null)
        {
            _liveCapture.StopRecording();
            _liveCapture.Dispose();
            _liveCapture = null;
        }
        CurrentPeakLeft = 0f;
        CurrentPeakRight = 0f;
    }

    public async Task ExportMixAsync(
        IReadOnlyList<AudioTrackModel> tracks,
        string outputPath,
        float masterVolume = 1.0f,
        ExportAudioFormat format = ExportAudioFormat.Wav24Bit,
        MasteringTarget mastering = MasteringTarget.StreamingMinus14Lufs,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await Task.Run(() =>
        {
            const int sr = 44100;
            var (master, disposables, maxDuration) = BuildMixGraph(tracks, sr, masterVolume, TimeSpan.Zero, attachSpectrumTap: false);
            try
            {
                if (maxDuration <= TimeSpan.Zero)
                    throw new InvalidOperationException("No active audio data to export.");

                var rendered = new List<float>((int)(maxDuration.TotalSeconds * sr * 2));
                var buf = new float[sr * 2];
                int read;
                long estSamples = (long)(maxDuration.TotalSeconds * sr * 2);

                while ((read = master.Read(buf, 0, buf.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    for (int i = 0; i < read; i++)
                        rendered.Add(buf[i]);

                    if (estSamples > 0)
                        progress?.Report((int)Math.Clamp((rendered.Count * 65L) / estSamples, 0, 65));
                }

                if (rendered.Count == 0)
                    throw new InvalidOperationException("Rendered stream was empty.");

                float maxPeak = 1e-6f;
                double sumSq = 0;
                for (int i = 0; i < rendered.Count; i++)
                {
                    float a = MathF.Abs(rendered[i]);
                    if (a > maxPeak) maxPeak = a;
                    sumSq += rendered[i] * (double)rendered[i];
                }
                float rms = MathF.Sqrt((float)(sumSq / rendered.Count));
                float currentRmsDb = 20f * MathF.Log10(Math.Max(rms, 1e-6f));

                float targetGain = mastering switch
                {
                    MasteringTarget.PeakMinus1dB => 0.891f / maxPeak,
                    MasteringTarget.PodcastMinus16Lufs => MathF.Pow(10f, (-16f - currentRmsDb) / 20f),
                    MasteringTarget.StreamingMinus14Lufs => MathF.Pow(10f, (-14f - currentRmsDb) / 20f),
                    _ => 1.0f
                };
                targetGain = Math.Clamp(targetGain, 0.1f, 8.0f);

                var finalArray = rendered.ToArray();
                for (int i = 0; i < finalArray.Length; i++)
                {
                    float s = finalArray[i] * targetGain;
                    if (MathF.Abs(s) > 0.85f)
                        s = MathF.Sign(s) * (0.85f + 0.13f * MathF.Tanh((MathF.Abs(s) - 0.85f) / 0.13f));
                    finalArray[i] = Math.Clamp(s, -0.98f, 0.98f);
                }

                progress?.Report(80);

                if (format == ExportAudioFormat.Mp3HighQuality320)
                {
                    MediaFoundationApi.Startup();
                    var provider = new RawSourceWaveStream(
                        FloatTo16BitBytes(finalArray), 0, finalArray.Length * 2, new WaveFormat(sr, 16, 2));
                    MediaFoundationEncoder.EncodeToMp3(provider, outputPath, 320000);
                }
                else
                {
                    int bits = format == ExportAudioFormat.Wav24Bit ? 24 : 16;
                    using var writer = new WaveFileWriter(outputPath, new WaveFormat(sr, bits, 2));
                    writer.WriteSamples(finalArray, 0, finalArray.Length);
                }

                progress?.Report(100);
            }
            finally
            {
                foreach (var d in disposables) d.Dispose();
            }
        }, cancellationToken);
    }

    public async Task ExportAllStemsAsync(
        IReadOnlyList<AudioTrackModel> tracks,
        string targetFolder,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var active = tracks.Where(t => !t.IsMuted && !string.IsNullOrEmpty(t.FilePath)).ToList();
        for (int i = 0; i < active.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var t = active[i];
            string safeName = string.Join("_", t.Name.Split(Path.GetInvalidFileNameChars()));
            string outPath = Path.Combine(targetFolder, $"{safeName}_STEM.wav");
            await ExportMixAsync([t], outPath, 1.0f, ExportAudioFormat.Wav24Bit, MasteringTarget.PeakMinus1dB, null, cancellationToken);
            progress?.Report(((i + 1) * 100) / active.Count);
        }
    }

    private static byte[] FloatTo16BitBytes(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short s = (short)Math.Clamp(samples[i] * 32767f, short.MinValue, short.MaxValue);
            bytes[i * 2] = (byte)(s & 0xFF);
            bytes[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
        }
        return bytes;
    }

    public void Dispose()
    {
        StopLiveInput();
        StopPlayback();
        GC.SuppressFinalize(this);
    }
}