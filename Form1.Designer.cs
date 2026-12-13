#nullable enable
using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using Dr_Edit.UI;

namespace Dr_Edit
{
    partial class Form1
    {
        private IContainer? components = null;
        private Panel topDeck = null!;
        private Label titleLbl = null!;
        private Button playBtn = null!;
        private Button pauseBtn = null!;
        private Button stopBtn = null!;
        private Button liveMicBtn = null!;
        private Button loopbackBtn = null!;
        private Button addTrackBtn = null!;
        private Button undoBtn = null!;
        private Button redoBtn = null!;
        private Button saveProjBtn = null!;
        private Button loadProjBtn = null!;
        private ComboBox formatCombo = null!;
        private ComboBox masterTargetCombo = null!;
        private Button exportMixBtn = null!;
        private Button exportStemsBtn = null!;
        private BiomechRotaryKnob masterVolumeKnob = null!;
        private BiomechLevelMeter levelMeter = null!;
        private Label playheadClockLbl = null!;
        private Label subSpecLbl = null!;
        private BiomechSpectrogramControl liveSpectrogram = null!;
        private FlowLayoutPanel trackContainer = null!;
        private Panel bottomBar = null!;
        private Label statusLabel = null!;
        private ProgressBar progressBar = null!;
        private System.Windows.Forms.Timer meterTimer = null!;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                components?.Dispose();
                _engine.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            components = new Container();
            topDeck = new Panel();
            titleLbl = new Label();
            playBtn = new Button();
            pauseBtn = new Button();
            stopBtn = new Button();
            liveMicBtn = new Button();
            loopbackBtn = new Button();
            addTrackBtn = new Button();
            undoBtn = new Button();
            redoBtn = new Button();
            saveProjBtn = new Button();
            loadProjBtn = new Button();
            formatCombo = new ComboBox();
            masterTargetCombo = new ComboBox();
            exportMixBtn = new Button();
            exportStemsBtn = new Button();
            masterVolumeKnob = new BiomechRotaryKnob();
            levelMeter = new BiomechLevelMeter();
            playheadClockLbl = new Label();
            subSpecLbl = new Label();
            liveSpectrogram = new BiomechSpectrogramControl();
            trackContainer = new FlowLayoutPanel();
            bottomBar = new Panel();
            statusLabel = new Label();
            progressBar = new ProgressBar();
            meterTimer = new System.Windows.Forms.Timer(components);

            topDeck.SuspendLayout();
            bottomBar.SuspendLayout();
            SuspendLayout();

            // 
            // topDeck
            // 
            topDeck.BackColor = Color.FromArgb(18, 20, 26);
            topDeck.Controls.Add(titleLbl);
            topDeck.Controls.Add(undoBtn);
            topDeck.Controls.Add(redoBtn);
            topDeck.Controls.Add(saveProjBtn);
            topDeck.Controls.Add(loadProjBtn);
            topDeck.Controls.Add(playBtn);
            topDeck.Controls.Add(pauseBtn);
            topDeck.Controls.Add(stopBtn);
            topDeck.Controls.Add(liveMicBtn);
            topDeck.Controls.Add(loopbackBtn);
            topDeck.Controls.Add(addTrackBtn);
            topDeck.Controls.Add(formatCombo);
            topDeck.Controls.Add(masterTargetCombo);
            topDeck.Controls.Add(exportMixBtn);
            topDeck.Controls.Add(exportStemsBtn);
            topDeck.Controls.Add(masterVolumeKnob);
            topDeck.Controls.Add(levelMeter);
            topDeck.Controls.Add(playheadClockLbl);
            topDeck.Controls.Add(subSpecLbl);
            topDeck.Dock = DockStyle.Top;
            topDeck.Location = new Point(0, 0);
            topDeck.Name = "topDeck";
            topDeck.Padding = new Padding(14, 10, 14, 8);
            topDeck.Size = new Size(1240, 124);
            topDeck.TabIndex = 0;
            topDeck.Paint += TopDeck_Paint;

            // 
            // titleLbl
            // 
            titleLbl.AutoSize = true;
            titleLbl.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            titleLbl.ForeColor = Color.Cyan;
            titleLbl.Location = new Point(22, 12);
            titleLbl.Name = "titleLbl";
            titleLbl.TabIndex = 0;
            titleLbl.Text = "DR. EDIT // BIOMECHANICAL NEURAL STUDIO v3.0";

