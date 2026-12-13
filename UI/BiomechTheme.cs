using System.Drawing.Drawing2D;

namespace Dr_Edit.UI;

public static class BiomechTheme
{
    public static readonly Color VoidObsidian = Color.FromArgb(11, 13, 17);
    public static readonly Color ChitinDark = Color.FromArgb(22, 25, 32);
    public static readonly Color RibbedSteel = Color.FromArgb(35, 40, 49);
    public static readonly Color ChromeHighlight = Color.FromArgb(98, 112, 134);
    public static readonly Color NeuralViolet = Color.FromArgb(152, 118, 255);
    public static readonly Color CyanPlasma = Color.FromArgb(68, 228, 214);
    public static readonly Color BioAmber = Color.FromArgb(238, 152, 54);
    public static readonly Color CrimsonAlert = Color.FromArgb(228, 56, 74);
    public static readonly Color BoneText = Color.FromArgb(228, 232, 240);
    public static readonly Color MutedText = Color.FromArgb(136, 146, 164);

    public static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int d = Math.Max(2, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void DrawBiomechCarapace(Graphics g, Rectangle rect, int radius = 14, bool activeGlow = false)
    {
        if (rect.Width <= 4 || rect.Height <= 4) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = CreateRoundedRect(rect, radius);

        using (var bgBrush = new LinearGradientBrush(rect, ChitinDark, VoidObsidian, LinearGradientMode.Vertical))
            g.FillPath(bgBrush, path);

        using (var ribShadow = new Pen(Color.FromArgb(90, 6, 8, 11), 2.2f))
        using (var ribHighlight = new Pen(Color.FromArgb(42, 145, 162, 190), 1.3f))
        {
            for (int x = rect.Left + 22; x < rect.Right - 22; x += 14)
            {
                g.DrawLine(ribShadow, x - 1, rect.Top + 2, x + 5, rect.Top + 9);
                g.DrawLine(ribHighlight, x, rect.Top + 2, x + 6, rect.Top + 9);

                g.DrawLine(ribShadow, x - 1, rect.Bottom - 2, x + 5, rect.Bottom - 9);
                g.DrawLine(ribHighlight, x, rect.Bottom - 2, x + 6, rect.Bottom - 9);
            }
        }

        DrawRivetSocket(g, rect.Left + 10, rect.Top + 10);
        DrawRivetSocket(g, rect.Right - 16, rect.Top + 10);
        DrawRivetSocket(g, rect.Left + 10, rect.Bottom - 16);
        DrawRivetSocket(g, rect.Right - 16, rect.Bottom - 16);

        Color borderColor = activeGlow ? CyanPlasma : ChromeHighlight;
        using var borderPen = new Pen(Color.FromArgb(activeGlow ? 200 : 130, borderColor), activeGlow ? 1.8f : 1.2f);
        g.DrawPath(borderPen, path);
    }

    private static void DrawRivetSocket(Graphics g, int x, int y)
    {
        var r = new Rectangle(x, y, 6, 6);
        using var b = new SolidBrush(Color.FromArgb(140, 12, 14, 18));
        using var p = new Pen(Color.FromArgb(110, ChromeHighlight), 1f);
        g.FillEllipse(b, r);
        g.DrawEllipse(p, r);
    }
}