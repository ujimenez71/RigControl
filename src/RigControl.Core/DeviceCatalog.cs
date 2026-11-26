using System.Text.Json;

namespace RigControl.Core;

public sealed class CatalogEntry
{
    public required string Key { get; set; }
    public required string Alias { get; set; }
    public List<string> Tags { get; set; } = [];
    public required string ProductName { get; set; }
    public string Vid { get; set; } = "";
    public string Pid { get; set; } = "";
    public string? Serial { get; set; }
    public DateTime LastSeenUtc { get; set; }

    /// <summary>
    /// Nombres de las entradas para mostrar: "b13" -> "ALT ON", "hat1" (o "hat1.up"), ejes "x".."s1".
    /// Editable a mano; "catalog" solo los rellena si faltan.
    /// </summary>
    public Dictionary<string, string>? Inputs { get; set; }

    /// <summary>
    /// Nombre de una entrada ("b13", "hat1.up", "y>95") o null si no tiene. Hats: "hat1.up" o
    /// "hat1" + flecha. Zonas de eje: nombre del eje + la zona ("Palanca 1 >95 %").
    /// </summary>
    public string? InputLabel(string part)
    {
        if (Inputs is null) return null;
        part = part.ToLowerInvariant();
        if (Inputs.TryGetValue(part, out var exact)) return exact;

        var dot = part.IndexOf('.');
        if (part.StartsWith("hat") && dot > 0 && Inputs.TryGetValue(part[..dot], out var hat))
        {
            var arrow = part[(dot + 1)..] switch { "up" => "↑", "right" => "→", "down" => "↓", "left" => "←", var x => x };
            return $"{hat} {arrow}";
        }

        var op = part.IndexOfAny(['<', '>', '=']);
        if (op > 0 && Inputs.TryGetValue(part[..op], out var axis))
            return $"{axis} {part[op..]} %";
        return null;
    }

    /// <summary>
    /// Pone el nombre de una entrada ("b13", "hat1", "x"), o lo quita si viene vacío. Devuelve si cambió algo.
    /// </summary>
    public bool SetInputLabel(string part, string? name)
    {
        part = part.Trim().ToLowerInvariant();
        name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (name is null) return Inputs is not null && Inputs.Remove(part);
        Inputs ??= [];
        if (Inputs.TryGetValue(part, out var old) && old == name) return false;
        Inputs[part] = name;
        return true;
    }
}

/// <summary>
/// devices.json: nombres legibles y etiquetas de uso (jet / helo / ga) por dispositivo.
/// Los bindings de la fase 2 se referirán a la clave estable, nunca al InstanceGuid.
/// El archivo es editable a mano: los alias y etiquetas se conservan al volver a escanear.
/// </summary>
public sealed class DeviceCatalog
{
    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RigControl", "devices.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Sin escapar "·", flechas ni acentos: el archivo se edita a mano.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    // Valores iniciales para tu equipo, por VID:PID. Solo se aplican a dispositivos nuevos.
    private static readonly Dictionary<string, (string Alias, string[] Tags)> Defaults = new()
    {
        ["346E:1000"] = ("Moza AB9 + MH16", ["jet", "helo"]),
        ["4098:BD64"] = ("Throttle F-15EX", ["jet"]),
        ["4098:BEF0"] = ("Pedales WinWing", ["jet", "helo", "ga"]),
        ["4098:BEE1"] = ("MFD izquierdo", ["jet"]),
        ["4098:BEE2"] = ("MFD derecho", ["jet"]),
        ["4098:BF05"] = ("PTO 2", ["jet"]),
        ["4098:BF06"] = ("ICP", ["jet"]),
        ["3344:832E"] = ("Colectivo AH-64", ["helo"]),
        ["294B:1900"] = ("Yoke Alpha", ["ga"]),
        ["294B:1901"] = ("Bravo", ["ga"]),
    };

