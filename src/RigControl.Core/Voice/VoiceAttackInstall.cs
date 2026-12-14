using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.Win32;
using RigControl.Core.Bindings;

namespace RigControl.Core.Voice;

public enum VoiceCheckLevel { Ok, Warning, Error }

/// <summary>Una línea del diagnóstico de la pantalla Voz.</summary>
public sealed record VoiceCheck(VoiceCheckLevel Level, string Title, string Detail);

/// <summary>Opciones de VoiceAttack que nos importan (user.config); null = no se sabe.</summary>
public sealed record VoiceAttackOptions(bool? Plugins, bool? RunAsAdmin);

/// <summary>
/// VoiceAttack en este equipo: dónde está, si está listo y la instalación del complemento y de los perfiles de voz.
/// Instalar = copiar el complemento a Apps\RigControl y el paquete de perfiles a Apps\Import (VoiceAttack lo importa
/// al arrancar). Está en Archivos de programa, así que se hace con un segundo proceso elevado (aviso de UAC).
/// Nunca se cierra VoiceAttack ni se tocan sus opciones, sus otros perfiles ni otros complementos.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class VoiceAttackInstall
{
    public const string ProcessName = "VoiceAttack";
    public const string PluginFile = "RigControl.VoiceAttack.dll";
    public const string PackageFile = "RigControl.vax";

    /// <summary>Argumento con el que la app o RigProbe se relanzan elevados: "--instalar-voz carpeta paquete resultado".</summary>
    public const string ElevatedArg = "--instalar-voz";

    public required string Dir { get; init; }
    public required Version Version { get; init; }

    public string Exe => Path.Combine(Dir, "VoiceAttack.exe");
    public string PluginPath => Path.Combine(Dir, "Apps", "RigControl", PluginFile);
    public string PendingPackage => Path.Combine(Dir, "Apps", "Import", PackageFile);

    /// <summary>Los complementos de VoiceAttack 2 son de .NET moderno: el nuestro es para la 1.x.</summary>
    public bool Supported => Version.Major == 1;

    public static string StagingDir => Path.Combine(Path.GetDirectoryName(DeviceCatalog.DefaultPath)!, "voz");

    public static VoiceAttackInstall? Find()
    {
        foreach (var dir in Candidates())
        {
            var exe = Path.Combine(dir, "VoiceAttack.exe");
            if (!File.Exists(exe)) continue;
            var info = FileVersionInfo.GetVersionInfo(exe);
            return new VoiceAttackInstall { Dir = Path.TrimEndingDirectorySeparator(dir), Version = new Version(info.FileMajorPart, info.FileMinorPart) };
        }
        return null;
    }

    private static IEnumerable<string> Candidates()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (var name in uninstall?.GetSubKeyNames() ?? [])
            {
                using var key = uninstall!.OpenSubKey(name);
                if (key?.GetValue("DisplayName") is string d && d.StartsWith("VoiceAttack", StringComparison.OrdinalIgnoreCase) &&
                    key.GetValue("InstallLocation") is string { Length: > 0 } location)
                    yield return location;
            }
        }
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VoiceAttack");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "VoiceAttack");
    }

    public static bool IsRunning()
    {
        var list = Process.GetProcessesByName(ProcessName);
        foreach (var p in list) p.Dispose();
        return list.Length > 0;
    }

    /// <summary>Lee las opciones de la última sesión de VoiceAttack (el user.config más reciente).</summary>
    public static VoiceAttackOptions ReadOptions(string? root = null)
    {
        root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceAttack.com");
        try
        {
            if (!Directory.Exists(root)) return new(null, null);
            var file = new DirectoryInfo(root).EnumerateFiles("user.config", SearchOption.AllDirectories).MaxBy(f => f.LastWriteTimeUtc);
            if (file is null) return new(null, null);
            var settings = XDocument.Load(file.FullName).Descendants("setting").ToList();
            bool? Read(string name) =>
                bool.TryParse(settings.FirstOrDefault(s => (string?)s.Attribute("name") == name)?.Element("value")?.Value, out var v) ? v : null;
            return new(Read("EnablePlugins"), Read("RunAsAdmin"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return new(null, null); }
    }

    // ------------------------------------------------------------ perfiles y diagnóstico

    /// <summary>Perfiles sin errores de la carpeta que llevan "voice".</summary>
    public static List<CompiledProfile> ProfilesWithVoice(string? dir = null)
    {
        dir ??= ProfileFile.ProfilesDir;
        var result = new List<CompiledProfile>();
        if (!Directory.Exists(dir)) return result;
        foreach (var path in Directory.GetFiles(dir, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var (profile, _) = ProfileCompiler.Compile(ProfileFile.Load(path));
                if (profile is not { Voice.Length: > 0 }) continue;
                profile.SourcePath = Path.GetFullPath(path);
                result.Add(profile);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException) { }
        }
        return result;
    }

    public static byte[] PluginBytes()
    {
        using var s = typeof(VoiceAttackInstall).Assembly.GetManifestResourceStream("RigControl.Voice.Plugin")
                      ?? throw new InvalidOperationException("RigControl se ha compilado sin el complemento de VoiceAttack.");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    public bool PluginInstalled => File.Exists(PluginPath);
    public bool PluginUpToDate => PluginInstalled && SameContent(PluginPath, PluginBytes());

    public static List<VoiceCheck> Check(VoiceAttackInstall? va, VoiceAttackOptions options, bool running, int profiles, bool hasSpanish)
    {
        var list = new List<VoiceCheck>();
        void Add(VoiceCheckLevel l, string t, string d) => list.Add(new(l, t, d));
        if (va is null)
        {
            Add(VoiceCheckLevel.Error, "VoiceAttack no está instalado", "No se encuentra VoiceAttack.exe en este equipo.");
            return list;
        }
        if (!va.Supported)
        {
            Add(VoiceCheckLevel.Error, $"VoiceAttack {va.Version} no es compatible", "El complemento de RigControl es para VoiceAttack 1.x.");
            return list;
        }
        Add(VoiceCheckLevel.Ok, $"VoiceAttack {va.Version}", $"{va.Dir}{(running ? " · abierto ahora" : " · cerrado")}");

        if (options.Plugins == false)
            Add(VoiceCheckLevel.Error, "Los complementos están desactivados", "Activa «Enable Plugin Support» en las opciones de VoiceAttack y reinícialo.");
        if (!va.PluginInstalled)
            Add(VoiceCheckLevel.Error, "Falta el complemento de RigControl", "Pulsa «Instalar en VoiceAttack».");
        else if (!va.PluginUpToDate)
            Add(VoiceCheckLevel.Warning, "El complemento instalado es de otra versión", "Cierra VoiceAttack y pulsa «Instalar en VoiceAttack».");
        else Add(VoiceCheckLevel.Ok, "Complemento de RigControl instalado", va.PluginPath);

        if (File.Exists(va.PendingPackage))
            Add(VoiceCheckLevel.Warning, "Perfiles de voz pendientes de importar", running
                ? "Cierra y vuelve a abrir VoiceAttack: los importa al arrancar." : "Abre VoiceAttack: los importa al arrancar.");
        if (options.RunAsAdmin == true)
            Add(VoiceCheckLevel.Warning, "VoiceAttack arranca como administrador",
                "Windows puede pedir permiso cada vez que se abre. Para RigControl no hace falta, porque las órdenes las envía él: se quita en las opciones de VoiceAttack, «Run as administrator».");
        if (!hasSpanish)
            Add(VoiceCheckLevel.Warning, "Windows no tiene reconocimiento de voz en español", "Añádelo en Configuración > Hora e idioma > Voz, o escribe las frases en el idioma que reconozca.");
        if (profiles == 0)
            Add(VoiceCheckLevel.Warning, "Ningún perfil tiene órdenes de voz", "Añádelas en Perfiles > Editar > pestaña Voz.");
        return list;
    }

    /// <summary>Hay un reconocedor de voz de escritorio (SAPI, el que usa VoiceAttack) en español.</summary>
    public static bool HasSpanishRecognizer()
    {
        using var tokens = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Speech\Recognizers\Tokens");
        foreach (var name in tokens?.GetSubKeyNames() ?? [])
        {
            using var attributes = tokens!.OpenSubKey(name + @"\Attributes");
            // Idiomas en hexadecimal separados por ";" ("c0a;40a"): los 10 bits bajos son el idioma (0x0A = español).
            foreach (var lang in (attributes?.GetValue("Language") as string ?? "").Split(';'))
                if (int.TryParse(lang, System.Globalization.NumberStyles.HexNumber, null, out var id) && (id & 0x3FF) == 0x0A) return true;
        }
        return false;
    }

    // ------------------------------------------------------------ instalar

    /// <summary>
    /// Prepara el paquete y lo instala. Si la carpeta no se deja escribir, relanza este mismo programa elevado solo
    /// para copiar. Devuelve null si todo fue bien, o el motivo del fallo.
    /// </summary>
    public string? Install(IReadOnlyList<CompiledProfile> profiles)
    {
        if (!Supported) return $"VoiceAttack {Version} no es compatible: hace falta la 1.x.";
        if (profiles.Count == 0) return "Ningún perfil tiene órdenes de voz.";
        Directory.CreateDirectory(StagingDir);
        var package = Path.Combine(StagingDir, PackageFile);
        var confidence = VoiceSettings.Load().Confidence;
        File.WriteAllBytes(package, VapFile.Package(profiles, confidence));
        // También sueltos, por si se prefiere importarlos a mano.
        foreach (var old in Directory.GetFiles(StagingDir, "RigControl - *.vap")) File.Delete(old);
        foreach (var p in profiles) VapFile.Build(p, confidence).Save(Path.Combine(StagingDir, VapFile.FileName(p)));

        if (PluginInstalled && !PluginUpToDate && IsRunning())
            return "Cierra VoiceAttack: tiene en uso la versión anterior del complemento.";

        try
        {
            CopyFiles(Dir, package);
            return null;
        }
        catch (UnauthorizedAccessException) { } // lo normal en Archivos de programa
        catch (IOException ex) { return ex.Message; }
        return InstallElevated(package);
    }

    private string? InstallElevated(string package)
    {
        var result = Path.Combine(StagingDir, "instalar.txt");
        File.Delete(result);
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        foreach (var a in new[] { ElevatedArg, Dir, package, result }) info.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(info);
            if (p is null) return "No se pudo pedir permiso de administrador.";
            if (!p.WaitForExit(60000)) return "La copia con permiso de administrador no ha terminado en un minuto.";
            if (p.ExitCode == 0) return null;
            return File.Exists(result) ? File.ReadAllText(result) : $"La copia con permiso de administrador falló (código {p.ExitCode}).";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "Cancelado: hace falta permiso de administrador para copiar en la carpeta de VoiceAttack.";
        }
        catch (Win32Exception ex) { return ex.Message; }
    }

    /// <summary>
    /// Si los argumentos son los de la copia elevada, la hace y devuelve el código de salida; si no, null. La app y
    /// RigProbe lo llaman nada más arrancar.
    /// </summary>
    public static int? RunElevated(string[] args)
    {
        if (args.Length != 4 || args[0] != ElevatedArg) return null;
        try
        {
            CopyFiles(args[1], args[2]);
            return 0;
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(args[3], ex.Message); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return 1;
        }
    }

    /// <summary>Copia el complemento (el que lleva dentro este programa) y el paquete de perfiles.</summary>
    public static void CopyFiles(string dir, string package)
    {
        if (!File.Exists(Path.Combine(dir, "VoiceAttack.exe"))) throw new IOException($"En {dir} no está VoiceAttack.");
        // Se lee una sola vez, se comprueba y se escribe eso mismo: lo importa un programa que suele ir elevado.
        var bytes = File.ReadAllBytes(package);
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
            if (zip.Entries.FirstOrDefault(e => e.FullName != e.Name || !e.Name.EndsWith(".vap", StringComparison.OrdinalIgnoreCase)) is { } bad)
                throw new IOException($"El paquete lleva algo que no es un perfil de voz: {bad.FullName}");

        var plugin = PluginBytes();
        var target = Path.Combine(dir, "Apps", "RigControl", PluginFile);
        if (!SameContent(target, plugin))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, plugin);
        }
        var import = Path.Combine(dir, "Apps", "Import");
        Directory.CreateDirectory(import);
        File.WriteAllBytes(Path.Combine(import, PackageFile), bytes);
    }

    private static bool SameContent(string path, byte[] content)
    {
        try { return File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
