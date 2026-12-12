using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace GaomonAnnotator;

internal sealed class CanvasForm : Form
{
    private const int HOTKEY_EXIT_ID = 0x1001;
    private const int HOTKEY_TOGGLE_PASSTHROUGH_ID = 0x1002;

    private readonly WintabManager _wintab = new();
    private readonly System.Windows.Forms.Timer _leaveDebounceTimer;
    private readonly System.Windows.Forms.Timer _wintabPollTimer;

    private Rectangle _canvasBounds;
    private IntPtr _screenDc;
    private IntPtr _dibMemDc;
    private IntPtr _dibHBitmap;
    private IntPtr _dibOldBitmap;
    private IntPtr _dibBits;
    private Bitmap _presentBitmap;
    private Graphics _presentGraphics;

    private readonly SolidBrush _penBrush;
    private readonly SolidBrush _eraseDrawBrush = new(Color.FromArgb(1, 0, 0, 0));
    private readonly SolidBrush _erasePassBrush = new(Color.Transparent);
    private readonly PointF[] _quadPoints = new PointF[4];

    private Rectangle _dirtyRect = Rectangle.Empty;
    private bool _dirtyFullScreen;

    private readonly List<StrokeAction> _activeStrokes = new();
    private readonly Stack<HistoryOp> _undoHistory = new();
    private readonly Stack<HistoryOp> _redoHistory = new();
    private bool _currentIsStrokeErase;
    private List<(int Index, StrokeAction Stroke)>? _strokeEraseRemoved;
    private StrokeAction? _currentStroke;
    private bool _isMouseFallbackDrawing;

    private IntPtr _mouseHook = IntPtr.Zero;
    private NativeMethods.LowLevelMouseProc? _mouseHookProc;
    private IntPtr _previousForegroundWindow = IntPtr.Zero;
    private long _lastPresentTicks;
    private long _enteredDrawingTickMs;
    private bool _presentDirty;
    private NativeMethods.POINT _lastPhysicalMousePt;
    private bool _hasLastPhysicalMousePt;
    private bool _manualDrawingOverride;
    private IntPtr _toolCursorIcon = IntPtr.Zero;

    public const float PenWidthMin = 1f;
    public const float PenWidthMax = 40f;
    public const float PenSliderStep = 1f;
    public const float EraserWidthMin = 8f;
    public const float EraserWidthMax = 96f;
    public const float EraserSliderStep = 2f;

    public InteractionMode CurrentMode { get; private set; } = InteractionMode.PassThrough;
    public AnnotationTool CurrentTool { get; private set; } = AnnotationTool.Pen;
    public Color PenColor { get; private set; } = Color.FromArgb(255, 239, 68, 68);
    public float PenBaseWidth { get; private set; } = 6f;
    public float EraserBaseWidth { get; private set; } = 28f;
    public EraserMode EraserMode { get; private set; } = EraserMode.Stroke;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool AutoPenSwitch { get; set; } = true;
    public bool LockPassThrough { get; private set; }
    public bool GlobalExitHotkeyRegistered { get; private set; }

