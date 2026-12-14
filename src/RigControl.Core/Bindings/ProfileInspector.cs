namespace RigControl.Core.Bindings;

/// <summary>Un dispositivo del perfil, cruzado con el catálogo y con lo que hay conectado.</summary>
public sealed record DeviceReport(string Alias, string Key, string? CatalogName, bool? Connected);

/// <summary>Una fila de la tabla de bindings, ya en texto. Description = "desc" del perfil o la automática.</summary>
/// InputText = entradas con su nombre del catálogo ("Yoke Alpha · ALT ON"); Trigger = lo del JSON.
public sealed record BindingReport(int Number, string Trigger, string Gesture, string Condition, string Action,
                                   string Description, bool CustomDescription, string Kind, int RepeatMs,
                                   string InputText = "", string GestureText = "", string KindHelp = "");

/// <summary>Una orden de voz: frases, condición, acción ("" si solo contesta), descripción y respuesta.</summary>
public sealed record VoiceReport(int Number, string Say, int Phrases, string Condition, string Action, string Description, string Reply);

/// <summary>Una regla de luz del Bravo.</summary>
public sealed record LightReport(string Light, string Rule);

/// <summary>
/// Resultado de revisar un perfil (lo mismo que "check", pero devuelto en vez de escrito en el log):
/// para la pantalla Perfiles. Nunca lanza: los errores van en <see cref="Errors"/>.
/// </summary>
public sealed class ProfileReport
{
    public required string Path { get; init; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Name { get; init; } = "";
    public string[] Aircraft { get; init; } = [];
    public SimKind Sim { get; init; }
    public string Notes { get; init; } = "";
    public string SimName => AutoProfileSource.SimLabel(Sim);
    /// <summary>Para ordenar los grupos: MSFS, DCS, general.</summary>
    public int SimOrder => Sim switch { SimKind.Msfs => 0, SimKind.Dcs => 1, SimKind.Il2 => 2, _ => 3 };
    public List<string> Errors { get; } = [];
    public List<Finding> Findings { get; } = [];
    public List<DeviceReport> Devices { get; } = [];
    public List<BindingReport> Bindings { get; } = [];
    public List<LightReport> Lights { get; } = [];
    public List<VoiceReport> Voice { get; } = [];

    /// <summary>Se puede usar: compila y no tiene duplicados (lo mismo que acepta "run").</summary>
    public bool Ok => Errors.Count == 0 && !Findings.Any(f => f.Severity == Severity.Error);
}

public static class ProfileInspector
{
    /// <param name="connectedKeys">Claves de los dispositivos conectados ahora (null = no se sabe).</param>
    public static ProfileReport Inspect(string path, DeviceCatalog? catalog = null, ISet<string>? connectedKeys = null)
    {
        ProfileFile file;
        try
        {
            file = ProfileFile.Load(path);
        }
        catch (Exception ex)
        {
            var bad = new ProfileReport { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path) };
            bad.Errors.Add(ex is System.Text.Json.JsonException ? $"JSON no válido: {ex.Message}" : ex.Message);
            return bad;
        }

        return Inspect(file, path, catalog, connectedKeys);
    }

    /// <summary>Revisa un perfil en memoria (el editor de la app, antes de guardarlo).</summary>
    public static ProfileReport Inspect(ProfileFile file, string path, DeviceCatalog? catalog = null,
                                        ISet<string>? connectedKeys = null)
    {
        var (profile, errors) = ProfileCompiler.Compile(file);
        var report = new ProfileReport
        {
            Path = path,
            Name = string.IsNullOrWhiteSpace(file.Name) ? System.IO.Path.GetFileNameWithoutExtension(path) : file.Name,
            Aircraft = [.. file.Aircraft],
            Sim = ProfileCompiler.ResolveSim(file, out _), // el error, si lo hay, ya viene en errors
            Notes = file.Notes ?? "",
        };
        report.Errors.AddRange(errors);

        // Los dispositivos se muestran aunque el perfil tenga errores (vienen del JSON tal cual).
        var entries = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (alias, key) in file.Devices)
        {
            // "VID:PID" en el perfil encaja con "VID:PID:serial" del catálogo o de lo conectado.
            var k0 = key.Trim();
            bool Same(string k) => k.Equals(k0, StringComparison.OrdinalIgnoreCase)
                                   || k.StartsWith(k0 + ":", StringComparison.OrdinalIgnoreCase);
            var entry = catalog?.Devices.FirstOrDefault(d => Same(d.Key));
            if (entry is not null) entries[alias] = entry;
            bool? connected = connectedKeys is null ? null : connectedKeys.Any(Same);
            report.Devices.Add(new DeviceReport(alias, key, entry is null ? null : $"{entry.Alias} ({entry.ProductName})", connected));
        }

