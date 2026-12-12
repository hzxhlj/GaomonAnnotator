using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace GaomonAnnotator;

/// <summary>
/// Premultiplied 32bpp DIB backing a per-pixel-alpha layered window (toolbar, flyout).
/// Fully transparent pixels are click-through, so soft shadows never block the desktop.
/// </summary>
internal sealed class LayeredSurface : IDisposable
{
    private IntPtr _memDc;
    private IntPtr _hBitmap;
    private IntPtr _oldBitmap;
    private IntPtr _bits;
    private Bitmap? _bitmap;
    private Size _size;

    /// <summary>Paint in logical (96 DPI) units; <paramref name="scale"/> maps them to device pixels.</summary>
    public void Render(Form form, float scale, Action<Graphics> paint)
    {
        if (!form.IsHandleCreated || form.IsDisposed)
            return;

        int w = form.Width;
        int h = form.Height;
        if (w <= 0 || h <= 0 || !Ensure(w, h))
            return;

        using (var g = Graphics.FromImage(_bitmap!))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(scale, scale);
            paint(g);
        }

        Present(form.Handle, form.Left, form.Top, w, h);
    }

    private bool Ensure(int w, int h)
    {
        if (_bitmap != null && _size.Width == w && _size.Height == h)
            return true;

        Release();

        _memDc = NativeMethods.CreateCompatibleDC(IntPtr.Zero);
        if (_memDc == IntPtr.Zero)
            return false;

        var bmi = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0 // BI_RGB
        };

        _hBitmap = NativeMethods.CreateDIBSection(IntPtr.Zero, ref bmi, 0, out _bits, IntPtr.Zero, 0);
        if (_hBitmap == IntPtr.Zero || _bits == IntPtr.Zero)
        {
            Release();
            return false;
        }

        _oldBitmap = NativeMethods.SelectObject(_memDc, _hBitmap);
        _bitmap = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, _bits);
        _size = new Size(w, h);
        return true;
    }

    private void Present(IntPtr hwnd, int left, int top, int w, int h)
    {
        var dst = new NativeMethods.POINT { X = left, Y = top };
        var size = new NativeMethods.SIZE { cx = w, cy = h };
        var src = new NativeMethods.POINT { X = 0, Y = 0 };
        var blend = new NativeMethods.BLENDFUNCTION
        {
            BlendOp = NativeMethods.AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = NativeMethods.AC_SRC_ALPHA
        };

        NativeMethods.UpdateLayeredWindow(hwnd, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0,
            ref blend, (uint)NativeMethods.ULW_ALPHA);
    }

    private void Release()
    {
        _bitmap?.Dispose();
        _bitmap = null;
        _size = Size.Empty;

        if (_memDc != IntPtr.Zero)
        {
            if (_oldBitmap != IntPtr.Zero)
                NativeMethods.SelectObject(_memDc, _oldBitmap);
            NativeMethods.DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
            _oldBitmap = IntPtr.Zero;
        }
        if (_hBitmap != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_hBitmap);
            _hBitmap = IntPtr.Zero;
        }
        _bits = IntPtr.Zero;
    }

    public void Dispose() => Release();
}
