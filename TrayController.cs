using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace GaomonAnnotator;

/// <summary>
/// Notification-area icon (state-aware logo) + modern dark context menu with inline switches.
///
///   [logo] 高漫 M5 批注            已连接
///   ─────────────────────────────────────
///   [◯━] 显示工具栏              双击图标
///   [◯━] 笔落板自动涂写
///   [◯━] 鼠标模式               Ctrl+Alt+P
///   ─────────────────────────────────────
///   [⌖]  重置工具栏位置
///   [⛨]  启用原生压感（仅在未加入白名单时出现）
///   ─────────────────────────────────────
///   [⏻]  退出                   Ctrl+Alt+Q
/// </summary>
internal sealed class TrayController : IDisposable
{
    private const string AppTitle = "高漫 M5 批注";
    private const float ImageW = 32f;
    private const float ImageH = 20f;

    private static readonly Color StatusOk = Color.FromArgb(255, 74, 222, 128);
    private static readonly Color StatusWarn = Color.FromArgb(255, 251, 191, 36);
    private static readonly Color DangerIcon = Color.FromArgb(255, 248, 113, 113);

    private readonly CanvasForm _canvas;
    private readonly ToolbarForm _toolbar;
    private readonly NotifyIcon _tray;
    private readonly ModernContextMenu _menu;
    private readonly ModernMenuRenderer _renderer;
    private readonly Font _menuFont;
    private readonly Font _headerFont;

    private readonly ToolStripMenuItem _header;
    private readonly ToolStripMenuItem _itemToolbar;
    private readonly ToolStripMenuItem _itemAutoPen;
    private readonly ToolStripMenuItem _itemMouse;
    private readonly ToolStripMenuItem _itemReset;
    private readonly ToolStripMenuItem _itemRepair;
    private readonly ToolStripMenuItem _itemExit;
    private readonly ToolStripMenuItem[] _toggles;

    private float _imageScale;
    private IntPtr _iconHandle;
    private Icon? _icon;
    private string? _iconKey;

    public TrayController(CanvasForm canvas, ToolbarForm toolbar)
    {
        _canvas = canvas;
        _toolbar = toolbar;

        _menuFont = new Font("Microsoft YaHei UI", 9.5f);
        _headerFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
        _renderer = new ModernMenuRenderer();
        _menu = new ModernContextMenu
        {
            Renderer = _renderer,
            Font = _menuFont,
            BackColor = ModernMenuRenderer.MenuBg,
            ShowImageMargin = true,
            ShowCheckMargin = false
        };

        _header = CreateItem(AppTitle, null, null);
        _header.Enabled = false;
        _header.Font = _headerFont;

        _itemToolbar = CreateItem("显示工具栏", "双击图标", () => _toolbar.Visible = !_toolbar.Visible);
        _itemAutoPen = CreateItem("笔落板自动涂写", null, () => _canvas.AutoPenSwitch = !_canvas.AutoPenSwitch);
        _itemMouse = CreateItem("鼠标模式", "Ctrl+Alt+P", _canvas.ToggleMouseMode);
        _itemReset = CreateItem("重置工具栏位置", null, () =>
        {
            _toolbar.Visible = true;
            _toolbar.ResetPosition();
        });
        _itemRepair = CreateItem("启用原生压感", null, EnableNativePressure);
        _itemExit = CreateItem("退出", "Ctrl+Alt+Q", _canvas.RequestExit);

        _toggles = [_itemToolbar, _itemAutoPen, _itemMouse];
        _renderer.HeaderItem = _header;
        _renderer.DangerItem = _itemExit;

        _menu.Items.AddRange(
        [
            _header,
            new ToolStripSeparator(),
            _itemToolbar,
            _itemAutoPen,
            _itemMouse,
            new ToolStripSeparator(),
            _itemReset,
            _itemRepair,
            new ToolStripSeparator(),
            _itemExit
        ]);
        _menu.Opening += (_, _) => RefreshMenu();
        _menu.Closing += OnMenuClosing;

        _tray = new NotifyIcon { ContextMenuStrip = _menu };
        _tray.DoubleClick += (_, _) => _toolbar.Visible = !_toolbar.Visible;
        UpdateIcon();
        _tray.Visible = true;

        _canvas.StateChanged += UpdateIcon;
    }

