using System.Drawing.Drawing2D;

namespace GaomonAnnotator;

internal enum UiIcon
{
    Pen,
    Eraser,
    StrokeEraser,
    Undo,
    Redo,
    Clear,
    Mouse,
    Collapse,
    Expand,
    Exit
}

/// <summary>Shared theme colours and vector icons for the toolbar and its flyouts (logical 96-DPI units).</summary>
internal static class UiPaint
{
    public static readonly Color PanelBg = Color.FromArgb(244, 24, 26, 32);
    public static readonly Color PanelBorder = Color.FromArgb(255, 58, 63, 76);
    public static readonly Color SeparatorColor = Color.FromArgb(34, 255, 255, 255);
    public static readonly Color BtnHover = Color.FromArgb(255, 46, 51, 62);
    public static readonly Color BtnPressed = Color.FromArgb(255, 62, 68, 82);
    public static readonly Color Accent = Color.FromArgb(255, 59, 130, 246);
    public static readonly Color DangerHover = Color.FromArgb(255, 220, 38, 38);
    public static readonly Color IconColor = Color.FromArgb(255, 226, 232, 240);
    public static readonly Color IconDisabled = Color.FromArgb(255, 92, 99, 114);
    public static readonly Color TextMuted = Color.FromArgb(255, 148, 158, 174);

    public static void DrawPanel(Graphics g, RectangleF panel, float radius, float shadow)
    {
        using (var shadowBrush = new SolidBrush(Color.FromArgb(6, 0, 0, 0)))
        {
            for (int i = (int)shadow; i >= 1; i--)
            {
                var r = panel;
                r.Inflate(i, i);
                r.Offset(0f, 1.5f);
                using var p = RoundedRect(r, radius + i);
                g.FillPath(shadowBrush, p);
            }
        }

        using (var path = RoundedRect(panel, radius))
        using (var bg = new SolidBrush(PanelBg))
        {
            g.FillPath(bg, path);
        }

        var borderRect = panel;
        borderRect.Inflate(-0.5f, -0.5f);
        using var borderPath = RoundedRect(borderRect, radius - 0.5f);
        using var borderPen = new Pen(PanelBorder, 1f);
        g.DrawPath(borderPen, borderPath);
    }

    public static Pen CreateIconPen(Color c, float width = 1.6f) => new(c, width)
    {
        StartCap = LineCap.Round,
        EndCap = LineCap.Round,
        LineJoin = LineJoin.Round
    };

