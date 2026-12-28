using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace RigControl;

public partial class App : Application
{
    /// <summary>Una sola instancia por sesión de Windows (dos a la vez pelearían por los mandos, el ICP y los LEDs).</summary>
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Relanzada como administrador solo para copiar el complemento de VoiceAttack: copia y sale, sin ventana.
        // Va antes del control de instancia única: se lanza con la app normal ya abierta.
        if (Core.Voice.VoiceAttackInstall.RunElevated(e.Args) is { } code)
            Environment.Exit(code);

        _single = new Mutex(true, @"Local\RigControl.UnaSolaInstancia", out bool first);
        if (!first)
        {
            BringExistingToFront();
            _single.Dispose();
            _single = null;
            Environment.Exit(0);
        }
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_single is not null)
        {
            try { _single.ReleaseMutex(); } catch (ApplicationException) { }
            _single.Dispose();
        }
        base.OnExit(e);
    }

    /// <summary>Trae al frente la ventana de la instancia que ya está abierta (si es posible).</summary>
    private static void BringExistingToFront()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName(me.ProcessName))
            {
                using (p)
                {
                    if (p.Id == me.Id || p.MainWindowHandle == IntPtr.Zero) continue;
                    if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9); // SW_RESTORE
                    SetForegroundWindow(p.MainWindowHandle);
                    return;
                }
            }
        }
        catch { /* solo es un detalle de comodidad */ }
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
}
