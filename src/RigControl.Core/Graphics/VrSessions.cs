using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RigControl.Core.Graphics;

/// <summary>
/// Una sesión de juego en el visor tal como la resume Pimax Play al cerrarla ("Performance body to send" en los
/// registros de PiService): duración, refresco, Smart Smoothing, FPS (media, mediana, 1 % y 5 % bajos, reparto por
/// tramos) y uso de GPU/CPU. Pimax muestrea una vez por segundo y cuenta también los segundos a 0 FPS (menús,
/// cargas, visor dormido), así que la media puede salir muy baja: la mediana y los tramos dicen más.
/// <see cref="Mission"/> = misiones de DCS cargadas durante la sesión (de dcs.log, si aún las tiene).
/// </summary>
public sealed record VrSession
{
    public DateTime Start { get; init; }
    public DateTime End { get; init; }
    public int Seconds { get; init; }
    public string Process { get; init; } = "";
    public int TargetHz { get; init; }
    public bool SmartSmoothing { get; init; }
    /// <summary>
    /// Bloqueo a la mitad del refresco de Pimax Play (runtime_dbg_force_framerate_divide_by = 2): el juego va a la mitad aunque
    /// pueda con más, con o sin Smart Smoothing. Null = sesión guardada antes de apuntarlo (07/12/2026).
    /// </summary>
    public bool? HalfLock { get; init; }
    /// <summary>
    /// FPS medios y fotograma del 1 % peor (ms) que entregó el juego según VectorXR, si lo usaba. Con su Turbo activo, la
    /// cifra de Pimax sale más alta que la real (07/12/2026: 89,8 de mediana frente a 85,9). Incluye las cargas de misión.
    /// </summary>
    public double? RealFps { get; init; }
    public double? RealP99Ms { get; init; }
    public string? Resolution { get; init; }
    public double AvgFps { get; init; }
    public double MedianFps { get; init; }
    public double P1Fps { get; init; }
    public double P5Fps { get; init; }
    /// <summary>Fracción de muestras (0..1) por debajo de 50 FPS, de 50 a 70, de 70 a 90 y por encima de 90.</summary>
    public double Below50 { get; init; }
    public double From50To70 { get; init; }
    public double From70To90 { get; init; }
    public double Above90 { get; init; }
    public double AvgGpu { get; init; }
    /// <summary>Fracción del tiempo (0..1) con la GPU por encima del 80 %.</summary>
    public double GpuOver80 { get; init; }
    public double AvgCpu { get; init; }
    public string? Mission { get; init; }
    /// <summary>
    /// Quad views de Pimax (runtime_enable_openxr_quadviews_fr) y foveated rendering fijo (runtime_enable_foveated_rendering)
    /// en esa sesión; null = sesión guardada antes de apuntarlo (18/11/2026). Sin quad views en el runtime (ni en
    /// otra capa, ver <see cref="DcsViews"/>), DCS pinta los dos ojos enteros aunque los tenga marcados: así fue el vuelo del 18/11/2026 tras actualizar Pimax Play.
    /// </summary>
    public bool? QuadViews { get; init; }
    public bool? Foveated { get; init; }

    /// <summary>
    /// Visor de la sesión: el último "HMD connected" del mismo registro de PiService antes de cerrarla. Null = no consta
    /// (las sesiones anteriores al 23/11/2026 eran todas con la Crystal Light).
    /// </summary>
    public string? Headset { get; init; }

    /// <summary>
    /// Tamaño ("ancho x alto") de cada vista que pintó DCS, según dcs.log: 4 = quad views (0 y 1 periferia, 2 y 3 centro),
    /// 2 = un ojo entero cada una. Manda sobre lo que diga Pimax: el 07/12/2026 Pimax tenía sus quad views apagados y DCS
    /// pintaba 4 vistas. Null = no consta (DCS solo guarda el registro de los dos últimos arranques).
    /// </summary>
    public List<string>? DcsViews { get; init; }

