using NAudio.Wave;

namespace Dr_Edit.Core;

public static class WaveformPeakGenerator
{
    public static Task<(float[] PeaksL, float[] PeaksR, TimeSpan Duration, int SampleRate, int Channels)> ExtractStereoPeaksAsync(
        string filePath,
        int bucketCount = 800,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            using var reader = new AudioFileReader(filePath);
            var duration = reader.TotalTime;
            var sampleRate = reader.WaveFormat.SampleRate;
            var channels = reader.WaveFormat.Channels;

            long totalFloats = reader.Length / 4; // AudioFileReader outputs 32-bit IEEE float
            if (totalFloats <= 0)
                return (Array.Empty<float>(), Array.Empty<float>(), duration, sampleRate, channels);

            int floatsPerBucket = Math.Max(channels, (int)(totalFloats / bucketCount));
            floatsPerBucket -= floatsPerBucket % channels;
            if (floatsPerBucket <= 0) floatsPerBucket = channels;

            var peaksL = new float[bucketCount];
            var peaksR = new float[bucketCount];
            var buffer = new float[floatsPerBucket];

            for (int b = 0; b < bucketCount; b++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = reader.Read(buffer, 0, floatsPerBucket);
                if (read == 0) break;

                float maxL = 0f, maxR = 0f;
                for (int i = 0; i < read; i += channels)
                {
                    float l = MathF.Abs(buffer[i]);
                    float r = channels > 1 && i + 1 < read ? MathF.Abs(buffer[i + 1]) : l;
                    if (l > maxL) maxL = l;
                    if (r > maxR) maxR = r;
                }
                peaksL[b] = Math.Clamp(maxL, 0f, 1f);
                peaksR[b] = Math.Clamp(maxR, 0f, 1f);
            }

            return (peaksL, peaksR, duration, sampleRate, channels);
        }, cancellationToken);
    }

    public static Task<List<AudioClipRegion>> DetectNonSilentRegionsAsync(
        string filePath,
        float thresholdDb = -42f,
        int minSilenceMs = 400,
        bool tightenGaps = true,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            using var reader = new AudioFileReader(filePath);
            int sr = reader.WaveFormat.SampleRate;
            int ch = reader.WaveFormat.Channels;
            float linearThreshold = MathF.Pow(10f, thresholdDb / 20f);

            int windowFrames = Math.Max(1, sr / 50); // 20 ms analysis windows
            var buffer = new float[windowFrames * ch];
            int minSilentWindows = Math.Max(1, minSilenceMs / 20);

            var activeWindows = new List<bool>();
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                float maxAmp = 0f;
                for (int i = 0; i < read; i++)
                {
                    float a = MathF.Abs(buffer[i]);
                    if (a > maxAmp) maxAmp = a;
                }
                activeWindows.Add(maxAmp >= linearThreshold);
            }

            int silentRun = 0;
            for (int i = 0; i < activeWindows.Count; i++)
            {
                if (!activeWindows[i])
                {
                    silentRun++;
                }
                else
                {
                    if (silentRun > 0 && silentRun < minSilentWindows && i - silentRun > 0)
                    {
                        for (int j = i - silentRun; j < i; j++)
                            activeWindows[j] = true;
                    }
                    silentRun = 0;
                }
            }

            var regions = new List<AudioClipRegion>();
            TimeSpan timelineCursor = TimeSpan.Zero;
            int startWin = -1;

            for (int i = 0; i <= activeWindows.Count; i++)
            {
                bool isActive = i < activeWindows.Count && activeWindows[i];
                if (isActive && startWin < 0)
                {
                    startWin = i;
                }
                else if (!isActive && startWin >= 0)
                {
                    var srcStart = TimeSpan.FromMilliseconds(Math.Max(0, startWin * 20 - 40));
                    var srcEnd = TimeSpan.FromMilliseconds(Math.Min(reader.TotalTime.TotalMilliseconds, i * 20 + 60));
                    var dur = srcEnd - srcStart;
                    if (dur.TotalMilliseconds >= 120)
                    {
                        regions.Add(new AudioClipRegion
                        {
                            SourceStart = srcStart,
                            Duration = dur,
                            TimelineOffset = tightenGaps ? timelineCursor : srcStart,
                            FadeIn = TimeSpan.FromMilliseconds(15),
                            FadeOut = TimeSpan.FromMilliseconds(15)
                        });
                        timelineCursor += dur + TimeSpan.FromMilliseconds(60);
                    }
                    startWin = -1;
                }
            }

            if (regions.Count == 0)
            {
                regions.Add(new AudioClipRegion
                {
                    SourceStart = TimeSpan.Zero,
                    Duration = reader.TotalTime,
                    TimelineOffset = TimeSpan.Zero
                });
            }

            return regions;
        }, cancellationToken);
    }
}