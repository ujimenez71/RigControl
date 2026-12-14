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

    // ------------------------------------------------------------ voz de las respuestas

    private VoiceSettings _voice = VoiceSettings.Load();
    private NaturalVoice? _speaker;
    private bool _isDownloading;
    private string _voiceMessage = "";

    public bool VoiceInstalled => PiperInstall.IsInstalled();
    public bool VoiceMissing => !VoiceInstalled;
    public bool CanDownload => !_isDownloading;

    public bool NaturalVoice { get => _voice.Natural; set => SaveVoice(_voice with { Natural = value }); }
    public bool WindowsVoice { get => !_voice.Natural; set => SaveVoice(_voice with { Natural = !value }); }
    public bool CanTestVoice => VoiceInstalled && _voice.Natural;

    /// <summary>En %, como se enseña.</summary>
    public double VoiceSpeed { get => Math.Round(_voice.Speed * 100); set => SaveVoice(_voice with { Speed = Math.Round(value) / 100 }); }
    public double VoiceVolume { get => _voice.Volume; set => SaveVoice(_voice with { Volume = (int)Math.Round(value) }); }

    public int MinConfidence => VapFile.MinConfidence;
    public int MaxConfidence => VapFile.MaxConfidence;

    /// <summary>Va dentro de los perfiles de VoiceAttack: no vale hasta reinstalarlos.</summary>
    public double Confidence
    {
        get => _voice.Confidence;
        set
        {
            var v = (int)Math.Round(value);
            if (v == _voice.Confidence) return;
            SaveVoice(_voice with { Confidence = v });
            Message = "Nivel mínimo cambiado: pulsa «Instalar en VoiceAttack» y reinicia VoiceAttack para que valga.";
        }
    }

    public string VoiceMessage { get => _voiceMessage; private set => Set(ref _voiceMessage, value); }

    private void SaveVoice(VoiceSettings value)
    {
        if (value == _voice) return;
        _voice = value;
        RaiseVoice();
        try { value.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { VoiceMessage = $"No se ha guardado: {ex.Message}"; }
    }

    private void RaiseVoice()
    {
        foreach (var p in new[] { nameof(VoiceInstalled), nameof(VoiceMissing), nameof(CanDownload), nameof(NaturalVoice), nameof(WindowsVoice),
                                  nameof(CanTestVoice), nameof(VoiceSpeed), nameof(VoiceVolume), nameof(Confidence) })
            Raise(p);
    }

    public void TestVoice()
    {
        VoiceMessage = "";
        _speaker ??= new NaturalVoice();
        var ui = Dispatcher.CurrentDispatcher;
        _speaker.Speak("Puertas cerradas. 60 bengalas y 30 de chaf.",
                       () => ui.BeginInvoke(() => VoiceMessage = "No se ha podido usar la voz natural: mira el registro de Ejecución."));
    }

    public async Task DownloadVoiceAsync()
    {
        if (_isDownloading) return;
        _isDownloading = true;
        RaiseVoice();
        try
        {
            await PiperInstall.InstallAsync(new Progress<double>(p => { if (_isDownloading) VoiceMessage = $"Descargando… {p:P0}"; }));
            VoiceMessage = "Descargada. Pulsa «Probar» para oírla.";
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            VoiceMessage = $"No se ha descargado. {ex.Message}";
        }
        finally { _isDownloading = false; }
        RaiseVoice();
    }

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
        if (visible)
        {
            _voice = VoiceSettings.Load(); // por si se ha tocado a mano
            RaiseVoice();
            _timer.Start();
            _ = RefreshAsync();
            return;
        }
        _timer.Stop();
        // La de «Probar» solo hace falta aquí: fuera de la pantalla no se deja Piper cargado (unos 100 MB).
        if (_speaker is { } s) { _speaker = null; _ = Task.Run(s.Dispose); }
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
