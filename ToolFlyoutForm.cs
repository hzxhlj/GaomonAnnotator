using System.Drawing.Drawing2D;

namespace GaomonAnnotator;

internal enum FlyoutKind
{
    Pen,
    Eraser
}

/// <summary>
/// Second-level panel opened by clicking an already-selected Pen / Eraser button again.
/// Pen: colour swatches + width slider + live stroke preview.
/// Eraser: stroke eraser / pixel eraser selector + size slider.
/// </summary>
internal sealed class ToolFlyoutForm : Form
{
    private enum PartKind
    {
        Swatch,
        Slider,
        EraserStroke,
        EraserPixel
    }

    private sealed class Part(PartKind kind, RectangleF bounds, int index = -1)
    {
        public PartKind Kind { get; } = kind;
        public RectangleF Bounds { get; } = bounds;
        public int Index { get; } = index;
    }

    private const float Shadow = 8f;
    private const float PanelWidth = 224f;
    private const float Pad = 12f;
    private const float Radius = 12f;

    private static readonly StringFormat LeftCenter = new()
    {
        Alignment = StringAlignment.Near,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap
    };

    private static readonly StringFormat RightCenter = new()
    {
        Alignment = StringAlignment.Far,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap
    };

    private static readonly StringFormat CenterCenter = new()
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap
    };

    private readonly CanvasForm _canvas;
    private readonly PointerGate _gate;
    private PointerSource _activeSource;
    private bool _ownsGesture;
    private readonly LayeredSurface _surface = new();
    private readonly List<Part> _parts = new();
    private readonly Font _fontLabel;
    private readonly Font _fontCard;

    private FlyoutKind _kind = FlyoutKind.Pen;
    private float _scale = 1f;
    private float _panelHeight;
    private RectangleF _label1;
    private RectangleF _label2;
    private RectangleF _preview;
    private RectangleF _desc;
    private Part? _slider;
    private Part? _hover;
    private Part? _pressed;
    private bool _sliderDragging;

    public ToolFlyoutForm(CanvasForm canvas, PointerGate gate)
    {
        _canvas = canvas;
        _gate = gate;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Text = "高漫 M5 批注工具选项";

        _fontLabel = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
        _fontCard = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);

        _canvas.StateChanged += OnCanvasStateChanged;
        BuildLayout();
    }

    public FlyoutKind Kind => _kind;

    /// <summary>Raised after a one-shot choice (colour / eraser type): the toolbar closes the panel.</summary>
    public event Action? CloseRequested;

    /// <summary>Set after a width adjustment: the panel closes once the pointer leaves it (and the bar).</summary>
    public bool CloseWhenPointerLeaves { get; private set; }

    /// <summary>True while the user is pressing / dragging inside the flyout (outside-click detection must ignore it).</summary>
    public bool IsInteracting => _sliderDragging || _pressed != null;

    public Rectangle PanelScreenRect
    {
        get
        {
            int s = (int)(Shadow * _scale);
            return new Rectangle(Left + s, Top + s, Math.Max(0, Width - 2 * s), Math.Max(0, Height - 2 * s));
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                        | NativeMethods.WS_EX_TOPMOST
                        | NativeMethods.WS_EX_TOOLWINDOW
                        | NativeMethods.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    /// <summary>Open (or re-target) the flyout under <paramref name="anchor"/>; flips above the bar near the screen bottom.</summary>
    public void ShowFor(FlyoutKind kind, Rectangle anchor, Rectangle bar, float scale)
    {
        _kind = kind;
        _scale = scale;
        _hover = null;
        _pressed = null;
        _sliderDragging = false;
        CloseWhenPointerLeaves = false;
        BuildLayout();

        int shadow = (int)(Shadow * scale);
        int gap = (int)(6f * scale);
        int panelW = (int)MathF.Ceiling(PanelWidth * scale);
        int panelH = (int)MathF.Ceiling(_panelHeight * scale);

        var wa = Screen.FromRectangle(anchor).WorkingArea;
        int panelLeft = anchor.Left + anchor.Width / 2 - panelW / 2;
        panelLeft = Math.Clamp(panelLeft, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - panelW - 4));
        int panelTop = bar.Bottom + gap;
        if (panelTop + panelH > wa.Bottom - 4)
            panelTop = bar.Top - gap - panelH;

        Bounds = new Rectangle(panelLeft - shadow, panelTop - shadow, panelW + 2 * shadow, panelH + 2 * shadow);

        if (!Visible)
            Show();
        RaiseToTop();
        Render();
    }

    public void RaiseToTop()
    {
        if (!IsHandleCreated || !Visible)
            return;
        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    // ===================== Lifecycle =====================

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Render();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            if (_ownsGesture)
            {
                _ownsGesture = false;
                _gate.Cancel();
            }
            _sliderDragging = false;
            CloseWhenPointerLeaves = false;
            _pressed = null;
            _hover = null;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _canvas.StateChanged -= OnCanvasStateChanged;
            _fontLabel.Dispose();
            _fontCard.Dispose();
            _surface.Dispose();
        }
        base.Dispose(disposing);
    }

    private void OnCanvasStateChanged()
    {
        if (IsDisposed || !Visible)
            return;
        if (InvokeRequired)
            BeginInvoke((Action)Render);
        else
            Render();
    }

    // ===================== Layout =====================

    private void BuildLayout()
    {
        _parts.Clear();
        float x = Shadow + Pad;
        float inner = PanelWidth - 2f * Pad;
        float y = Shadow + Pad;

        if (_kind == FlyoutKind.Pen)
        {
            _label1 = new RectangleF(x, y, inner, 16f);
            y += 18f;

            int n = AnnotationPalette.Colors.Length;
            float cell = inner / n;
            for (int i = 0; i < n; i++)
                _parts.Add(new Part(PartKind.Swatch, new RectangleF(x + i * cell, y, cell, 28f), i));
            y += 28f + 10f;

            _label2 = new RectangleF(x, y, inner, 16f);
            y += 18f;

            _slider = new Part(PartKind.Slider, new RectangleF(x, y, inner, 24f));
            _parts.Add(_slider);
            y += 24f + 8f;

            _preview = new RectangleF(x, y, inner, 32f);
            y += 32f;
        }
        else
        {
            _label1 = new RectangleF(x, y, inner, 16f);
            y += 18f;

            float cardW = (inner - 8f) / 2f;
            _parts.Add(new Part(PartKind.EraserStroke, new RectangleF(x, y, cardW, 56f)));
            _parts.Add(new Part(PartKind.EraserPixel, new RectangleF(x + cardW + 8f, y, cardW, 56f)));
            y += 56f + 6f;

            _desc = new RectangleF(x, y, inner, 16f);
            y += 16f + 10f;

            _label2 = new RectangleF(x, y, inner, 16f);
            y += 18f;

            _slider = new Part(PartKind.Slider, new RectangleF(x, y, inner, 24f));
            _parts.Add(_slider);
            y += 24f;
        }

        _panelHeight = y + Pad - Shadow;
    }

    // ===================== Slider =====================

    private (float Min, float Max, float Step, float Value) SliderSpec() => _kind == FlyoutKind.Pen
        ? (CanvasForm.PenWidthMin, CanvasForm.PenWidthMax, CanvasForm.PenSliderStep, _canvas.PenBaseWidth)
        : (CanvasForm.EraserWidthMin, CanvasForm.EraserWidthMax, CanvasForm.EraserSliderStep, _canvas.EraserBaseWidth);

    private RectangleF TrackRect()
    {
        var r = _slider?.Bounds ?? RectangleF.Empty;
        return new RectangleF(r.Left + 8f, r.Top + r.Height / 2f - 2f, Math.Max(1f, r.Width - 16f), 4f);
    }

    private void SetSliderFromX(int clientX)
    {
        if (_slider == null)
            return;
        var (min, max, step, _) = SliderSpec();
        var track = TrackRect();
        float t = Math.Clamp((clientX / _scale - track.Left) / track.Width, 0f, 1f);
        float v = min + MathF.Round(t * (max - min) / step) * step;
        SetSliderValue(v);
    }

    private void SetSliderValue(float v)
    {
        if (_kind == FlyoutKind.Pen)
            _canvas.SetPenBaseWidth(v);
        else
            _canvas.SetEraserBaseWidth(v);
    }

    // ===================== Input =====================

    private Part? HitTest(Point clientPx)
    {
        var p = new PointF(clientPx.X / _scale, clientPx.Y / _scale);
        foreach (var part in _parts)
        {
            if (part.Bounds.Contains(p))
                return part;
        }
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointerMove(PointerSource.Mouse, e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        PointerLeave(PointerSource.Mouse);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
            PointerDown(PointerSource.Mouse, e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            PointerUp(PointerSource.Mouse, e.Location);
    }

    // Shared by the real mouse and the Wintab pen (routed from the toolbar).

    public void PointerMove(PointerSource src, Point client)
    {
        if (_sliderDragging)
        {
            if (src == _activeSource)
                SetSliderFromX(client.X);
            return;
        }
        if (_gate.IsBlocked(src))
            return;

        var hit = HitTest(client);
        if (!ReferenceEquals(hit, _hover))
        {
            _hover = hit;
            Cursor = hit != null ? Cursors.Hand : Cursors.Default;
            Render();
        }
    }

    public void PointerLeave(PointerSource src)
    {
        if (_sliderDragging || _gate.IsActive)
            return;
        if (_hover == null && _pressed == null)
            return;
        _hover = null;
        _pressed = null;
        Render();
    }

    public bool PointerDown(PointerSource src, Point client)
    {
        if (!_gate.TryBegin(src))
            return false;
        _ownsGesture = true;
        _activeSource = src;

        var hit = HitTest(client);
        if (hit?.Kind == PartKind.Slider)
        {
            _sliderDragging = true;
            SetSliderFromX(client.X);
        }
        else
        {
            _pressed = hit;
        }
        Render();
        return true;
    }

    public void PointerUp(PointerSource src, Point client)
    {
        if (!_gate.End(src))
            return;
        _ownsGesture = false;

        if (_sliderDragging)
        {
            // Width is often fine-tuned: keep the panel until the pointer moves away.
            _sliderDragging = false;
            CloseWhenPointerLeaves = true;
            Render();
            return;
        }

        var pressed = _pressed;
        _pressed = null;
        bool oneShot = false;
        if (pressed != null && ReferenceEquals(HitTest(client), pressed))
        {
            switch (pressed.Kind)
            {
                case PartKind.Swatch:
                    _canvas.SetPenColor(AnnotationPalette.Colors[pressed.Index].Color);
                    oneShot = true;
                    break;
                case PartKind.EraserStroke:
                    _canvas.SetEraserMode(EraserMode.Stroke);
                    oneShot = true;
                    break;
                case PartKind.EraserPixel:
                    _canvas.SetEraserMode(EraserMode.Pixel);
                    oneShot = true;
                    break;
            }
        }

        if (oneShot)
        {
            CloseRequested?.Invoke();
            return;
        }
        Render();
    }

    public void CancelPointer()
    {
        _ownsGesture = false;
        _sliderDragging = false;
        _pressed = null;
        Render();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int steps = Math.Sign(e.Delta);
        if (steps == 0)
            return;
        if (_kind == FlyoutKind.Pen)
            _canvas.AdjustPenWidth(steps);
        else
            _canvas.AdjustEraserWidth(steps);
        CloseWhenPointerLeaves = true;
    }

    // ===================== Rendering =====================

    private void Render() => _surface.Render(this, _scale, PaintFlyout);

    private void PaintFlyout(Graphics g)
    {
        var panel = new RectangleF(Shadow, Shadow, PanelWidth, _panelHeight);
        UiPaint.DrawPanel(g, panel, Radius, Shadow);

        using var muted = new SolidBrush(UiPaint.TextMuted);
        using var text = new SolidBrush(UiPaint.IconColor);

        if (_kind == FlyoutKind.Pen)
        {
            g.DrawString("颜色", _fontLabel, muted, _label1, LeftCenter);
            foreach (var part in _parts)
            {
                if (part.Kind == PartKind.Swatch)
                    PaintSwatch(g, part);
            }

            g.DrawString("粗细", _fontLabel, muted, _label2, LeftCenter);
            g.DrawString($"{(int)_canvas.PenBaseWidth} px", _fontLabel, text, _label2, RightCenter);
            PaintSlider(g);
            PaintPreview(g);
        }
        else
        {
            bool stroke = _canvas.EraserMode == EraserMode.Stroke;
            g.DrawString("类型", _fontLabel, muted, _label1, LeftCenter);
            foreach (var part in _parts)
            {
                if (part.Kind == PartKind.EraserStroke)
                    PaintEraserCard(g, part, stroke, UiIcon.StrokeEraser, "笔迹橡皮");
                else if (part.Kind == PartKind.EraserPixel)
                    PaintEraserCard(g, part, !stroke, UiIcon.Eraser, "常规橡皮");
            }

            g.DrawString(stroke ? "碰到的整条笔迹会被一次擦掉" : "按大小擦除笔经过的部分",
                _fontLabel, muted, _desc, LeftCenter);

            g.DrawString("大小", _fontLabel, muted, _label2, LeftCenter);
            g.DrawString($"{(int)_canvas.EraserBaseWidth} px", _fontLabel, text, _label2, RightCenter);
            PaintSlider(g);
        }
    }

    private void PaintSwatch(Graphics g, Part part)
    {
        var color = AnnotationPalette.Colors[part.Index].Color;
        float cx = part.Bounds.X + part.Bounds.Width / 2f;
        float cy = part.Bounds.Y + part.Bounds.Height / 2f;
        bool hover = ReferenceEquals(part, _hover);
        bool selected = _canvas.PenColor.ToArgb() == Color.FromArgb(255, color).ToArgb();

        if (selected || hover)
        {
            using var ring = new Pen(selected ? Color.White : Color.FromArgb(110, 255, 255, 255), selected ? 2f : 1.5f);
            g.DrawEllipse(ring, cx - 12f, cy - 12f, 24f, 24f);
        }

        float d = selected ? 17f : (hover ? 20f : 19f);
        using (var fill = new SolidBrush(color))
            g.FillEllipse(fill, cx - d / 2f, cy - d / 2f, d, d);
        using (var edge = new Pen(Color.FromArgb(70, 255, 255, 255), 1f))
            g.DrawEllipse(edge, cx - d / 2f, cy - d / 2f, d, d);
    }

    private void PaintSlider(Graphics g)
    {
        if (_slider == null)
            return;

        var (min, max, _, value) = SliderSpec();
        var track = TrackRect();
        float t = Math.Clamp((value - min) / (max - min), 0f, 1f);

        using (var path = UiPaint.RoundedRect(track, 2f))
        using (var bg = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
            g.FillPath(bg, path);

        if (track.Width * t > 0.5f)
        {
            var filled = new RectangleF(track.Left, track.Top, track.Width * t, track.Height);
            using var path = UiPaint.RoundedRect(filled, 2f);
            using var fill = new SolidBrush(UiPaint.Accent);
            g.FillPath(fill, path);
        }

        bool hot = _sliderDragging || ReferenceEquals(_hover, _slider);
        float kr = hot ? 8f : 7f;
        float kx = track.Left + track.Width * t;
        float ky = track.Top + track.Height / 2f;
        using (var shadow = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
            g.FillEllipse(shadow, kx - kr, ky - kr + 1f, kr * 2f, kr * 2f);
        g.FillEllipse(Brushes.White, kx - kr, ky - kr, kr * 2f, kr * 2f);
    }

    /// <summary>Sample tapered stroke in the current ink at true on-screen size.</summary>
    private void PaintPreview(Graphics g)
    {
        var r = _preview;
        var color = _canvas.PenColor;
        Color bg = UiPaint.Luminance(color) < 0.35f
            ? Color.FromArgb(235, 236, 240, 245)
            : Color.FromArgb(22, 255, 255, 255);

        using (var path = UiPaint.RoundedRect(r, 8f))
        using (var bgBrush = new SolidBrush(bg))
            g.FillPath(bgBrush, path);

        var state = g.Save();
        g.SetClip(r);
        try
        {
            var sample = new StrokeAction(AnnotationTool.Pen, color, _canvas.PenBaseWidth);
            float maxW = CanvasForm.ComputeStrokeWidth(sample, 1f) / _scale;
            float amp = Math.Clamp(r.Height / 2f - maxW / 2f - 2f, 0f, 6f);
            float cy = r.Top + r.Height / 2f;
            const int n = 48;

            using var pen = new Pen(color, 1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            PointF prev = default;
            float prevW = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                float p = 0.15f + 0.85f * MathF.Sin(MathF.PI * t);
                var pt = new PointF(r.Left + 12f + t * (r.Width - 24f), cy + MathF.Sin(t * MathF.PI * 2f) * amp);
                float w = CanvasForm.ComputeStrokeWidth(sample, p) / _scale;
                if (i > 0)
                {
                    pen.Width = Math.Max(0.6f, (w + prevW) / 2f);
                    g.DrawLine(pen, prev, pt);
                }
                prev = pt;
                prevW = w;
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    private void PaintEraserCard(Graphics g, Part part, bool selected, UiIcon icon, string label)
    {
        bool hover = ReferenceEquals(part, _hover);
        bool pressed = hover && ReferenceEquals(part, _pressed);
        var r = part.Bounds;
        r.Inflate(-0.5f, -0.5f);

        Color bg = selected
            ? Color.FromArgb(64, UiPaint.Accent)
            : pressed ? UiPaint.BtnPressed : hover ? UiPaint.BtnHover : Color.FromArgb(14, 255, 255, 255);

        using (var path = UiPaint.RoundedRect(r, 9f))
        {
            using (var brush = new SolidBrush(bg))
                g.FillPath(brush, path);
            if (selected)
            {
                using var border = new Pen(UiPaint.Accent, 1.4f);
                g.DrawPath(border, path);
            }
        }

        Color fg = selected ? Color.White : UiPaint.IconColor;
        float cx = r.Left + r.Width / 2f;
        var state = g.Save();
        g.TranslateTransform(cx, r.Top + 20f);
        g.ScaleTransform(1.2f, 1.2f);
        using (var pen = UiPaint.CreateIconPen(fg))
            UiPaint.DrawIcon(g, icon, 0f, 0f, pen, fg, Color.Empty);
        g.Restore(state);

        using var textBrush = new SolidBrush(fg);
        g.DrawString(label, _fontCard, textBrush, new RectangleF(r.Left, r.Top + 35f, r.Width, 18f), CenterCenter);
    }
}
