using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace Dr_Edit.UI;

public sealed class BiomechRotaryKnob : Control
{
    private float _minimum = 0f;
    private float _maximum = 1f;
    private float _value = 0.5f;
    private float _defaultValue = 0.5f;
    private bool _isDragging;
    private int _dragStartY;
    private float _dragStartValue;

    public event EventHandler? ValueChanged;
    public event EventHandler? EditCommitted;

    [Category("Behavior")]
    public float Minimum { get => _minimum; set { _minimum = value; Invalidate(); } }

    [Category("Behavior")]
    public float Maximum { get => _maximum; set { _maximum = value; Invalidate(); } }

    [Category("Behavior")]
    public float DefaultValue { get => _defaultValue; set => _defaultValue = value; }

    [Category("Behavior")]
    public float Value
    {
        get => _value;
        set
        {
            float clamped = Math.Clamp(value, _minimum, _maximum);
            if (Math.Abs(_value - clamped) > 0.0001f)
            {
                _value = clamped;
                Invalidate();
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    [Category("Appearance")]
    public string Label { get; set; } = "KNOB";

    [Category("Appearance")]
    public Color AccentColor { get; set; } = BiomechTheme.CyanPlasma;

    public BiomechRotaryKnob()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(46, 56);
        Cursor = Cursors.SizeNS;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _isDragging = true;
            _dragStartY = e.Y;
            _dragStartValue = _value;
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        Value = _defaultValue;
        EditCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isDragging)
        {
            float delta = (_dragStartY - e.Y) / 100f;
            Value = _dragStartValue + delta * (_maximum - _minimum);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_isDragging)
        {
            _isDragging = false;
            EditCommitted?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int diameter = Math.Min(Width - 8, Height - 18);
        var knobRect = new Rectangle((Width - diameter) / 2, 2, diameter, diameter);

        using (var socketBrush = new LinearGradientBrush(knobRect, BiomechTheme.RibbedSteel, BiomechTheme.VoidObsidian, 45f))
            g.FillEllipse(socketBrush, knobRect);

        float norm = (_value - _minimum) / Math.Max(0.0001f, _maximum - _minimum);
        float sweep = norm * 270f;
        var arcRect = Rectangle.Inflate(knobRect, -2, -2);

        using (var bgArc = new Pen(Color.FromArgb(60, 255, 255, 255), 2.5f))
            g.DrawArc(bgArc, arcRect, 135f, 270f);

        using (var valArc = new Pen(AccentColor, 2.5f))
            g.DrawArc(valArc, arcRect, 135f, sweep);

        var innerRect = Rectangle.Inflate(knobRect, -6, -6);
        using (var capBrush = new LinearGradientBrush(innerRect, Color.FromArgb(72, 80, 96), Color.FromArgb(20, 23, 28), 60f))
            g.FillEllipse(capBrush, innerRect);

        using (var rimPen = new Pen(BiomechTheme.ChromeHighlight, 1f))
            g.DrawEllipse(rimPen, innerRect);

        double angleRad = (135.0 + sweep) * Math.PI / 180.0;
        float cx = innerRect.X + innerRect.Width / 2f;
        float cy = innerRect.Y + innerRect.Height / 2f;
        float r = innerRect.Width / 2f - 2f;
        using (var needlePen = new Pen(AccentColor, 2f))
            g.DrawLine(needlePen, cx, cy, cx + (float)Math.Cos(angleRad) * r, cy + (float)Math.Sin(angleRad) * r);

        using var font = new Font("Segoe UI", 6.8f, FontStyle.Bold);
        using var textBrush = new SolidBrush(BiomechTheme.BoneText);
        var sf = new StringFormat { Alignment = StringAlignment.Center };
        g.DrawString(Label, font, textBrush, new RectangleF(0, Height - 14, Width, 13), sf);
    }
}