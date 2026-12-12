namespace GaomonAnnotator;

/// <summary>
/// Floating toolbar rendered as a single per-pixel-alpha layered window (see <see cref="LayeredSurface"/>).
///
/// Layout:  [grip] [画笔][橡皮] | [撤销][重做][清屏] | [鼠标][收起][退出]
///
/// The highlight follows the live interaction mode: drawing -> the active Pen/Eraser button,
/// pass-through -> the Mouse button. Clicking an already-highlighted Pen/Eraser opens its
/// second-level flyout (colour + width / eraser type + size).
/// </summary>
internal sealed class ToolbarForm : Form
{
    private enum ItemKind
    {
        Grip,
        Pen,
        Eraser,
        Undo,
        Redo,
        Clear,
        Mouse,
        Collapse,
        Exit
    }

    private sealed class ToolItem(ItemKind kind, RectangleF bounds)
    {
        public ItemKind Kind { get; } = kind;
        public RectangleF Bounds { get; } = bounds;
    }

    // ---- Logical metrics (96 DPI units) ----
    private const float ShadowSize = 8f;
    private const float BarHeight = 44f;
    private const float ItemSize = 32f;
    private const float ItemGap = 2f;
    private const float BarPadding = 6f;
    private const float CornerRadius = 12f;
    private const float SeparatorWidth = 11f;

    private readonly CanvasForm _canvas;
    private readonly AppSettings _settings;
    private readonly List<ToolItem> _items = new();
    private readonly List<float> _separators = new();
    private readonly ToolTip _toolTip;
    private readonly System.Windows.Forms.Timer _tipTimer;
    private readonly System.Windows.Forms.Timer _flyoutWatch;
    private readonly LayeredSurface _surface = new();
    private readonly ToolFlyoutForm _flyout;
    private readonly PointerGate _gate = new();
    private readonly System.Windows.Forms.Timer _penIdleTimer;

    private enum PenTarget { None, Bar, Flyout }
    private PenTarget _penTarget;
    private bool _penTipPrev;
    private bool _penHovering;
    private long _lastPenInputTick;
    private PointerSource _dragSource;

    private float _scale = 1f;
    private float _barWidth;
    private bool _collapsed;

    private ToolItem? _hover;
    private ToolItem? _pressed;

    private bool _dragging;
    private bool _dragMoved;
    private Point _dragStartMouse;
    private Point _dragStartForm;

    private float _pressure;
    private int _lastPressurePct = -1;
    private long _lastPressureTicks;

