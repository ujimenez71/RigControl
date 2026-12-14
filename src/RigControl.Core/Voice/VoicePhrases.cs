using System.Text;

namespace RigControl.Core.Voice;

/// <summary>
/// Frases de una orden de voz, con la misma sintaxis que el "When I say" de VoiceAttack:
///   "tren arriba; sube el tren"          alternativas separadas por ";"
///   "[sube;recoge] el tren"              una de las opciones
///   "tren arriba [por favor;]"           opcional (una opción vacía)
///   "canal [1..20]"                      rango de números
/// Expand da todas las frases que se pueden decir (para detectar repeticiones y enseñarlas).
/// </summary>
public static class VoicePhrases
{
    /// <summary>Más frases que esto en una sola orden es casi seguro un error (y hace lento el reconocedor).</summary>
    public const int MaxPhrases = 1000;

    /// <summary>Clave de la orden: minúsculas y espacios simples. Es lo que viaja entre VoiceAttack y RigControl.</summary>
    public static string Normalize(string say) =>
        string.Join(' ', say.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    public static bool TryExpand(string say, out string[] phrases, out string? error)
    {
        phrases = [];
        error = null;
        var text = Normalize(say);
        if (text.Length == 0) { error = "falta la frase (\"say\")."; return false; }
        if (text.IndexOfAny(['{', '}', '*']) >= 0)
        {
            error = $"\"{say}\": una frase no puede llevar {{, }} ni * (VoiceAttack les da otro significado).";
            return false;
        }

        var result = new List<string>();
        foreach (var part in SplitTop(text, out error))
        {
            if (part.Trim().Length == 0) continue; // "a; b;" : un ";" de más no estorba
            if (!ExpandOne(part, say, result, out error)) return false;
        }
        if (error is not null) { error = $"\"{say}\": {error}"; return false; }
        if (result.Count == 0) { error = $"\"{say}\": no queda ninguna frase."; return false; }
        phrases = [.. result.Distinct()];
        return true;
    }

    /// <summary>Corta por los ";" que no están entre corchetes.</summary>
    private static List<string> SplitTop(string text, out string? error)
    {
        error = null;
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '[':
                    if (++depth > 1) { error = "corchetes dentro de corchetes."; return []; }
                    break;
                case ']':
                    if (--depth < 0) { error = "\"]\" sin \"[\"."; return []; }
                    break;
                case ';' when depth == 0:
                    parts.Add(text[start..i]);
                    start = i + 1;
                    break;
            }
        }
        if (depth != 0) { error = "falta la \"]\" de cierre."; return []; }
        parts.Add(text[start..]);
        return parts;
    }

    private static bool ExpandOne(string part, string say, List<string> result, out string? error)
    {
        error = null;
        var partial = new List<StringBuilder> { new() };
        var i = 0;
        while (i < part.Length)
        {
            if (part[i] != '[')
            {
                var next = part.IndexOf('[', i);
                if (next < 0) next = part.Length;
                foreach (var p in partial) p.Append(part, i, next - i);
                i = next;
                continue;
            }
            var end = part.IndexOf(']', i);
            if (!Options(part[(i + 1)..end], out var options, out error)) { error = $"\"{say}\": {error}"; return false; }
            if ((long)partial.Count * options.Count + result.Count > MaxPhrases)
            {
                error = $"\"{say}\": salen más de {MaxPhrases} frases; usa menos opciones.";
                return false;
            }
            partial = [.. partial.SelectMany(p => options.Select(o => new StringBuilder(p.ToString()).Append(' ').Append(o).Append(' ')))];
            i = end + 1;
        }
        foreach (var p in partial)
        {
            var phrase = Normalize(p.ToString());
            if (phrase.Length == 0) { error = $"\"{say}\": con todo opcional, la frase puede quedar vacía."; return false; }
            result.Add(phrase);
        }
        return true;
    }

    private static bool Options(string body, out List<string> options, out string? error)
    {
        options = [];
        error = null;
        foreach (var raw in body.Split(';'))
        {
            var o = raw.Trim();
            var dots = o.IndexOf("..", StringComparison.Ordinal);
            if (dots < 0) { options.Add(o); continue; }
            if (!int.TryParse(o[..dots], out var from) || !int.TryParse(o[(dots + 2)..], out var to) || to < from)
            {
                error = $"rango \"[{o}]\" no válido; se espera p. ej. \"[1..20]\".";
                return false;
            }
            if ((long)to - from >= MaxPhrases) { error = $"el rango \"[{o}]\" tiene demasiados números (máximo {MaxPhrases})."; return false; }
            for (var n = from; n <= to; n++) options.Add(n.ToString());
        }
        if (options.All(o => o.Length == 0)) { error = "hay unos corchetes vacíos."; return false; }
        return true;
    }
}
