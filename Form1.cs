using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Dr_Edit.AI;
using Dr_Edit.Core;
using Dr_Edit.UI;

namespace Dr_Edit
{
    public partial class Form1 : Form
    {
        private readonly AudioEngine _engine = new();
        private readonly UndoRedoManager _history = new();
        private readonly List<AudioTrackControl> _tracks = [];
        private CancellationTokenSource? _exportCts;
        private TimeSpan _currentSeekOrigin = TimeSpan.Zero;

        private static readonly (Color Primary, Color Secondary)[] TrackPalettes =
        [
            (BiomechTheme.NeuralViolet, Color.FromArgb(135, 195, 255)),
            (Color.FromArgb(72, 195, 130), BiomechTheme.BioAmber),
            (BiomechTheme.CyanPlasma, BiomechTheme.NeuralViolet),
            (BiomechTheme.BioAmber, BiomechTheme.CrimsonAlert)
        ];

        public Form1()
        {
            InitializeComponent();
            ApplyBiomechTheme();

            formatCombo.SelectedIndex = 0;
            masterTargetCombo.SelectedIndex = 0;

            _engine.LiveSpectrumUpdated += bins => liveSpectrogram.PushSpectrumFrame(bins);

            AddTrack();
            AddTrack();
            CommitHistorySnapshot();

            meterTimer.Start();
        }

        private void ApplyBiomechTheme()
        {
            BackColor = BiomechTheme.VoidObsidian;
            ForeColor = BiomechTheme.BoneText;

            topDeck.BackColor = BiomechTheme.VoidObsidian;
            titleLbl.ForeColor = BiomechTheme.CyanPlasma;

            ApplyButtonTheme(undoBtn, BiomechTheme.MutedText);
            ApplyButtonTheme(redoBtn, BiomechTheme.MutedText);
            ApplyButtonTheme(saveProjBtn, BiomechTheme.CyanPlasma);
            ApplyButtonTheme(loadProjBtn, BiomechTheme.BioAmber);

            ApplyButtonTheme(playBtn, BiomechTheme.CyanPlasma);
            ApplyButtonTheme(pauseBtn, BiomechTheme.NeuralViolet);
            ApplyButtonTheme(stopBtn, BiomechTheme.CrimsonAlert);
            ApplyButtonTheme(liveMicBtn, BiomechTheme.BioAmber);
            ApplyButtonTheme(loopbackBtn, BiomechTheme.NeuralViolet);
            ApplyButtonTheme(addTrackBtn, BiomechTheme.BioAmber);
            ApplyButtonTheme(exportMixBtn, BiomechTheme.CyanPlasma);
            ApplyButtonTheme(exportStemsBtn, BiomechTheme.NeuralViolet);

            formatCombo.BackColor = BiomechTheme.RibbedSteel;
            formatCombo.ForeColor = BiomechTheme.BoneText;

            masterTargetCombo.BackColor = BiomechTheme.RibbedSteel;
            masterTargetCombo.ForeColor = BiomechTheme.CyanPlasma;

            masterVolumeKnob.AccentColor = BiomechTheme.CyanPlasma;
            playheadClockLbl.ForeColor = BiomechTheme.CyanPlasma;
            subSpecLbl.ForeColor = BiomechTheme.MutedText;

            trackContainer.BackColor = BiomechTheme.VoidObsidian;
            bottomBar.BackColor = BiomechTheme.ChitinDark;
            statusLabel.ForeColor = BiomechTheme.BoneText;
        }

        private static void ApplyButtonTheme(Button btn, Color accent)
        {
            btn.BackColor = BiomechTheme.RibbedSteel;
            btn.ForeColor = BiomechTheme.BoneText;
            btn.FlatAppearance.BorderColor = accent;
        }

        private void CommitHistorySnapshot()
        {
            _history.RecordSnapshot([.. _tracks.Select(t => t.Model)], masterVolumeKnob.Value);
            undoBtn.Enabled = _history.CanUndo;
            redoBtn.Enabled = _history.CanRedo;
        }

        private void TopDeck_Paint(object? sender, PaintEventArgs e)
        {
            BiomechTheme.DrawBiomechCarapace(
                e.Graphics,
                new Rectangle(8, 6, topDeck.Width - 16, topDeck.Height - 10),
                14,
                _engine.IsPlaying || _engine.IsLiveInputActive);
        }

