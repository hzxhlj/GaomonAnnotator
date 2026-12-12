using System.Runtime.InteropServices;

namespace GaomonAnnotator;

internal static class WintabNative
{
    public const uint WTI_INTERFACE = 1;
    public const uint WTI_DEFCONTEXT = 3;
    public const uint WTI_DEFSYSCTX = 4;
    public const uint WTI_DEVICES = 100;
    public const uint WTI_CURSORS = 200;

    public const uint IFC_WINTABID = 1;
    public const uint IFC_NDEVICES = 4;

    public const uint DVC_NAME = 1;
    public const uint DVC_X = 12;
    public const uint DVC_Y = 13;
    public const uint DVC_NPRESSURE = 15;

    public const uint CSR_NAME = 1;

    public const uint CXO_SYSTEM = 0x0001;
    public const uint CXO_PEN = 0x0002;
    public const uint CXO_MESSAGES = 0x0004;
    public const uint CXO_MARGIN = 0x0008;
    public const uint CXO_CSRMESSAGES = 0x0040;

    public const uint TPS_PROXIMITY = 0x0001;
    public const uint TPS_QUEUE_ERR = 0x0002;
    public const uint TPS_MARGIN = 0x0004;
    public const uint TPS_GRAB = 0x0008;
    public const uint TPS_INVERT = 0x0010;

    public const uint PK_STATUS = 0x0002;
    public const uint PK_TIME = 0x0004;
    public const uint PK_CHANGED = 0x0008;
    public const uint PK_SERIAL_NUMBER = 0x0010;
    public const uint PK_CURSOR = 0x0020;
    public const uint PK_BUTTONS = 0x0040;
    public const uint PK_X = 0x0080;
    public const uint PK_Y = 0x0100;
    public const uint PK_NORMAL_PRESSURE = 0x0400;

    public const uint PACKET_DATA_MASK =
        PK_STATUS | PK_TIME | PK_CHANGED | PK_SERIAL_NUMBER |
        PK_CURSOR | PK_BUTTONS | PK_X | PK_Y | PK_NORMAL_PRESSURE;

