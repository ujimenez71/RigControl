using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RigControl.Core.Sheets;

/// <summary>Una entrada asignada en el propio DCS.</summary>
/// <param name="Seat">"Piloto", "Artillero (CPG)"...; vacío si el avión solo tiene un juego de controles.</param>
/// <param name="Product">Nombre del mando en DCS (= ProductName del catálogo).</param>
/// <param name="Part">Como en los perfiles: "b12", "hat1.up", "rx".</param>
/// <param name="Name">Nombre del control en DCS (en inglés, como en su pantalla de controles).</param>
/// <param name="Modifiers">Modificadores de DCS que hay que mantener ("b5", "LShift").</param>
public sealed record DcsAssignment(string Seat, string Product, string Part, string Name, string Modifiers);

/// <summary>
/// Asignaciones hechas en la pantalla de controles de DCS: Config\Input\&lt;avión&gt;\joystick\&lt;mando&gt; {guid}.diff.lua.
/// Solo lectura. Cada archivo guarda los CAMBIOS respecto a los valores de serie de DCS ("added" = añadido, "changed" =
/// el de serie con otra curva, "removed" = quitado): lo que DCS trae asignado y no se ha tocado no sale.
/// Un mando puede tener varios archivos (el guid cambia al reinstalarlo): vale el escrito más tarde.
/// </summary>
public static class DcsInputFiles
{
    private static readonly Regex FileName = new(@"^(.*?)\s*\{[0-9A-F-]+\}\.diff\.lua$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <param name="inputDir">Saved Games\DCS...\Config\Input.</param>
    /// <param name="aircraft">"aircraft" del perfil ("dcs:ah-64d_blk_ii").</param>
    public static List<DcsAssignment> Read(string inputDir, IEnumerable<string> aircraft)
    {
        List<DcsAssignment> list = [];
        if (!Directory.Exists(inputDir)) return list;
        var patterns = aircraft.Where(a => a.StartsWith("dcs:", StringComparison.OrdinalIgnoreCase))
            .Select(a => a[4..].Trim().ToLowerInvariant()).Where(a => a.Length > 0 && a != "*").ToList();
        var folders = Directory.EnumerateDirectories(inputDir)
            .Select(dir => (Dir: dir, Seat: SeatOf(Path.GetFileName(dir), patterns)))
            .Where(f => f.Seat is not null).OrderBy(f => SeatOrder(f.Seat!)).ThenBy(f => f.Dir, StringComparer.OrdinalIgnoreCase);
        foreach (var (dir, seat) in folders)
        {
            var joystick = Path.Combine(dir, "joystick");
            if (!Directory.Exists(joystick)) continue;
            var files = Directory.EnumerateFiles(joystick, "*.diff.lua")
                .Select(f => (Path: f, Match: FileName.Match(Path.GetFileName(f)))).Where(f => f.Match.Success)
                .GroupBy(f => f.Match.Groups[1].Value, StringComparer.OrdinalIgnoreCase);
            foreach (var g in files)
            {
                var newest = g.MaxBy(f => File.GetLastWriteTimeUtc(f.Path)).Path;
                try { list.AddRange(Parse(File.ReadAllText(newest)).Select(a => a with { Seat = seat!, Product = g.Key })); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
                {
                    Log.Warning($"Controles de DCS: no se puede leer {Path.GetFileName(newest)} ({ex.Message}).");
                }
            }
        }
        return list;
    }

    /// <summary>Asiento de una carpeta de DCS para ese avión; null si la carpeta no es del avión.</summary>
    private static string? SeatOf(string folder, List<string> patterns)
    {
        // DCS-BIOS llama "A-10C_2" a lo que DCS guarda en "A-10C II".
        var name = folder.Equals("A-10C II", StringComparison.OrdinalIgnoreCase) ? "a-10c_2" : folder.ToLowerInvariant();
        var pattern = patterns.Where(name.Contains).MaxBy(p => p.Length);
        if (pattern is null) return null;
        return name[(name.IndexOf(pattern, StringComparison.Ordinal) + pattern.Length)..].Trim('_', '-', ' ') switch
        {
            "" => "",
            "plt" => "Piloto",
            "cpg" => "Artillero (CPG)",
            "ai_menu" => "Menú de George",
            _ => folder,
        };
    }

    private static int SeatOrder(string seat) => seat switch { "" or "Piloto" => 0, "Artillero (CPG)" => 1, _ => 2 };

    /// <summary>Asignaciones de un .diff.lua (sin asiento ni mando). FormatException si no se entiende.</summary>
    public static List<DcsAssignment> Parse(string lua)
    {
        List<DcsAssignment> list = [];
        var start = lua.IndexOf('{');
        if (start < 0) return list;
        var root = new LuaReader(lua, start).Table();
        foreach (var section in new[] { "keyDiffs", "axisDiffs" })
            foreach (var diff in Tables(root.GetValueOrDefault(section)))
                foreach (var kind in new[] { "added", "changed" })
                    foreach (var combo in Tables(diff.GetValueOrDefault(kind)))
                    {
                        if (PartOf(combo.GetValueOrDefault("key") as string) is not { } part) continue;
                        var modifiers = combo.GetValueOrDefault("reformers") is Dictionary<string, object> m
                            ? string.Join(" + ", m.Values.OfType<string>().Select(x => PartOf(x) ?? x)) : "";
                        list.Add(new DcsAssignment("", "", part, diff.GetValueOrDefault("name") as string ?? "?", modifiers));
                    }
        return list;

        static IEnumerable<Dictionary<string, object>> Tables(object? t) =>
            t is Dictionary<string, object> d ? d.Values.OfType<Dictionary<string, object>>() : [];
    }

    /// <summary>"JOY_BTN12" -> "b12", "JOY_BTN_POV1_U" -> "hat1.up", "JOY_RX" -> "rx", "JOY_SLIDER1" -> "s0"; null = otra cosa.</summary>
    public static string? PartOf(string? key)
    {
        if (key is null || !key.StartsWith("JOY_", StringComparison.Ordinal)) return null;
        var k = key[4..];
        if (k.StartsWith("BTN_POV", StringComparison.Ordinal) && k.Length > 9 && k[8] == '_')
            return $"hat{k[7]}." + k[9..] switch
            {
                "U" => "up", "R" => "right", "D" => "down", "L" => "left",
                "UR" => "up-right", "DR" => "down-right", "DL" => "down-left", "UL" => "up-left", var x => x.ToLowerInvariant(),
            };
        if (k.StartsWith("BTN", StringComparison.Ordinal) && int.TryParse(k[3..], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return $"b{n}";
        return k switch { "X" or "Y" or "Z" or "RX" or "RY" or "RZ" => k.ToLowerInvariant(), "SLIDER1" => "s0", "SLIDER2" => "s1", _ => null };
    }

    /// <summary>Tablas de Lua con literales (lo que escribe DCS): claves ["x"], [1] o x; valores texto, número, booleano o tabla.</summary>
    private sealed class LuaReader(string text, int pos)
    {
        private int _pos = pos;

        private char Peek()
        {
            while (_pos < text.Length)
            {
                if (char.IsWhiteSpace(text[_pos])) _pos++;
                else if (text[_pos] == '-' && _pos + 1 < text.Length && text[_pos + 1] == '-')
                    while (_pos < text.Length && text[_pos] != '\n') _pos++;
                else return text[_pos];
            }
            throw new FormatException("archivo incompleto");
        }

        private void Expect(char c)
        {
            if (Peek() != c) throw new FormatException($"se esperaba «{c}» en la posición {_pos}");
            _pos++;
        }

        public Dictionary<string, object> Table()
        {
            Dictionary<string, object> table = [];
            Expect('{');
            while (Peek() != '}')
            {
                string key;
                if (Peek() == '[')
                {
                    _pos++;
                    key = Value().ToString()!;
                    Expect(']');
                }
                else key = Word();
                Expect('=');
                table[key] = Value();
                if (Peek() is ',' or ';') _pos++;
            }
            _pos++;
            return table;
        }

        private object Value() => Peek() switch { '{' => Table(), '"' => Quoted(), _ => Word() };

        private string Word()
        {
            Peek();
            var start = _pos;
            while (_pos < text.Length && (char.IsLetterOrDigit(text[_pos]) || text[_pos] is '_' or '.' or '-' or '+')) _pos++;
            return _pos > start ? text[start.._pos] : throw new FormatException($"carácter inesperado en la posición {_pos}");
        }

        private string Quoted()
        {
            var sb = new StringBuilder();
            for (_pos++; _pos < text.Length; _pos++)
            {
                if (text[_pos] == '"') { _pos++; return sb.ToString(); }
                if (text[_pos] == '\\' && _pos + 1 < text.Length) _pos++;
                sb.Append(text[_pos]);
            }
            throw new FormatException("texto sin cerrar");
        }
    }
}
