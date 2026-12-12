namespace GaomonAnnotator;

internal enum AnnotationTool
{
    Pen,
    Eraser
}

/// <summary>Eraser behaviour: Stroke removes whole strokes it touches, Pixel wipes only the pixels it passes over.</summary>
internal enum EraserMode
{
    Pixel,
    Stroke
}

internal enum InteractionMode
{
    PassThrough, // Pen away -> mouse controls desktop
    Drawing      // Pen on tablet -> ink overlay captures pen
}

internal readonly record struct StrokePoint(float X, float Y, float Pressure);

internal sealed class StrokeAction
{
    private RectangleF _bounds;
    private int _boundsCount = -1;

    public AnnotationTool Tool { get; }
    public Color Color { get; }
    public float BaseWidth { get; }
    public List<StrokePoint> Points { get; } = new();

    public StrokeAction(AnnotationTool tool, Color color, float baseWidth)
    {
        Tool = tool;
        Color = color;
        BaseWidth = baseWidth;
    }

    /// <summary>Bounding box of the stroke's centre-line points (cached until points are added).</summary>
    public RectangleF GetPointBounds()
    {
        if (_boundsCount == Points.Count)
            return _bounds;

        if (Points.Count == 0)
        {
            _bounds = RectangleF.Empty;
        }
        else
        {
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            foreach (var p in Points)
            {
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }
            _bounds = RectangleF.FromLTRB(minX, minY, maxX, maxY);
        }

        _boundsCount = Points.Count;
        return _bounds;
    }
}

/// <summary>Shared pen palette (pen flyout swatches + number-key shortcuts 1..6).</summary>
internal static class AnnotationPalette
{
    public static readonly (Color Color, string Name)[] Colors =
    [
        (Color.FromArgb(239, 68, 68), "红"),
        (Color.FromArgb(245, 158, 11), "橙"),
        (Color.FromArgb(34, 197, 94), "绿"),
        (Color.FromArgb(59, 130, 246), "蓝"),
        (Color.FromArgb(248, 250, 252), "白"),
        (Color.FromArgb(17, 24, 39), "黑")
    ];
}