            // 
            // undoBtn
            // 
            undoBtn.BackColor = Color.FromArgb(40, 44, 52);
            undoBtn.Cursor = Cursors.Hand;
            undoBtn.FlatAppearance.BorderColor = Color.Gray;
            undoBtn.FlatAppearance.BorderSize = 1;
            undoBtn.FlatStyle = FlatStyle.Flat;
            undoBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            undoBtn.ForeColor = Color.Gainsboro;
            undoBtn.Location = new Point(440, 10);
            undoBtn.Name = "undoBtn";
            undoBtn.Size = new Size(74, 24);
            undoBtn.TabIndex = 10;
            undoBtn.Text = "↶ UNDO";
            undoBtn.UseVisualStyleBackColor = false;
            undoBtn.Click += UndoBtn_Click;

            // 
            // redoBtn
            // 
            redoBtn.BackColor = Color.FromArgb(40, 44, 52);
            redoBtn.Cursor = Cursors.Hand;
            redoBtn.FlatAppearance.BorderColor = Color.Gray;
            redoBtn.FlatAppearance.BorderSize = 1;
            redoBtn.FlatStyle = FlatStyle.Flat;
            redoBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            redoBtn.ForeColor = Color.Gainsboro;
            redoBtn.Location = new Point(518, 10);
            redoBtn.Name = "redoBtn";
            redoBtn.Size = new Size(74, 24);
            redoBtn.TabIndex = 11;
            redoBtn.Text = "↷ REDO";
            redoBtn.UseVisualStyleBackColor = false;
            redoBtn.Click += RedoBtn_Click;

            // 
            // saveProjBtn
            // 
            saveProjBtn.BackColor = Color.FromArgb(40, 44, 52);
            saveProjBtn.Cursor = Cursors.Hand;
            saveProjBtn.FlatAppearance.BorderColor = Color.Cyan;
            saveProjBtn.FlatAppearance.BorderSize = 1;
            saveProjBtn.FlatStyle = FlatStyle.Flat;
            saveProjBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            saveProjBtn.ForeColor = Color.Gainsboro;
            saveProjBtn.Location = new Point(602, 10);
            saveProjBtn.Name = "saveProjBtn";
            saveProjBtn.Size = new Size(112, 24);
            saveProjBtn.TabIndex = 12;
            saveProjBtn.Text = "💾 SAVE .DREDIT";
            saveProjBtn.UseVisualStyleBackColor = false;
            saveProjBtn.Click += SaveProjBtn_Click;

            // 
            // loadProjBtn
            // 
            loadProjBtn.BackColor = Color.FromArgb(40, 44, 52);
            loadProjBtn.Cursor = Cursors.Hand;
            loadProjBtn.FlatAppearance.BorderColor = Color.Orange;
            loadProjBtn.FlatAppearance.BorderSize = 1;
            loadProjBtn.FlatStyle = FlatStyle.Flat;
            loadProjBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            loadProjBtn.ForeColor = Color.Gainsboro;
            loadProjBtn.Location = new Point(718, 10);
            loadProjBtn.Name = "loadProjBtn";
            loadProjBtn.Size = new Size(114, 24);
            loadProjBtn.TabIndex = 13;
            loadProjBtn.Text = "📂 OPEN .DREDIT";
            loadProjBtn.UseVisualStyleBackColor = false;
            loadProjBtn.Click += LoadProjBtn_Click;

            // 
            // playBtn
            // 
            playBtn.BackColor = Color.FromArgb(40, 44, 52);
            playBtn.Cursor = Cursors.Hand;
            playBtn.FlatAppearance.BorderColor = Color.Cyan;
            playBtn.FlatAppearance.BorderSize = 1;
            playBtn.FlatStyle = FlatStyle.Flat;
            playBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            playBtn.ForeColor = Color.Gainsboro;
            playBtn.Location = new Point(22, 44);
            playBtn.Name = "playBtn";
            playBtn.Size = new Size(78, 36);
            playBtn.TabIndex = 1;
            playBtn.Text = "▶ PLAY";
            playBtn.UseVisualStyleBackColor = false;
            playBtn.Click += PlayBtn_Click;

