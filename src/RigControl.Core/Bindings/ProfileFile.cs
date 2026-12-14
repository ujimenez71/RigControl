using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace RigControl.Core.Bindings;

/// <summary>
/// Perfil tal como está escrito en el JSON (editable a mano). ProfileCompiler lo valida y lo
/// convierte en un CompiledProfile listo para el motor.
///
/// Formato de entrada: "alias:b12" (botón 12, base 1, como en monitor) o "alias:hat1.up"
/// (up/right/down/left; las diagonales activan las dos direcciones).
/// Zonas de eje (en %, ejes x, y, z, rx, ry, rz, s0, s1 como en monitor): "alias:z>90",
/// "alias:z<10" o "alias:z=40..60". Se comportan como un botón pulsado mientras el eje está dentro.
/// </summary>
public sealed class ProfileFile
{
    public string Name { get; set; } = "";

    /// <summary>
    /// "msfs", "dcs" o "general". Opcional: si falta, se deduce de "aircraft" (todos "dcs:..." = DCS,
    /// alguno de MSFS = MSFS, ninguno o solo "*" = general).
    /// </summary>
    public string? Sim { get; set; }

    /// <summary>Notas libres del perfil (se conservan al guardar desde la app, a diferencia de los // comentarios).</summary>
    public string? Notes { get; set; }

    public TimingFile Timing { get; set; } = new();

    /// <summary>
    /// Aviones a los que aplica (para "run auto"): trozos de la ruta del aircraft.cfg que da MSFS,
    /// p. ej. "uh1h" o "c172". "*" = comodín para cualquier avión sin perfil propio.
    /// </summary>
    public List<string> Aircraft { get; set; } = [];

    /// <summary>Histéresis de las zonas de eje, en % del recorrido.</summary>
    public double AxisHysteresis { get; set; } = 2;

    /// <summary>Alias local del perfil -> clave de dispositivo (VID:PID:serial, ver "catalog").</summary>
    public Dictionary<string, string> Devices { get; set; } = [];

    /// <summary>Capas con nombre: condiciones reutilizables (típicamente un modificador mantenido).</summary>
    public Dictionary<string, ConditionFile> Layers { get; set; } = [];

    public List<BindingFile> Bindings { get; set; } = [];

    /// <summary>
    /// Luces del Bravo según el simulador: nombre de la luz (ver BravoLed) -> condición o lista de
    /// condiciones que deben cumplirse todas, p. ej. "Autopilot": "A:AUTOPILOT MASTER".
    /// </summary>
    public Dictionary<string, JsonElement> Lights { get; set; } = [];

    /// <summary>
    /// Pantalla del ICP (hasta 5 líneas de 25 caracteres): texto con valores entre llaves, p. ej.
    /// "UHF {D:UHF_RADIO}", "FUEL {A:FUEL TOTAL QUANTITY, gallons|0}", "{perfil}"; entre corchetes = invertido.
    /// Ver IcpTemplate. Vacía = no se toca la pantalla.
    /// </summary>
    public List<string> Icp { get; set; } = [];

    /// <summary>Órdenes de voz por VoiceAttack (ver VoiceFile y la carpeta Voice).</summary>
    public List<VoiceFile> Voice { get; set; } = [];

    public static string ProfilesDir { get; } =
        Path.Combine(Path.GetDirectoryName(DeviceCatalog.DefaultPath)!, "profiles");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Acepta una ruta a un .json o el nombre de un perfil en %APPDATA%\RigControl\profiles.</summary>
    public static string Resolve(string nameOrPath)
    {
        if (File.Exists(nameOrPath)) return Path.GetFullPath(nameOrPath);
        var fileName = nameOrPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? nameOrPath : nameOrPath + ".json";
        return Path.Combine(ProfilesDir, fileName);
    }

    public static ProfileFile Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>Perfil a partir del texto JSON (admite // comentarios y comas finales).</summary>
    public static ProfileFile Parse(string json) =>
        JsonSerializer.Deserialize<ProfileFile>(json, JsonOptions)
        ?? throw new InvalidDataException("El perfil está vacío.");

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // acentos, "·" y flechas tal cual
        WriteIndented = true,
    };

    private static readonly JsonSerializerOptions CompactOptions = new(WriteOptions) { WriteIndented = false };