    internal WintabManager Wintab => _wintab;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<Point, bool>? IsPointOverToolbar { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal IntPtr ToolbarHandle { get; set; }

    public void RequestExit() => ExitRequested?.Invoke();

    public event Action? StateChanged;
    public event Action<TabletPacketEventArgs>? TelemetryUpdated;
    public event Action? ExitRequested;
    /// <summary>Raised when a pen/mouse stroke begins on the canvas (toolbar closes its flyout).</summary>
    public event Action? StrokeStarted;

    /// <summary>Re-asserts topmost z-order of toolbar windows when the canvas enters drawing mode.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action? RaiseOverlays { get; set; }

    /// <summary>Wintab pen position + tip state offered to the toolbar first; returns true if consumed.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<Point, bool, bool>? PenOverlayInput { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action? PenOverlayLeave { get; set; }

    private abstract record HistoryOp { }
    private sealed record AddStrokeOp(StrokeAction Stroke) : HistoryOp;
    private sealed record ClearOp(List<StrokeAction> Snapshot) : HistoryOp;
    /// <summary>Strokes removed by the stroke eraser, in removal order, with their index at removal time.</summary>
    private sealed record EraseStrokesOp(List<(int Index, StrokeAction Stroke)> Removed) : HistoryOp;

    public CanvasForm()
    {
        _canvasBounds = SystemInformation.VirtualScreen;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = _canvasBounds;
        _penBrush = new SolidBrush(PenColor);
        UpdateToolCursor();
        (_presentBitmap, _presentGraphics) = CreateBackingDibSurface(_canvasBounds.Width, _canvasBounds.Height);

        _leaveDebounceTimer = new System.Windows.Forms.Timer { Interval = 30 };
        _leaveDebounceTimer.Tick += (_, _) =>
        {
            _leaveDebounceTimer.Stop();
            if (!_wintab.IsPenInProximity && AutoPenSwitch && !_manualDrawingOverride)
            {
                FinishCurrentStroke();
                SetInteractionMode(InteractionMode.PassThrough);
            }
        };

        _wintabPollTimer = new System.Windows.Forms.Timer { Interval = 16 };
        _wintabPollTimer.Tick += (_, _) =>
        {
            _wintab.PollPackets();
            FlushPresentIfDirty(force: false);


            // Gaomon M5 driver holds WT_PROXIMITY(false) for ~3s after pen lift,
            // while WT_PACKET stops immediately when the pen leaves sensing range.
            if (CurrentMode == InteractionMode.Drawing &&
                AutoPenSwitch &&
                !LockPassThrough &&
                !_manualDrawingOverride &&
                _currentStroke == null)
            {
                long nowMs = Environment.TickCount64;
                long lastActivityMs = Math.Max(_wintab.LastPacketTickMs, _enteredDrawingTickMs);
                if (nowMs - lastActivityMs >= 100)
                {
                    _wintab.ForceProximityOut();
                    PenOverlayLeave?.Invoke();
                    SetInteractionMode(InteractionMode.PassThrough);
                }
            }
        };

        _wintab.ProximityChanged += OnWintabProximityChanged;
        _wintab.PacketReceived += OnWintabPacketReceived;
    }

    private (Bitmap Bitmap, Graphics Graphics) CreateBackingDibSurface(int width, int height)
    {
        _screenDc = NativeMethods.GetDC(IntPtr.Zero);
        _dibMemDc = NativeMethods.CreateCompatibleDC(_screenDc);

        var bmi = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // Top-down DIB
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0 // BI_RGB
        };

        _dibHBitmap = NativeMethods.CreateDIBSection(_screenDc, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
        _dibOldBitmap = NativeMethods.SelectObject(_dibMemDc, _dibHBitmap);

        var bmp = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, _dibBits);
        var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        return (bmp, g);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_LAYERED
                        | NativeMethods.WS_EX_TOPMOST
                        | NativeMethods.WS_EX_TOOLWINDOW
                        | NativeMethods.WS_EX_TRANSPARENT
                        | NativeMethods.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        _wintab.Initialize(Handle);

        GlobalExitHotkeyRegistered = NativeMethods.RegisterHotKey(
            Handle,
            HOTKEY_EXIT_ID,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
            (uint)Keys.Q);

        NativeMethods.RegisterHotKey(
            Handle,
            HOTKEY_TOGGLE_PASSTHROUGH_ID,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
            (uint)Keys.P);

        InstallLowLevelMouseHook();
        MarkFullDirtyAndUpload();
        _wintabPollTimer.Start();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _wintabPollTimer.Stop();
        NativeMethods.UnregisterHotKey(Handle, HOTKEY_EXIT_ID);
        NativeMethods.UnregisterHotKey(Handle, HOTKEY_TOGGLE_PASSTHROUGH_ID);
        UninstallLowLevelMouseHook();
        _wintab.Shutdown();
        base.OnHandleDestroyed(e);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        // Activating the full-screen canvas moves it to the top of the topmost band; keep the
        // toolbar above it or the toolbar becomes visible-but-unclickable (clicks hit the canvas).
        if (IsHandleCreated)
            BeginInvoke(() => RaiseOverlays?.Invoke());
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == HOTKEY_EXIT_ID)
            {
                ExitRequested?.Invoke();
                return;
            }
            if (id == HOTKEY_TOGGLE_PASSTHROUGH_ID)
            {
                ToggleLockPassThrough();
                return;
            }
        }

        if (_wintab.ProcessWindowMessage(ref m))
        {
            FlushPresentIfDirty(force: false);
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Control && (e.KeyCode == Keys.Y || (e.Shift && e.KeyCode == Keys.Z)))
            Redo();
        else if (e.Control && e.KeyCode == Keys.Z)
            Undo();
        else if (e.KeyCode == Keys.Delete)
            Clear();
        else if (e.KeyCode == Keys.E)
        {
            if (e.Shift)
                SetEraserMode(EraserMode == EraserMode.Stroke ? EraserMode.Pixel : EraserMode.Stroke);
            else
                SetTool(CurrentTool == AnnotationTool.Eraser ? AnnotationTool.Pen : AnnotationTool.Eraser);
        }
        else if (e.KeyCode == Keys.B || e.KeyCode == Keys.P)
            SetTool(AnnotationTool.Pen);
        else if (e.KeyCode == Keys.OemOpenBrackets)
            AdjustToolWidth(-1);
        else if (e.KeyCode == Keys.OemCloseBrackets)
            AdjustToolWidth(1);
        else if (!e.Control && !e.Alt && TryGetPaletteIndex(e.KeyCode, out int colorIndex))
            SetPenColor(AnnotationPalette.Colors[colorIndex].Color);
        else
            return;

        e.Handled = true;
    }

    private static bool TryGetPaletteIndex(Keys key, out int index)
    {
        index = -1;
        if (key >= Keys.D1 && key <= Keys.D9)
            index = key - Keys.D1;
        else if (key >= Keys.NumPad1 && key <= Keys.NumPad9)
            index = key - Keys.NumPad1;
        return index >= 0 && index < AnnotationPalette.Colors.Length;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_wintab.IsPenInProximity || CurrentMode != InteractionMode.Drawing)
            return;

        if (e.Button == MouseButtons.Left)
        {
            if (IsPointOverToolbar?.Invoke(PointToScreen(e.Location)) == true)
                return;
            _isMouseFallbackDrawing = true;
            BeginStroke(e.X, e.Y, 0.55f, CurrentTool);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isMouseFallbackDrawing || _wintab.IsPenInProximity || CurrentMode != InteractionMode.Drawing)
            return;

        AppendStrokePoint(e.X, e.Y, 0.55f);
        FlushPresentIfDirty(force: false);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_isMouseFallbackDrawing && e.Button == MouseButtons.Left)
        {
            _isMouseFallbackDrawing = false;
            FinishCurrentStroke();
            FlushPresentIfDirty(force: true);
        }
    }

    public float CurrentToolWidth => CurrentTool == AnnotationTool.Eraser ? EraserBaseWidth : PenBaseWidth;

    public bool CanDecreaseToolWidth => CurrentTool == AnnotationTool.Eraser
        ? EraserBaseWidth > EraserWidthMin
        : PenBaseWidth > PenWidthMin;

    public bool CanIncreaseToolWidth => CurrentTool == AnnotationTool.Eraser
        ? EraserBaseWidth < EraserWidthMax
        : PenBaseWidth < PenWidthMax;

    public void SetTool(AnnotationTool tool)
    {
        if (CurrentTool == tool)
            return;
        FinishCurrentStroke();
        CurrentTool = tool;
        UpdateToolCursor();
        StateChanged?.Invoke();
    }

    public void SetPenColor(Color color)
    {
        PenColor = Color.FromArgb(255, color.R, color.G, color.B);
        _penBrush.Color = PenColor;
        if (CurrentTool != AnnotationTool.Pen)
        {
            FinishCurrentStroke();
            CurrentTool = AnnotationTool.Pen;
        }
        UpdateToolCursor();
        StateChanged?.Invoke();
    }

    public void SetPenBaseWidth(float width)
    {
        float w = Math.Clamp(width, PenWidthMin, PenWidthMax);
        if (w == PenBaseWidth)
            return;
        PenBaseWidth = w;
        if (CurrentTool == AnnotationTool.Pen)
            UpdateToolCursor();
        StateChanged?.Invoke();
    }

    public void SetEraserBaseWidth(float width)
    {
        float w = Math.Clamp(width, EraserWidthMin, EraserWidthMax);
        if (w == EraserBaseWidth)
            return;
        EraserBaseWidth = w;
        if (CurrentTool == AnnotationTool.Eraser)
            UpdateToolCursor();
        StateChanged?.Invoke();
    }

    /// <summary>Adaptive step: fine at small sizes, coarser at large ones.</summary>
    private static float WidthStep(bool eraser, float width) => eraser
        ? (width < 32f ? 4f : 8f)
        : (width < 8f ? 1f : width < 20f ? 2f : 4f);

    private static float StepWidth(bool eraser, float width, int steps)
    {
        for (int i = 0; i < Math.Abs(steps); i++)
            width += steps > 0 ? WidthStep(eraser, width) : -WidthStep(eraser, width - 0.01f);
        return width;
    }

    public void AdjustPenWidth(int steps)
    {
        if (steps != 0)
            SetPenBaseWidth(StepWidth(false, PenBaseWidth, steps));
    }

    public void AdjustEraserWidth(int steps)
    {
        if (steps != 0)
            SetEraserBaseWidth(StepWidth(true, EraserBaseWidth, steps));
    }

    /// <summary>Grow/shrink the active tool (toolbar wheel, [ ]).</summary>
    public void AdjustToolWidth(int steps)
    {
        if (CurrentTool == AnnotationTool.Eraser)
            AdjustEraserWidth(steps);
        else
            AdjustPenWidth(steps);
    }

    public void SetEraserMode(EraserMode mode)
    {
        if (EraserMode == mode && CurrentTool == AnnotationTool.Eraser)
            return;
        FinishCurrentStroke();
        EraserMode = mode;
        CurrentTool = AnnotationTool.Eraser;
        UpdateToolCursor();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Toolbar Pen/Eraser button: select the tool and leave mouse mode.
    /// With the tablet pen nearby we return to automatic pen switching; with a physical
    /// mouse we enter manual drawing so the mouse can annotate until Mouse is clicked.
    /// </summary>
    public void ActivateDrawingTool(AnnotationTool tool)
    {
        SetTool(tool);

        bool penNearby = AutoPenSwitch &&
                         _wintab.IsPenInProximity &&
                         Environment.TickCount64 - _wintab.LastPacketTickMs < 150;
        if (penNearby)
        {
            LockPassThrough = false;
            _manualDrawingOverride = false;
            SetInteractionMode(InteractionMode.Drawing);
        }
        else if (LockPassThrough || CurrentMode != InteractionMode.Drawing)
        {
            SetManualDrawingMode(true);
        }

        StateChanged?.Invoke();
    }

    /// <summary>
    /// Toolbar Mouse button / Ctrl+Alt+P. On: the pen works as a mouse (no auto ink).
    /// Off: back to automatic switching (pen on tablet = ink), keeping the last tool.
    /// </summary>
    public void ToggleMouseMode() => ToggleLockPassThrough();

    public void ToggleLockPassThrough()
    {
        LockPassThrough = !LockPassThrough;
        if (LockPassThrough)
        {
            _manualDrawingOverride = false;
            FinishCurrentStroke();
            SetInteractionMode(InteractionMode.PassThrough);
        }
        else if (_wintab.IsPenInProximity && AutoPenSwitch &&
                 Environment.TickCount64 - _wintab.LastPacketTickMs < 150)
        {
            SetInteractionMode(InteractionMode.Drawing);
        }
        StateChanged?.Invoke();
    }

    public void SetManualDrawingMode(bool drawing)
    {
        if (drawing)
        {
            LockPassThrough = false;
            _manualDrawingOverride = true;
            SetInteractionMode(InteractionMode.Drawing);
        }
        else
        {
            _manualDrawingOverride = false;
            FinishCurrentStroke();
            SetInteractionMode(InteractionMode.PassThrough);
        }
    }

    public bool CanUndo => _undoHistory.Count > 0;
    public bool CanRedo => _redoHistory.Count > 0;
    public bool HasStrokes => _activeStrokes.Count > 0;

    public void Undo()
    {
        FinishCurrentStroke();
        if (_undoHistory.Count == 0)
            return;

        var op = _undoHistory.Pop();
        switch (op)
        {
            case AddStrokeOp add:
                _activeStrokes.Remove(add.Stroke);
                break;
            case ClearOp clear:
                _activeStrokes.Clear();
                _activeStrokes.AddRange(clear.Snapshot);
                break;
            case EraseStrokesOp erase:
                for (int i = erase.Removed.Count - 1; i >= 0; i--)
                {
                    var (index, stroke) = erase.Removed[i];
                    _activeStrokes.Insert(Math.Clamp(index, 0, _activeStrokes.Count), stroke);
                }
                break;
        }
        _redoHistory.Push(op);

        RedrawAllStrokes();
        MarkFullDirtyAndUpload();
        StateChanged?.Invoke();
    }

    public void Redo()
    {
        FinishCurrentStroke();
        if (_redoHistory.Count == 0)
            return;

        var op = _redoHistory.Pop();
        _undoHistory.Push(op);

        if (op is AddStrokeOp add)
        {
            _activeStrokes.Add(add.Stroke);
            // Incremental: only paint the restored (top-most) stroke instead of a full redraw.
            DrawStroke(add.Stroke);
            FlushPresentIfDirty(force: true);
        }
        else
        {
            if (op is ClearOp)
            {
                _activeStrokes.Clear();
            }
            else if (op is EraseStrokesOp erase)
            {
                foreach (var (_, stroke) in erase.Removed)
                    _activeStrokes.Remove(stroke);
            }
            RedrawAllStrokes();
            MarkFullDirtyAndUpload();
        }

        StateChanged?.Invoke();
    }

    public void Clear()
    {
        FinishCurrentStroke();
        if (_activeStrokes.Count == 0)
            return;

        _undoHistory.Push(new ClearOp(new List<StrokeAction>(_activeStrokes)));
        _activeStrokes.Clear();
        _redoHistory.Clear();

        RedrawAllStrokes();
        MarkFullDirtyAndUpload();
        StateChanged?.Invoke();
    }

    private void OnWintabProximityChanged(bool inProximity)
    {
        if (inProximity)
        {
            _manualDrawingOverride = false;
            _leaveDebounceTimer.Stop();
            if (AutoPenSwitch && !LockPassThrough)
            {
                SetInteractionMode(InteractionMode.Drawing);
            }
        }
        else
        {
            PenOverlayLeave?.Invoke();
            FinishCurrentStroke();
            FlushPresentIfDirty(force: true);
            if (AutoPenSwitch && !_manualDrawingOverride && CurrentMode == InteractionMode.Drawing)
            {
                _leaveDebounceTimer.Stop();
                SetInteractionMode(InteractionMode.PassThrough);
            }
        }
        StateChanged?.Invoke();
    }

    private void OnWintabPacketReceived(TabletPacketEventArgs pkt)
    {
        TelemetryUpdated?.Invoke(pkt);

        bool isTipDown = pkt.RawPressure > 4 || (pkt.Buttons & 0x01) != 0;
        var screenPt = new Point((int)MathF.Round(pkt.ScreenX), (int)MathF.Round(pkt.ScreenY));

        // Toolbar / flyout get the pen first in every mode, so they stay controllable with the pen.
        if (_currentStroke == null && PenOverlayInput?.Invoke(screenPt, isTipDown) == true)
            return;

        if (LockPassThrough)
            return;

        if (AutoPenSwitch && pkt.InProximity && CurrentMode != InteractionMode.Drawing)
        {
            _leaveDebounceTimer.Stop();
            SetInteractionMode(InteractionMode.Drawing);
        }

        if (CurrentMode != InteractionMode.Drawing)
            return;

        float localX = pkt.ScreenX - _canvasBounds.Left;
        float localY = pkt.ScreenY - _canvasBounds.Top;

        if (isTipDown)
        {
            if (_currentStroke == null)
            {
                if (IsPointOverToolbar?.Invoke(screenPt) == true)
                    return;

                var tool = pkt.IsEraser ? AnnotationTool.Eraser : CurrentTool;
                BeginStroke(localX, localY, pkt.Pressure, tool);
            }
            else
            {
                AppendStrokePoint(localX, localY, pkt.Pressure);
            }
        }
        else if (_currentStroke != null)
        {
            FinishCurrentStroke();
            FlushPresentIfDirty(force: true);
        }
    }

    private void SetInteractionMode(InteractionMode mode)
    {
        if (CurrentMode == mode)
            return;

        CurrentMode = mode;

        if (mode == InteractionMode.Drawing)
        {
            _enteredDrawingTickMs = Environment.TickCount64;
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != Handle && fg != ToolbarHandle)
            {
                _previousForegroundWindow = fg;
            }

            UpdateBackgroundHitTestAlpha(enableHitTest: true);
            NativeMethods.SetClickThrough(Handle, clickThrough: false);
            MarkFullDirtyAndUpload();

            NativeMethods.ForceForegroundWindow(Handle);
            _wintab.BringContextToTop();

            RaiseOverlays?.Invoke();
            if (ToolbarHandle != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(ToolbarHandle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }
        }
        else
        {
            // Restore click-through and foreground window first so mouse input passes through immediately
            NativeMethods.SetClickThrough(Handle, clickThrough: true);
            if (_previousForegroundWindow != IntPtr.Zero && NativeMethods.IsWindow(_previousForegroundWindow))
            {
                NativeMethods.SetForegroundWindow(_previousForegroundWindow);
            }
            UpdateBackgroundHitTestAlpha(enableHitTest: false);
            MarkFullDirtyAndUpload();
        }

        StateChanged?.Invoke();
    }

    private unsafe void UpdateBackgroundHitTestAlpha(bool enableHitTest)
    {
        if (_dibBits == IntPtr.Zero)
            return;

        // Runs on every pen-in / pen-out switch over the whole virtual screen (8M+ pixels on
        // dual 4K). Span.Replace is SIMD-vectorised, several times faster than a scalar loop.
        var pixels = new Span<uint>(_dibBits.ToPointer(), _canvasBounds.Width * _canvasBounds.Height);
        if (enableHitTest)
            pixels.Replace(0x00000000u, 0x01000000u);
        else
            pixels.Replace(0x01000000u, 0x00000000u);
    }

    private void BeginStroke(float x, float y, float pressure, AnnotationTool tool)
    {
        StrokeStarted?.Invoke();

        float baseWidth = tool == AnnotationTool.Eraser ? EraserBaseWidth : PenBaseWidth;
        _currentStroke = new StrokeAction(tool, PenColor, baseWidth);
        var pt = new StrokePoint(x, y, pressure);
        _currentStroke.Points.Add(pt);

        _currentIsStrokeErase = tool == AnnotationTool.Eraser && EraserMode == EraserMode.Stroke;
        if (_currentIsStrokeErase)
        {
            _strokeEraseRemoved = new List<(int Index, StrokeAction Stroke)>();
            EraseStrokesAlong(x, y, x, y);
            return;
        }

        DrawSingleDot(pt, _currentStroke);
        FlushPresentIfDirty(force: true);
    }

    private void AppendStrokePoint(float x, float y, float pressure)
    {
        if (_currentStroke == null || _currentStroke.Points.Count == 0)
            return;

        var prev = _currentStroke.Points[^1];
        float dx = x - prev.X;
        float dy = y - prev.Y;
        if (dx * dx + dy * dy < 0.35f && MathF.Abs(pressure - prev.Pressure) < 0.02f)
            return;

        var next = new StrokePoint(x, y, pressure);
        _currentStroke.Points.Add(next);

        if (_currentIsStrokeErase)
        {
            EraseStrokesAlong(prev.X, prev.Y, x, y);
            return;
        }

        DrawTaperedSegment(prev, next, _currentStroke);
    }

    private void FinishCurrentStroke()
    {
        if (_currentStroke == null)
            return;

        if (_currentIsStrokeErase)
        {
            if (_strokeEraseRemoved is { Count: > 0 } removed)
            {
                _undoHistory.Push(new EraseStrokesOp(removed));
                _redoHistory.Clear();
            }
            _strokeEraseRemoved = null;
            _currentIsStrokeErase = false;
        }
        else if (_currentStroke.Points.Count > 0)
        {
            _activeStrokes.Add(_currentStroke);
            _undoHistory.Push(new AddStrokeOp(_currentStroke));
            _redoHistory.Clear();
        }

        _currentStroke = null;
        StateChanged?.Invoke();
    }

    /// <summary>Stroke eraser: remove every pen stroke touched by the eraser moving from (x0,y0) to (x1,y1).</summary>
    private void EraseStrokesAlong(float x0, float y0, float x1, float y1)
    {
        if (_strokeEraseRemoved == null || _activeStrokes.Count == 0)
            return;

        float r = MathF.Max(3f, EraserBaseWidth * 0.5f);
        float dx = x1 - x0;
        float dy = y1 - y0;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        int samples = Math.Max(1, (int)MathF.Ceiling(len / MathF.Max(2f, r * 0.5f)));

        bool removedAny = false;
        for (int i = _activeStrokes.Count - 1; i >= 0; i--)
        {
            var stroke = _activeStrokes[i];
            if (stroke.Tool != AnnotationTool.Pen || stroke.Points.Count == 0)
                continue;

            bool hit = false;
            for (int k = 0; k <= samples && !hit; k++)
            {
                float t = k / (float)samples;
                hit = HitsStroke(stroke, x0 + dx * t, y0 + dy * t, r);
            }
            if (!hit)
                continue;

            _activeStrokes.RemoveAt(i);
            _strokeEraseRemoved.Add((i, stroke));
            removedAny = true;
        }

        if (!removedAny)
            return;

        RedrawAllStrokes();
        MarkFullDirtyAndUpload();
        StateChanged?.Invoke();
    }

    private static bool HitsStroke(StrokeAction stroke, float px, float py, float r)
    {
        var b = stroke.GetPointBounds();
        float pad = r + stroke.BaseWidth * 0.75f + 1f;
        if (px < b.Left - pad || px > b.Right + pad || py < b.Top - pad || py > b.Bottom + pad)
            return false;

        var pts = stroke.Points;
        if (pts.Count == 1)
        {
            float h = ComputeStrokeWidth(stroke, pts[0].Pressure) * 0.5f + r;
            float ddx = px - pts[0].X;
            float ddy = py - pts[0].Y;
            return ddx * ddx + ddy * ddy <= h * h;
        }

        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var c = pts[i];
            float h = MathF.Max(ComputeStrokeWidth(stroke, a.Pressure), ComputeStrokeWidth(stroke, c.Pressure)) * 0.5f + r;
            if (DistSqToSegment(px, py, a.X, a.Y, c.X, c.Y) <= h * h)
                return true;
        }
        return false;
    }

    private static float DistSqToSegment(float px, float py, float ax, float ay, float bx, float by)
    {
        float vx = bx - ax;
        float vy = by - ay;
        float len2 = vx * vx + vy * vy;
        float t = len2 > 1e-6f ? Math.Clamp(((px - ax) * vx + (py - ay) * vy) / len2, 0f, 1f) : 0f;
        float qx = ax + vx * t - px;
        float qy = ay + vy * t - py;
        return qx * qx + qy * qy;
    }

    internal static float ComputeStrokeWidth(StrokeAction stroke, float pressure)
    {
        float p = Math.Clamp(pressure, 0f, 1f);
        if (stroke.Tool == AnnotationTool.Eraser)
        {
            return stroke.BaseWidth * (0.45f + 0.85f * p);
        }
        return Math.Max(1.0f, stroke.BaseWidth * (0.14f + 1.36f * MathF.Pow(p, 0.85f)));
    }

    private SolidBrush GetBrushForStroke(StrokeAction stroke)
    {
        if (stroke.Tool == AnnotationTool.Eraser)
        {
            return CurrentMode == InteractionMode.Drawing ? _eraseDrawBrush : _erasePassBrush;
        }
        if (_penBrush.Color != stroke.Color)
        {
            _penBrush.Color = stroke.Color;
        }
        return _penBrush;
    }

    private void DrawSingleDot(StrokePoint pt, StrokeAction stroke)
    {
        float w = ComputeStrokeWidth(stroke, pt.Pressure);
        float r = w * 0.5f;
        _presentGraphics.CompositingMode = stroke.Tool == AnnotationTool.Eraser
            ? CompositingMode.SourceCopy
            : CompositingMode.SourceOver;
        var brush = GetBrushForStroke(stroke);
        _presentGraphics.FillEllipse(brush, pt.X - r, pt.Y - r, w, w);
        ExpandDirtyRect(pt.X - r, pt.Y - r, pt.X + r, pt.Y + r);
    }

    private void DrawTaperedSegment(StrokePoint a, StrokePoint b, StrokeAction stroke)
    {
        float wa = ComputeStrokeWidth(stroke, a.Pressure);
        float wb = ComputeStrokeWidth(stroke, b.Pressure);
        float ra = wa * 0.5f;
        float rb = wb * 0.5f;

        _presentGraphics.CompositingMode = stroke.Tool == AnnotationTool.Eraser
            ? CompositingMode.SourceCopy
            : CompositingMode.SourceOver;
        var brush = GetBrushForStroke(stroke);

        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        float dist = MathF.Sqrt(dx * dx + dy * dy);

        if (dist > 0.01f && dist > MathF.Abs(ra - rb) * 0.5f)
        {
            float nx = -dy / dist;
            float ny = dx / dist;

            _quadPoints[0] = new PointF(a.X + nx * ra, a.Y + ny * ra);
            _quadPoints[1] = new PointF(b.X + nx * rb, b.Y + ny * rb);
            _quadPoints[2] = new PointF(b.X - nx * rb, b.Y - ny * rb);
            _quadPoints[3] = new PointF(a.X - nx * ra, a.Y - ny * ra);
            _presentGraphics.FillPolygon(brush, _quadPoints);
        }

        _presentGraphics.FillEllipse(brush, b.X - rb, b.Y - rb, wb, wb);

        float minX = MathF.Min(a.X - ra, b.X - rb);
        float minY = MathF.Min(a.Y - ra, b.Y - rb);
        float maxX = MathF.Max(a.X + ra, b.X + rb);
        float maxY = MathF.Max(a.Y + ra, b.Y + rb);
        ExpandDirtyRect(minX, minY, maxX, maxY);
    }

    private void ExpandDirtyRect(float minX, float minY, float maxX, float maxY)
    {
        int x1 = Math.Clamp((int)MathF.Floor(minX) - 3, 0, _canvasBounds.Width);
        int y1 = Math.Clamp((int)MathF.Floor(minY) - 3, 0, _canvasBounds.Height);
        int x2 = Math.Clamp((int)MathF.Ceiling(maxX) + 3, 0, _canvasBounds.Width);
        int y2 = Math.Clamp((int)MathF.Ceiling(maxY) + 3, 0, _canvasBounds.Height);
        if (x2 <= x1 || y2 <= y1)
            return;

        var rect = Rectangle.FromLTRB(x1, y1, x2, y2);
        _dirtyRect = _dirtyRect.IsEmpty ? rect : Rectangle.Union(_dirtyRect, rect);
        _presentDirty = true;
    }

    private void RedrawAllStrokes()
    {
        _presentGraphics.CompositingMode = CompositingMode.SourceCopy;
        _presentGraphics.Clear(CurrentMode == InteractionMode.Drawing
            ? Color.FromArgb(1, 0, 0, 0)
            : Color.Transparent);

        foreach (var stroke in _activeStrokes)
            DrawStroke(stroke);
    }

    private void DrawStroke(StrokeAction stroke)
    {
        if (stroke.Points.Count == 0)
            return;

        DrawSingleDot(stroke.Points[0], stroke);
        for (int i = 1; i < stroke.Points.Count; i++)
        {
            DrawTaperedSegment(stroke.Points[i - 1], stroke.Points[i], stroke);
        }
    }

    private void MarkFullDirtyAndUpload()
    {
        _dirtyFullScreen = true;
        _presentDirty = true;
        FlushPresentIfDirty(force: true);
    }

    private void FlushPresentIfDirty(bool force)
    {
        if (!_presentDirty)
            return;

        long now = Stopwatch.GetTimestamp();
        if (!force && (now - _lastPresentTicks) * 1000.0 / Stopwatch.Frequency < 4.0)
            return;

        _lastPresentTicks = now;
        _presentDirty = false;
        UploadDirtyLayeredRegion();
    }

    private unsafe void UploadDirtyLayeredRegion()
    {
        if (!IsHandleCreated || _dibMemDc == IntPtr.Zero)
            return;

        var size = new NativeMethods.SIZE { cx = _canvasBounds.Width, cy = _canvasBounds.Height };
        var srcPt = new NativeMethods.POINT { X = 0, Y = 0 };
        var dstPt = new NativeMethods.POINT { X = _canvasBounds.Left, Y = _canvasBounds.Top };
        var blend = new NativeMethods.BLENDFUNCTION
        {
            BlendOp = NativeMethods.AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = NativeMethods.AC_SRC_ALPHA
        };

        var dirty = new NativeMethods.RECT();
        bool useDirty = !_dirtyFullScreen && !_dirtyRect.IsEmpty;
        if (useDirty)
        {
            dirty.Left = _dirtyRect.Left;
            dirty.Top = _dirtyRect.Top;
            dirty.Right = _dirtyRect.Right;
            dirty.Bottom = _dirtyRect.Bottom;
        }

        _dirtyRect = Rectangle.Empty;
        _dirtyFullScreen = false;

        var info = new NativeMethods.UPDATELAYEREDWINDOWINFO
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.UPDATELAYEREDWINDOWINFO>(),
            hdcDst = _screenDc,
            pptDst = new IntPtr(&dstPt),
            psize = new IntPtr(&size),
            hdcSrc = _dibMemDc,
            pptSrc = new IntPtr(&srcPt),
            crKey = 0,
            pblend = new IntPtr(&blend),
            dwFlags = NativeMethods.ULW_ALPHA,
            prcDirty = useDirty ? new IntPtr(&dirty) : IntPtr.Zero
        };

        NativeMethods.UpdateLayeredWindowIndirect(Handle, ref info);
    }

    private void InstallLowLevelMouseHook()
    {
        _mouseHookProc = LowLevelMouseCallback;
        using var curProc = Process.GetCurrentProcess();
        using var curModule = curProc.MainModule;
        IntPtr hMod = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseHookProc, hMod, 0);
    }

    private void UninstallLowLevelMouseHook()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    private IntPtr LowLevelMouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && AutoPenSwitch && !LockPassThrough)
        {
            int msg = wParam.ToInt32();
            bool isMove = msg == NativeMethods.WM_MOUSEMOVE;
            bool isMouseClickOrWheel = msg == NativeMethods.WM_LBUTTONDOWN
                                    || msg == NativeMethods.WM_RBUTTONDOWN
                                    || msg == NativeMethods.WM_MBUTTONDOWN
                                    || msg == NativeMethods.WM_MOUSEWHEEL;
            if (isMove || isMouseClickOrWheel)
            {
                var hookData = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                ulong extra = hookData.dwExtraInfo.ToUInt64();
                bool isInjected = (hookData.flags & NativeMethods.LLMHF_INJECTED) != 0;
                bool isWinInkSig = (extra & NativeMethods.MI_WP_SIGNATURE_MASK) == NativeMethods.MI_WP_SIGNATURE;

                if (CurrentMode == InteractionMode.PassThrough && (isInjected || isWinInkSig) &&
                    IsPointOverToolbar?.Invoke(new Point(hookData.pt.X, hookData.pt.Y)) != true)
                {
                    _hasLastPhysicalMousePt = false;
                    BeginInvoke(() =>
                    {
                        if (AutoPenSwitch && !LockPassThrough && CurrentMode == InteractionMode.PassThrough)
                        {
                            _manualDrawingOverride = false;
                            SetInteractionMode(InteractionMode.Drawing);
                        }
                    });
                }
                else if (CurrentMode == InteractionMode.Drawing && !_manualDrawingOverride && !isInjected && !isWinInkSig &&
                         _currentStroke == null &&
                         Environment.TickCount64 - _wintab.LastPacketTickMs > 45)
                {
                    bool triggerSwitch = isMouseClickOrWheel;
                    if (!triggerSwitch)
                    {
                        if (!_hasLastPhysicalMousePt)
                        {
                            _lastPhysicalMousePt = hookData.pt;
                            _hasLastPhysicalMousePt = true;
                        }
                        else
                        {
                            int dx = hookData.pt.X - _lastPhysicalMousePt.X;
                            int dy = hookData.pt.Y - _lastPhysicalMousePt.Y;
                            if (dx * dx + dy * dy >= 4) // >= 2px physical mouse movement
                            {
                                triggerSwitch = true;
                            }
                        }
                    }

                    if (triggerSwitch)
                    {
                        _hasLastPhysicalMousePt = false;
                        BeginInvoke(() =>
                        {
                            if (AutoPenSwitch && CurrentMode == InteractionMode.Drawing &&
                                _currentStroke == null &&
                                Environment.TickCount64 - _wintab.LastPacketTickMs > 45)
                            {
                                _wintab.ForceProximityOut();
                                SetInteractionMode(InteractionMode.PassThrough);
                            }
                        });
                    }
                }
            }
        }
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _wintabPollTimer.Dispose();
            _leaveDebounceTimer.Dispose();
            _wintab.Dispose();
            _penBrush.Dispose();
            _eraseDrawBrush.Dispose();
            _erasePassBrush.Dispose();
            _presentGraphics.Dispose();
            _presentBitmap.Dispose();
        }

        if (_toolCursorIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_toolCursorIcon);
            _toolCursorIcon = IntPtr.Zero;
        }

        if (_dibMemDc != IntPtr.Zero)
        {
            if (_dibOldBitmap != IntPtr.Zero)
                NativeMethods.SelectObject(_dibMemDc, _dibOldBitmap);
            if (_dibHBitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(_dibHBitmap);
            NativeMethods.DeleteDC(_dibMemDc);
            _dibMemDc = IntPtr.Zero;
        }
        if (_screenDc != IntPtr.Zero)
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, _screenDc);
            _screenDc = IntPtr.Zero;
        }

        base.Dispose(disposing);
    }

    internal void ApplySettings(AppSettings settings)
    {
        var c = Color.FromArgb(settings.PenColorArgb);
        PenColor = Color.FromArgb(255, c.R, c.G, c.B);
        _penBrush.Color = PenColor;
        if (float.IsFinite(settings.PenWidth))
            PenBaseWidth = Math.Clamp(settings.PenWidth, PenWidthMin, PenWidthMax);
        if (float.IsFinite(settings.EraserWidth))
            EraserBaseWidth = Math.Clamp(settings.EraserWidth, EraserWidthMin, EraserWidthMax);
        AutoPenSwitch = settings.AutoPenSwitch;
        if (Enum.IsDefined(settings.EraserMode))
            EraserMode = settings.EraserMode;
        UpdateToolCursor();
        StateChanged?.Invoke();
    }

    internal void CaptureSettings(AppSettings settings)
    {
        settings.PenColorArgb = PenColor.ToArgb();
        settings.PenWidth = PenBaseWidth;
        settings.EraserWidth = EraserBaseWidth;
        settings.AutoPenSwitch = AutoPenSwitch;
        settings.EraserMode = EraserMode;
    }

    /// <summary>Show a ring cursor matching the active tool's real footprint and colour.</summary>
    private void UpdateToolCursor()
    {
        bool eraser = CurrentTool == AnnotationTool.Eraser;
        Cursor next;
        IntPtr nextIcon;
        try
        {
            next = ToolCursorFactory.Create(CurrentTool, EraserMode, eraser ? EraserBaseWidth : PenBaseWidth, PenColor, out nextIcon);
        }
        catch
        {
            Cursor = eraser ? Cursors.NoMove2D : Cursors.Cross;
            return;
        }

        IntPtr oldIcon = _toolCursorIcon;
        _toolCursorIcon = nextIcon;
        Cursor = next;
        if (oldIcon != IntPtr.Zero)
            NativeMethods.DestroyIcon(oldIcon);
    }

    internal string RunSelfTest()
    {
        SetManualDrawingMode(true);
        long exDrawing = NativeMethods.GetWindowLongPtr(Handle, NativeMethods.GWL_EXSTYLE).ToInt64();
        bool clickThroughInDrawing = (exDrawing & NativeMethods.WS_EX_TRANSPARENT) != 0;

        BeginStroke(120f, 120f, 0.8f, AnnotationTool.Pen);
        AppendStrokePoint(420f, 420f, 0.9f);
        FinishCurrentStroke();
        FlushPresentIfDirty(force: true);

        Color presMid = _presentBitmap.GetPixel(270, 270);
        Color presBg = _presentBitmap.GetPixel(10, 10);

        Undo();
        Color afterUndo = _presentBitmap.GetPixel(270, 270);

        BeginStroke(150f, 150f, 0.8f, AnnotationTool.Pen);
        AppendStrokePoint(300f, 300f, 0.8f);
        FinishCurrentStroke();
        Clear();
        Color afterClear = _presentBitmap.GetPixel(225, 225);
        Undo();
        Color afterUndoClear = _presentBitmap.GetPixel(225, 225);
        Clear();

        SetManualDrawingMode(false);
        long exPass = NativeMethods.GetWindowLongPtr(Handle, NativeMethods.GWL_EXSTYLE).ToInt64();
        bool clickThroughInPass = (exPass & NativeMethods.WS_EX_TRANSPARENT) != 0;

        return $"Visible={Visible}, Bounds={Bounds}, ClickThrough(Draw)={clickThroughInDrawing}, ClickThrough(Pass)={clickThroughInPass}, " +
               $"PresMid=({presMid.A},{presMid.R},{presMid.G},{presMid.B}), PresBgA={presBg.A}, " +
               $"UndoA={afterUndo.A}, ClearA={afterClear.A}, UndoClearA={afterUndoClear.A}";
    }
}