    public ToolbarForm(CanvasForm canvas, AppSettings settings)
    {
        _canvas = canvas;
        _settings = settings;
        _collapsed = settings.ToolbarCollapsed;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Text = "高漫 M5 批注工具栏";
        Cursor = Cursors.SizeAll;

        _flyout = new ToolFlyoutForm(canvas, _gate);
        _flyout.CloseRequested += CloseFlyout;

        // Pen hover state is fed by Wintab packets; drop it once packets stop (pen lifted away).
        _penIdleTimer = new System.Windows.Forms.Timer { Interval = 60 };
        _penIdleTimer.Tick += (_, _) =>
        {
            if (Environment.TickCount64 - _lastPenInputTick > 150)
                PenLeft();
        };

        _toolTip = new ToolTip { ShowAlways = true, UseAnimation = false, UseFading = false };
        _tipTimer = new System.Windows.Forms.Timer { Interval = 450 };
        _tipTimer.Tick += (_, _) =>
        {
            _tipTimer.Stop();
            ShowTipForHover();
        };

        // Close the flyout when the user clicks anywhere else (desktop, canvas, other apps).
        _flyoutWatch = new System.Windows.Forms.Timer { Interval = 40 };
        _flyoutWatch.Tick += (_, _) => WatchFlyout();

        _scale = Math.Max(1f, DeviceDpi / 96f);
        BuildLayout();
        Size = ComputeWindowSize();
        Location = ResolveInitialLocation();

        _canvas.StateChanged += OnCanvasStateChanged;
        _canvas.TelemetryUpdated += OnTelemetryUpdated;
        _canvas.StrokeStarted += OnStrokeStarted;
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

    // ===================== Public API =====================

    public void ResetPosition()
    {
        CloseFlyout();
        Location = DefaultLocation();
        SavePosition();
        Render();
    }

    /// <summary>True when the screen point is over the bar or its open flyout (pen strokes must not start there).</summary>
    public bool ContainsScreenPoint(Point pt)
    {
        if (!Visible)
            return false;
        if (BarScreenRect.Contains(pt))
            return true;
        return _flyout.Visible && _flyout.PanelScreenRect.Contains(pt);
    }

    /// <summary>Keep bar + flyout above the full-screen ink canvas.</summary>
    public void RaiseToTop()
    {
        if (!IsHandleCreated)
            return;
        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        _flyout.RaiseToTop();
    }

    /// <summary>
    /// Tablet pen routed straight from Wintab packets, so the bar and its flyout work with the pen
    /// in every mode (drawing, auto pass-through, locked mouse mode), whether or not the driver
    /// also emulates mouse clicks. Returns true when the packet was consumed (no ink should be drawn).
    /// </summary>
    public bool HandlePenInput(Point screen, bool tipDown)
    {
        bool pressEdge = tipDown && !_penTipPrev;
        _penTipPrev = tipDown;

        if (!Visible || IsDisposed || !IsHandleCreated)
            return false;

        _lastPenInputTick = Environment.TickCount64;

        if (_penTarget != PenTarget.None && _gate.IsOwner(PointerSource.Pen))
        {
            if (_penTarget == PenTarget.Flyout && _flyout.Visible)
            {
                var fc = _flyout.PointToClient(screen);
                _flyout.PointerMove(PointerSource.Pen, fc);
                if (!tipDown)
                    _flyout.PointerUp(PointerSource.Pen, fc);
            }
            else
            {
                var bc = PointToClient(screen);
                BarPointerMove(PointerSource.Pen, bc, screen);
                if (!tipDown)
                    BarPointerUp(PointerSource.Pen, bc);
            }
            if (!tipDown)
                _penTarget = PenTarget.None;
            return true;
        }
        _penTarget = PenTarget.None;

        bool overFlyout = _flyout.Visible && _flyout.PanelScreenRect.Contains(screen);
        bool overBar = !overFlyout && BarScreenRect.Contains(screen);
        if (!overFlyout && !overBar)
        {
            if (_penHovering)
                ClearPenHover();
            if (pressEdge || _flyout.CloseWhenPointerLeaves)
                CloseFlyout(); // pen tapped elsewhere, or moved away after adjusting width
            return false;
        }

        if (!_penHovering)
        {
            _penHovering = true;
            _penIdleTimer.Start();
        }

        if (overFlyout)
        {
            BarPointerLeave(PointerSource.Pen);
            var fc = _flyout.PointToClient(screen);
            _flyout.PointerMove(PointerSource.Pen, fc);
            if (pressEdge && _flyout.PointerDown(PointerSource.Pen, fc))
                _penTarget = PenTarget.Flyout;
        }
        else
        {
            _flyout.PointerLeave(PointerSource.Pen);
            var bc = PointToClient(screen);
            BarPointerMove(PointerSource.Pen, bc, screen);
            if (pressEdge && BarPointerDown(PointerSource.Pen, bc, screen))
                _penTarget = PenTarget.Bar;
        }
        return true;
    }

    /// <summary>Pen left proximity / stopped sending packets: drop pen hover and any pen-owned press.</summary>
    public void PenLeft()
    {
        _penTipPrev = false;
        _penIdleTimer.Stop();

        if (_gate.IsOwner(PointerSource.Pen))
        {
            if (_penTarget == PenTarget.Flyout)
            {
                _flyout.CancelPointer();
            }
            else
            {
                if (_dragging && _dragSource == PointerSource.Pen)
                {
                    _dragging = false;
                    if (_dragMoved)
                        SavePosition();
                }
                _pressed = null;
            }
            _gate.Cancel();
        }
        _penTarget = PenTarget.None;

        if (_penHovering)
            ClearPenHover();
    }

    private void ClearPenHover()
    {
        _penHovering = false;
        BarPointerLeave(PointerSource.Pen);
        _flyout.PointerLeave(PointerSource.Pen);
    }

    // ===================== Lifecycle =====================

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Owned window => always stays above the toolbar in z-order.
        _flyout.Owner = this;
        float s = DeviceDpi / 96f;
        if (Math.Abs(s - _scale) > 0.01f)
        {
            _scale = s;
            BuildLayout();
            Size = ComputeWindowSize();
            Location = ClampLocation(Location);
        }
        Render();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            Render();
        }
        else
        {
            HideTip();
            CloseFlyout();
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _scale = e.DeviceDpiNew / 96f;
        CloseFlyout();
        Relayout();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _canvas.StateChanged -= OnCanvasStateChanged;
            _canvas.TelemetryUpdated -= OnTelemetryUpdated;
            _canvas.StrokeStarted -= OnStrokeStarted;
            _tipTimer.Dispose();
            _flyoutWatch.Dispose();
            _penIdleTimer.Dispose();
            _toolTip.Dispose();
            _flyout.Dispose();
            _surface.Dispose();
        }
        base.Dispose(disposing);
    }

    // ===================== Layout =====================

    private void BuildLayout()
    {
        _items.Clear();
        _separators.Clear();

        float x = ShadowSize + BarPadding;
        float y = ShadowSize + (BarHeight - ItemSize) / 2f;

        void Add(ItemKind kind, float w)
        {
            _items.Add(new ToolItem(kind, new RectangleF(x, y, w, ItemSize)));
            x += w + ItemGap;
        }

        void Separator()
        {
            _separators.Add(x - ItemGap / 2f + SeparatorWidth / 2f);
            x += SeparatorWidth;
        }

        Add(ItemKind.Grip, 16f);
        Add(ItemKind.Pen, ItemSize);
        Add(ItemKind.Eraser, ItemSize);

        if (_collapsed)
        {
            Add(ItemKind.Mouse, ItemSize);
            Add(ItemKind.Collapse, 22f);
        }
        else
        {
            Separator();
            Add(ItemKind.Undo, ItemSize);
            Add(ItemKind.Redo, ItemSize);
            Add(ItemKind.Clear, ItemSize);
            Separator();
            Add(ItemKind.Mouse, ItemSize);
            Add(ItemKind.Collapse, 22f);
            Add(ItemKind.Exit, ItemSize);
        }

        x = x - ItemGap + BarPadding;
        _barWidth = x - ShadowSize;
    }

    private Size ComputeWindowSize() => new(
        (int)MathF.Ceiling((_barWidth + 2f * ShadowSize) * _scale),
        (int)MathF.Ceiling((BarHeight + 2f * ShadowSize) * _scale));

    private void Relayout()
    {
        BuildLayout();
        var size = ComputeWindowSize();
        if (Size != size)
            Size = size; // keeps the top-left anchor
        Location = ClampLocation(Location);

        _pressed = null;
        _hover = IsHandleCreated ? HitTest(PointToClient(Cursor.Position)) : null;
        Render();
    }

    private int ShadowPx => (int)(ShadowSize * _scale);

    private Rectangle BarScreenRect => new(Left + ShadowPx, Top + ShadowPx,
        Math.Max(0, Width - 2 * ShadowPx), Math.Max(0, Height - 2 * ShadowPx));

    private Rectangle ItemScreenRect(ToolItem item) => new(
        Left + (int)(item.Bounds.X * _scale),
        Top + (int)(item.Bounds.Y * _scale),
        (int)(item.Bounds.Width * _scale),
        (int)(item.Bounds.Height * _scale));

    private Point DefaultLocation()
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        return new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (int)(10 * _scale) - ShadowPx);
    }

    private Point ResolveInitialLocation()
    {
        if (_settings.ToolbarX is int sx && _settings.ToolbarY is int sy)
        {
            var rect = new Rectangle(sx, sy, Width, Height);
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect)))
                return ClampLocation(new Point(sx, sy));
        }
        return DefaultLocation();
    }

    /// <summary>Keeps the bar fully inside the working area of the monitor it is on (shadow may overhang).</summary>
    private Point ClampLocation(Point p)
    {
        int shadow = ShadowPx;
        var center = new Point(p.X + Width / 2, p.Y + Height / 2);
        var wa = Screen.FromPoint(center).WorkingArea;
        int minX = wa.Left - shadow;
        int minY = wa.Top - shadow;
        int maxX = Math.Max(minX, wa.Right - Width + shadow);
        int maxY = Math.Max(minY, wa.Bottom - Height + shadow);
        return new Point(Math.Clamp(p.X, minX, maxX), Math.Clamp(p.Y, minY, maxY));
    }

    private void SavePosition()
    {
        _settings.ToolbarX = Left;
        _settings.ToolbarY = Top;
        _settings.Save();
    }

    private void SetCollapsed(bool collapsed)
    {
        if (_collapsed == collapsed)
            return;
        _collapsed = collapsed;
        _settings.ToolbarCollapsed = collapsed;
        HideTip();
        CloseFlyout();
        Relayout();
        _settings.Save();
    }

    // ===================== State =====================

    /// <summary>Pass-through (auto or locked) => the Mouse button carries the highlight.</summary>
    private bool MouseActive => _canvas.LockPassThrough || _canvas.CurrentMode == InteractionMode.PassThrough;

    private bool IsCurrentTool(ItemKind kind) =>
        (kind == ItemKind.Pen && _canvas.CurrentTool == AnnotationTool.Pen) ||
        (kind == ItemKind.Eraser && _canvas.CurrentTool == AnnotationTool.Eraser);

    private bool IsActive(ItemKind kind) => kind switch
    {
        ItemKind.Pen or ItemKind.Eraser => !MouseActive && IsCurrentTool(kind),
        ItemKind.Mouse => MouseActive,
        _ => false
    };

    private bool IsEnabled(ItemKind kind) => kind switch
    {
        ItemKind.Undo => _canvas.CanUndo,
        ItemKind.Redo => _canvas.CanRedo,
        ItemKind.Clear => _canvas.HasStrokes,
        _ => true
    };

    private bool IsFlyoutOpenFor(ItemKind kind) => _flyout.Visible &&
        ((kind == ItemKind.Pen && _flyout.Kind == FlyoutKind.Pen) ||
         (kind == ItemKind.Eraser && _flyout.Kind == FlyoutKind.Eraser));

    private float DisplayPressure => _canvas.Wintab.IsPenInProximity ? Math.Clamp(_pressure, 0f, 1f) : 0f;

    private void OnCanvasStateChanged()
    {
        if (IsDisposed)
            return;
        if (InvokeRequired)
        {
            BeginInvoke((Action)OnCanvasStateChanged);
            return;
        }
        // Any exit from drawing (pen lifted, physical mouse, mouse mode) closes the options panel.
        if (_flyout.Visible && (_canvas.LockPassThrough || _canvas.CurrentMode != InteractionMode.Drawing))
            CloseFlyout();
        Render();
    }

    private void OnStrokeStarted()
    {
        if (IsDisposed)
            return;
        if (InvokeRequired)
            BeginInvoke((Action)CloseFlyout);
        else
            CloseFlyout();
    }

    private void OnTelemetryUpdated(TabletPacketEventArgs pkt)
    {
        _pressure = pkt.Pressure;
        long now = Environment.TickCount64;
        if (now - _lastPressureTicks < 40)
            return;

        int pct = (int)MathF.Round(Math.Clamp(_pressure, 0f, 1f) * 100f);
        bool droppedToZero = pct == 0 && _lastPressurePct != 0;
        if (!droppedToZero && Math.Abs(pct - _lastPressurePct) < 2)
            return;

        _lastPressureTicks = now;
        _lastPressurePct = pct;
        if (InvokeRequired)
            BeginInvoke((Action)Render);
        else
            Render();
    }

    // ===================== Flyout =====================

    private void ToggleFlyout(FlyoutKind kind, ToolItem anchor)
    {
        if (_flyout.Owner == null && IsHandleCreated)
            _flyout.Owner = this;
        if (_flyout.Visible && _flyout.Kind == kind)
        {
            CloseFlyout();
            return;
        }

        HideTip();
        _flyout.ShowFor(kind, ItemScreenRect(anchor), BarScreenRect, _scale);
        _flyoutWatch.Start();
        Render();
    }

    private void CloseFlyout()
    {
        _flyoutWatch.Stop();
        if (_flyout.Visible)
        {
            _flyout.Hide();
            Render();
        }
    }

    private void WatchFlyout()
    {
        if (!_flyout.Visible)
        {
            _flyoutWatch.Stop();
            return;
        }
        if (_flyout.IsInteracting)
            return;

        // After a width adjustment: close once the mouse leaves panel + bar (pen is handled in HandlePenInput).
        if (_flyout.CloseWhenPointerLeaves && Environment.TickCount64 - _lastPenInputTick > 200)
        {
            var c = Cursor.Position;
            if (!_flyout.PanelScreenRect.Contains(c) && !BarScreenRect.Contains(c))
            {
                CloseFlyout();
                return;
            }
        }

        // Physical button state, so clicks delivered to other apps are seen too.
        bool down = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0 ||
                    (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RBUTTON) & 0x8000) != 0;
        if (!down)
            return;

        var p = Cursor.Position;
        if (_flyout.PanelScreenRect.Contains(p) || BarScreenRect.Contains(p))
            return;
        CloseFlyout();
    }

    // ===================== Input =====================

    private ToolItem? HitTest(Point clientPx)
    {
        var p = new PointF(clientPx.X / _scale, clientPx.Y / _scale);
        foreach (var item in _items)
        {
            if (item.Bounds.Contains(p))
                return item;
        }
        return null;
    }

    private void SetHover(ToolItem? item)
    {
        if (ReferenceEquals(item, _hover))
            return;
        _hover = item;

        Cursor = item == null || item.Kind == ItemKind.Grip
            ? Cursors.SizeAll
            : IsEnabled(item.Kind) ? Cursors.Hand : Cursors.Default;

        HideTip();
        if (item != null && !_flyout.Visible)
            _tipTimer.Start();
        Render();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        BarPointerMove(PointerSource.Mouse, e.Location, Cursor.Position);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        BarPointerLeave(PointerSource.Mouse);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
            BarPointerDown(PointerSource.Mouse, e.Location, Cursor.Position);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            BarPointerUp(PointerSource.Mouse, e.Location);
    }

    // Shared by the real mouse and the Wintab pen (screen = pointer position in screen pixels).

    private void BarPointerMove(PointerSource src, Point client, Point screen)
    {
        if (_dragging)
        {
            if (src != _dragSource)
                return;
            int dx = screen.X - _dragStartMouse.X;
            int dy = screen.Y - _dragStartMouse.Y;
            if (!_dragMoved && dx * dx + dy * dy < 9)
                return;
            if (!_dragMoved)
                CloseFlyout();
            _dragMoved = true;
            Location = ClampLocation(new Point(_dragStartForm.X + dx, _dragStartForm.Y + dy));
            return;
        }

        if (_gate.IsBlocked(src))
            return;
        SetHover(HitTest(client));
    }

    private void BarPointerLeave(PointerSource src)
    {
        if (_dragging || _gate.IsActive)
            return;
        if (_hover == null && _pressed == null)
            return;
        _pressed = null;
        SetHover(null);
    }

    private bool BarPointerDown(PointerSource src, Point client, Point screen)
    {
        if (!_gate.TryBegin(src))
            return false;

        HideTip();
        var hit = HitTest(client);
        if (hit == null || hit.Kind == ItemKind.Grip)
        {
            // Grip and empty bar area act as the drag handle.
            _dragging = true;
            _dragSource = src;
            _dragMoved = false;
            _dragStartMouse = screen;
            _dragStartForm = Location;
            return true;
        }

        _pressed = IsEnabled(hit.Kind) ? hit : null;
        Render();
        return true;
    }

    private void BarPointerUp(PointerSource src, Point client)
    {
        if (!_gate.End(src))
            return;

        if (_dragging)
        {
            _dragging = false;
            if (_dragMoved)
                SavePosition();
            SetHover(HitTest(client));
            Render();
            return;
        }

        var pressed = _pressed;
        _pressed = null;
        if (pressed != null && ReferenceEquals(HitTest(client), pressed) && IsEnabled(pressed.Kind))
        {
            if (pressed.Kind == ItemKind.Exit)
            {
                CloseFlyout();
                _canvas.RequestExit();
                return;
            }
            Activate(pressed);
        }
        Render();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && HitTest(e.Location)?.Kind == ItemKind.Grip)
            _canvas.SetManualDrawingMode(_canvas.CurrentMode != InteractionMode.Drawing);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int steps = Math.Sign(e.Delta);
        if (steps != 0)
            _canvas.AdjustToolWidth(steps);
    }

    private void Activate(ToolItem item)
    {
        switch (item.Kind)
        {
            case ItemKind.Pen:
            case ItemKind.Eraser:
            {
                // First click selects the tool (highlight moves here); clicking it again opens its options.
                if (IsActive(item.Kind))
                {
                    ToggleFlyout(item.Kind == ItemKind.Pen ? FlyoutKind.Pen : FlyoutKind.Eraser, item);
                }
                else
                {
                    CloseFlyout();
                    _canvas.ActivateDrawingTool(item.Kind == ItemKind.Pen ? AnnotationTool.Pen : AnnotationTool.Eraser);
                }
                break;
            }
            case ItemKind.Mouse:
                CloseFlyout();
                _canvas.ToggleMouseMode();
                break;
            case ItemKind.Undo:
                _canvas.Undo();
                break;
            case ItemKind.Redo:
                _canvas.Redo();
                break;
            case ItemKind.Clear:
                _canvas.Clear();
                break;
            case ItemKind.Collapse:
                SetCollapsed(!_collapsed);
                break;
        }
    }

    // ===================== Tooltips =====================

    private void HideTip()
    {
        _tipTimer.Stop();
        if (IsHandleCreated)
            _toolTip.Hide(this);
    }

    private void ShowTipForHover()
    {
        if (_hover == null || _dragging || _flyout.Visible || !Visible || !IsHandleCreated)
            return;

        string tip = GetTip(_hover);
        if (string.IsNullOrEmpty(tip))
            return;

        int x = (int)(_hover.Bounds.Left * _scale);
        int y = (int)((ShadowSize + BarHeight + 6f) * _scale);

        var wa = Screen.FromControl(this).WorkingArea;
        int lines = tip.Count(c => c == '\n') + 1;
        int approxTipHeight = (int)((lines * 18f + 12f) * _scale);
        if (Bottom + approxTipHeight > wa.Bottom)
            y = (int)((ShadowSize - 6f) * _scale) - approxTipHeight;

        _toolTip.Show(tip, this, x, y, 4000);
    }

    private string GetTip(ToolItem item)
    {
        bool strokeEraser = _canvas.EraserMode == EraserMode.Stroke;
        bool active = IsActive(item.Kind);

        return item.Kind switch
        {
            ItemKind.Grip => $"拖动可移动工具栏\n设备：{_canvas.Wintab.DeviceName}",
            ItemKind.Pen => active
                ? $"画笔 {(int)_canvas.PenBaseWidth}px  (B)\n再点一次：颜色和粗细"
                : "画笔  (B)\n选中后再点一次可设置颜色和粗细",
            ItemKind.Eraser => (strokeEraser ? "笔迹橡皮" : "常规橡皮") + "  (E 切换画笔/橡皮，Shift+E 切换类型)\n" +
                               (active ? "再点一次：橡皮类型和大小" : "选中后再点一次可切换类型和大小"),
            ItemKind.Undo => "撤销  (Ctrl+Z)",
            ItemKind.Redo => "重做  (Ctrl+Y)",
            ItemKind.Clear => "清屏  (Delete，可撤销)",
            ItemKind.Mouse => _canvas.LockPassThrough
                ? "鼠标模式已开：笔也当鼠标用\n再点一次恢复自动涂写  (Ctrl+Alt+P)"
                : "鼠标模式：让笔也当鼠标用，再点一次恢复  (Ctrl+Alt+P)",
            ItemKind.Collapse => _collapsed ? "展开工具栏" : "收起工具栏",
            ItemKind.Exit => "退出  (Ctrl+Alt+Q)",
            _ => string.Empty
        };
    }

    // ===================== Rendering =====================

    private void Render() => _surface.Render(this, _scale, PaintToolbar);

    private void PaintToolbar(Graphics g)
    {
        var bar = new RectangleF(ShadowSize, ShadowSize, _barWidth, BarHeight);
        UiPaint.DrawPanel(g, bar, CornerRadius, ShadowSize);

        using (var sepPen = new Pen(UiPaint.SeparatorColor, 1f))
        {
            foreach (float sx in _separators)
                g.DrawLine(sepPen, sx, bar.Top + 11f, sx, bar.Bottom - 11f);
        }

        foreach (var item in _items)
            PaintItem(g, item);
    }

    private void PaintItem(Graphics g, ToolItem item)
    {
        bool hover = ReferenceEquals(item, _hover) && !_dragging;
        bool pressed = hover && ReferenceEquals(item, _pressed);
        var r = item.Bounds;

        if (item.Kind == ItemKind.Grip)
        {
            PaintGrip(g, r, hover);
            return;
        }

        bool enabled = IsEnabled(item.Kind);
        bool active = IsActive(item.Kind);
        bool flyoutOpen = IsFlyoutOpenFor(item.Kind);

        Color bg = Color.Empty;
        if (active)
            bg = UiPaint.Accent;
        else if (enabled && (pressed || flyoutOpen))
            bg = UiPaint.BtnPressed;
        else if (enabled && hover)
            bg = item.Kind == ItemKind.Exit ? UiPaint.DangerHover : UiPaint.BtnHover;
        if (active && (hover || flyoutOpen))
            bg = UiPaint.Lighten(bg, 0.12f);

        if (!bg.IsEmpty)
        {
            var br = r;
            br.Inflate(-1f, -1f);
            using var path = UiPaint.RoundedRect(br, 8f);
            using var brush = new SolidBrush(bg);
            g.FillPath(brush, path);
        }

        Color fg = !enabled
            ? UiPaint.IconDisabled
            : active || (hover && item.Kind == ItemKind.Exit) ? Color.White : UiPaint.IconColor;

        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        if (pressed)
            cy += 0.5f;

        UiIcon icon = item.Kind switch
        {
            ItemKind.Pen => UiIcon.Pen,
            ItemKind.Eraser => _canvas.EraserMode == EraserMode.Stroke ? UiIcon.StrokeEraser : UiIcon.Eraser,
            ItemKind.Undo => UiIcon.Undo,
            ItemKind.Redo => UiIcon.Redo,
            ItemKind.Clear => UiIcon.Clear,
            ItemKind.Mouse => UiIcon.Mouse,
            ItemKind.Collapse => _collapsed ? UiIcon.Expand : UiIcon.Collapse,
            _ => UiIcon.Exit
        };

        using (var pen = UiPaint.CreateIconPen(fg))
            UiPaint.DrawIcon(g, icon, cx, cy, pen, fg, item.Kind == ItemKind.Pen ? _canvas.PenColor : Color.Empty);

        if (item.Kind is ItemKind.Pen or ItemKind.Eraser)
        {
            // Corner triangle: this button has a second-level panel.
            using (var tri = new SolidBrush(Color.FromArgb(active ? 220 : 130, fg)))
            {
                g.FillPolygon(tri, new[]
                {
                    new PointF(r.Right - 4f, r.Bottom - 9f),
                    new PointF(r.Right - 4f, r.Bottom - 4f),
                    new PointF(r.Right - 9f, r.Bottom - 4f)
                });
            }

            // In mouse mode, a small dot marks which drawing tool will come back.
            if (!active && MouseActive && IsCurrentTool(item.Kind))
            {
                using var dot = new SolidBrush(UiPaint.Accent);
                g.FillEllipse(dot, cx - 2f, r.Bottom - 5.5f, 4f, 4f);
            }

            // Live pressure on the active drawing tool.
            if (active)
            {
                float p = DisplayPressure;
                if (p > 0.005f)
                {
                    using var bar = new SolidBrush(Color.FromArgb(220, 255, 255, 255));
                    g.FillRectangle(bar, r.Left + 6f, r.Top + 3f, (r.Width - 12f) * p, 2f);
                }
            }
        }

        if (item.Kind == ItemKind.Mouse && _canvas.LockPassThrough)
            UiPaint.DrawModeDot(g, r.Right - 6f, r.Top + 6f);
    }

    private static void PaintGrip(Graphics g, RectangleF r, bool hover)
    {
        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        using var grip = new SolidBrush(Color.FromArgb(hover ? 200 : 110, UiPaint.IconColor));
        for (int row = 0; row < 3; row++)
        {
            for (int col = 0; col < 2; col++)
            {
                float gx = cx - 2.6f + col * 4f;
                float gy = cy - 5f + row * 4.5f;
                g.FillEllipse(grip, gx - 1f, gy - 1f, 2f, 2f);
            }
        }
    }
}
