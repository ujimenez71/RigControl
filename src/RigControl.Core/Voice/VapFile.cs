using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using RigControl.Core.Bindings;

namespace RigControl.Core.Voice;

/// <summary>
/// Genera el perfil de VoiceAttack (.vap) de un perfil de RigControl con "voice": una orden por frase, que solo
/// llama al complemento de RigControl con la clave de la frase. Qué se hace lo decide RigControl al recibirla: por
/// eso cambiar acciones, condiciones o respuestas no obliga a reinstalar nada; cambiar frases o la confianza mínima, sí (ver Tag).
/// Los elementos y su orden son los de los perfiles que exporta VoiceAttack 1.x.
/// </summary>
public static class VapFile
{
    /// <summary>Identificador del complemento (VA_Id en src/RigControl.VoiceAttack).</summary>
    public static readonly Guid PluginId = new("6f0c2b6e-6a0b-4d0e-9a7e-5d3b1f7c24a1");

    /// <summary>Confianza mínima (%) para aceptar una frase: con 0 cualquier ruido parecido acciona la cabina.
    /// Se cambia en la pantalla Voz (VoiceSettings); con 60, siglas como «apu» se quedaban a las puertas (54).</summary>
    public const int DefaultConfidence = 50;
    public const int MinConfidence = 20, MaxConfidence = 90;

    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    public static string Title(string profileName) => "RigControl - " + profileName;

    /// <summary>Identificador estable del perfil de voz: sale del nombre del archivo, así reinstalar sustituye al anterior.</summary>
    public static Guid Id(CompiledProfile profile) =>
        StableGuid("perfil:" + (profile.SourcePath is { } p ? Path.GetFileNameWithoutExtension(p) : profile.Name).ToLowerInvariant());

    /// <summary>Huella de lo que VoiceAttack tiene que saber (nombre, frases y confianza mínima); va en AuthorTag1.</summary>
    public static string Tag(CompiledProfile profile, int confidence = DefaultConfidence)
    {
        var text = profile.Name + "\n" + confidence + "\n" + string.Join("\n", profile.Voice.Select(v => v.Key).Distinct().Order(StringComparer.Ordinal));
        return "rigcontrol-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12].ToLowerInvariant();
    }