            // 
            // pauseBtn
            // 
            pauseBtn.BackColor = Color.FromArgb(40, 44, 52);
            pauseBtn.Cursor = Cursors.Hand;
            pauseBtn.FlatAppearance.BorderColor = Color.MediumPurple;
            pauseBtn.FlatAppearance.BorderSize = 1;
            pauseBtn.FlatStyle = FlatStyle.Flat;
            pauseBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            pauseBtn.ForeColor = Color.Gainsboro;
            pauseBtn.Location = new Point(104, 44);
            pauseBtn.Name = "pauseBtn";
            pauseBtn.Size = new Size(80, 36);
            pauseBtn.TabIndex = 2;
            pauseBtn.Text = "❚❚ PAUSE";
            pauseBtn.UseVisualStyleBackColor = false;
            pauseBtn.Click += PauseBtn_Click;

            // 
            // stopBtn
            // 
            stopBtn.BackColor = Color.FromArgb(40, 44, 52);
            stopBtn.Cursor = Cursors.Hand;
            stopBtn.FlatAppearance.BorderColor = Color.Crimson;
            stopBtn.FlatAppearance.BorderSize = 1;
            stopBtn.FlatStyle = FlatStyle.Flat;
            stopBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            stopBtn.ForeColor = Color.Gainsboro;
            stopBtn.Location = new Point(188, 44);
            stopBtn.Name = "stopBtn";
            stopBtn.Size = new Size(76, 36);
            stopBtn.TabIndex = 3;
            stopBtn.Text = "■ STOP";
            stopBtn.UseVisualStyleBackColor = false;
            stopBtn.Click += StopBtn_Click;

            // 
            // liveMicBtn
            // 
            liveMicBtn.BackColor = Color.FromArgb(40, 44, 52);
            liveMicBtn.Cursor = Cursors.Hand;
            liveMicBtn.FlatAppearance.BorderColor = Color.Orange;
            liveMicBtn.FlatAppearance.BorderSize = 1;
            liveMicBtn.FlatStyle = FlatStyle.Flat;
            liveMicBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            liveMicBtn.ForeColor = Color.Gainsboro;
            liveMicBtn.Location = new Point(274, 44);
            liveMicBtn.Name = "liveMicBtn";
            liveMicBtn.Size = new Size(92, 36);
            liveMicBtn.TabIndex = 4;
            liveMicBtn.Text = "🎙 MIC FEED";
            liveMicBtn.UseVisualStyleBackColor = false;
            liveMicBtn.Click += LiveMicBtn_Click;

            // 
            // loopbackBtn
            // 
            loopbackBtn.BackColor = Color.FromArgb(40, 44, 52);
            loopbackBtn.Cursor = Cursors.Hand;
            loopbackBtn.FlatAppearance.BorderColor = Color.MediumPurple;
            loopbackBtn.FlatAppearance.BorderSize = 1;
            loopbackBtn.FlatStyle = FlatStyle.Flat;
            loopbackBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            loopbackBtn.ForeColor = Color.Gainsboro;
            loopbackBtn.Location = new Point(370, 44);
            loopbackBtn.Name = "loopbackBtn";
            loopbackBtn.Size = new Size(92, 36);
            loopbackBtn.TabIndex = 5;
            loopbackBtn.Text = "🔊 SYS FEED";
            loopbackBtn.UseVisualStyleBackColor = false;
            loopbackBtn.Click += LoopbackBtn_Click;

            // 
            // addTrackBtn
            // 
            addTrackBtn.BackColor = Color.FromArgb(40, 44, 52);
            addTrackBtn.Cursor = Cursors.Hand;
            addTrackBtn.FlatAppearance.BorderColor = Color.Orange;
            addTrackBtn.FlatAppearance.BorderSize = 1;
            addTrackBtn.FlatStyle = FlatStyle.Flat;
            addTrackBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            addTrackBtn.ForeColor = Color.Gainsboro;
            addTrackBtn.Location = new Point(472, 44);
            addTrackBtn.Name = "addTrackBtn";
            addTrackBtn.Size = new Size(80, 36);
            addTrackBtn.TabIndex = 6;
            addTrackBtn.Text = "+ TRACK";
            addTrackBtn.UseVisualStyleBackColor = false;
            addTrackBtn.Click += AddTrackBtn_Click;

