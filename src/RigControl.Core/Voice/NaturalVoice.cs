using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RigControl.Core.Voice;

/// <summary>Quién dice las respuestas. Si no puede, llama a <c>fallback</c> (la voz de Windows, en VoiceAttack).</summary>
public interface ISpeaker : IDisposable
{
    /// <summary>No bloquea. Una respuesta nueva corta la anterior.</summary>
    void Speak(string text, Action fallback);
}

/// <summary>
/// Ajustes de la pantalla Voz: %APPDATA%\RigControl\voz.json. Los de las respuestas valen sin reiniciar la ejecución; la
/// confianza mínima va en los perfiles de VoiceAttack, así que obliga a reinstalarlos.
/// </summary>
public sealed record VoiceSettings
{
    /// <summary>Voz natural (Piper, si está descargada) o la de Windows que usa el complemento de VoiceAttack.</summary>
    public bool Natural { get; init; } = true;

    /// <summary>1 = normal; 1,2 = un 20 % más rápido.</summary>
    public double Speed { get; init; } = 1;

    /// <summary>0..100.</summary>
    public int Volume { get; init; } = 100;

    /// <summary>Confianza mínima (%) con la que VoiceAttack acepta una frase.</summary>
    public int Confidence { get; init; } = VapFile.DefaultConfidence;