        private void TrackContainer_SizeChanged(object? sender, EventArgs e)
        {
            foreach (Control c in trackContainer.Controls)
                c.Width = Math.Max(700, trackContainer.ClientSize.Width - 28);
        }

        private void MeterTimer_Tick(object? sender, EventArgs e)
        {
            levelMeter.SetLevels(_engine.CurrentPeakLeft, _engine.CurrentPeakRight);
            if (_engine.IsPlaying)
            {
                var pos = _engine.CurrentPlayheadPosition;
                playheadClockLbl.Text = $"{pos:mm\\:ss\\.ff}";
                foreach (var t in _tracks)
                    t.SetPlayhead(pos);
            }
        }

        private void PlayBtn_Click(object? sender, EventArgs e) => StartMixPlayback(_currentSeekOrigin);

        private void StartMixPlayback(TimeSpan startAt)
        {
            _currentSeekOrigin = startAt;
            UpdateLiveFeedButtonVisuals(micActive: false, loopbackActive: false);
            liveSpectrogram.SourceTag = "LIVE BUS // MASTER MIX FEED";

            _engine.StartPlayback(
                [.. _tracks.Select(t => t.Model)],
                masterVolumeKnob.Value,
                startAt,
                () => BeginInvoke(() =>
                {
                    statusLabel.Text = "Playback complete.";
                    liveSpectrogram.SourceTag = "STANDBY // PLAY OR ENGAGE LIVE FEED";
                    topDeck.Invalidate();
                }));

            statusLabel.Text = $"Playing non-destructive mix from {startAt:mm\\:ss\\.f}...";
            topDeck.Invalidate();
        }

        private void PauseBtn_Click(object? sender, EventArgs e)
        {
            _currentSeekOrigin = _engine.CurrentPlayheadPosition;
            _engine.PausePlayback();
            statusLabel.Text = "Playback paused.";
            liveSpectrogram.SourceTag = "PAUSED // MASTER BUS";
        }

        private void StopBtn_Click(object? sender, EventArgs e)
        {
            _engine.StopLiveInput();
            _engine.StopPlayback();
            _currentSeekOrigin = TimeSpan.Zero;
            playheadClockLbl.Text = "00:00.00";
            foreach (var t in _tracks) t.SetPlayhead(TimeSpan.Zero);

            UpdateLiveFeedButtonVisuals(micActive: false, loopbackActive: false);
            liveSpectrogram.SourceTag = "STANDBY // PLAY OR ENGAGE LIVE FEED";
            statusLabel.Text = "Transport & live feeds halted.";
            topDeck.Invalidate();
        }