            // 
            // formatCombo
            // 
            formatCombo.BackColor = Color.FromArgb(40, 44, 52);
            formatCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            formatCombo.FlatStyle = FlatStyle.Flat;
            formatCombo.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            formatCombo.ForeColor = Color.Gainsboro;
            formatCombo.FormattingEnabled = true;
            formatCombo.Items.AddRange(new object[] { "24-Bit Studio WAV", "16-Bit CD WAV", "320kbps Master MP3" });
            formatCombo.Location = new Point(562, 44);
            formatCombo.Name = "formatCombo";
            formatCombo.Size = new Size(134, 23);
            formatCombo.TabIndex = 14;

            // 
            // masterTargetCombo
            // 
            masterTargetCombo.BackColor = Color.FromArgb(40, 44, 52);
            masterTargetCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            masterTargetCombo.FlatStyle = FlatStyle.Flat;
            masterTargetCombo.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            masterTargetCombo.ForeColor = Color.Cyan;
            masterTargetCombo.FormattingEnabled = true;
            masterTargetCombo.Items.AddRange(new object[] { "-14 LUFS (Streaming)", "-16 LUFS (Podcast)", "-1.0 dBFS (Peak Norm)" });
            masterTargetCombo.Location = new Point(562, 68);
            masterTargetCombo.Name = "masterTargetCombo";
            masterTargetCombo.Size = new Size(134, 23);
            masterTargetCombo.TabIndex = 15;

            // 
            // exportMixBtn
            // 
            exportMixBtn.BackColor = Color.FromArgb(40, 44, 52);
            exportMixBtn.Cursor = Cursors.Hand;
            exportMixBtn.FlatAppearance.BorderColor = Color.Cyan;
            exportMixBtn.FlatAppearance.BorderSize = 1;
            exportMixBtn.FlatStyle = FlatStyle.Flat;
            exportMixBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            exportMixBtn.ForeColor = Color.Gainsboro;
            exportMixBtn.Location = new Point(704, 44);
            exportMixBtn.Name = "exportMixBtn";
            exportMixBtn.Size = new Size(134, 36);
            exportMixBtn.TabIndex = 7;
            exportMixBtn.Text = "⚡ RENDER MASTER";
            exportMixBtn.UseVisualStyleBackColor = false;
            exportMixBtn.Click += ExportMixBtn_Click;

            // 
            // exportStemsBtn
            // 
            exportStemsBtn.BackColor = Color.FromArgb(40, 44, 52);
            exportStemsBtn.Cursor = Cursors.Hand;
            exportStemsBtn.FlatAppearance.BorderColor = Color.MediumPurple;
            exportStemsBtn.FlatAppearance.BorderSize = 1;
            exportStemsBtn.FlatStyle = FlatStyle.Flat;
            exportStemsBtn.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            exportStemsBtn.ForeColor = Color.Gainsboro;
            exportStemsBtn.Location = new Point(842, 44);
            exportStemsBtn.Name = "exportStemsBtn";
            exportStemsBtn.Size = new Size(52, 36);
            exportStemsBtn.TabIndex = 8;
            exportStemsBtn.Text = "STMS";
            exportStemsBtn.UseVisualStyleBackColor = false;
            exportStemsBtn.Click += ExportStemsBtn_Click;

            // 
            // masterVolumeKnob
            // 
            masterVolumeKnob.AccentColor = Color.Cyan;
            masterVolumeKnob.DefaultValue = 1F;
            masterVolumeKnob.Label = "MASTER";
            masterVolumeKnob.Location = new Point(906, 16);
            masterVolumeKnob.Maximum = 1.5F;
            masterVolumeKnob.Minimum = 0F;
            masterVolumeKnob.Name = "masterVolumeKnob";
            masterVolumeKnob.Size = new Size(62, 74);
            masterVolumeKnob.TabIndex = 16;
            masterVolumeKnob.Value = 1F;

            // 
            // levelMeter
            // 
            levelMeter.Location = new Point(976, 14);
            levelMeter.Name = "levelMeter";
            levelMeter.Size = new Size(44, 86);
            levelMeter.TabIndex = 17;

            // 
            // playheadClockLbl
            // 
            playheadClockLbl.AutoSize = true;
            playheadClockLbl.Font = new Font("Consolas", 13F, FontStyle.Bold);
            playheadClockLbl.ForeColor = Color.Cyan;
            playheadClockLbl.Location = new Point(1030, 26);
            playheadClockLbl.Name = "playheadClockLbl";
            playheadClockLbl.TabIndex = 18;
            playheadClockLbl.Text = "00:00.00";

