using Dr_Edit.AI;
using Dr_Edit.Core;

namespace Dr_Edit.UI;

public sealed class AudioTrackControl : UserControl
{
    public AudioTrackModel Model { get; }
    public event EventHandler? EditCommitted;
    public event EventHandler<TimeSpan>? SeekRequested;
    public event EventHandler<AudioTrackControl>? RemoveRequested;
    public event EventHandler<SeparatedStemsResult>? StemsSeparated;

    private readonly Label _titleLabel;
    private readonly Label _metaLabel;
    private readonly Button _muteBtn;
    private readonly Button _soloBtn;
    private readonly Button _duckBtn;
    private readonly Button _stemsBtn;
    private readonly WaveformCanvas _waveform;

    public AudioTrackControl(int trackNumber, Color wavePrimary, Color waveSecondary, AudioTrackModel? existingModel = null)
    {
        Model = existingModel ?? new AudioTrackModel { Name = $"Track {trackNumber:00}" };

        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        Height = 176;
        Padding = new Padding(10);
        BackColor = BiomechTheme.VoidObsidian;
        AllowDrop = true;

        var leftPod = new Panel { Dock = DockStyle.Left, Width = 285, BackColor = Color.Transparent };

        var loadBtn = CreateBiomechButton("LOAD", new Rectangle(4, 6, 54, 24), BiomechTheme.CyanPlasma);
        loadBtn.Click += async (_, _) => await BrowseAndLoadAsync();

        _muteBtn = CreateBiomechButton("M", new Rectangle(62, 6, 28, 24), BiomechTheme.CrimsonAlert);
        _muteBtn.Click += (_, _) =>
        {
            Model.IsMuted = !Model.IsMuted;
            RefreshToggleVisuals();
            EditCommitted?.Invoke(this, EventArgs.Empty);
        };

        _soloBtn = CreateBiomechButton("S", new Rectangle(94, 6, 28, 24), BiomechTheme.BioAmber);
        _soloBtn.Click += (_, _) =>
        {
            Model.IsSolo = !Model.IsSolo;
            RefreshToggleVisuals();
            EditCommitted?.Invoke(this, EventArgs.Empty);
        };

        _duckBtn = CreateBiomechButton("DUCK", new Rectangle(126, 6, 48, 24), BiomechTheme.NeuralViolet);
        _duckBtn.Click += (_, _) =>
        {
            Model.DuckToTrackOne = !Model.DuckToTrackOne;
            RefreshToggleVisuals();
            EditCommitted?.Invoke(this, EventArgs.Empty);
        };

        var deSilenceBtn = CreateBiomechButton("DE-SIL", new Rectangle(178, 6, 58, 24), BiomechTheme.BioAmber);
        deSilenceBtn.Click += async (_, _) => await StripSilenceAsync();

        var closeBtn = CreateBiomechButton("X", new Rectangle(242, 6, 28, 24), BiomechTheme.MutedText);
        closeBtn.Click += (_, _) => RemoveRequested?.Invoke(this, this);

        var volKnob = CreateKnob("GAIN", 0f, 1.5f, 1.0f, Model.Volume, waveSecondary, new Point(6, 36));
        volKnob.ValueChanged += (_, _) => Model.Volume = volKnob.Value;
        volKnob.EditCommitted += (_, _) => EditCommitted?.Invoke(this, EventArgs.Empty);

        var panKnob = CreateKnob("PAN", -1f, 1f, 0f, Model.Pan, wavePrimary, new Point(54, 36));
        panKnob.ValueChanged += (_, _) => Model.Pan = panKnob.Value;
        panKnob.EditCommitted += (_, _) => EditCommitted?.Invoke(this, EventArgs.Empty);

        var compKnob = CreateKnob("COMP", 0f, 1f, 0f, Model.CompressorAmount, BiomechTheme.BioAmber, new Point(102, 36));
        compKnob.ValueChanged += (_, _) => Model.CompressorAmount = compKnob.Value;
        compKnob.EditCommitted += (_, _) => EditCommitted?.Invoke(this, EventArgs.Empty);

        var eqLowKnob = CreateKnob("LOW", -12f, 12f, 0f, Model.EqLowDb, BiomechTheme.CyanPlasma, new Point(150, 36));
        eqLowKnob.ValueChanged += (_, _) => Model.EqLowDb = eqLowKnob.Value;
        eqLowKnob.EditCommitted += (_, _) => EditCommitted?.Invoke(this, EventArgs.Empty);

        var eqMidKnob = CreateKnob("MID", -12f, 12f, 0f, Model.EqMidDb, BiomechTheme.CyanPlasma, new Point(194, 36));
        eqMidKnob.ValueChanged += (_, _) => Model.EqMidDb = eqMidKnob.Value;
        eqMidKnob.EditCommitted += (_, _) => EditCommitted?.Invoke(this, EventArgs.Empty);

        var eqHighKnob = CreateKnob("HIGH", -12f, 12f, 0f, Model.EqHighDb, BiomechTheme.CyanPlasma, new Point(238, 36));
        eqHighKnob.ValueChanged += (_, _) => Model.EqHighDb = eqHighKnob.Value;
        eqHighKnob.EditCommitted += (_, _) => EditCommitted?.Invoke(this, EventArgs.Empty);

        _stemsBtn = CreateBiomechButton("🧬 ONNX STEMS", new Rectangle(4, 134, 146, 26), BiomechTheme.NeuralViolet);
        _stemsBtn.Click += async (_, _) => await RunNeuralStemSeparationAsync();

        var exportTrimBtn = CreateBiomechButton("EXPORT TRACK", new Rectangle(154, 134, 116, 26), BiomechTheme.BioAmber);
        exportTrimBtn.Click += (_, _) => ExportSingleTrack();

        leftPod.Controls.AddRange([
            loadBtn, _muteBtn, _soloBtn, _duckBtn, deSilenceBtn, closeBtn,
            volKnob, panKnob, compKnob, eqLowKnob, eqMidKnob, eqHighKnob,
            _stemsBtn, exportTrimBtn
        ]);

        var rightChamber = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 4, 6, 6), BackColor = Color.Transparent };

        var headerBar = new Panel { Dock = DockStyle.Top, Height = 22, BackColor = Color.Transparent };
        _titleLabel = new Label
        {
            Text = string.IsNullOrEmpty(Model.FilePath)
                ? $"{Model.Name}: [Empty Specimen]"
                : $"{Model.Name}: {Path.GetFileName(Model.FilePath)}",
            ForeColor = BiomechTheme.BoneText,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(2, 2)
        };
        _metaLabel = new Label
        {
            Text = "Wheel: Zoom | Right-Click: Split",
            ForeColor = BiomechTheme.CyanPlasma,
            Font = new Font("Consolas", 8.2f),
            Dock = DockStyle.Right,
            TextAlign = ContentAlignment.MiddleRight,
            Width = 310
        };
        headerBar.Controls.Add(_titleLabel);
        headerBar.Controls.Add(_metaLabel);

        _waveform = new WaveformCanvas
        {
            Dock = DockStyle.Fill,
            Track = Model,
            WaveColorPrimary = wavePrimary,
            WaveColorSecondary = waveSecondary
        };
        _waveform.EditCommitted += (_, _) =>
        {
            UpdateMetadataDisplay();
            EditCommitted?.Invoke(this, EventArgs.Empty);
        };
        _waveform.SeekRequested += (_, ts) => SeekRequested?.Invoke(this, ts);

        rightChamber.Controls.Add(_waveform);
        rightChamber.Controls.Add(headerBar);

        Controls.Add(rightChamber);
        Controls.Add(leftPod);

        DragEnter += OnDragEnterFile;
        DragDrop += OnDragDropFile;
        _waveform.DragEnter += OnDragEnterFile;
        _waveform.DragDrop += OnDragDropFile;

        RefreshToggleVisuals();
        UpdateMetadataDisplay();
    }

    public void SetPlayhead(TimeSpan pos) => _waveform.PlayheadPosition = pos;

    private void RefreshToggleVisuals()
    {
        _muteBtn.BackColor = Model.IsMuted ? BiomechTheme.CrimsonAlert : BiomechTheme.RibbedSteel;
        _soloBtn.BackColor = Model.IsSolo ? BiomechTheme.BioAmber : BiomechTheme.RibbedSteel;
        _soloBtn.ForeColor = Model.IsSolo ? Color.Black : BiomechTheme.BoneText;
        _duckBtn.BackColor = Model.DuckToTrackOne ? BiomechTheme.NeuralViolet : BiomechTheme.RibbedSteel;
        _duckBtn.ForeColor = Model.DuckToTrackOne ? Color.Black : BiomechTheme.BoneText;
    }

    private static BiomechRotaryKnob CreateKnob(string label, float min, float max, float def, float val, Color accent, Point loc)
    {
        return new BiomechRotaryKnob
        {
            Label = label,
            Minimum = min,
            Maximum = max,
            DefaultValue = def,
            Value = val,
            AccentColor = accent,
            Location = loc,
            Size = new Size(42, 54)
        };
    }

    private static Button CreateBiomechButton(string text, Rectangle bounds, Color accent)
    {
        var btn = new Button
        {
            Text = text,
            Bounds = bounds,
            FlatStyle = FlatStyle.Flat,
            BackColor = BiomechTheme.RibbedSteel,
            ForeColor = BiomechTheme.BoneText,
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = accent;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    private void OnDragEnterFile(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            e.Effect = DragDropEffects.Copy;
    }

    private async void OnDragDropFile(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            await LoadFileAsync(files[0]);
    }

    public async Task BrowseAndLoadAsync()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Audio Files|*.wav;*.mp3;*.aac;*.wma;*.flac|All Files|*.*",
            Title = $"Load Audio into {Model.Name}"
        };
        if (dlg.ShowDialog() == DialogResult.OK)
            await LoadFileAsync(dlg.FileName);
    }

    public async Task LoadFileAsync(string path, bool preserveExistingClips = false)
    {
        try
        {
            _titleLabel.Text = $"{Model.Name}: Scanning stereo waveform...";
            var (peaksL, peaksR, duration, sampleRate, channels) = await WaveformPeakGenerator.ExtractStereoPeaksAsync(path);

            Model.FilePath = path;
            Model.PeaksLeft = peaksL;
            Model.PeaksRight = peaksR;
            Model.TotalDuration = duration;
            Model.SampleRate = sampleRate;
            Model.Channels = channels;

            if (!preserveExistingClips || Model.Clips.Count == 0)
            {
                Model.Clips.Clear();
                Model.Clips.Add(new AudioClipRegion
                {
                    SourceStart = TimeSpan.Zero,
                    Duration = duration,
                    TimelineOffset = TimeSpan.Zero
                });
            }

            _titleLabel.Text = $"{Model.Name}: {Path.GetFileName(path)} ({sampleRate}Hz / {channels}ch)";
            UpdateMetadataDisplay();
            _waveform.Invalidate();
            Invalidate();
            EditCommitted?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to load audio specimen: {ex.Message}", "Dr. Edit Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task StripSilenceAsync()
    {
        if (string.IsNullOrEmpty(Model.FilePath)) return;
        _metaLabel.Text = "Stripping silent dead-air...";
        var regions = await WaveformPeakGenerator.DetectNonSilentRegionsAsync(Model.FilePath);
        Model.Clips.Clear();
        Model.Clips.AddRange(regions);
        UpdateMetadataDisplay();
        _waveform.Invalidate();
        EditCommitted?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunNeuralStemSeparationAsync()
    {
        if (string.IsNullOrEmpty(Model.FilePath))
        {
            MessageBox.Show("Load an audio file onto this track first.", "ONNX Neural Separator", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _stemsBtn.Enabled = false;
        _stemsBtn.Text = "SEPARATING...";
        try
        {
            var progress = new Progress<int>(p => _metaLabel.Text = $"ONNX Neural Isolation: {p}%");
            var result = await OnnxNeuralStemSeparator.SeparateStemsAsync(Model.FilePath, null, progress);
            StemsSeparated?.Invoke(this, result);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Neural stem separation error: {ex.Message}", "ONNX Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _stemsBtn.Enabled = true;
            _stemsBtn.Text = "🧬 ONNX STEMS";
            UpdateMetadataDisplay();
        }
    }

    private void UpdateMetadataDisplay()
    {
        if (Model.TotalDuration <= TimeSpan.Zero || Model.Clips.Count == 0) return;
        double activeSec = Model.Clips.Sum(c => c.Duration.TotalSeconds);
        _metaLabel.Text = $"CLIPS: {Model.Clips.Count} | ACTIVE: {TimeSpan.FromSeconds(activeSec):mm\\:ss\\.f} / {Model.TotalDuration:mm\\:ss\\.f}";
    }

    private async void ExportSingleTrack()
    {
        if (string.IsNullOrEmpty(Model.FilePath)) return;
        using var sfd = new SaveFileDialog
        {
            Filter = "24-Bit Studio WAV|*.wav",
            FileName = $"{Path.GetFileNameWithoutExtension(Model.FilePath)}_edited.wav"
        };
        if (sfd.ShowDialog() != DialogResult.OK) return;
        if (sfd.FileName.Equals(Model.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("Cannot overwrite active source audio file.", "Safety Lock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var engine = new AudioEngine();
        await engine.ExportMixAsync([Model], sfd.FileName, 1.0f, ExportAudioFormat.Wav24Bit, MasteringTarget.PeakMinus1dB);
        MessageBox.Show("Track exported cleanly!", "Dr. Edit", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var rect = new Rectangle(2, 2, Width - 5, Height - 5);
        BiomechTheme.DrawBiomechCarapace(e.Graphics, rect, 12, !string.IsNullOrEmpty(Model.FilePath));
    }
}