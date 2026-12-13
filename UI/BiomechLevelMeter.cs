using System.Drawing.Drawing2D;

namespace Dr_Edit.UI;

public sealed class BiomechLevelMeter : Control
{
    private float _left;
    private float _right;

    public void SetLevels(float left, float right)
    {
        _left = Math.Clamp(left, 0f, 1f);
        _right = Math.Clamp(right, 0f, 1f);
        Invalidate();
    }

    public BiomechLevelMeter()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(46, 86);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BiomechTheme.VoidObsidian);
        DrawChannel(g, new Rectangle(6, 4, 14, Height - 8), _left);
        DrawChannel(g, new Rectangle(26, 4, 14, Height - 8), _right);
    }

    private static void DrawChannel(Graphics g, Rectangle bar, float level)
    {
        using (var bg = new SolidBrush(Color.FromArgb(26, 30, 38)))
            g.FillRectangle(bg, bar);

        int fillH = (int)(bar.Height * level);
        if (fillH > 0)
        {
            var fillRect = new Rectangle(bar.X, bar.Bottom - fillH, bar.Width, fillH);
            using var grad = new LinearGradientBrush(bar, BiomechTheme.CrimsonAlert, BiomechTheme.CyanPlasma, 90f);
            g.FillRectangle(grad, fillRect);
        }

        using var gridPen = new Pen(BiomechTheme.VoidObsidian, 2f);
        for (int y = bar.Top; y < bar.Bottom; y += 6)
            g.DrawLine(gridPen, bar.Left, y, bar.Right, y);
    }
}