    public const double MinSpeed = 0.6, MaxSpeed = 1.6;

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RigControl", "voz.json");

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    /// <summary>Nunca lanza: si falta o está mal escrito, lo normal.</summary>
    public static VoiceSettings Load(string? path = null)
    {
        try
        {
            var s = JsonSerializer.Deserialize<VoiceSettings>(File.ReadAllText(path ?? DefaultPath), Json) ?? new();
            return s with { Speed = double.IsFinite(s.Speed) ? Math.Clamp(s.Speed, MinSpeed, MaxSpeed) : 1, Volume = Math.Clamp(s.Volume, 0, 100),
                Confidence = Math.Clamp(s.Confidence, VapFile.MinConfidence, VapFile.MaxConfidence) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}

/// <summary>
/// Descarga de Piper (voz neuronal sin conexión, github.com/rhasspy/piper, MIT; usa espeak-ng, GPL-3) y la voz
/// "davefx" (es_ES, grabaciones CC0). No van en el repositorio ni dentro de RigControl: se bajan cuando lo pide el
/// usuario, con la versión y el hash fijados. En %LOCALAPPDATA% y no en %APPDATA%\RigControl, que entra entero en las
/// instantáneas (son unos 100 MB).
/// </summary>
public static class PiperInstall
{
    private const string Model = "es_ES-davefx-medium.onnx";
    private const string Voices = "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/es/es_ES/davefx/medium/";

    private static readonly (string Url, string File, string Sha256)[] Files =
    [
        ("https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip", "piper.zip",
         "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea"),
        (Voices + Model, Model, "6658b03b1a6c316ee4c265a9896abc1393353c2d9e1bca7d66c2c442e222a917"),
        (Voices + Model + ".json", Model + ".json", "0e0dda87c732f6f38771ff274a6380d9252f327dca77aa2963d5fbdf9ec54842"),
    ];

    /// <summary>Lo que ocupa la descarga, aproximado, para la barra de progreso.</summary>
    private const long TotalBytes = 85_000_000;

    public static string DefaultDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RigControl", "piper");

    public static string Exe(string dir) => Path.Combine(dir, "piper", "piper.exe");
    public const string ModelFile = Model;

    public static bool IsInstalled(string? dir = null)
    {
        dir ??= DefaultDir;
        return File.Exists(Exe(dir)) && File.Exists(Path.Combine(dir, Model)) && File.Exists(Path.Combine(dir, Model + ".json"));
    }

    /// <summary>Lo baja todo a una carpeta aparte y solo la pone en su sitio cuando está completa y comprobada.</summary>
    public static async Task InstallAsync(IProgress<double>? progress = null, CancellationToken stop = default, string? dir = null)
    {
        dir ??= DefaultDir;
        var tmp = dir + ".descarga";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        Directory.CreateDirectory(tmp);
        try
        {
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            long done = 0;
            foreach (var (url, file, sha) in Files)
            {
                var path = Path.Combine(tmp, file);
                using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    await using var from = await response.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
                    await using var to = File.Create(path);
                    var buffer = new byte[81920];
                    int n;
                    while ((n = await from.ReadAsync(buffer, stop).ConfigureAwait(false)) > 0)
                    {
                        await to.WriteAsync(buffer.AsMemory(0, n), stop).ConfigureAwait(false);
                        done += n;
                        progress?.Report(Math.Min(1, (double)done / TotalBytes));
                    }
                }
                await using var check = File.OpenRead(path);
                var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, stop).ConfigureAwait(false));
                if (hash != sha) throw new InvalidDataException($"{file} no es el archivo esperado (ha cambiado o la descarga está dañada).");
            }
            var zip = Path.Combine(tmp, "piper.zip");
            ZipFile.ExtractToDirectory(zip, tmp); // rechaza por sí mismo las rutas que se salen de la carpeta
            File.Delete(zip);
            if (!IsInstalled(tmp)) throw new InvalidDataException("El paquete de Piper no trae lo esperado.");
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            Directory.Move(tmp, dir);
            progress?.Report(1);
        }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

/// <summary>
/// Voz natural con Piper. El proceso queda abierto con la voz cargada (una frase corta tarda ~0,05 s): recibe una
/// línea JSON por frase y contesta con la ruta del .wav cuando lo termina. Si RigControl se cierra de golpe, Piper
/// también acaba, porque se le cierra la entrada. Todo en un hilo propio: Speak solo deja el texto.
/// </summary>
public sealed partial class NaturalVoice : ISpeaker
{
    private const int SynthTimeoutMs = 5000;

    private readonly string _dir;
    private readonly string? _settingsPath;
    private readonly Func<byte[]?, bool> _play;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly string _wav = $"salida-{Guid.NewGuid():N}.wav";
    private (string Text, Action Fallback)? _next;
    private readonly object _gate = new();
    private volatile bool _stop;

    // Solo del hilo propio.
    private Process? _piper;
    private double _piperSpeed;
    private VoiceSettings _settings = new();
    private DateTime _settingsTime = DateTime.MinValue;
    private bool _warned;

    /// <param name="play">Para pruebas: recibe el .wav (null = callar). Por defecto, la salida de audio de Windows.</param>
    public NaturalVoice(string? dir = null, string? settingsPath = null, Func<byte[]?, bool>? play = null)
    {
        _dir = dir ?? PiperInstall.DefaultDir;
        _settingsPath = settingsPath;
        _play = play ?? WavPlayer.Play;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Voz natural" };
        _thread.Start();
    }

    public void Speak(string text, Action fallback)
    {
        lock (_gate) _next = (text, fallback); // si aún no se ha dicho la anterior, manda la nueva
        _wake.Set();
    }

    private void Loop()
    {
        try
        {
            ReadSettings();
            if (Usable) EnsurePiper(); // ya cargado para la primera respuesta
        }
        catch (Exception ex) when (IsExpected(ex)) { StopPiper(); }

        while (true)
        {
            _wake.WaitOne();
            if (_stop) break;
            (string Text, Action Fallback)? item;
            lock (_gate) (item, _next) = (_next, null);
            if (item is not { } say) continue;
            try
            {
                ReadSettings();
                if (!Usable) { _play(null); say.Fallback(); continue; }
                var wav = Synthesize(SpellAcronyms(say.Text));
                lock (_gate) if (_next is not null) continue; // ha llegado otra mientras tanto
                SetVolume(wav, _settings.Volume);
                if (!_play(wav)) throw new IOException("no hay salida de audio");
                _warned = false;
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                StopPiper();
                if (!_warned) Log.Warning($"Voz natural: {ex.Message}. Contesta la voz de Windows.");
                _warned = true;
                say.Fallback();
            }
        }
        StopPiper();
        _play(null);
        try { File.Delete(Path.Combine(_dir, _wav)); } catch (Exception ex) when (IsExpected(ex)) { }
    }

    private static bool IsExpected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception or TimeoutException or AggregateException or InvalidDataException;

    private bool Usable => _settings.Natural && PiperInstall.IsInstalled(_dir);

    private void ReadSettings()
    {
        var time = File.GetLastWriteTimeUtc(_settingsPath ?? VoiceSettings.DefaultPath); // 1601 si no existe
        if (time == _settingsTime) return;
        _settingsTime = time;
        _settings = VoiceSettings.Load(_settingsPath);
    }

    private Process EnsurePiper()
    {
        if (_piper is { HasExited: false } && _piperSpeed == _settings.Speed) return _piper;
        StopPiper();
        var info = new ProcessStartInfo(PiperInstall.Exe(_dir))
        {
            WorkingDirectory = _dir, // rutas relativas: a Piper no le gustan las que llevan acentos
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-q", "-m", PiperInstall.ModelFile, "--json-input", "--length_scale",
                                  (1 / _settings.Speed).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) })
            info.ArgumentList.Add(a);
        _piper = Process.Start(info) ?? throw new IOException("Piper no arranca");
        _piperSpeed = _settings.Speed;
        return _piper;
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])\p{Lu}{2,5}(?!\p{L})")]
    private static partial Regex AcronymRegex();

    /// <summary>
    /// Piper lee las siglas como palabras: "APU" -> "A P U", "FM1" -> "F M 1". Se deletrean las de dos o tres letras y
    /// las más largas sin vocales (CMWS); TADS o FLIR se dicen como palabras. Un texto todo en mayúsculas no son siglas.
    /// </summary>
    public static string SpellAcronyms(string text)
    {
        if (!text.Any(char.IsLower) && text.Trim().Contains(' ')) return text;
        return AcronymRegex().Replace(text, m =>
        {
            var word = m.Value;
            if (word == "OK" || word.Length > 3 && word.IndexOfAny(Vowels) >= 0) return word;
            var digit = m.Index + m.Length < text.Length && char.IsDigit(text[m.Index + m.Length]);
            return string.Join(' ', word.ToCharArray()) + (digit ? " " : "");
        });
    }

    private static readonly char[] Vowels = [.. "AEIOUÁÉÍÓÚÜ"];

    private byte[] Synthesize(string text)
    {
        var piper = EnsurePiper();
        var path = Path.Combine(_dir, _wav);
        File.Delete(path);
        piper.StandardInput.WriteLine(JsonSerializer.Serialize(new Dictionary<string, string> { ["text"] = text, ["output_file"] = _wav }));
        piper.StandardInput.Flush();
        var answer = piper.StandardOutput.ReadLineAsync();
        if (!answer.Wait(SynthTimeoutMs)) throw new TimeoutException("Piper no contesta");
        if (answer.Result is null) throw new IOException("Piper se ha cerrado");
        return File.ReadAllBytes(path);
    }

    private void StopPiper()
    {
        if (_piper is not { } p) return;
        _piper = null;
        try
        {
            if (!p.HasExited) p.Kill();
        }
        catch (Exception ex) when (IsExpected(ex)) { }
        p.Dispose();
    }

    /// <summary>Baja el volumen de las muestras (PCM de 16 bits) sin tocar la cabecera ni el volumen de Windows.</summary>
    internal static void SetVolume(byte[] wav, int volume)
    {
        if (volume >= 100) return;
        var data = wav.AsSpan().IndexOf("data"u8);
        if (data < 0 || data + 8 > wav.Length) return;
        var samples = MemoryMarshal.Cast<byte, short>(wav.AsSpan(data + 8));
        var gain = volume / 100.0 * (volume / 100.0); // el oído no es lineal: así el 50 % suena a la mitad
        foreach (ref var s in samples) s = (short)(s * gain);
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread.Join(SynthTimeoutMs + 1000)) _wake.Dispose();
    }
}

/// <summary>Reproduce un .wav en la salida de audio predeterminada, sin esperar; el siguiente corta al anterior.</summary>
internal static class WavPlayer
{
    private static readonly object Gate = new();
    private static IntPtr _playing;

    public static bool Play(byte[]? wav)
    {
        lock (Gate)
        {
            PlaySound(IntPtr.Zero, IntPtr.Zero, 0); // para y deja libre la memoria de la anterior
            if (_playing != IntPtr.Zero) { Marshal.FreeHGlobal(_playing); _playing = IntPtr.Zero; }
            if (wav is null) return true;
            _playing = Marshal.AllocHGlobal(wav.Length);
            Marshal.Copy(wav, 0, _playing, wav.Length);
            return PlaySound(_playing, IntPtr.Zero, 0x0001 /* ASYNC */ | 0x0002 /* NODEFAULT */ | 0x0004 /* MEMORY */);
        }
    }

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
}
