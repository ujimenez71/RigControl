using System.Collections.Concurrent;
using System.Text.Json;

namespace RigControl.Core.Sheets;

/// <summary>
/// Mantiene al día la hoja (HTML) de un perfil: vigila el perfil, los controles de DCS (Config\Input), las fotos y
/// devices.json, y la rehace al cambiar algo. La página abierta en el navegador se recarga sola (ver ProfileSheet.LiveScript).
/// Si el perfil queda a medias o con errores, se conserva la última hoja buena.
/// </summary>
public sealed class SheetWatcher : IDisposable
{
    private static readonly ConcurrentDictionary<string, SheetWatcher> Active = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _timer;
    private readonly Action _update;
    private readonly int _delayMs;
    private volatile bool _disposed;

    /// <summary>Vigila la hoja de este perfil hasta que se cierre el programa (llamarlo otra vez no hace nada).</summary>
    public static void Watch(string profilePath) =>
        Active.GetOrAdd(Path.GetFullPath(profilePath), p => new SheetWatcher(p, () => ProfileSheet.WriteHtml(p), ProfileSheet.FindDcsInput()));

    /// <param name="delayMs">Espera desde el último aviso: los programas guardan en varios pasos y DCS, varios archivos seguidos.</param>
    public SheetWatcher(string profilePath, Action update, string? dcsInput, int delayMs = 700)
    {
        _update = update;
        _delayMs = delayMs;
        _timer = new Timer(_ => Update(profilePath));
        Add(Path.GetDirectoryName(Path.GetFullPath(profilePath)), Path.GetFileName(profilePath));
        Add(dcsInput, "*.lua", recursive: true);
        Add(DeviceLayout.Dir, "*");
        Add(Path.GetDirectoryName(DeviceCatalog.DefaultPath), Path.GetFileName(DeviceCatalog.DefaultPath));
    }

    private void Add(string? dir, string filter, bool recursive = false)
    {
        if (dir is null || !Directory.Exists(dir)) return;
        var w = new FileSystemWatcher(dir, filter) { IncludeSubdirectories = recursive };
        w.Changed += (_, _) => Schedule();
        w.Created += (_, _) => Schedule();
        w.Deleted += (_, _) => Schedule();
        w.Renamed += (_, _) => Schedule();
        w.Error += (_, _) => Schedule(); // avisos perdidos: rehacerla por si acaso
        w.EnableRaisingEvents = true;
        _watchers.Add(w);
    }

    private void Schedule()
    {
        if (_disposed) return;
        try { _timer.Change(_delayMs, Timeout.Infinite); } catch (ObjectDisposedException) { }
    }

    private void Update(string profilePath)
    {
        if (_disposed || !File.Exists(profilePath)) return;
        try { _update(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            Log.Warning($"Hoja de mandos de {Path.GetFileName(profilePath)} sin actualizar: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var w in _watchers) w.Dispose();
        _timer.Dispose();
    }
}