    /// <summary>
    /// Cómo se pintó la imagen: "QV" (quad views), "FFR" (foveated fijo), "estéreo" o null si no consta. Con "?" = en DCS,
    /// Pimax tenía los quad views apagados pero falta dcs.log para saber si los había por otro lado.
    /// </summary>
    public string? Rendering
    {
        get
        {
            if (DcsViews is { Count: >= 4 }) return "QV";
            if (DcsViews is null && QuadViews is null && Foveated is null) return null;
            if (DcsViews is null && QuadViews == true) return "QV";
            return (Foveated == true ? "FFR" : "estéreo") + (DcsViews is null && Process == "DCS" ? "?" : "");
        }
    }

    public string Game => Process switch
    {
        "DCS" => "DCS World",
        "FlightSimulator2024" => "MSFS 2024",
        "FlightSimulator" => "MSFS 2020",
        _ => Process,
    };

    /// <summary>Medición o optimización de RigControl (la misión de prueba), no un vuelo.</summary>
    public bool IsBenchmark => Mission?.Contains("rigcontrol_bench", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Veredicto en pocas palabras: si llegó al refresco, si estuvo fija a la mitad (bloqueo de Pimax o Smart Smoothing) o no llegó.
    /// Con la mediana: la media la hunden los segundos a 0 de menús y cargas.
    /// </summary>
    public string Verdict
    {
        get
        {
            if (Seconds < 120) return "Sesión corta";
            if (MedianFps <= 1) return "Sin imagen casi todo el rato";
            var t = TargetHz;
            if (t <= 0) return "";
            if (MedianFps >= t * 0.95)
            {
                // Lo que está por debajo de 50 FPS es la mitad del refresco (Smart Smoothing), cargas o menús.
                if (P5Fps >= t * 0.9 && Below50 < 0.05)
                    return RealFps is not { } real || real >= t * 0.97 ? $"Llega a {t} Hz"
                        : real >= t * 0.9 ? $"Casi llega a {t} Hz: {real:0} FPS reales de media"
                        : $"No llega: {real:0} FPS reales de media";
                if (Below50 <= 0.2) return $"Llega a {t} Hz casi siempre (con caídas)";
                return $"Llega a {t} Hz el {(1 - Below50) * 100:0} % del tiempo";
            }
            if (Math.Abs(MedianFps - t / 2.0) <= t * 0.03)
                return $"A la mitad ({t / 2} FPS)" + (HalfLock == true ? ", bloqueo de Pimax" : SmartSmoothing ? ", Smart Smoothing" : "");
            return $"No llega: {MedianFps:0} FPS de mediana";
        }
    }
}

public static class VrSessions
{
    /// <summary>Historial propio: Pimax borra sus registros viejos (guarda unas semanas).</summary>
    public static string HistoryPath { get; } = Path.Combine(Path.GetDirectoryName(DeviceCatalog.DefaultPath)!, "sesiones-vr.json");

    private const string Mark = "Performance body to send:";