    // Nombres de entradas por VID:PID (mapeo verificado con "monitor"). Se copian al catálogo
    // cuando un dispositivo no tiene ninguno; después manda lo que haya en devices.json.
    private static readonly Dictionary<string, Dictionary<string, string>> DefaultInputs = new()
    {
        ["294B:1901"] = new()
        {
            ["b1"] = "HDG", ["b2"] = "NAV", ["b3"] = "APR", ["b4"] = "REV", ["b5"] = "ALT", ["b6"] = "VS",
            ["b7"] = "IAS", ["b8"] = "AP", ["b22"] = "Trim morro abajo", ["b23"] = "Trim morro arriba",
            ["b24"] = "Palanca 1 bajo el tope", ["b25"] = "Palanca 2 bajo el tope", ["b26"] = "Palanca 3 bajo el tope",
            ["b27"] = "Palanca 4 bajo el tope", ["b28"] = "Palanca 5 bajo el tope", ["b33"] = "Palanca 6 bajo el tope",
            ["b31"] = "Tren arriba", ["b32"] = "Tren abajo",
            ["y"] = "Palanca 1", ["x"] = "Palanca 2", ["rz"] = "Palanca 3", ["ry"] = "Palanca 4", ["rx"] = "Palanca 5",
            ["z"] = "Palanca 6",
        },
        ["294B:1900"] = new()
        {
            ["b1"] = "Empuñ. izq. · botón 1", ["b2"] = "Empuñ. izq. · botón 2",
            ["b3"] = "Empuñ. der. · botón 1", ["b4"] = "Empuñ. der. · botón 2",
            ["b5"] = "Empuñ. izq. · basculante izq. ↓", ["b6"] = "Empuñ. izq. · basculante izq. ↑",
            ["b7"] = "Empuñ. izq. · basculante der. ↓", ["b8"] = "Empuñ. izq. · basculante der. ↑",
            ["b9"] = "Empuñ. der. · basculante izq. ←", ["b10"] = "Empuñ. der. · basculante izq. →",
            ["b11"] = "Empuñ. der. · basculante der. ←", ["b12"] = "Empuñ. der. · basculante der. →",
            ["b13"] = "ALT ON", ["b14"] = "ALT OFF", ["b15"] = "BAT ON", ["b16"] = "BAT OFF",
            ["b17"] = "BUS1 ON", ["b18"] = "BUS1 OFF", ["b19"] = "BUS2 ON", ["b20"] = "BUS2 OFF",
            ["b21"] = "BCN ON", ["b22"] = "BCN OFF", ["b23"] = "LAND ON", ["b24"] = "LAND OFF",
            ["b25"] = "TAXI ON", ["b26"] = "TAXI OFF", ["b27"] = "NAV ON", ["b28"] = "NAV OFF",
            ["b29"] = "STROBE ON", ["b30"] = "STROBE OFF",
            ["b31"] = "Magnetos OFF", ["b32"] = "Magnetos R", ["b33"] = "Magnetos L", ["b34"] = "Magnetos BOTH",
            ["b35"] = "Magnetos START", ["hat1"] = "Empuñ. izq. · hat",
        },
        // Moza MH16 con todos los hats en modo botones de Pit House (verificado el 04/11/2026). Nombres por posición,
        // no por función: el mismo stick sirve de cíclico y de stick de jet.
        ["346E:1000"] = new()
        {
            ["b1"] = "Gatillo · primer tope", ["b6"] = "Gatillo · a fondo",
            ["b2"] = "Botón de arriba del todo", ["b5"] = "Botón del lado derecho",
            ["b20"] = "Hat de arriba ↑", ["b21"] = "Hat de arriba →", ["b22"] = "Hat de arriba ↓", ["b23"] = "Hat de arriba ←",
            ["b24"] = "Hat de arriba · centro",
            ["b28"] = "Hat del pulgar ↑", ["b29"] = "Hat del pulgar →", ["b30"] = "Hat del pulgar ↓", ["b31"] = "Hat del pulgar ←",
            ["b11"] = "Hat bajo el pulgar ↑", ["b12"] = "Hat bajo el pulgar →", ["b13"] = "Hat bajo el pulgar ↓",
            ["b14"] = "Hat bajo el pulgar ←",
            ["b7"] = "Hat central ↑", ["b8"] = "Hat central →", ["b9"] = "Hat central ↓", ["b10"] = "Hat central ←",
            ["b15"] = "Hat izquierdo ↑", ["b16"] = "Hat izquierdo →", ["b17"] = "Hat izquierdo ↓", ["b18"] = "Hat izquierdo ←",
            ["b19"] = "Hat izquierdo · centro",
            ["b26"] = "Basculante ↑", ["b25"] = "Basculante ↓",
        },
        // Colectivo VPC Rotor TCS PLUS, réplica del del AH-64D: rótulos del real (verificado con DCS el 03-04/11/2026).
        ["3344:832E"] = new()
        {
            ["x"] = "Colectivo", ["y"] = "Palanca de fricción", ["rx"] = "Cursor X", ["ry"] = "Cursor Y",
            ["b3"] = "FCR Scan Size ↑ (Z)", ["b4"] = "FCR Scan Size → (W)", ["b5"] = "FCR Scan Size ↓ (M)",
            ["b6"] = "FCR Scan Size ← (N)", ["b2"] = "FCR Scan Size · centro",
            ["b8"] = "FCR Mode ↑ (GTM)", ["b9"] = "FCR Mode → (RMAP)", ["b10"] = "FCR Mode ↓ (ATM)",
            ["b11"] = "FCR Mode ← (TPM)", ["b7"] = "FCR Mode · centro",
            ["b14"] = "Sight Select ↑ (HMD)", ["b15"] = "Sight Select → (TADS)", ["b16"] = "Sight Select ↓ (LINK)",
            ["b17"] = "Sight Select ← (FCR)", ["b21"] = "Sight Select · centro",
            ["b12"] = "Cursor Enter", ["b18"] = "Cursor Display", ["b19"] = "Gatillo (Alt. Cursor Enter)",
            ["b20"] = "CUED Search", ["b22"] = "FCR Scan S", ["b23"] = "FCR Scan C", ["b24"] = "Missile Advance",
            ["b26"] = "B/S · PLRT", ["b27"] = "B/S · Boresight",
            ["b28"] = "Foco ON", ["b29"] = "Foco STOW", ["b31"] = "Foco ↑ (EXT)", ["b33"] = "Foco ↓ (RET)",
            ["b34"] = "Foco ← (L)", ["b32"] = "Foco → (R)",
            ["b35"] = "Jettison", ["b37"] = "NVS Select TADS", ["b38"] = "NVS Select PNVS",
            ["b41"] = "Estabilizador NU", ["b40"] = "Estabilizador ND", ["b39"] = "Estabilizador reset",
            ["b42"] = "BUCS", ["b43"] = "CHOP", ["b44"] = "Bloqueo de rueda de cola",
        },
    };