    public void ShowBalloon(int timeoutMs, string title, string text, ToolTipIcon icon) =>
        _tray.ShowBalloonTip(timeoutMs, title, text, icon);

    public void Hide() => _tray.Visible = false;

    /// <summary>Refresh the tray logo / tooltip (mouse-mode badge, tablet availability).</summary>
    public void UpdateIcon()
    {
        bool ready = _canvas.Wintab.IsInitialized;
        bool mouse = _canvas.LockPassThrough;
        string key = $"{ready}|{mouse}";
        if (key == _iconKey)
            return;
        _iconKey = key;

        int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
        IntPtr handle;
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                Color badge = !ready ? Color.FromArgb(255, 148, 158, 174) : mouse ? StatusWarn : Color.Empty;
                DrawLogo(g, new RectangleF(0f, 0f, size, size), badge);
            }
            handle = bmp.GetHicon();
        }

        var oldIcon = _icon;
        IntPtr oldHandle = _iconHandle;
        _icon = Icon.FromHandle(handle);
        _iconHandle = handle;
        _tray.Icon = _icon;
        _tray.Text = !ready
            ? $"{AppTitle} · 未检测到数位板"
            : $"{AppTitle} · {(mouse ? "鼠标模式" : "批注就绪")}";

        oldIcon?.Dispose();
        if (oldHandle != IntPtr.Zero)
            NativeMethods.DestroyIcon(oldHandle);
    }

    // ===================== Menu =====================

    private ToolStripMenuItem CreateItem(string text, string? hint, Action? onClick)
    {
        var item = new ToolStripMenuItem(text)
        {
            ImageScaling = ToolStripItemImageScaling.None,
            ShortcutKeyDisplayString = hint
        };
        if (onClick != null)
        {
            item.Click += (_, _) =>
            {
                onClick();
                RefreshToggles();
            };
        }
        return item;
    }

    /// <summary>Toggle rows keep the menu open so several switches can be flipped in one go.</summary>
    private void OnMenuClosing(object? sender, ToolStripDropDownClosingEventArgs e)
    {
        if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && _toggles.Any(t => t.Selected))
            e.Cancel = true;
    }

    private void RefreshMenu()
    {
        float s = _menu.DeviceDpi / 96f;
        if (Math.Abs(s - _imageScale) > 0.01f)
        {
            _imageScale = s;
            int v = (int)MathF.Round(3f * s);
            foreach (ToolStripItem item in _menu.Items)
            {
                if (item is ToolStripMenuItem)
                    item.Padding = new Padding(0, v, 0, v);
            }
            _menu.Padding = new Padding((int)(4 * s), (int)(6 * s), (int)(4 * s), (int)(6 * s));

            SetImage(_header, CreateImage(g => DrawLogo(g, new RectangleF(7f, 0f, 20f, 20f), Color.Empty)));
            SetImage(_itemReset, CreateImage(DrawLocateIcon));
            SetImage(_itemRepair, CreateImage(DrawShieldIcon));
            SetImage(_itemExit, CreateImage(DrawPowerIcon));
        }

        bool ready = _canvas.Wintab.IsInitialized;
        bool whitelisted = ready && GaomonWhitelist.IsWhitelisted(out _);
        _header.ShortcutKeyDisplayString = !ready ? "未检测到数位板" : whitelisted ? "已连接" : "压感未启用";
        _renderer.HeaderStatusColor = ready && whitelisted ? StatusOk : StatusWarn;
        _itemRepair.Visible = ready && !whitelisted;

        RefreshToggles();
    }

    private void RefreshToggles()
    {
        if (_imageScale <= 0f)
            return;
        SetImage(_itemToolbar, CreateImage(g => DrawSwitch(g, _toolbar.Visible)));
        SetImage(_itemAutoPen, CreateImage(g => DrawSwitch(g, _canvas.AutoPenSwitch)));
        SetImage(_itemMouse, CreateImage(g => DrawSwitch(g, _canvas.LockPassThrough)));
    }

    private void EnableNativePressure()
    {
        bool ok = GaomonWhitelist.EnsureWhitelisted(out string msg1);
        if (!ok)
        {
            MessageBox.Show(msg1, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        bool restarted = GaomonWhitelist.RestartGaomonDriver(out string msg2);
        MessageBox.Show($"{msg1}\n{msg2}", AppTitle,
            MessageBoxButtons.OK, restarted ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private static void SetImage(ToolStripItem item, Image image)
    {
        var old = item.Image;
        item.Image = image;
        old?.Dispose();
    }

    private Bitmap CreateImage(Action<Graphics> draw)
    {
        int w = (int)MathF.Round(ImageW * _imageScale);
        int h = (int)MathF.Round(ImageH * _imageScale);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.ScaleTransform(_imageScale, _imageScale);
        draw(g);
        return bmp;
    }

    // ===================== Drawing (logical 32x20 image box) =====================

    private static void DrawSwitch(Graphics g, bool on)
    {
        var track = new RectangleF(3f, 3f, 26f, 14f);
        using (var path = UiPaint.RoundedRect(track, 7f))
        using (var fill = new SolidBrush(on ? UiPaint.Accent : Color.FromArgb(255, 72, 78, 92)))
            g.FillPath(fill, path);

        float d = 10f;
        float x = on ? track.Right - 2f - d : track.Left + 2f;
        using var knob = new SolidBrush(on ? Color.White : Color.FromArgb(255, 210, 216, 226));
        g.FillEllipse(knob, x, track.Top + 2f, d, d);
    }

    private static void DrawLocateIcon(Graphics g)
    {
        using var pen = UiPaint.CreateIconPen(UiPaint.IconColor, 1.5f);
        g.DrawEllipse(pen, 11f, 5f, 10f, 10f);
        g.DrawLine(pen, 16f, 1.5f, 16f, 4f);
        g.DrawLine(pen, 16f, 16f, 16f, 18.5f);
        g.DrawLine(pen, 7.5f, 10f, 10f, 10f);
        g.DrawLine(pen, 22f, 10f, 24.5f, 10f);
        using var dot = new SolidBrush(UiPaint.IconColor);
        g.FillEllipse(dot, 14.6f, 8.6f, 2.8f, 2.8f);
    }

    private static void DrawShieldIcon(Graphics g)
    {
        using var pen = UiPaint.CreateIconPen(StatusWarn, 1.5f);
        using (var shield = new GraphicsPath())
        {
            shield.AddLines(new[]
            {
                new PointF(16f, 2.5f), new PointF(22f, 4.8f), new PointF(21.2f, 11.5f),
                new PointF(16f, 17.5f), new PointF(10.8f, 11.5f), new PointF(10f, 4.8f)
            });
            shield.CloseFigure();
            g.DrawPath(pen, shield);
        }
        g.DrawLines(pen, new[] { new PointF(13.3f, 9.8f), new PointF(15.4f, 11.9f), new PointF(18.9f, 7.9f) });
    }

    private static void DrawPowerIcon(Graphics g)
    {
        using var pen = UiPaint.CreateIconPen(DangerIcon, 1.6f);
        g.DrawArc(pen, 10.5f, 4.5f, 11f, 11f, 300f, 300f);
        g.DrawLine(pen, 16f, 2.5f, 16f, 9f);
    }

    /// <summary>App logo in a 32x32 design space mapped onto <paramref name="r"/>; optional status badge.</summary>
    internal static void DrawLogo(Graphics g, RectangleF r, Color badge)
    {
        var state = g.Save();
        g.TranslateTransform(r.X, r.Y);
        g.ScaleTransform(r.Width / 32f, r.Height / 32f);
        try
        {
            using (var path = UiPaint.RoundedRect(new RectangleF(1f, 1f, 30f, 30f), 8f))
            using (var bg = new LinearGradientBrush(new PointF(1f, 1f), new PointF(31f, 31f),
                       Color.FromArgb(255, 96, 165, 250), Color.FromArgb(255, 29, 78, 216)))
            {
                g.FillPath(bg, path);
            }

            using (var ink = new Pen(Color.FromArgb(210, 255, 255, 255), 2.4f)
                   { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawBezier(ink, 6f, 25f, 9.5f, 20.5f, 12.5f, 28f, 17f, 23.5f);
            }

            var penState = g.Save();
            g.TranslateTransform(19.5f, 12.5f);
            g.RotateTransform(45f);
            using (var white = new SolidBrush(Color.White))
            {
                g.FillRectangle(white, -3.2f, -10f, 6.4f, 12.5f);
                g.FillPolygon(white, new[] { new PointF(-3.2f, 3.5f), new PointF(3.2f, 3.5f), new PointF(0f, 9f) });
            }
            g.Restore(penState);

            if (!badge.IsEmpty)
            {
                using (var ring = new SolidBrush(Color.White))
                    g.FillEllipse(ring, 18.5f, 18.5f, 13f, 13f);
                using var dot = new SolidBrush(badge);
                g.FillEllipse(dot, 20.5f, 20.5f, 9f, 9f);
            }
        }
        finally
        {
            g.Restore(state);
        }
    }

    public void Dispose()
    {
        _canvas.StateChanged -= UpdateIcon;
        _tray.Visible = false;
        _tray.Dispose();

        foreach (ToolStripItem item in _menu.Items)
        {
            item.Image?.Dispose();
            item.Image = null;
        }
        _menu.Dispose();
        _menuFont.Dispose();
        _headerFont.Dispose();

        _icon?.Dispose();
        if (_iconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }
}

/// <summary>Context menu with Windows 11 rounded corners (DWM) and a matching border colour.</summary>
internal sealed class ModernContextMenu : ContextMenuStrip
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        int corner = DWMWCP_ROUND;
        bool rounded = NativeMethods.DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int)) == 0;
        if (rounded)
        {
            int border = ColorTranslator.ToWin32(ModernMenuRenderer.MenuBorder);
            NativeMethods.DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));
        }

        // Windows 10: no DWM rounding, so the renderer draws its own 1px border.
        if (Renderer is ModernMenuRenderer r)
            r.DrawOwnBorder = !rounded;
    }
}

