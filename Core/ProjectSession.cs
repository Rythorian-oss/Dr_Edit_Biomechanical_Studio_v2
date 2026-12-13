using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Dr_Edit.Core;

public enum MasteringTarget
{
    PeakMinus1dB,
    PodcastMinus16Lufs,
    StreamingMinus14Lufs
}

public enum ExportAudioFormat
{
    Wav16Bit,
    Wav24Bit,
    Mp3HighQuality320
}

public sealed class ProjectSessionData
{
    public string Version { get; set; } = "3.0-Biomech";
    public float MasterVolume { get; set; } = 1.0f;
    public MasteringTarget MasteringPreset { get; set; } = MasteringTarget.StreamingMinus14Lufs;
    public List<AudioTrackModel> Tracks { get; set; } = [];
}

public sealed class UndoRedoManager
{
    private readonly Stack<string> _undoStack = new();
    private readonly Stack<string> _redoStack = new();

    private static readonly JsonSerializerOptions CompactJsonOpts = new() { WriteIndented = false };
    private static readonly JsonSerializerOptions IndentedJsonOpts = new() { WriteIndented = true };

    public bool CanUndo => _undoStack.Count > 1;
    public bool CanRedo => _redoStack.Count > 0;

    public void RecordSnapshot(IReadOnlyList<AudioTrackModel> tracks, float masterVolume)
    {
        var snap = new ProjectSessionData
        {
            MasterVolume = masterVolume,
            Tracks = [.. tracks.Select(t => t.CloneState())]
        };
        string json = JsonSerializer.Serialize(snap, CompactJsonOpts);
        if (_undoStack.Count > 0 && _undoStack.Peek() == json)
            return;

        _undoStack.Push(json);
        _redoStack.Clear();
    }

    public ProjectSessionData? Undo()
    {
        if (!CanUndo) return null;
        string current = _undoStack.Pop();
        _redoStack.Push(current);
        return JsonSerializer.Deserialize<ProjectSessionData>(_undoStack.Peek(), CompactJsonOpts);
    }

    public ProjectSessionData? Redo()
    {
        if (!CanRedo) return null;
        string next = _redoStack.Pop();
        _undoStack.Push(next);
        return JsonSerializer.Deserialize<ProjectSessionData>(next, CompactJsonOpts);
    }

    public static void SaveToFile(string path, IReadOnlyList<AudioTrackModel> tracks, float masterVolume, MasteringTarget target)
    {
        var data = new ProjectSessionData
        {
            MasterVolume = masterVolume,
            MasteringPreset = target,
            Tracks = [.. tracks.Select(t => t.CloneState())]
        };
        string json = JsonSerializer.Serialize(data, IndentedJsonOpts);
        File.WriteAllText(path, json);
    }

    public static ProjectSessionData LoadFromFile(string path)
    {
        string json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<ProjectSessionData>(json, IndentedJsonOpts)
               ?? throw new InvalidDataException("Invalid .dredit project file.");
    }
}