using Dr_Edit.Core;
using System.Drawing.Drawing2D;

namespace Dr_Edit.UI;

public sealed class WaveformCanvas : Control
{
    private AudioTrackModel? _track;
    private TimeSpan _playheadPosition = TimeSpan.Zero;
    private float _zoom = 1.0f;
    private double _scrollOffsetSec = 0.0;
    private int _hoverX = -1;

    private enum DragMode { None, TrimLeft, TrimRight, MoveClip }
    private DragMode _dragMode = DragMode.None;
    private AudioClipRegion? _activeClip;
    private int _dragStartX;
    private TimeSpan _origStart;
    private TimeSpan _origDuration;
    private TimeSpan _origOffset;

    public event EventHandler? EditCommitted;
    public event EventHandler<TimeSpan>? SeekRequested;

    public Color WaveColorPrimary { get; set; } = BiomechTheme.NeuralViolet;
    public Color WaveColorSecondary { get; set; } = BiomechTheme.CyanPlasma;

    public AudioTrackModel? Track
    {
        get => _track;
        set { _track = value; Invalidate(); }
    }

    public TimeSpan PlayheadPosition
    {
        get => _playheadPosition;
        set
        {
            if (_playheadPosition != value)
            {
                _playheadPosition = value;
                Invalidate();
            }
        }
    }