    public const int WT_DEFBASE = 0x7FF0;
    public const int WT_PACKET = WT_DEFBASE + 0;
    public const int WT_CTXOPEN = WT_DEFBASE + 1;
    public const int WT_CTXCLOSE = WT_DEFBASE + 2;
    public const int WT_CTXUPDATE = WT_DEFBASE + 3;
    public const int WT_CTXOVERLAP = WT_DEFBASE + 4;
    public const int WT_PROXIMITY = WT_DEFBASE + 5;
    public const int WT_INFOCHANGE = WT_DEFBASE + 6;
    public const int WT_CSRCHANGE = WT_DEFBASE + 7;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct LOGCONTEXTW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 40)]
        public string lcName;
        public uint lcOptions;
        public uint lcStatus;
        public uint lcLocks;
        public uint lcMsgBase;
        public uint lcDevice;
        public uint lcPktRate;
        public uint lcPktData;
        public uint lcPktMode;
        public uint lcMoveMask;
        public uint lcBtnDnMask;
        public uint lcBtnUpMask;
        public int lcInOrgX;
        public int lcInOrgY;
        public int lcInOrgZ;
        public int lcInExtX;
        public int lcInExtY;
        public int lcInExtZ;
        public int lcOutOrgX;
        public int lcOutOrgY;
        public int lcOutOrgZ;
        public int lcOutExtX;
        public int lcOutExtY;
        public int lcOutExtZ;
        public uint lcSensX;
        public uint lcSensY;
        public uint lcSensZ;
        public int lcSysMode;
        public int lcSysOrgX;
        public int lcSysOrgY;
        public int lcSysExtX;
        public int lcSysExtY;
        public uint lcSysSensX;
        public uint lcSysSensY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AXIS
    {
        public int axMin;
        public int axMax;
        public uint axUnits;
        public uint axResolution;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WintabPacket
    {
        public uint pkStatus;
        public uint pkTime;
        public uint pkChanged;
        public uint pkSerialNumber;
        public uint pkCursor;
        public uint pkButtons;
        public int pkX;
        public int pkY;
        public uint pkNormalPressure;
    }

    [DllImport("Wintab32.dll", CharSet = CharSet.Unicode)]
    public static extern uint WTInfoW(uint wCategory, uint nIndex, IntPtr lpOutput);

    [DllImport("Wintab32.dll", CharSet = CharSet.Unicode)]
    public static extern uint WTInfoW(uint wCategory, uint nIndex, ref LOGCONTEXTW lpOutput);

    [DllImport("Wintab32.dll", CharSet = CharSet.Unicode)]
    public static extern uint WTInfoW(uint wCategory, uint nIndex, ref AXIS lpOutput);

    [DllImport("Wintab32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr WTOpenW(IntPtr hWnd, ref LOGCONTEXTW lpLogCtx, [MarshalAs(UnmanagedType.Bool)] bool fEnable);

    [DllImport("Wintab32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTGetW(IntPtr hCtx, ref LOGCONTEXTW lpLogCtx);

    [DllImport("Wintab32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTQueuePacketsEx(IntPtr hCtx, out uint lpOld, out uint lpNew);

    [DllImport("Wintab32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTClose(IntPtr hCtx);

    [DllImport("Wintab32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTEnable(IntPtr hCtx, [MarshalAs(UnmanagedType.Bool)] bool fEnable);

    [DllImport("Wintab32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTOverlap(IntPtr hCtx, [MarshalAs(UnmanagedType.Bool)] bool fToTop);

    [DllImport("Wintab32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool WTQueueSizeSet(IntPtr hCtx, int nPkts);

    [DllImport("Wintab32.dll")]
    public static extern int WTPacketsGet(IntPtr hCtx, int cMaxPkts, [Out] WintabPacket[] lpPkts);
}

internal readonly record struct TabletPacketEventArgs(
    float ScreenX,
    float ScreenY,
    float Pressure,
    uint RawPressure,
    uint MaxPressure,
    uint Buttons,
    uint CursorId,
    bool IsEraser,
    bool InProximity,
    uint StatusFlags);

internal sealed class WintabManager : IDisposable
{
    private IntPtr _hCtx;
    private readonly WintabNative.WintabPacket[] _packetBuffer = new WintabNative.WintabPacket[64];

    private int _inOrgX;
    private int _inOrgY;
    private int _inExtX = 50800;
    private int _inExtY = 31750;

    private int _sysOrgX;
    private int _sysOrgY;
    private int _sysExtX = 1920;
    private int _sysExtY = 1080;

    private bool _yOrientationCalibrated;
    private int _lastCalibPkY;
    private int _lastCalibCurY;
    private bool _hasCalibAnchor;

    public bool IsInitialized { get; private set; }
    public bool IsPenInProximity { get; private set; }
    public uint MaxPressure { get; private set; } = 8191;
    public string DeviceName { get; private set; } = "未检测到 Wintab 设备";
    public bool InvertY { get; private set; } = true; // bottom-up by default, auto-calibrated from hover movement
    public long LastPacketTickMs { get; private set; }

    public event Action<bool>? ProximityChanged;
    public event Action<TabletPacketEventArgs>? PacketReceived;

    public bool Initialize(IntPtr hWnd)
    {
        Shutdown();

        try
        {
            var lc = new WintabNative.LOGCONTEXTW();
            uint bytes = WintabNative.WTInfoW(WintabNative.WTI_DEFSYSCTX, 0, ref lc);
            if (bytes == 0)
            {
                bytes = WintabNative.WTInfoW(WintabNative.WTI_DEFCONTEXT, 0, ref lc);
                if (bytes == 0)
                {
                    DeviceName = "Wintab 上下文不可用";
                    return false;
                }
            }

            DeviceName = ReadUnicodeInfo(WintabNative.WTI_DEVICES, WintabNative.DVC_NAME) ?? "Gaomon Tablet";

            var axisX = new WintabNative.AXIS();
            var axisY = new WintabNative.AXIS();
            var axisP = new WintabNative.AXIS();

            if (WintabNative.WTInfoW(WintabNative.WTI_DEVICES, WintabNative.DVC_X, ref axisX) > 0 && axisX.axMax > axisX.axMin)
            {
                if (lc.lcInExtX <= 0)
                {
                    lc.lcInOrgX = axisX.axMin;
                    lc.lcInExtX = axisX.axMax - axisX.axMin;
                }
            }
            if (WintabNative.WTInfoW(WintabNative.WTI_DEVICES, WintabNative.DVC_Y, ref axisY) > 0 && axisY.axMax > axisY.axMin)
            {
                if (lc.lcInExtY <= 0)
                {
                    lc.lcInOrgY = axisY.axMin;
                    lc.lcInExtY = axisY.axMax - axisY.axMin;
                }
            }
            if (WintabNative.WTInfoW(WintabNative.WTI_DEVICES, WintabNative.DVC_NPRESSURE, ref axisP) > 0 && axisP.axMax > 0)
            {
                MaxPressure = (uint)axisP.axMax;
            }

            _inOrgX = lc.lcInOrgX;
            _inOrgY = lc.lcInOrgY;
            _inExtX = lc.lcInExtX > 0 ? lc.lcInExtX : 50800;
            _inExtY = lc.lcInExtY > 0 ? lc.lcInExtY : 31750;

            var vs = SystemInformation.VirtualScreen;
            // Wintab lcSysExt may be reported in DPI-unaware logical coordinates (e.g. 1536x864 on 1920x1080 @ 125%).
            // In our PerMonitorV2 process, VirtualScreen / PrimaryScreen are physical pixels.
            if (Screen.AllScreens.Length == 1)
            {
                var primary = Screen.PrimaryScreen?.Bounds ?? vs;
                _sysOrgX = primary.Left;
                _sysOrgY = primary.Top;
                _sysExtX = primary.Width;
                _sysExtY = primary.Height;
            }
            else if (lc.lcSysExtX > 0 && lc.lcSysExtY > 0 &&
                     Math.Abs(lc.lcSysExtX - vs.Width) <= 2 && Math.Abs(lc.lcSysExtY - vs.Height) <= 2)
            {
                _sysOrgX = lc.lcSysOrgX;
                _sysOrgY = lc.lcSysOrgY;
                _sysExtX = lc.lcSysExtX;
                _sysExtY = lc.lcSysExtY;
            }
            else
            {
                _sysOrgX = vs.Left;
                _sysOrgY = vs.Top;
                _sysExtX = vs.Width;
                _sysExtY = vs.Height;
            }

            lc.lcName = "GaomonAnnotator";
            lc.lcOptions |= WintabNative.CXO_MESSAGES | WintabNative.CXO_CSRMESSAGES | WintabNative.CXO_SYSTEM | WintabNative.CXO_MARGIN;
            lc.lcMsgBase = WintabNative.WT_DEFBASE;
            lc.lcPktData = WintabNative.PACKET_DATA_MASK;
            lc.lcPktMode = 0; // Absolute mode for all fields
            lc.lcMoveMask = WintabNative.PACKET_DATA_MASK;
            lc.lcBtnDnMask = 0xFFFFFFFF;
            lc.lcBtnUpMask = 0xFFFFFFFF;

            // Keep raw tablet units in lcOut so we handle high-precision mapping + Y auto-calibration cleanly
            lc.lcOutOrgX = _inOrgX;
            lc.lcOutOrgY = _inOrgY;
            lc.lcOutExtX = _inExtX;
            lc.lcOutExtY = _inExtY;

            _hCtx = WintabNative.WTOpenW(hWnd, ref lc, true);
            if (_hCtx == IntPtr.Zero)
            {
                DeviceName = "WTOpenW 打开失败";
                return false;
            }

            WintabNative.WTQueueSizeSet(_hCtx, 128);
            WintabNative.WTOverlap(_hCtx, true);


            IsInitialized = true;
            return true;
        }
        catch (DllNotFoundException)
        {
            DeviceName = "未找到 Wintab32.dll";
            return false;
        }
        catch (Exception ex)
        {
            DeviceName = $"Wintab 初始化异常: {ex.Message}";
            return false;
        }
    }

    public void BringContextToTop()
    {
        if (_hCtx != IntPtr.Zero)
        {
            WintabNative.WTEnable(_hCtx, true);
            WintabNative.WTOverlap(_hCtx, true);
        }
    }

    public void ForceProximityOut()
    {
        IsPenInProximity = false;
    }

    public bool ProcessWindowMessage(ref Message m)
    {
        if (!IsInitialized || _hCtx == IntPtr.Zero)
            return false;

        switch (m.Msg)
        {
            case WintabNative.WT_PROXIMITY:
            {
                bool enteringContext = (m.LParam.ToInt64() & 0xFFFF) != 0;
                bool enteringHardware = ((m.LParam.ToInt64() >> 16) & 0xFFFF) != 0;
                bool inProx = enteringContext || enteringHardware;
                UpdateProximity(inProx);
                return true;
            }

            case WintabNative.WT_CTXOVERLAP:
                return true;

            case WintabNative.WT_PACKET:
            {
                DrainPackets();
                return true;
            }

            case WintabNative.WT_CSRCHANGE:
                return true;
            case WintabNative.WT_INFOCHANGE:
                return true;
        }

        return false;
    }

    public void PollPackets()
    {
        if (!IsInitialized || _hCtx == IntPtr.Zero)
            return;

        DrainPackets();
    }

    public void DrainPackets()
    {
        if (_hCtx == IntPtr.Zero)
            return;

        int count;
        while ((count = WintabNative.WTPacketsGet(_hCtx, _packetBuffer.Length, _packetBuffer)) > 0)
        {
            for (int i = 0; i < count; i++)
            {
                ref readonly var pkt = ref _packetBuffer[i];
                LastPacketTickMs = Environment.TickCount64;

                bool inProx = (pkt.pkStatus & WintabNative.TPS_PROXIMITY) != 0
                           || pkt.pkNormalPressure > 0
                           || (pkt.pkButtons & 0x01) != 0;
                // Some drivers omit TPS_PROXIMITY during hover; treat coordinate movement as in-proximity if not explicitly out
                if (inProx || ((pkt.pkChanged & (WintabNative.PK_X | WintabNative.PK_Y)) != 0 && !IsPenInProximity))
                {
                    if (!IsPenInProximity)
                        UpdateProximity(true);
                }

                // Auto-calibrate Y axis direction on steady hover movement using OS cursor position (CXO_SYSTEM)
                if (!_yOrientationCalibrated && count <= 2 && pkt.pkNormalPressure == 0 &&
                    NativeMethods.GetCursorPos(out var curPt))
                {
                    if (!_hasCalibAnchor)
                    {
                        _lastCalibPkY = pkt.pkY;
                        _lastCalibCurY = curPt.Y;
                        _hasCalibAnchor = true;
                    }
                    else
                    {
                        int dPkY = pkt.pkY - _lastCalibPkY;
                        int dCurY = curPt.Y - _lastCalibCurY;
                        if (Math.Abs(dCurY) >= 20 && Math.Abs(dPkY) >= 200)
                        {
                            // If dPkY and dCurY have opposite signs, pkY is bottom-up (InvertY = true)
                            InvertY = (long)dPkY * dCurY < 0;
                            _yOrientationCalibrated = true;
                        }
                    }
                }

                float normX = (pkt.pkX - _inOrgX) / (float)_inExtX;
                float normY = (pkt.pkY - _inOrgY) / (float)_inExtY;
                if (InvertY)
                {
                    normY = 1.0f - normY;
                }

                float sx = _sysOrgX + normX * _sysExtX;
                float sy = _sysOrgY + normY * _sysExtY;

                float pressure = MaxPressure > 0
                    ? Math.Clamp(pkt.pkNormalPressure / (float)MaxPressure, 0f, 1f)
                    : 0f;

                bool isEraser = pkt.pkCursor == 2 || (pkt.pkStatus & WintabNative.TPS_INVERT) != 0;

                PacketReceived?.Invoke(new TabletPacketEventArgs(
                    sx,
                    sy,
                    pressure,
                    pkt.pkNormalPressure,
                    MaxPressure,
                    pkt.pkButtons,
                    pkt.pkCursor,
                    isEraser,
                    IsPenInProximity || inProx,
                    pkt.pkStatus));
            }
        }
    }

    private void UpdateProximity(bool inProx)
    {
        if (IsPenInProximity == inProx)
            return;
        IsPenInProximity = inProx;
        ProximityChanged?.Invoke(inProx);
    }

    private static string? ReadUnicodeInfo(uint category, uint index)
    {
        IntPtr buf = Marshal.AllocHGlobal(512);
        try
        {
            for (int i = 0; i < 512; i++)
                Marshal.WriteByte(buf, i, 0);

            uint len = WintabNative.WTInfoW(category, index, buf);
            if (len == 0)
                return null;
            return Marshal.PtrToStringUni(buf)?.TrimEnd('\0');
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    public void Shutdown()
    {
        if (_hCtx != IntPtr.Zero)
        {
            WintabNative.WTClose(_hCtx);
            _hCtx = IntPtr.Zero;
        }
        IsInitialized = false;
        IsPenInProximity = false;
    }

    public void Dispose()
    {
        Shutdown();
    }
}