    public static XDocument Build(CompiledProfile profile, int confidence = DefaultConfidence)
    {
        var id = Id(profile);
        var commands = profile.Voice.GroupBy(v => v.Key).Select(g => Command(id, g.Key, Describe(g.First())));
        var root = new XElement("Profile",
            new XAttribute(XNamespace.Xmlns + "xsi", Xsi.NamespaceName),
            new XElement("HasMB", false),
            new XElement("Id", id),
            new XElement("Name", Title(profile.Name)),
            new XElement("Commands", commands),
            new XElement("OverrideGlobal", false),
            new XElement("OverrideMouse", false),
            new XElement("OverrideStop", false),
            new XElement("DisableShortcuts", false),
            new XElement("UseOverrideListening", false),
            new XElement("OverrideJoystickGlobal", false),
            Nil("ReferencedProfile"),
            new XElement("ExportVAVersion", "1.8.9"),
            new XElement("ExportOSVersionMajor", 10),
            new XElement("ExportOSVersionMinor", 0),
            new XElement("OverrideConfidence", true),
            new XElement("Confidence", confidence),
            new XElement("CatchAllEnabled", false),
            Nil("CatchAllId"),
            new XElement("InitializeCommandEnabled", false),
            Nil("InitializeCommandId"),
            new XElement("UseProcessOverride", false),
            new XElement("ProcessOverrideAciveWindow", true), // así lo escribe VoiceAttack
            new XElement("DictationCommandEnabled", false),
            Nil("DictationCommandId"),
            new XElement("EnableProfileSwitch", false),
            new XElement("GroupCategory", false),
            new XElement("IS", 0),
            new XElement("IO", 0),
            new XElement("IP", 0),
            new XElement("BE", 0),
            new XElement("UnloadCommandEnabled", false),
            Nil("UnloadCommandId"),
            new XElement("BlockExternal", false),
            Nil("AuthorID"),
            Nil("ProductID"),
            new XElement("CR", 0),
            new XElement("InternalID", id),
            new XElement("PR", 0),
            new XElement("CO", 1), // al reinstalar se conservan las opciones del perfil que haya puesto el usuario
            new XElement("OP", 1), // sustituye al perfil con el mismo InternalID (importación por Apps\Import)
            new XElement("CV", 1),
            new XElement("PD", 0),
            new XElement("PE", 0),
            new XElement("AuthorTag1", Tag(profile, confidence)));
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    /// <summary>Paquete .vax (un .zip con los .vap en la raíz). Solo perfiles: nunca lleva carpeta Apps.</summary>
    public static byte[] Package(IEnumerable<CompiledProfile> profiles, int confidence = DefaultConfidence)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var p in profiles)
            {
                using var entry = zip.CreateEntry(FileName(p), CompressionLevel.Optimal).Open();
                Build(p, confidence).Save(entry);
            }
        return stream.ToArray();
    }

    public static string FileName(CompiledProfile p) =>
        string.Join("_", Title(p.Name).Split(Path.GetInvalidFileNameChars())) + ".vap";

    private static string Describe(VoiceCommand v) =>
        v.Binding.Description ?? (v.HasAction ? ActionDescriber.Describe(v.Binding) : "Responde con datos del simulador");

    private static XElement Command(Guid profile, string key, string description)
    {
        var id = StableGuid($"{profile}:{key}");
        return new XElement("Command",
            Nil("Referrer"),
            new XElement("ExecType", 3),
            new XElement("Confidence", 0),
            new XElement("IsSubCommand", false),
            new XElement("IsOverride", false),
            new XElement("BaseId", id),
            new XElement("OriginId", Guid.Empty),
            new XElement("SessionEnabled", true),
            new XElement("Id", id),
            new XElement("CommandString", key),
            new XElement("ActionSequence", new XElement("CommandAction",
                new XElement("PairingSet", false),
                new XElement("PairingSetElse", false),
                new XElement("Ordinal", 0),
                Nil("ConditionMet"),
                new XElement("IndentLevel", 0),
                new XElement("ConditionSkip", false),
                new XElement("IsSuffixAction", false),
                new XElement("DecimalTransient1", 0),
                new XElement("Id", StableGuid($"{id}:accion")),
                new XElement("ActionType", "ExternalInvoke"),
                new XElement("Duration", 0),
                new XElement("Delay", 0),
                new XElement("KeyCodes"),
                new XElement("Context", PluginId),
                new XElement("Context2"),
                new XElement("Context3"),
                new XElement("Context4", key), // contexto que recibe el complemento
                new XElement("X", 1),          // esperar a que vuelva (vuelve al momento)
                new XElement("Y", 0),
                new XElement("Z", 0),
                new XElement("InputMode", 0),
                new XElement("ConditionPairing", 0),
                new XElement("ConditionGroup", 0),
                new XElement("ConditionStartOperator", 0),
                new XElement("ConditionStartValue", 0),
                new XElement("ConditionStartValueType", 0),
                new XElement("ConditionStartType", 0),
                new XElement("DecimalContext1", 0),
                new XElement("DecimalContext2", 0),
                new XElement("DateContext1", "0001-01-01T00:00:00"),
                new XElement("DateContext2", "0001-01-01T00:00:00"),
                new XElement("Disabled", false))),
            new XElement("Async", true),
            new XElement("Enabled", true),
            new XElement("Description", description),
            new XElement("Category", "RigControl"),
            new XElement("UseShortcut", false),
            new XElement("keyValue", 0),
            new XElement("keyShift", 0),
            new XElement("keyAlt", 0),
            new XElement("keyCtrl", 0),
            new XElement("keyWin", 0),
            new XElement("keyPassthru", true),
            new XElement("UseSpokenPhrase", true),
            new XElement("onlyKeyUp", false),
            new XElement("RepeatNumber", 2),
            new XElement("RepeatType", 0),
            new XElement("CommandType", 0),
            new XElement("SourceProfile", Guid.Empty),
            new XElement("UseConfidence", false),
            new XElement("minimumConfidenceLevel", 0),
            new XElement("UseJoystick", false),
            new XElement("joystickNumber", 0),
            new XElement("joystickButton", 0),
            new XElement("joystickNumber2", 0),
            new XElement("joystickButton2", 0),
            new XElement("joystickUp", false),
            new XElement("KeepRepeating", false),
            new XElement("UseProcessOverride", false),
            new XElement("ProcessOverrideActiveWindow", true),
            new XElement("LostFocusStop", false),
            new XElement("PauseLostFocus", false),
            new XElement("LostFocusBackCompat", true),
            new XElement("UseMouse", false),
            Nil("InternalId"),
            Nil("HasInput"));
    }

    private static XElement Nil(string name) => new(name, new XAttribute(Xsi + "nil", true));

    private static Guid StableGuid(string text) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes("rigcontrol-voz:" + text)).AsSpan(0, 16));
}