        private void LiveMicBtn_Click(object? sender, EventArgs e)
        {
            try
            {
                _engine.StartLiveInput(useSystemLoopback: false);
                UpdateLiveFeedButtonVisuals(micActive: true, loopbackActive: false);
                liveSpectrogram.SourceTag = "LIVE INPUT // MICROPHONE CAPTURE";
                statusLabel.Text = "Live Microphone feed active — streaming real-time FFT spectrogram.";
                topDeck.Invalidate();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Microphone error: {ex.Message}", "Dr. Edit", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoopbackBtn_Click(object? sender, EventArgs e)
        {
            try
            {
                _engine.StartLiveInput(useSystemLoopback: true);
                UpdateLiveFeedButtonVisuals(micActive: false, loopbackActive: true);
                liveSpectrogram.SourceTag = "LIVE LOOPBACK // SYSTEM AUDIO FEED";
                statusLabel.Text = "Live System Audio Loopback active — streaming real-time FFT spectrogram.";
                topDeck.Invalidate();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Loopback error: {ex.Message}", "Dr. Edit", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void UpdateLiveFeedButtonVisuals(bool micActive, bool loopbackActive)
        {
            liveMicBtn.BackColor = micActive ? BiomechTheme.BioAmber : BiomechTheme.RibbedSteel;
            liveMicBtn.ForeColor = micActive ? Color.Black : BiomechTheme.BoneText;
            loopbackBtn.BackColor = loopbackActive ? BiomechTheme.NeuralViolet : BiomechTheme.RibbedSteel;
            loopbackBtn.ForeColor = loopbackActive ? Color.Black : BiomechTheme.BoneText;
        }

        private void AddTrackBtn_Click(object? sender, EventArgs e)
        {
            AddTrack();
            CommitHistorySnapshot();
        }

        private AudioTrackControl AddTrack(AudioTrackModel? existingModel = null)
        {
            int idx = _tracks.Count;
            var (Primary, Secondary) = TrackPalettes[idx % TrackPalettes.Length];
            var trackCtrl = new AudioTrackControl(idx + 1, Primary, Secondary, existingModel)
            {
                Width = Math.Max(700, trackContainer.ClientSize.Width - 28),
                Margin = new Padding(0, 0, 0, 8)
            };

            trackCtrl.EditCommitted += (_, _) => CommitHistorySnapshot();
            trackCtrl.SeekRequested += (_, seekPos) =>
            {
                _currentSeekOrigin = seekPos;
                playheadClockLbl.Text = $"{seekPos:mm\\:ss\\.ff}";
                foreach (var t in _tracks) t.SetPlayhead(seekPos);
                if (_engine.IsPlaying)
                    StartMixPlayback(seekPos);
            };

            trackCtrl.StemsSeparated += async (_, result) =>
            {
                var vTrack = AddTrack();
                vTrack.Model.Name = "STEM // Vocals";
                await vTrack.LoadFileAsync(result.VocalsPath);

                var iTrack = AddTrack();
                iTrack.Model.Name = "STEM // Instrumental";
                await iTrack.LoadFileAsync(result.InstrumentalPath);

                var bTrack = AddTrack();
                bTrack.Model.Name = "STEM // Sub-Bass";
                await bTrack.LoadFileAsync(result.BassPath);

                CommitHistorySnapshot();
                string mode = result.UsedOnnxModel ? "ONNX Runtime GPU/CPU Model" : "Spectral Neural Masking";
                statusLabel.Text = $"Neural Stem Separation complete ({mode}) — 3 isolated stem tracks mounted.";
            };

            trackCtrl.RemoveRequested += (_, ctrl) =>
            {
                if (_tracks.Count <= 1) return;
                _tracks.Remove(ctrl);
                trackContainer.Controls.Remove(ctrl);
                ctrl.Dispose();
                CommitHistorySnapshot();
            };

            _tracks.Add(trackCtrl);
            trackContainer.Controls.Add(trackCtrl);
            return trackCtrl;
        }

        public async void UndoBtn_Click(object? sender, EventArgs e)
        {
            var state = _history.Undo();
            if (state != null) await RestoreSessionStateAsync(state);
        }

        public async void RedoBtn_Click(object? sender, EventArgs e)
        {
            var state = _history.Redo();
            if (state != null) await RestoreSessionStateAsync(state);
        }

        private async Task RestoreSessionStateAsync(ProjectSessionData data)
        {
            _engine.StopPlayback();
            foreach (var ctrl in _tracks)
            {
                trackContainer.Controls.Remove(ctrl);
                ctrl.Dispose();
            }
            _tracks.Clear();

            masterVolumeKnob.Value = data.MasterVolume;
            foreach (var model in data.Tracks)
            {
                var ctrl = AddTrack(model);
                if (!string.IsNullOrEmpty(model.FilePath) && File.Exists(model.FilePath))
                    await ctrl.LoadFileAsync(model.FilePath, preserveExistingClips: true);
            }

            undoBtn.Enabled = _history.CanUndo;
            redoBtn.Enabled = _history.CanRedo;
            statusLabel.Text = "Session state restored.";
        }

        private void SaveProjBtn_Click(object? sender, EventArgs e)
        {
            using var sfd = new SaveFileDialog
            {
                Filter = "Dr. Edit Biomech Session|*.dredit",
                FileName = "Session.dredit"
            };
            if (sfd.ShowDialog() != DialogResult.OK) return;

            UndoRedoManager.SaveToFile(sfd.FileName, [.. _tracks.Select(t => t.Model)], masterVolumeKnob.Value, GetSelectedMastering());
            statusLabel.Text = $"Session saved: {Path.GetFileName(sfd.FileName)}";
        }

        private async void LoadProjBtn_Click(object? sender, EventArgs e)
        {
            using var ofd = new OpenFileDialog { Filter = "Dr. Edit Biomech Session|*.dredit" };
            if (ofd.ShowDialog() != DialogResult.OK) return;

            var data = UndoRedoManager.LoadFromFile(ofd.FileName);
            masterTargetCombo.SelectedIndex = (int)data.MasteringPreset;
            await RestoreSessionStateAsync(data);
            CommitHistorySnapshot();
            statusLabel.Text = $"Loaded session: {Path.GetFileName(ofd.FileName)}";
        }

        private ExportAudioFormat GetSelectedFormat() => formatCombo.SelectedIndex switch
        {
            1 => ExportAudioFormat.Wav16Bit,
            2 => ExportAudioFormat.Mp3HighQuality320,
            _ => ExportAudioFormat.Wav24Bit
        };

        private MasteringTarget GetSelectedMastering() => masterTargetCombo.SelectedIndex switch
        {
            1 => MasteringTarget.PodcastMinus16Lufs,
            2 => MasteringTarget.PeakMinus1dB,
            _ => MasteringTarget.StreamingMinus14Lufs
        };

        private async void ExportMixBtn_Click(object? sender, EventArgs e)
        {
            var models = _tracks.Select(t => t.Model).ToList();
            if (!models.Any(m => !string.IsNullOrEmpty(m.FilePath)))
            {
                MessageBox.Show("Load at least one audio specimen before rendering.", "Dr. Edit", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var fmt = GetSelectedFormat();
            bool isMp3 = fmt == ExportAudioFormat.Mp3HighQuality320;
            using var sfd = new SaveFileDialog
            {
                Filter = isMp3 ? "320kbps Master MP3|*.mp3" : "Studio Master WAV|*.wav",
                FileName = isMp3 ? "DrEdit_Master.mp3" : "DrEdit_Master.wav"
            };
            if (sfd.ShowDialog() != DialogResult.OK) return;

            if (models.Any(m => sfd.FileName.Equals(m.FilePath, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show("Output file cannot overwrite an active source file.", "Safety Lock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _exportCts?.Cancel();
            _exportCts = new CancellationTokenSource();
            progressBar.Value = 0;
            progressBar.Visible = true;
            statusLabel.Text = "Mastering & rendering final mix...";

            var progress = new Progress<int>(p => progressBar.Value = p);
            try
            {
                await _engine.ExportMixAsync(models, sfd.FileName, masterVolumeKnob.Value, fmt, GetSelectedMastering(), progress, _exportCts.Token);
                statusLabel.Text = $"Master rendered: {Path.GetFileName(sfd.FileName)}";
                MessageBox.Show("Master mix exported with loudness normalization!", "Dr. Edit", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Render error: {ex.Message}", "Dr. Edit", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                progressBar.Visible = false;
            }
        }

        private async void ExportStemsBtn_Click(object? sender, EventArgs e)
        {
            var models = _tracks.Select(t => t.Model).ToList();
            if (!models.Any(m => !string.IsNullOrEmpty(m.FilePath))) return;

            using var fbd = new FolderBrowserDialog { Description = "Select Folder for Individual 24-Bit Track Stems" };
            if (fbd.ShowDialog() != DialogResult.OK) return;

            progressBar.Value = 0;
            progressBar.Visible = true;
            statusLabel.Text = "Rendering aligned 24-bit multi-track stems...";
            try
            {
                await _engine.ExportAllStemsAsync(models, fbd.SelectedPath, new Progress<int>(p => progressBar.Value = p));
                statusLabel.Text = "All individual stems exported!";
                MessageBox.Show("All unmuted tracks exported as individual 24-bit WAV stems!", "Dr. Edit", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally
            {
                progressBar.Visible = false;
            }
        }

        private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
        {
            meterTimer.Stop();
            _exportCts?.Cancel();
            _engine.Dispose();
        }

        private void Form1_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.Z) { UndoBtn_Click(sender, e); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.Y) { RedoBtn_Click(sender, e); e.Handled = true; }
            else if (e.KeyCode == Keys.Space)
            {
                if (_engine.IsPlaying) PauseBtn_Click(sender, e);
                else PlayBtn_Click(sender, e);
                e.Handled = true;
            }
        }
    }
}