/// <summary>Flat dark renderer: rounded hover pills, muted shortcut hints, no image-margin band.</summary>
internal sealed class ModernMenuRenderer : ToolStripRenderer
{
    public static readonly Color MenuBg = Color.FromArgb(255, 30, 32, 38);
    public static readonly Color MenuBorder = Color.FromArgb(255, 58, 63, 76);
    private static readonly Color HoverBg = Color.FromArgb(255, 50, 55, 66);
    private static readonly Color DangerHoverBg = Color.FromArgb(255, 92, 30, 36);
    private static readonly Color TextColor = Color.FromArgb(255, 230, 234, 240);
    private static readonly Color HintColor = Color.FromArgb(255, 130, 140, 156);
    private static readonly Color DisabledColor = Color.FromArgb(255, 100, 106, 120);

    public bool DrawOwnBorder { get; set; } = true;
    public Color HeaderStatusColor { get; set; } = Color.FromArgb(255, 74, 222, 128);
    public ToolStripItem? HeaderItem { get; set; }
    public ToolStripItem? DangerItem { get; set; }

    private static float Scale(ToolStrip? strip) => (strip?.DeviceDpi ?? 96) / 96f;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var bg = new SolidBrush(MenuBg);
        e.Graphics.FillRectangle(bg, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (!DrawOwnBorder)
            return;
        using var pen = new Pen(MenuBorder);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // Flat: no separate icon column background.
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item;
        if (ReferenceEquals(item, HeaderItem) || !item.Enabled || !(item.Selected || item.Pressed))
            return;

        float s = Scale(e.ToolStrip);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(2f * s, 1f, item.Width - 4f * s, item.Height - 2f);
        using var path = UiPaint.RoundedRect(r, 6f * s);
        using var brush = new SolidBrush(ReferenceEquals(item, DangerItem) ? DangerHoverBg : HoverBg);
        g.FillPath(brush, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var item = e.Item;
        bool isHint = item is ToolStripMenuItem mi &&
                      !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) &&
                      e.Text == mi.ShortcutKeyDisplayString;

        Color color;
        if (ReferenceEquals(item, HeaderItem))
            color = isHint ? HeaderStatusColor : Color.White;
        else if (!item.Enabled)
            color = DisabledColor;
        else if (isHint)
            color = HintColor;
        else
            color = TextColor;

        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, color, e.TextFormat);
    }

    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
    {
        // Draw as-is (no grey-out for the disabled header row).
        if (e.Image != null)
            e.Graphics.DrawImage(e.Image, e.ImageRectangle);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        float s = Scale(e.ToolStrip);
        int y = e.Item.Height / 2;
        using var pen = new Pen(Color.FromArgb(40, 255, 255, 255));
        e.Graphics.DrawLine(pen, 10f * s, y, e.Item.Width - 10f * s, y);
    }
}