        if (profile is null) return report;

        report.Findings.AddRange(ConflictGuard.Check(profile));

        // "yoke:b13" -> "Yoke Alpha · ALT ON" (o "Yoke Alpha · b13" si la entrada no tiene nombre).
        var labels = profile.InputNames.Select(n => InputLabel(n, entries)).ToArray();
        string Labelled(string text)
        {
            // Las condiciones usan los mismos nombres "alias:parte": se sustituyen, los largos primero.
            foreach (var i in Enumerable.Range(0, labels.Length).OrderByDescending(i => profile.InputNames[i].Length))
                text = text.Replace(profile.InputNames[i], labels[i], StringComparison.OrdinalIgnoreCase);
            return text;
        }

        // Perfil de DCS: descripciones de las acciones D: con las definiciones de DCS-BIOS de su avión.
        var dcsAircraft = profile.Sim == SimKind.Dcs ? profile.Aircraft.FirstOrDefault(a => a.StartsWith("dcs:")) : null;
        var dcsControls = dcsAircraft is null ? null : DcsBiosCatalog.ForAircraft(dcsAircraft);

        foreach (var b in profile.Bindings)
            report.Bindings.Add(new BindingReport(b.Number, b.Trigger, b.Gesture.ToString().ToLowerInvariant(),
                b.When is null ? "" : Labelled(b.When.Describe()), b.Action,
                b.Description ?? ActionDescriber.Describe(b, dcsControls), b.Description is not null,
                KindName(b.Output.Kind), b.RepeatMs,
                string.Join("  >  ", b.Inputs.Select(i => labels[i])), GestureName(b.Gesture), KindHelp(b.Output.Kind)));
        foreach (var r in profile.Lights)
            report.Lights.Add(new LightReport(r.Name, r.Text));
        foreach (var v in profile.Voice)
            report.Voice.Add(new VoiceReport(v.Number, v.Key, v.Phrases.Length, v.Binding.When is null ? "" : Labelled(v.Binding.When.Describe()),
                v.HasAction ? v.Binding.Action : "",
                v.Binding.Description ?? (v.HasAction ? ActionDescriber.Describe(v.Binding, dcsControls) : "Solo contesta"), v.Reply?.Source ?? ""));
        return report;
    }

    private static string InputLabel(string name, Dictionary<string, CatalogEntry> entries)
    {
        var colon = name.IndexOf(':');
        var alias = name[..colon];
        var part = name[(colon + 1)..];
        if (!entries.TryGetValue(alias, out var entry)) return name;
        return $"{entry.Alias} · {entry.InputLabel(part) ?? part}";
    }

    public static string GestureName(Gesture g) => g switch
    {
        Gesture.Press => "al pulsar",
        Gesture.Release => "al soltar",
        Gesture.Short => "pulsación corta",
        Gesture.Long => "pulsación larga",
        Gesture.Hold => "mientras se mantiene",
        Gesture.Double => "doble toque",
        _ => "secuencia",
    };

    public static string KindName(ActionKind kind) => kind switch
    {
        ActionKind.SimEvent => "MSFS (evento general)",
        ActionKind.InputEvent => "MSFS (cabina del avión)",
        ActionKind.LVar => "MSFS (variable del avión)",
        ActionKind.AVar => "MSFS (variable de simulación)",
        ActionKind.Key => "Teclado",
        ActionKind.DcsBios => "DCS (cabina)",
        ActionKind.Listen => "VoiceAttack",
        ActionKind.Macro => "Varias acciones",
        _ => "Nada (solo registro)",
    };

    /// <summary>Explicación para la ayuda emergente de la columna "Se envía a".</summary>
    public static string KindHelp(ActionKind kind) => kind switch
    {
        ActionKind.SimEvent => "K: evento de MSFS válido para cualquier avión (p. ej. trim, tren, autopiloto).",
        ActionKind.InputEvent => "B: control de la cabina del avión cargado (interruptores, botones, mandos).",
        ActionKind.LVar => "L: variable local del avión; la usan aviones con sistemas propios.",
        ActionKind.AVar => "A: variable de simulación de MSFS (solo las que el SDK marca como modificables).",
        ActionKind.Key => "key: simula una tecla en la ventana que tiene el foco.",
        ActionKind.DcsBios => "D: control de la cabina de DCS a través de DCS-BIOS.",
        ActionKind.Listen => "voz:escuchar: VoiceAttack escucha mientras mantienes el botón (o alterna, con los demás gestos).",
        ActionKind.Macro => "Una lista de acciones que se envían en orden, con pausas entre ellas.",
        _ => "Sin prefijo: no se envía nada, solo aparece en el registro.",
    };
}
