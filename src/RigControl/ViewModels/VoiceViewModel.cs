using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using RigControl.Core.Bindings;
using RigControl.Core.Voice;

namespace RigControl.ViewModels;

/// <summary>Un perfil con órdenes de voz y su nombre en VoiceAttack.</summary>
public sealed record VoiceProfileItem(string Name, string File, string VoiceAttackName, IReadOnlyList<VoiceReport> Commands)
{
    public string CountText => Commands.Count == 1 ? "1 orden" : $"{Commands.Count} órdenes";
}

/// <summary>
/// Pantalla Voz: comprueba que VoiceAttack está listo, le instala el complemento y los perfiles de voz (salen de
/// "voice" en los perfiles de RigControl) y lo añade a los hangares. Las órdenes se editan en Perfiles.
/// </summary>
public sealed class VoiceViewModel : ObservableObject
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private VoiceAttackInstall? _install;
    private bool _refreshing;
    private bool _isBusy;
    private string _message = "";
    private string _profilesKey = "";
    private VoiceProfileItem? _selected;

    public VoiceViewModel() => _timer.Tick += async (_, _) => await RefreshAsync();

    public ObservableCollection<VoiceCheck> Checks { get; } = [];
    public ObservableCollection<VoiceProfileItem> Profiles { get; } = [];

    public VoiceProfileItem? Selected { get => _selected; set { if (Set(ref _selected, value)) Raise(nameof(HasSelected)); } }
    public bool HasSelected => _selected is not null;
    public bool NoProfiles => Profiles.Count == 0;

    public string Message { get => _message; private set => Set(ref _message, value); }
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) Raise(nameof(CanInstall)); } }
    public bool CanInstall => !_isBusy && _install is { Supported: true } && Profiles.Count > 0;
    public bool CanAddToHangars => _install is not null;

    /// <summary>Ruta de VoiceAttack.exe, para el paso de los hangares.</summary>
    public string? Exe => _install?.Exe;

    public string StagingDir => VoiceAttackInstall.StagingDir;

    public void SetVisible(bool visible)
    {
        if (visible) { _timer.Start(); _ = RefreshAsync(); }
        else _timer.Stop();
    }

    /// <summary>Fuera del hilo de la interfaz: registro, procesos y lectura de todos los perfiles.</summary>
    public async Task RefreshAsync()
    {
        if (_refreshing || _isBusy) return;
        _refreshing = true;
        try
        {
            var (install, checks, profiles) = await Task.Run(() =>
            {
                var va = VoiceAttackInstall.Find();
                var list = VoiceAttackInstall.ProfilesWithVoice();
                var found = VoiceAttackInstall.Check(va, VoiceAttackInstall.ReadOptions(), VoiceAttackInstall.IsRunning(), list.Count,
                                                     VoiceAttackInstall.HasSpanishRecognizer());
                var items = list.Select(p => new VoiceProfileItem(p.Name, Path.GetFileName(p.SourcePath)!, VapFile.Title(p.Name),
                    ProfileInspector.Inspect(p.SourcePath!).Voice)).ToList();
                return (va, found, items);
            });
            _install = install;
            if (!Checks.SequenceEqual(checks))
            {
                Checks.Clear();
                foreach (var c in checks) Checks.Add(c);
            }
            // Solo si cambia algo: si no, se perdería el perfil elegido y la posición de la lista cada 2 s.
            var key = string.Join("\n", profiles.Select(p => p.File + p.Name + string.Join("|", p.Commands)));
            if (key != _profilesKey)
            {
                _profilesKey = key;
                var file = Selected?.File;
                Profiles.Clear();
                foreach (var p in profiles) Profiles.Add(p);
                Selected = Profiles.FirstOrDefault(p => p.File == file) ?? Profiles.FirstOrDefault();
                Raise(nameof(NoProfiles));
            }
            Raise(nameof(CanInstall));
            Raise(nameof(CanAddToHangars));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Message = $"No se ha podido comprobar VoiceAttack: {ex.Message}";
        }
        finally { _refreshing = false; }
    }

    public async Task InstallAsync()
    {
        if (!CanInstall || _install is not { } va) return;
        IsBusy = true;
        Message = "Instalando… (Windows pedirá permiso para copiar en la carpeta de VoiceAttack)";
        try
        {
            var error = await Task.Run(() => va.Install(VoiceAttackInstall.ProfilesWithVoice()));
            Message = error is not null ? $"No se ha instalado. {error}"
                : VoiceAttackInstall.IsRunning() ? "Copiado. Cierra y vuelve a abrir VoiceAttack: importa los perfiles al arrancar."
                : "Copiado. Abre VoiceAttack: importa los perfiles al arrancar.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Message = $"No se ha instalado. {ex.Message}";
        }
        finally { IsBusy = false; }
        await RefreshAsync();
    }

    public void ShowHangarResult(string text) => Message = text;
}
