using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using RigControl.Core;
using Vortice.DirectInput;

namespace RigControl.ViewModels;

/// <summary>
/// Pantalla Dispositivos: abre todos los mandos en modo compartido y los lee a ~60 Hz en el hilo de la
/// interfaz (DirectInput es rápido y así no hay que sincronizar nada). Equivale a "RigProbe monitor".
/// </summary>
public sealed class MonitorViewModel : ObservableObject, IDisposable
{
    private const int MaxLog = 500;

    private readonly IDirectInput8 _di = DInput.DirectInput8Create();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = new();
    private DeviceMonitor? _monitor;
    private IntPtr _window;
    private DeviceViewModel? _selected;
    private string _status = "";
    private bool _paused;
    private bool _editingNames;

    public MonitorViewModel() => _timer.Tick += (_, _) => Tick();

    public ObservableCollection<DeviceViewModel> Devices { get; } = [];
    public ObservableCollection<string> Log { get; } = [];

    public DeviceViewModel? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value)) value?.EnsurePhoto(); }
    }

    /// <summary>Vuelve a leer la foto del mando elegido (tras cambiarla en «Fotos de los mandos»).</summary>
    public void ReloadPhoto() => Selected?.EnsurePhoto(force: true);
    public string Status { get => _status; private set => Set(ref _status, value); }

    /// <summary>
    /// Modo «Editar nombres»: un campo por eje, hat y botón. Pulsar un control de un mando lo elige y lleva a su campo.
    /// </summary>
    public bool EditingNames { get => _editingNames; set => Set(ref _editingNames, value); }

    /// <summary>Al editar nombres: hay que llevar el foco al campo de esta entrada (del mando elegido).</summary>
    public event Action<InputViewModel>? FocusInput;

    /// <summary>Con el registro en pausa se siguen viendo los mandos, pero no se anotan cambios.</summary>
    public bool Paused { get => _paused; set => Set(ref _paused, value); }

    /// <param name="window">Ventana principal, para el nivel cooperativo de DirectInput.</param>
    public void Start(IntPtr window)
    {
        _window = window;
        Reopen();
    }

    /// <summary>Cierra y vuelve a abrir todos los mandos (p. ej. tras conectar uno nuevo).</summary>
    public void Reopen()
    {
        _timer.Stop();
        _monitor?.Dispose();

        var previous = Selected?.Key;
        Devices.Clear();

        _monitor = DeviceMonitor.Open(_di, _window);
        var catalog = DeviceCatalog.Load();
        foreach (var d in _monitor.Devices)
        {
            var vm = new DeviceViewModel(d, catalog.Find(d.Key));
            vm.InputTouched += OnInputTouched;
            Devices.Add(vm);
        }
        Selected = Devices.FirstOrDefault(d => d.Key == previous) ?? Devices.FirstOrDefault();

        Status = $"{Devices.Count} dispositivo(s) abiertos en modo compartido a ~60 Hz." +
                 (_monitor.OpenErrors.Count == 0 ? "" : $"  No se pudieron abrir: {string.Join("; ", _monitor.OpenErrors)}");
        AddLog($"---- {Devices.Count} dispositivo(s) abiertos ----");

        _clock.Restart();
        _timer.Start();
    }

    public void ClearLog() => Log.Clear();

    /// <summary>Pantalla oculta: deja de leer (los dispositivos siguen abiertos). Visible otra vez: sigue.</summary>
    public void SetVisible(bool visible)
    {
        if (_monitor is null) return;
        if (visible) _timer.Start();
        else _timer.Stop();
    }

    public void Dispose()
    {
        _timer.Stop();
        _monitor?.Dispose();
        _di.Dispose();
    }

    private void Tick()
    {
        if (_monitor is null) return;
        _monitor.Poll();

        var now = _clock.ElapsedMilliseconds;
        // Primer segundo: DirectInput da ceros hasta que llega el estado real; solo se fija la base.
        var log = now >= 1000 && !Paused;
        foreach (var d in Devices) d.Update(now, log, AddLog);
    }

    private void OnInputTouched(DeviceViewModel device, InputViewModel input)
    {
        if (!EditingNames) return;
        Selected = device;
        FocusInput?.Invoke(input);
    }

    private void AddLog(string text)
    {
        Log.Insert(0, $"{DateTime.Now:HH:mm:ss.fff}  {text}");
        if (Log.Count > MaxLog) Log.RemoveAt(Log.Count - 1);
    }
}