    /// <param name="accent">Pen icon: nib fill colour (current ink); ignored by other icons. Color.Empty = none.</param>
    public static void DrawIcon(Graphics g, UiIcon icon, float cx, float cy, Pen pen, Color fg, Color accent)
    {
        var state = g.Save();
        g.TranslateTransform(cx, cy);
        try
        {
            switch (icon)
            {
                case UiIcon.Pen:
                {
                    g.RotateTransform(45f);
                    if (!accent.IsEmpty)
                    {
                        using var nib = new SolidBrush(accent);
                        g.FillPolygon(nib, new[] { new PointF(-2.6f, 3.5f), new PointF(2.6f, 3.5f), new PointF(0f, 8f) });
                    }
                    using var body = new GraphicsPath();
                    body.AddLines(new[]
                    {
                        new PointF(-2.6f, -8f), new PointF(2.6f, -8f), new PointF(2.6f, 3.5f),
                        new PointF(0f, 8f), new PointF(-2.6f, 3.5f)
                    });
                    body.CloseFigure();
                    g.DrawPath(pen, body);
                    g.DrawLine(pen, -2.6f, 3.5f, 2.6f, 3.5f);
                    g.DrawLine(pen, -2.6f, -5f, 2.6f, -5f);
                    break;
                }
                case UiIcon.Eraser:
                {
                    g.RotateTransform(45f);
                    DrawEraserShape(g, pen, fg);
                    break;
                }
                case UiIcon.StrokeEraser:
                {
                    using (var wave = CreateIconPen(Color.FromArgb(170, fg), 1.4f))
                        g.DrawBezier(wave, -8f, 6.5f, -5f, 1.5f, -2f, 10.5f, 2f, 5.5f);
                    g.TranslateTransform(2.5f, -2.5f);
                    g.ScaleTransform(0.78f, 0.78f);
                    g.RotateTransform(45f);
                    DrawEraserShape(g, pen, fg);
                    break;
                }
                case UiIcon.Undo:
                case UiIcon.Redo:
                {
                    if (icon == UiIcon.Redo)
                        g.ScaleTransform(-1f, 1f);
                    g.TranslateTransform(0.5f, 0f);
                    using var path = new GraphicsPath();
                    path.AddLine(-6f, -2.5f, 1.5f, -2.5f);
                    path.AddArc(-2f, -2.5f, 7f, 7.5f, 270f, 180f);
                    path.AddLine(1.5f, 5f, -3f, 5f);
                    g.DrawPath(pen, path);
                    g.DrawLines(pen, new[] { new PointF(-2.5f, -6f), new PointF(-6f, -2.5f), new PointF(-2.5f, 1f) });
                    break;
                }
                case UiIcon.Clear:
                {
                    g.DrawLine(pen, -6.5f, -4.5f, 6.5f, -4.5f);
                    g.DrawLines(pen, new[] { new PointF(-2.5f, -4.5f), new PointF(-2f, -7f), new PointF(2f, -7f), new PointF(2.5f, -4.5f) });
                    using var body = new GraphicsPath();
                    body.AddLines(new[] { new PointF(-5f, -4.5f), new PointF(-4f, 7f), new PointF(4f, 7f), new PointF(5f, -4.5f) });
                    g.DrawPath(pen, body);
                    g.DrawLine(pen, -1.5f, -1.5f, -1.3f, 4f);
                    g.DrawLine(pen, 1.5f, -1.5f, 1.3f, 4f);
                    break;
                }
                case UiIcon.Mouse:
                {
                    g.TranslateTransform(-0.5f, 0f);
                    using var arrow = new GraphicsPath();
                    arrow.AddLines(new[]
                    {
                        new PointF(-4f, -8f), new PointF(-4f, 5.5f), new PointF(-0.9f, 2.7f), new PointF(1.6f, 7.8f),
                        new PointF(3.6f, 6.8f), new PointF(1.2f, 1.9f), new PointF(5.4f, 1.9f)
                    });
                    arrow.CloseFigure();
                    g.DrawPath(pen, arrow);
                    break;
                }
                case UiIcon.Collapse:
                    g.DrawLines(pen, new[] { new PointF(2f, -5f), new PointF(-2.5f, 0f), new PointF(2f, 5f) });
                    break;
                case UiIcon.Expand:
                    g.DrawLines(pen, new[] { new PointF(-2f, -5f), new PointF(2.5f, 0f), new PointF(-2f, 5f) });
                    break;
                case UiIcon.Exit:
                    g.DrawLine(pen, -4.5f, -4.5f, 4.5f, 4.5f);
                    g.DrawLine(pen, 4.5f, -4.5f, -4.5f, 4.5f);
                    break;
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static void DrawEraserShape(Graphics g, Pen pen, Color fg)
    {
        using (var outline = RoundedRect(new RectangleF(-4.5f, -8f, 9f, 15f), 2.2f))
            g.DrawPath(pen, outline);
        using (var tip = RoundedRect(new RectangleF(-4.5f, 1.5f, 9f, 5.5f), 2f))
        using (var tipBrush = new SolidBrush(Color.FromArgb(120, fg)))
            g.FillPath(tipBrush, tip);
        g.DrawLine(pen, -4.5f, 1.5f, 4.5f, 1.5f);
    }

    /// <summary>Small amber dot: mouse mode was switched on manually (vs. automatic pass-through).</summary>
    public static void DrawModeDot(Graphics g, float cx, float cy)
    {
        using (var ring = new SolidBrush(PanelBg))
            g.FillEllipse(ring, cx - 4f, cy - 4f, 8f, 8f);
        using var dot = new SolidBrush(Color.FromArgb(255, 251, 191, 36));
        g.FillEllipse(dot, cx - 2.8f, cy - 2.8f, 5.6f, 5.6f);
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.Left, r.Top, d, d, 180f, 90f);
        path.AddArc(r.Right - d, r.Top, d, d, 270f, 90f);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    public static Color Lighten(Color c, float amount) => Color.FromArgb(
        c.A,
        c.R + (int)((255 - c.R) * amount),
        c.G + (int)((255 - c.G) * amount),
        c.B + (int)((255 - c.B) * amount));

    public static float Luminance(Color c) => (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) / 255f;
}
