using System.Windows;

namespace RigControl;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Relanzada como administrador solo para copiar el complemento de VoiceAttack: copia y sale, sin ventana.
        if (Core.Voice.VoiceAttackInstall.RunElevated(e.Args) is { } code)
            Environment.Exit(code);
        base.OnStartup(e);
    }
}
