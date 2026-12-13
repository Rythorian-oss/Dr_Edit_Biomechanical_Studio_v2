using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Dr_Edit.UI;

public sealed class BiomechSpectrogramControl : Control
{
    private Bitmap? _waterfallBitmap;
    private float[] _latestSpectrum = new float[512];
    private readonly float[] _peakHold = new float[512];
    private readonly Color[] _lut = new Color[256];
    private string _sourceTag = "STANDBY // NO SIGNAL";

    public string SourceTag
    {
        get => _sourceTag;
        set { _sourceTag = value; Invalidate(); }
    }

    public BiomechSpectrogramControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BuildBiomechanicalColorLut();
    }

    private void BuildBiomechanicalColorLut()
    {
        for (int i = 0; i < 256; i++)
        {
            float t = i / 255f;
            if (t < 0.25f)
                _lut[i] = LerpColor(Color.FromArgb(10, 12, 16), Color.FromArgb(62, 38, 128), t / 0.25f);
            else if (t < 0.55f)
                _lut[i] = LerpColor(Color.FromArgb(62, 38, 128), BiomechTheme.CyanPlasma, (t - 0.25f) / 0.30f);
            else if (t < 0.82f)
                _lut[i] = LerpColor(BiomechTheme.CyanPlasma, BiomechTheme.BioAmber, (t - 0.55f) / 0.27f);
            else
                _lut[i] = LerpColor(BiomechTheme.BioAmber, Color.FromArgb(255, 248, 235), (t - 0.82f) / 0.18f);
        }
    }

    private static Color LerpColor(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        EnsureWaterfallBitmap();
    }

    private void EnsureWaterfallBitmap()
    {
        int w = Math.Max(64, Width - 16);
        int h = Math.Max(48, Height - 28);
        if (_waterfallBitmap != null && _waterfallBitmap.Width == w && _waterfallBitmap.Height == h)
            return;

        var next = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(next))
        {
            g.Clear(BiomechTheme.VoidObsidian);
            if (_waterfallBitmap != null)
                g.DrawImage(_waterfallBitmap, new Rectangle(0, 0, w, h));
        }
        _waterfallBitmap?.Dispose();
        _waterfallBitmap = next;
    }

    public void PushSpectrumFrame(float[] magnitudes)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => PushSpectrumFrame(magnitudes));
            return;
        }

        _latestSpectrum = magnitudes;
        int len = Math.Min(magnitudes.Length, _peakHold.Length);
        for (int i = 0; i < len; i++)
            _peakHold[i] = magnitudes[i] >= _peakHold[i] ? magnitudes[i] : Math.Max(0f, _peakHold[i] - 0.018f);

        EnsureWaterfallBitmap();
        if (_waterfallBitmap != null)
            ScrollWaterfallColumn(magnitudes);

        Invalidate();
    }

    private void ScrollWaterfallColumn(float[] magnitudes)
    {
        if (_waterfallBitmap == null) return;
        int w = _waterfallBitmap.Width;
        int h = _waterfallBitmap.Height;

        var rect = new Rectangle(0, 0, w, h);
        var data = _waterfallBitmap.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            int totalBytes = stride * h;
            byte[] pixels = new byte[totalBytes];
            Marshal.Copy(data.Scan0, pixels, 0, totalBytes);

            const int shiftPx = 2;
            int shiftBytes = shiftPx * 4;
            for (int y = 0; y < h; y++)
            {
                int rowStart = y * stride;
                Buffer.BlockCopy(pixels, rowStart + shiftBytes, pixels, rowStart, (w - shiftPx) * 4);
            }

            int maxBin = magnitudes.Length - 1;
            for (int y = 0; y < h; y++)
            {
                float normY = 1f - (y / (float)(h - 1));
                float logPos = MathF.Pow(normY, 2.2f);
                int bin = Math.Clamp((int)(logPos * maxBin), 0, maxBin);

                float val = magnitudes[bin];
                Color c = _lut[(int)(Math.Clamp(val, 0f, 1f) * 255f)];

                int rowStart = y * stride;
                for (int dx = 0; dx < shiftPx; dx++)
                {
                    int pxOffset = rowStart + (w - shiftPx + dx) * 4;
                    pixels[pxOffset + 0] = c.B;
                    pixels[pxOffset + 1] = c.G;
                    pixels[pxOffset + 2] = c.R;
                    pixels[pxOffset + 3] = 255;
                }
            }

            Marshal.Copy(pixels, 0, data.Scan0, totalBytes);
        }
        finally
        {
            _waterfallBitmap.UnlockBits(data);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var outer = new Rectangle(1, 1, Width - 3, Height - 3);
        BiomechTheme.DrawBiomechCarapace(g, outer, 12, true);

        using (var titleFont = new Font("Segoe UI", 8.5f, FontStyle.Bold))
        using (var tagFont = new Font("Consolas", 8f, FontStyle.Bold))
        using (var cyanBrush = new SolidBrush(BiomechTheme.CyanPlasma))
        using (var amberBrush = new SolidBrush(BiomechTheme.BioAmber))
        {
            g.DrawString("NEURAL REAL-TIME SPECTROGRAM // FFT-1024", titleFont, cyanBrush, 14, 6);
            var tagSize = g.MeasureString(_sourceTag, tagFont);
            g.DrawString(_sourceTag, tagFont, amberBrush, Width - tagSize.Width - 14, 7);
        }

        var plotRect = new Rectangle(8, 22, Width - 16, Height - 28);
        if (plotRect.Width <= 10 || plotRect.Height <= 10) return;

        if (_waterfallBitmap != null)
            g.DrawImage(_waterfallBitmap, plotRect);

        using (var gridPen = new Pen(Color.FromArgb(45, 180, 210, 240), 1f) { DashStyle = DashStyle.Dot })
        using (var freqFont = new Font("Consolas", 7f))
        using (var freqBrush = new SolidBrush(Color.FromArgb(170, BiomechTheme.BoneText)))
        {
            (float NormY, string Label)[] markers = [(0.22f, "250Hz"), (0.45f, "1kHz"), (0.68f, "5kHz"), (0.88f, "14kHz")];
            foreach (var m in markers)
            {
                int y = plotRect.Bottom - (int)(m.NormY * plotRect.Height);
                g.DrawLine(gridPen, plotRect.Left, y, plotRect.Right, y);
                g.DrawString(m.Label, freqFont, freqBrush, plotRect.Left + 4, y - 11);
            }
        }

        int binsToDraw = Math.Min(160, _latestSpectrum.Length);
        if (binsToDraw > 2)
        {
            var pts = new PointF[binsToDraw];
            for (int i = 0; i < binsToDraw; i++)
            {
                float x = plotRect.Left + (i / (float)(binsToDraw - 1)) * plotRect.Width;
                float amp = _latestSpectrum[i] * (plotRect.Height * 0.42f);
                pts[i] = new PointF(x, plotRect.Bottom - amp);
            }
            using var crestPen = new Pen(Color.FromArgb(190, BiomechTheme.CyanPlasma), 1.5f);
            g.DrawLines(crestPen, pts);
        }

        using var framePen = new Pen(Color.FromArgb(130, BiomechTheme.ChromeHighlight), 1f);
        g.DrawRectangle(framePen, plotRect);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _waterfallBitmap?.Dispose();
        base.Dispose(disposing);
    }
}