    /// <summary>Todas las sesiones de los registros de PiService, de la más antigua a la más reciente.</summary>
    public static List<VrSession> ReadPimax(string? logDir = null)
    {
        logDir ??= PimaxInfo.LogDir;
        List<VrSession> list = [];
        if (!Directory.Exists(logDir)) return list;
        foreach (var file in Directory.EnumerateFiles(logDir, "PiService_*.log"))
        {
            string text;
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);
                text = reader.ReadToEnd();
            }
            catch (IOException) { continue; }
            string? headset = null;
            foreach (var line in text.Split('\n'))
            {
                if (PimaxInfo.HeadsetInLine(line) is { } hmd) { headset = hmd; continue; }
                var at = line.IndexOf(Mark, StringComparison.Ordinal);
                if (at >= 0 && Parse(line[(at + Mark.Length)..]) is { } s) list.Add(headset is null ? s : s with { Headset = headset });
            }
        }
        return [.. list.OrderBy(s => s.Start)];
    }

    /// <summary>El JSON de una línea "Performance body to send"; null si no se entiende.</summary>
    public static VrSession? Parse(string json)
    {
        try
        {
            var game = JsonNode.Parse(json.Trim())?["game_info"];
            if (game is null) return null;
            var fps = game["fps_analysis"];
            var levels = fps?["fps_level_ratio"];
            var gpu = game["gpu_analysis"];
            var cpu = game["cpu_analysis"];
            var info = game["session_info"];
            var ints = game["pimax_play_config"]?["int_configs"];
            if (ParseTime(Str(game["session_start_time"])) is not { } start) return null;
            var seconds = (int)Num(info?["session_duration_seconds"]);
            var end = ParseTime(Str(game["session_end_time"])) ?? start.AddSeconds(seconds);
            return new VrSession
            {
                Start = start,
                End = end,
                Seconds = seconds > 0 ? seconds : (int)(end - start).TotalSeconds,
                Process = Str(game["client_process"]) ?? "?",
                TargetHz = (int)Num(fps?["fps_target"]),
                SmartSmoothing = Num(ints?["runtime_dbg_asw_enable"]) == 1,
                HalfLock = ints?["runtime_dbg_force_framerate_divide_by"] is { } divide ? Num(divide) >= 2 : null,
                QuadViews = Flag(ints?["runtime_enable_openxr_quadviews_fr"]),
                Foveated = Flag(ints?["runtime_enable_foveated_rendering"]),
                Resolution = Str(game["client_resolution"]),
                AvgFps = Math.Round(Num(fps?["avg_fps"]), 1),
                MedianFps = Math.Round(Num(fps?["median_fps"]), 1),
                P1Fps = Math.Round(Num(fps?["p1_fps"]), 1),
                P5Fps = Math.Round(Num(fps?["p5_fps"]), 1),
                Below50 = Num(levels?["below_50"]),
                From50To70 = Num(levels?["50_70"]),
                From70To90 = Num(levels?["70_90"]),
                Above90 = Num(levels?["above_90"]),
                AvgGpu = Math.Round(Num(gpu?["avg_gpu_usage"]), 1),
                GpuOver80 = Num(gpu?["gpu_level_ratio"]?["80_100"]),
                AvgCpu = Math.Round(Num(cpu?["avg_cpu_usage"]), 1),
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static bool? Flag(JsonNode? n) => n is null ? null : Num(n) != 0;

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static double Num(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<double>(out var d) ? d : v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0
        : 0;

    /// <summary>"2026-11-17 19:26:47" o el formato raro del final, "2026-11-17 19:29M:40S".</summary>
    public static DateTime? ParseTime(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var clean = s.Replace("M:", ":").Replace("S", "").Trim();
        return DateTime.TryParseExact(clean, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
    }

    private static readonly Regex MissionLine = new(@"loading mission from: ""([^""]+)""", RegexOptions.Compiled);
    private static readonly Regex ViewLine = new(@"Creating swapchain for view (\d+) with dimensions Width=(\d+) Height=(\d+)", RegexOptions.Compiled);

    /// <summary>Misiones cargadas (hora local, nombre sin .miz) en dcs.log y dcs.log.old de la carpeta de DCS.</summary>
    public static List<(DateTime When, string Name)> DcsMissions(string? savedGamesDir) => ReadDcsLog(savedGamesDir).Missions;

    /// <summary>
    /// Misiones cargadas y vistas de OpenXR creadas ("ancho x alto" de cada una; la vista 0 empieza un grupo nuevo) en
    /// dcs.log.old y dcs.log. Las horas de dcs.log son UTC y aquí salen en hora local, como las de Pimax.
    /// </summary>
    public static (List<(DateTime When, string Name)> Missions, List<(DateTime When, List<string> Views)> Views) ReadDcsLog(string? savedGamesDir)
    {
        List<(DateTime, string)> missions = [];
        List<(DateTime When, List<string> Views)> views = [];
        if (savedGamesDir is null) return (missions, views);
        foreach (var name in new[] { "dcs.log.old", "dcs.log" })
        {
            var path = Path.Combine(savedGamesDir, "Logs", name);
            if (!File.Exists(path)) continue;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);
                while (reader.ReadLine() is { } line)
                {
                    if (line.Contains("loading mission from:", StringComparison.Ordinal))
                    {
                        if (MissionLine.Match(line) is { Success: true } m && LogTime(line) is { } t)
                            missions.Add((t, Path.GetFileNameWithoutExtension(m.Groups[1].Value.Replace('/', '\\'))));
                    }
                    else if (line.Contains("Creating swapchain for view", StringComparison.Ordinal))
                    {
                        if (ViewLine.Match(line) is not { Success: true } m || LogTime(line) is not { } t) continue;
                        if (m.Groups[1].Value == "0") views.Add((t, []));
                        if (views.Count > 0) views[^1].Views.Add($"{m.Groups[2].Value}x{m.Groups[3].Value}");
                    }
                }
            }
            catch (IOException) { }
        }
        return (missions, views);
    }

    /// <summary>Hora (UTC) del principio de una línea de dcs.log, en hora local.</summary>
    private static DateTime? LogTime(string line) =>
        line.Length >= 19 && DateTime.TryParseExact(line.AsSpan(0, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    /// <summary>
    /// Pone a cada sesión de DCS las últimas vistas que creó DCS antes de su final (las crea unos segundos antes de que
    /// Pimax dé la sesión por empezada).
    /// </summary>
    public static List<VrSession> WithViews(IEnumerable<VrSession> sessions, List<(DateTime When, List<string> Views)> views) =>
        [.. sessions.Select(s =>
        {
            if (s.DcsViews is not null || s.Process != "DCS") return s;
            var last = views.LastOrDefault(v => v.When >= s.Start.AddMinutes(-1) && v.When <= s.End).Views;
            return last is null ? s : s with { DcsViews = last };
        })];

    /// <summary>Pone a cada sesión de DCS sin misión las que se cargaron entre su inicio y su final.</summary>
    public static List<VrSession> WithMissions(IEnumerable<VrSession> sessions, List<(DateTime When, string Name)> missions) =>
        [.. sessions.Select(s =>
        {
            if (s.Mission is not null || s.Process != "DCS") return s;
            var names = missions.Where(m => m.When >= s.Start.AddMinutes(-1) && m.When <= s.End).Select(m => m.Name).Distinct().ToList();
            return names.Count == 0 ? s : s with { Mission = string.Join(", ", names) };
        })];

    /// <summary>Medidas por sesión de la capa OpenXR VectorXR (solo lectura; guarda unas pocas sesiones).</summary>
    public static string VectorXrMetricsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VectorXR", "config", "turbo-metrics.json");

    /// <summary>
    /// Pone a cada sesión los FPS reales de VectorXR: mismo programa e inicio a menos de un minuto (el más cercano). De cada
    /// sesión de VectorXR vale el tramo más largo (con Turbo o sin él): el otro son los segundos del arranque.
    /// "live" no se mira: MSFS lo deja en true al cerrarse, y aquí solo llegan sesiones que Pimax ya dio por cerradas.
    /// </summary>
    public static List<VrSession> WithVectorXr(IEnumerable<VrSession> sessions, string? metricsPath = null)
    {
        metricsPath ??= VectorXrMetricsPath;
        List<(string Process, DateTime Start, double Fps, double P99)> found = [];
        try
        {
            if (File.Exists(metricsPath))
            {
                using var fs = new FileStream(metricsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                foreach (var x in JsonNode.Parse(fs)?["sessions"] as JsonArray ?? [])
                {
                    if ((x?["buckets"] as JsonArray)?.MaxBy(b => Num(b?["seconds"])) is not { } main || Num(main["seconds"]) <= 0) continue;
                    found.Add((Path.GetFileNameWithoutExtension(Str(x["appName"]) ?? ""),
                               DateTimeOffset.FromUnixTimeSeconds((long)Num(x["startedUnixSeconds"])).LocalDateTime,
                               Math.Round(Num(main["frames"]) / Num(main["seconds"]), 1), Num(main["p99FrameMs"])));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentOutOfRangeException) { }
        return [.. sessions.Select(s =>
        {
            var near = found.Where(f => f.Process.Equals(s.Process, StringComparison.OrdinalIgnoreCase) && (f.Start - s.Start).Duration() <= TimeSpan.FromMinutes(1))
                            .OrderBy(f => (f.Start - s.Start).Duration()).ToList();
            return near.Count == 0 ? s : s with { RealFps = near[0].Fps, RealP99Ms = near[0].P99 };
        })];
    }

    public static List<VrSession> LoadHistory(string? path = null)
    {
        path ??= HistoryPath;
        if (!File.Exists(path)) return [];
        try { return JsonSerializer.Deserialize<List<VrSession>>(File.ReadAllText(path)) ?? []; }
        catch (JsonException) { return []; }
    }

    public static void SaveHistory(IEnumerable<VrSession> sessions, string? path = null)
    {
        path ??= HistoryPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(sessions, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Historial + lo nuevo de Pimax (misma hora de inicio y programa = la misma sesión; la del historial
    /// conserva su misión y se completa con los datos que le falten). Devuelve de la más reciente a la más antigua.</summary>
    public static List<VrSession> Merge(IEnumerable<VrSession> history, IEnumerable<VrSession> fresh)
    {
        var map = new Dictionary<(DateTime, string), VrSession>();
        foreach (var s in fresh) map[(s.Start, s.Process)] = s;
        foreach (var h in history)
        {
            if (!map.TryGetValue((h.Start, h.Process), out var f)) { map[(h.Start, h.Process)] = h; continue; }
            // La del historial manda (misión ya resuelta), pero se completa con lo que no tenía apuntado.
            map[(h.Start, h.Process)] = h with
            {
                Mission = h.Mission ?? f.Mission,
                QuadViews = h.QuadViews ?? f.QuadViews,
                Foveated = h.Foveated ?? f.Foveated,
                Headset = h.Headset ?? f.Headset,
                DcsViews = h.DcsViews ?? f.DcsViews,
                HalfLock = h.HalfLock ?? f.HalfLock,
                RealFps = h.RealFps ?? f.RealFps,
                RealP99Ms = h.RealP99Ms ?? f.RealP99Ms,
            };
        }
        return [.. map.Values.OrderByDescending(s => s.Start)];
    }

    /// <summary>
    /// Refresh al abrir un hangar, sin fallar nunca: DCS se relanza al arrancar y con eso gasta los dos registros que guarda,
    /// así que la misión y las vistas del vuelo anterior hay que apuntarlas antes de abrirlo.
    /// </summary>
    public static void TryRefresh()
    {
        if (!Directory.Exists(PimaxInfo.LogDir)) return;
        try { Refresh(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Lee Pimax, le pone las misiones y las vistas de DCS y los FPS de VectorXR, lo junta con el historial, lo guarda y lo devuelve.</summary>
    public static List<VrSession> Refresh(string? pimaxLogDir = null, string? dcsSavedGames = null, string? historyPath = null, string? vectorXrMetrics = null)
    {
        var (missions, views) = ReadDcsLog(dcsSavedGames ?? DcsBenchmark.FindSavedGames());
        var fresh = WithVectorXr(WithViews(WithMissions(ReadPimax(pimaxLogDir), missions), views), vectorXrMetrics);
        var all = Merge(LoadHistory(historyPath), fresh);
        try { SaveHistory(all, historyPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return all;
    }
}