            // 
            // subSpecLbl
            // 
            subSpecLbl.AutoSize = true;
            subSpecLbl.Font = new Font("Consolas", 7.8F);
            subSpecLbl.ForeColor = Color.Gray;
            subSpecLbl.Location = new Point(1030, 54);
            subSpecLbl.Name = "subSpecLbl";
            subSpecLbl.TabIndex = 19;
            subSpecLbl.Text = "ONNX RUNTIME READY\r\n44.1kHz FLOAT / LIMITER";

            // 
            // liveSpectrogram
            // 
            liveSpectrogram.Dock = DockStyle.Top;
            liveSpectrogram.Location = new Point(0, 124);
            liveSpectrogram.Name = "liveSpectrogram";
            liveSpectrogram.Size = new Size(1240, 144);
            liveSpectrogram.SourceTag = "STANDBY // PLAY OR ENGAGE LIVE FEED";
            liveSpectrogram.TabIndex = 1;

            // 
            // trackContainer
            // 
            trackContainer.AutoScroll = true;
            trackContainer.BackColor = Color.FromArgb(18, 20, 26);
            trackContainer.Dock = DockStyle.Fill;
            trackContainer.FlowDirection = FlowDirection.TopDown;
            trackContainer.Location = new Point(0, 268);
            trackContainer.Name = "trackContainer";
            trackContainer.Padding = new Padding(10, 8, 10, 10);
            trackContainer.Size = new Size(1240, 466);
            trackContainer.TabIndex = 2;
            trackContainer.WrapContents = false;
            trackContainer.SizeChanged += TrackContainer_SizeChanged;

            // 
            // bottomBar
            // 
            bottomBar.BackColor = Color.FromArgb(26, 29, 36);
            bottomBar.Controls.Add(statusLabel);
            bottomBar.Controls.Add(progressBar);
            bottomBar.Dock = DockStyle.Bottom;
            bottomBar.Location = new Point(0, 734);
            bottomBar.Name = "bottomBar";
            bottomBar.Padding = new Padding(12, 6, 12, 6);
            bottomBar.Size = new Size(1240, 36);
            bottomBar.TabIndex = 3;

            // 
            // statusLabel
            // 
            statusLabel.Dock = DockStyle.Fill;
            statusLabel.Font = new Font("Segoe UI", 9F);
            statusLabel.ForeColor = Color.Gainsboro;
            statusLabel.Location = new Point(12, 6);
            statusLabel.Name = "statusLabel";
            statusLabel.Size = new Size(996, 24);
            statusLabel.TabIndex = 0;
            statusLabel.Text = "Ready. Drop audio specimens onto tracks, run ONNX Neural Stem Separation, or engage LIVE MIC / SYS FEED.";
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;

            // 
            // progressBar
            // 
            progressBar.Dock = DockStyle.Right;
            progressBar.Location = new Point(1008, 6);
            progressBar.Name = "progressBar";
            progressBar.Size = new Size(220, 24);
            progressBar.TabIndex = 1;
            progressBar.Visible = false;

            // 
            // meterTimer
            // 
            meterTimer.Interval = 35;
            meterTimer.Tick += MeterTimer_Tick;

            // 
            // Form1
            // 
            AutoScaleDimensions = new SizeF(7F, 15F);
            AutoScaleMode = AutoScaleMode.Font;
            BackColor = Color.FromArgb(18, 20, 26);
            ClientSize = new Size(1240, 770);
            Controls.Add(trackContainer);
            Controls.Add(liveSpectrogram);
            Controls.Add(topDeck);
            Controls.Add(bottomBar);
            ForeColor = Color.Gainsboro;
            KeyPreview = true;
            MinimumSize = new Size(1120, 640);
            Name = "Form1";
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Dr. Edit — Biomechanical Neural Audio Studio v3.0";
            FormClosing += Form1_FormClosing;
            KeyDown += Form1_KeyDown;

            topDeck.ResumeLayout(false);
            topDeck.PerformLayout();
            bottomBar.ResumeLayout(false);
            ResumeLayout(false);
        }
    }
}