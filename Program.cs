namespace GaomonAnnotator;

internal static class Program
{
    private const string AppTitle = "高漫 M5 批注";

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--check", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            RunCheck(args.Contains("--self-test", StringComparer.OrdinalIgnoreCase));
            return;
        }

        using var singleInstance = new Mutex(true, "GaomonAnnotator_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("已经在运行了（可按 Ctrl+Alt+Q 退出）。", AppTitle,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var settings = AppSettings.Load();
        using var canvas = new CanvasForm();
        canvas.ApplySettings(settings);
        using var toolbar = new ToolbarForm(canvas, settings);
        // Owned by the canvas => Windows always keeps the toolbar above the full-screen canvas.
        toolbar.Owner = canvas;

        canvas.ToolbarHandle = toolbar.Handle;
        canvas.IsPointOverToolbar = toolbar.ContainsScreenPoint;
        canvas.RaiseOverlays = toolbar.RaiseToTop;
        canvas.PenOverlayInput = toolbar.HandlePenInput;
        canvas.PenOverlayLeave = toolbar.PenLeft;

        using var tray = new TrayController(canvas, toolbar);

        canvas.ExitRequested += () =>
        {
            canvas.CaptureSettings(settings);
            settings.Save();
            tray.Hide();
            Application.ExitThread();
        };

        canvas.Show();
        toolbar.Show();
        NativeMethods.SetWindowPos(toolbar.Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        tray.UpdateIcon();

        if (!canvas.Wintab.IsInitialized)
        {
            tray.ShowBalloon(3000, "未检测到数位板",
                $"{canvas.Wintab.DeviceName}。现在可以先用鼠标批注。", ToolTipIcon.Warning);
        }
        else if (!GaomonWhitelist.IsWhitelisted(out _))
        {
            tray.ShowBalloon(4000, "原生压感未启用",
                "右键托盘图标，选择“启用原生压感”即可。", ToolTipIcon.Info);
        }

        Application.Run();
    }

    private static void RunCheck(bool selfTest)
    {
        ApplicationConfiguration.Initialize();
        using var testCanvas = new CanvasForm();
        testCanvas.Show();
        bool wl = GaomonWhitelist.IsWhitelisted(out string wlMsg);
        var vs = SystemInformation.VirtualScreen;
        Console.WriteLine($"WintabInitialized={testCanvas.Wintab.IsInitialized}");
        Console.WriteLine($"DeviceName={testCanvas.Wintab.DeviceName}");
        Console.WriteLine($"MaxPressure={testCanvas.Wintab.MaxPressure}");
        Console.WriteLine($"VirtualScreen={vs.Left},{vs.Top},{vs.Width}x{vs.Height}");
        Console.WriteLine($"GlobalExitHotkeyRegistered={testCanvas.GlobalExitHotkeyRegistered}");
        Console.WriteLine($"Whitelisted={wl} ({wlMsg})");
        if (selfTest)
            Console.WriteLine($"SelfTest={testCanvas.RunSelfTest()}");
    }
}
