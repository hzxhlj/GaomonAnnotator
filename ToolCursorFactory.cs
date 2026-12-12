using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace GaomonAnnotator;

/// <summary>
/// Builds size-aware "brush ring" cursors so the user can see the actual pen/eraser
/// footprint (in physical pixels) before touching the canvas.
/// Pen: solid ring in ink colour. Pixel eraser: solid white ring. Stroke eraser: dashed white ring.
/// </summary>
internal static class ToolCursorFactory
{
    /// <param name="iconHandle">Native HICON backing the cursor; caller must DestroyIcon it when replaced.</param>
    public static Cursor Create(AnnotationTool tool, EraserMode eraserMode, float diameter, Color penColor, out IntPtr iconHandle)
    {
        float d = Math.Max(diameter, 6f);
        int size = Math.Clamp((int)MathF.Ceiling(d) + 8, 32, 256);
        if ((size & 1) == 1)
            size++;

        float c = size / 2f; // icons used as cursors put the hotspot at the centre
        float r = d / 2f;

        bool eraser = tool == AnnotationTool.Eraser;
        bool strokeEraser = eraser && eraserMode == EraserMode.Stroke;
        Color ringColor = eraser ? Color.White : penColor;
        // Contrast halo: dark halo for light rings, light halo for dark rings (e.g. black pen).
        Color haloColor = UiPaint.Luminance(ringColor) < 0.35f
            ? Color.FromArgb(200, 255, 255, 255)
            : Color.FromArgb(170, 0, 0, 0);

        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using (var halo = new Pen(haloColor, 3f))
                g.DrawEllipse(halo, c - r, c - r, d, d);

            using (var ring = new Pen(ringColor, 1.4f))
            {
                if (strokeEraser)
                    ring.DashPattern = new[] { 3f, 2f };
                g.DrawEllipse(ring, c - r, c - r, d, d);
            }

            // Centre marker for precise placement.
            using (var dotHalo = new SolidBrush(haloColor))
                g.FillEllipse(dotHalo, c - 2f, c - 2f, 4f, 4f);
            using (var dot = new SolidBrush(ringColor))
                g.FillEllipse(dot, c - 1.2f, c - 1.2f, 2.4f, 2.4f);
        }

        iconHandle = bmp.GetHicon();
        return new Cursor(iconHandle);
    }
}