    public List<CatalogEntry> Devices { get; set; } = [];

    public static DeviceCatalog Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new DeviceCatalog();
        var catalog = JsonSerializer.Deserialize<DeviceCatalog>(File.ReadAllText(path), JsonOptions) ?? new DeviceCatalog();
        // Dispositivos sin nombres de entradas: los de fábrica (aunque no estén conectados ahora).
        foreach (var e in catalog.Devices)
            if (e.Inputs is null && int.TryParse(e.Vid, System.Globalization.NumberStyles.HexNumber, null, out var vid)
                                 && int.TryParse(e.Pid, System.Globalization.NumberStyles.HexNumber, null, out var pid))
                e.Inputs = DefaultInputsFor(vid, pid);
        return catalog;
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Temporal + renombrar: un corte a medias no deja el catálogo vacío.
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public CatalogEntry? Find(string key) => Devices.FirstOrDefault(d => d.Key == key);

    /// <summary>
    /// El dispositivo de esa clave, o uno nuevo con el alias y los nombres de fábrica (la app no escanea:
    /// un mando abierto puede no estar aún en el catálogo).
    /// </summary>
    public CatalogEntry GetOrAdd(string key, string productName)
    {
        if (Find(key) is { } existing) return existing;
        var parts = key.Split(':', 3);
        int.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber, null, out var vid);
        var pid = 0;
        if (parts.Length > 1) int.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out pid);
        var (alias, tags) = Defaults.TryGetValue($"{vid:X4}:{pid:X4}", out var d) ? d : (productName, Array.Empty<string>());
        var entry = new CatalogEntry
        {
            Key = key, Alias = alias, Tags = [.. tags], ProductName = productName,
            Vid = $"{vid:X4}", Pid = $"{pid:X4}", Serial = parts.Length > 2 ? parts[2] : null,
            LastSeenUtc = DateTime.UtcNow, Inputs = DefaultInputsFor(vid, pid),
        };
        Devices.Add(entry);
        return entry;
    }

    /// <summary>
    /// Cambia el nombre de una entrada en devices.json (vacío = sin nombre). Lee el archivo de nuevo justo antes,
    /// para no pisar lo que se haya editado a mano entretanto. Devuelve el dispositivo tal como queda.
    /// </summary>
    public static CatalogEntry RenameInput(string key, string productName, string part, string? name, string? path = null)
    {
        var catalog = Load(path);
        var added = catalog.Find(key) is null;
        var entry = catalog.GetOrAdd(key, productName);
        if (entry.SetInputLabel(part, name) | added) catalog.Save(path);
        return entry;
    }

    /// <summary>Añade dispositivos nuevos y actualiza los conocidos sin tocar alias ni etiquetas.</summary>
    public (int Added, int Updated) Merge(IEnumerable<ScannedDevice> scanned)
    {
        int added = 0, updated = 0;
        var now = DateTime.UtcNow;

        foreach (var s in scanned)
        {
            var existing = Find(s.Key);
            if (existing is not null)
            {
                existing.ProductName = s.ProductName;
                existing.LastSeenUtc = now;
                existing.Inputs ??= DefaultInputsFor(s.VendorId, s.ProductId);
                updated++;
                continue;
            }

            var vidPid = $"{s.VendorId:X4}:{s.ProductId:X4}";
            var (alias, tags) = Defaults.TryGetValue(vidPid, out var d) ? d : (s.ProductName, Array.Empty<string>());

            Devices.Add(new CatalogEntry
            {
                Key = s.Key,
                Alias = alias,
                Tags = [.. tags],
                ProductName = s.ProductName,
                Vid = $"{s.VendorId:X4}",
                Pid = $"{s.ProductId:X4}",
                Serial = s.Serial,
                LastSeenUtc = now,
                Inputs = DefaultInputsFor(s.VendorId, s.ProductId),
            });
            added++;
        }

        return (added, updated);
    }

    private static Dictionary<string, string>? DefaultInputsFor(int vid, int pid) =>
        DefaultInputs.TryGetValue($"{vid:X4}:{pid:X4}", out var d) ? new Dictionary<string, string>(d) : null;
}