    public WaveformCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        AllowDrop = true;
    }

    private double VisibleDurationSec
    {
        get
        {
            double total = _track != null && _track.TotalDuration > TimeSpan.Zero
                ? Math.Max(_track.TotalDuration.TotalSeconds, _track.Clips.DefaultIfEmpty().Max(c => c?.TimelineEnd.TotalSeconds ?? 0))
                : 10.0;
            return Math.Max(0.25, total / _zoom);
        }
    }

    private float TimeToX(TimeSpan t) =>
        (float)(((t.TotalSeconds - _scrollOffsetSec) / VisibleDurationSec) * Width);

    private TimeSpan XToTime(int x)
    {
        double sec = _scrollOffsetSec + (x / (double)Math.Max(1, Width)) * VisibleDurationSec;
        return TimeSpan.FromSeconds(Math.Max(0, sec));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_track == null || _track.TotalDuration <= TimeSpan.Zero) return;

        if ((ModifierKeys & Keys.Shift) == Keys.Shift)
        {
            double maxScroll = Math.Max(0, _track.TotalDuration.TotalSeconds - VisibleDurationSec);
            _scrollOffsetSec = Math.Clamp(_scrollOffsetSec - Math.Sign(e.Delta) * VisibleDurationSec * 0.15, 0, maxScroll);
        }
        else
        {
            double anchorSec = XToTime(e.X).TotalSeconds;
            float factor = e.Delta > 0 ? 1.25f : 0.8f;
            _zoom = Math.Clamp(_zoom * factor, 1.0f, 32.0f);
            double newVis = VisibleDurationSec;
            double maxScroll = Math.Max(0, _track.TotalDuration.TotalSeconds - newVis);
            _scrollOffsetSec = Math.Clamp(anchorSec - (e.X / (double)Width) * newVis, 0, maxScroll);
        }
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_track == null || _track.TotalDuration <= TimeSpan.Zero) return;

        if (e.Button == MouseButtons.Right)
        {
            SplitClipAtX(e.X);
            return;
        }

        if (e.Button != MouseButtons.Left) return;

        foreach (var clip in _track.Clips)
        {
            float sx = TimeToX(clip.TimelineOffset);
            float ex = TimeToX(clip.TimelineEnd);

            if (Math.Abs(e.X - sx) <= 8)
            {
                BeginClipDrag(DragMode.TrimLeft, clip, e.X);
                return;
            }
            if (Math.Abs(e.X - ex) <= 8)
            {
                BeginClipDrag(DragMode.TrimRight, clip, e.X);
                return;
            }
            if (e.X > sx + 8 && e.X < ex - 8 && (ModifierKeys & Keys.Alt) == Keys.Alt)
            {
                BeginClipDrag(DragMode.MoveClip, clip, e.X);
                return;
            }
        }

        var seekTime = XToTime(e.X);
        _playheadPosition = seekTime;
        Invalidate();
        SeekRequested?.Invoke(this, seekTime);
    }

    private void BeginClipDrag(DragMode mode, AudioClipRegion clip, int x)
    {
        _dragMode = mode;
        _activeClip = clip;
        _dragStartX = x;
        _origStart = clip.SourceStart;
        _origDuration = clip.Duration;
        _origOffset = clip.TimelineOffset;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _hoverX = e.X;
        if (_track == null || _track.TotalDuration <= TimeSpan.Zero) return;

        if (_dragMode == DragMode.None)
        {
            bool nearEdge = _track.Clips.Any(c => Math.Abs(e.X - TimeToX(c.TimelineOffset)) <= 8 || Math.Abs(e.X - TimeToX(c.TimelineEnd)) <= 8);
            var __branchValue157 = default(object?);
            if (nearEdge)
            {
                __branchValue157 = Cursors.SizeWE;
            }
            else if ((ModifierKeys & Keys.Alt) == Keys.Alt)
            {
                __branchValue157 = Cursors.SizeAll;
            }
            else
            {
                __branchValue157 = Cursors.Cross;
            }
            Cursor = (Cursor)__branchValue157;
            Invalidate();
            return;
        }

        if (_activeClip == null) return;
        double deltaSec = ((e.X - _dragStartX) / (double)Width) * VisibleDurationSec;

        if (_dragMode == DragMode.TrimLeft)
        {
            double maxDelta = _origDuration.TotalSeconds - 0.08;
            double clampedDelta = Math.Clamp(deltaSec, -_origStart.TotalSeconds, maxDelta);
            _activeClip.SourceStart = _origStart + TimeSpan.FromSeconds(clampedDelta);
            _activeClip.TimelineOffset = TimeSpan.FromSeconds(Math.Max(0, _origOffset.TotalSeconds + clampedDelta));
            _activeClip.Duration = _origDuration - TimeSpan.FromSeconds(clampedDelta);
        }
        else if (_dragMode == DragMode.TrimRight)
        {
            double maxDur = (_track.TotalDuration - _activeClip.SourceStart).TotalSeconds;
            double newDur = Math.Clamp(_origDuration.TotalSeconds + deltaSec, 0.08, maxDur);
            _activeClip.Duration = TimeSpan.FromSeconds(newDur);
        }
        else if (_dragMode == DragMode.MoveClip)
        {
            _activeClip.TimelineOffset = TimeSpan.FromSeconds(Math.Max(0, _origOffset.TotalSeconds + deltaSec));
        }

        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            _activeClip = null;
            EditCommitted?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.S && _hoverX >= 0)
            SplitClipAtX(_hoverX);
    }

    public void SplitClipAtX(int x)
    {
        if (_track == null) return;
        TimeSpan splitTime = XToTime(x);
        var target = _track.Clips.FirstOrDefault(c => splitTime > c.TimelineOffset + TimeSpan.FromMilliseconds(80) &&
                                                      splitTime < c.TimelineEnd - TimeSpan.FromMilliseconds(80));
        if (target == null) return;

        TimeSpan leftDur = splitTime - target.TimelineOffset;
        TimeSpan rightDur = target.Duration - leftDur;

        var rightClip = new AudioClipRegion
        {
            SourceStart = target.SourceStart + leftDur,
            Duration = rightDur,
            TimelineOffset = splitTime,
            FadeIn = TimeSpan.FromMilliseconds(15),
            FadeOut = target.FadeOut
        };

        target.Duration = leftDur;
        target.FadeOut = TimeSpan.FromMilliseconds(15);
        _track.Clips.Add(rightClip);
        _track.Clips.Sort((a, b) => a.TimelineOffset.CompareTo(b.TimelineOffset));

        Invalidate();
        EditCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var bg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(12, 14, 18), Color.FromArgb(20, 24, 32), 90f))
            g.FillRectangle(bg, ClientRectangle);

        if (_track == null || _track.PeaksLeft.Length == 0)
        {
            using var font = new Font("Segoe UI", 9.2f, FontStyle.Italic);
            using var brush = new SolidBrush(BiomechTheme.MutedText);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("Drop audio specimen here or click [LOAD]  •  Wheel: Zoom  •  Right-Click / [S]: Razor Split  •  Alt+Drag: Slide Clip", font, brush, ClientRectangle, sf);
            return;
        }

        float midL = Height * 0.27f;
        float midR = Height * 0.73f;
        using (var divPen = new Pen(Color.FromArgb(55, 130, 150, 180), 1f))
        {
            g.DrawLine(divPen, 0, Height / 2f, Width, Height / 2f);
            g.DrawLine(divPen, 0, midL, Width, midL);
            g.DrawLine(divPen, 0, midR, Width, midR);
        }

        using var penL = new Pen(WaveColorSecondary, 1.4f);
        using var penR = new Pen(WaveColorPrimary, 1.4f);
        using var clipBg = new SolidBrush(Color.FromArgb(28, WaveColorSecondary));
        using var handlePen = new Pen(BiomechTheme.BioAmber, 2f);
        using var handleBrush = new SolidBrush(BiomechTheme.BioAmber);

        double totalSec = Math.Max(0.01, _track.TotalDuration.TotalSeconds);
        int peakCount = _track.PeaksLeft.Length;

        foreach (var clip in _track.Clips)
        {
            float sx = TimeToX(clip.TimelineOffset);
            float ex = TimeToX(clip.TimelineEnd);
            if (ex < 0 || sx > Width) continue;

            var clipRect = new RectangleF(sx, 2, Math.Max(2, ex - sx), Height - 4);
            g.FillRectangle(clipBg, clipRect);

            int pxStart = Math.Max(0, (int)sx);
            int pxEnd = Math.Min(Width - 1, (int)ex);

            for (int px = pxStart; px <= pxEnd; px++)
            {
                double timelineSec = XToTime(px).TotalSeconds;
                double srcSec = clip.SourceStart.TotalSeconds + (timelineSec - clip.TimelineOffset.TotalSeconds);
                int bucket = Math.Clamp((int)((srcSec / totalSec) * peakCount), 0, peakCount - 1);

                float ampL = _track.PeaksLeft[bucket] * (Height * 0.22f);
                float ampR = _track.PeaksRight[bucket] * (Height * 0.22f);

                g.DrawLine(penL, px, midL - ampL, px, midL + ampL);
                g.DrawLine(penR, px, midR - ampR, px, midR + ampR);
            }

            g.DrawLine(handlePen, sx, 0, sx, Height);
            g.DrawLine(handlePen, ex, 0, ex, Height);
            g.FillPolygon(handleBrush, [new PointF(sx, 0), new PointF(sx + 8, 0), new PointF(sx, 10)]);
            g.FillPolygon(handleBrush, [new PointF(ex, 0), new PointF(ex - 8, 0), new PointF(ex, 10)]);
        }

        if (_hoverX >= 0 && _dragMode == DragMode.None)
        {
            using var hoverPen = new Pen(Color.FromArgb(75, BiomechTheme.BioAmber), 1f) { DashStyle = DashStyle.Dash };
            g.DrawLine(hoverPen, _hoverX, 0, _hoverX, Height);
        }

        float playX = TimeToX(_playheadPosition);
        if (playX >= 0 && playX <= Width)
        {
            using var glowPen = new Pen(Color.FromArgb(80, BiomechTheme.CyanPlasma), 5f);
            using var needlePen = new Pen(BiomechTheme.CyanPlasma, 1.8f);
            g.DrawLine(glowPen, playX, 0, playX, Height);
            g.DrawLine(needlePen, playX, 0, playX, Height);
        }
    }
}