    /// <summary>
    /// Guarda el perfil (desde el editor de la app). Deja una copia del anterior en ".json.bak"
    /// (no la lee nadie: "*.json" no la incluye) y escribe en un temporal que luego renombra, para
    /// que "run" nunca lea un archivo a medias. Un binding por línea, como al escribirlo a mano.
    /// Los // comentarios no se conservan: para eso están "notes" y "desc".
    /// </summary>
    public void Save(string path)
    {
        var node = JsonSerializer.SerializeToNode(this, WriteOptions)!.AsObject();
        foreach (var empty in new[] { "layers", "lights" })
            if (node[empty] is JsonObject { Count: 0 }) node.Remove(empty);
        foreach (var empty in new[] { "icp", "voice" })
            if (node[empty] is JsonArray { Count: 0 }) node.Remove(empty);

        const string NL = "\r\n";
        var sb = new StringBuilder("{" + NL);
        var props = node.ToList();
        for (var i = 0; i < props.Count; i++)
        {
            var (name, value) = props[i];
            sb.Append("  \"").Append(name).Append("\": ");
            if (name is "bindings" or "voice" && value is JsonArray { Count: > 0 } list)
            {
                sb.Append('[').Append(NL);
                for (var j = 0; j < list.Count; j++)
                    sb.Append("    ").Append(list[j]!.ToJsonString(CompactOptions)).Append(j < list.Count - 1 ? "," : "").Append(NL);
                sb.Append("  ]");
            }
            else if (name is "aircraft" or "timing")
                sb.Append(value?.ToJsonString(CompactOptions) ?? "null");
            else
                sb.Append((value?.ToJsonString(WriteOptions) ?? "null").ReplaceLineEndings(NL + "  "));
            sb.Append(i < props.Count - 1 ? "," : "").Append(NL);
        }
        sb.Append('}').Append(NL);

        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (File.Exists(full)) File.Copy(full, full + ".bak", overwrite: true);
        var tmp = full + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
        File.Move(tmp, full, overwrite: true);
    }
}

public sealed class TimingFile
{
    /// <summary>A partir de este tiempo mantenido, la pulsación es larga.</summary>
    public int LongMs { get; set; } = 500;

    /// <summary>Máximo entre soltar y volver a pulsar para contar como doble toque.</summary>
    public int DoubleMs { get; set; } = 300;

    /// <summary>Máximo entre dos pasos consecutivos de una secuencia.</summary>
    public int SequenceMs { get; set; } = 1000;
}

public sealed class BindingFile
{
    public string? Input { get; set; }

    /// <summary>press | release | short | long | hold | double. Se omite en las secuencias.</summary>
    public string? Gesture { get; set; }

    /// <summary>Entradas que hay que pulsar en orden. Excluyente con Input.</summary>
    public List<string>? Sequence { get; set; }

    public ConditionFile? When { get; set; }

    /// <summary>La acción. Excluyente con Actions; hace falta una de las dos.</summary>
    public string? Action { get; set; }

    /// <summary>Varias acciones en orden: ["D:BATT 1", "espera:500", "D:APU 1"]. No vale en un "hold".</summary>
    public List<string>? Actions { get; set; }

    /// <summary>Las acciones escritas, sean una o varias.</summary>
    public IEnumerable<string> AllActions() => Actions ?? (Action is null ? [] : [Action]);

    /// <summary>Descripción para mostrar (opcional; si falta, se genera a partir de la acción).</summary>
    public string? Desc { get; set; }

    /// <summary>Solo en "hold" con K:/B:/L:: reenvía la acción cada tantos ms mientras se mantiene (p. ej. trim).</summary>
    public int? RepeatMs { get; set; }
}

/// <summary>
/// Una orden de voz: { "say": "tren arriba; sube el tren", "action": "K:GEAR_UP", "reply": "Tren arriba" }.
/// Las frases siguen la sintaxis de VoiceAttack (VoicePhrases). Tiene que llevar "action", "reply" o las dos; con
/// la misma frase y condiciones distintas se elige como en los bindings.
/// </summary>
public sealed class VoiceFile
{
    public string Say { get; set; } = "";
    public ConditionFile? When { get; set; }

    /// <summary>La misma sintaxis que en un binding. Opcional si solo contesta.</summary>
    public string? Action { get; set; }

    /// <summary>Varias acciones en orden, como en un binding; la respuesta llega al terminar.</summary>
    public List<string>? Actions { get; set; }

    public IEnumerable<string> AllActions() => Actions ?? (Action is null ? [] : [Action]);

    public string? Desc { get; set; }

    /// <summary>Lo que contesta en voz alta, con valores entre llaves como en "icp": "Altitud {A:INDICATED ALTITUDE, feet|0} pies".</summary>
    public string? Reply { get; set; }
}

/// <summary>Exactamente una de las propiedades debe tener valor.</summary>
public sealed class ConditionFile
{
    /// <summary>Verdadera mientras esa entrada está pulsada.</summary>
    public string? Input { get; set; }

    public string? Layer { get; set; }

    /// <summary>Estado del simulador, con la misma sintaxis que las luces: "D:CONTROL=2", "A:VAR, unidades>5", "!L:Var".</summary>
    public string? State { get; set; }

    public List<ConditionFile>? All { get; set; }
    public List<ConditionFile>? Any { get; set; }
    public ConditionFile? Not { get; set; }
}
