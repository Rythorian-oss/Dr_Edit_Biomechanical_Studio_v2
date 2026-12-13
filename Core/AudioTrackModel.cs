using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Dr_Edit.Core;

public sealed class AudioClipRegion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public TimeSpan SourceStart { get; set; } = TimeSpan.Zero;
    public TimeSpan Duration { get; set; } = TimeSpan.Zero;
    public TimeSpan TimelineOffset { get; set; } = TimeSpan.Zero;
    public TimeSpan FadeIn { get; set; } = TimeSpan.FromMilliseconds(15);
    public TimeSpan FadeOut { get; set; } = TimeSpan.FromMilliseconds(15);

    [JsonIgnore]
    public TimeSpan TimelineEnd => TimelineOffset + Duration;
}

public sealed class AudioTrackModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Untitled Track";
    public string? FilePath { get; set; }
    public TimeSpan TotalDuration { get; set; } = TimeSpan.Zero;
    public int SampleRate { get; set; } = 44100;
    public int Channels { get; set; } = 2;

    // Non-destructive Multi-Clip Regions (supports Razor Split, Silence Strip, Drag Trim)
    public List<AudioClipRegion> Clips { get; set; } = [];

    // Channel Strip Mix Controls
    public float Volume { get; set; } = 1.0f;         // 0.0 to 1.5
    public float Pan { get; set; } = 0.0f;            // -1.0 (L) to +1.0 (R)
    public bool IsMuted { get; set; }
    public bool IsSolo { get; set; }

    // Per-Track Pro DSP Rack
    public float EqLowDb { get; set; } = 0f;          // -12 dB to +12 dB (120 Hz Low Shelf)
    public float EqMidDb { get; set; } = 0f;          // -12 dB to +12 dB (1.2 kHz Bell)
    public float EqHighDb { get; set; } = 0f;         // -12 dB to +12 dB (8 kHz High Shelf)
    public float CompressorAmount { get; set; } = 0f; // 0.0 to 1.0 (Threshold & Ratio macro)
    public bool DuckToTrackOne { get; set; }          // Sidechain auto-ducking against Track 01

    // Stereo Visual Waveform Peaks (rebuilt on load, ignored in JSON project file)
    [JsonIgnore]
    public float[] PeaksLeft { get; set; } = [];

    [JsonIgnore]
    public float[] PeaksRight { get; set; } = [];

    public AudioTrackModel CloneState()
    {
        var copy = new AudioTrackModel
        {
            Id = Id,
            Name = Name,
            FilePath = FilePath,
            TotalDuration = TotalDuration,
            SampleRate = SampleRate,
            Channels = Channels,
            Volume = Volume,
            Pan = Pan,
            IsMuted = IsMuted,
            IsSolo = IsSolo,
            EqLowDb = EqLowDb,
            EqMidDb = EqMidDb,
            EqHighDb = EqHighDb,
            CompressorAmount = CompressorAmount,
            DuckToTrackOne = DuckToTrackOne,
            PeaksLeft = PeaksLeft,
            PeaksRight = PeaksRight
        };
        foreach (var c in Clips)
        {
            copy.Clips.Add(new AudioClipRegion
            {
                Id = c.Id,
                SourceStart = c.SourceStart,
                Duration = c.Duration,
                TimelineOffset = c.TimelineOffset,
                FadeIn = c.FadeIn,
                FadeOut = c.FadeOut
            });
        }
        return copy;
    }
}