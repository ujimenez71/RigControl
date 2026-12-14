using RigControl.Core.Bindings;

namespace RigControl.Core.Voice;

/// <summary>Una orden de voz compilada: la frase, la acción (como un binding más) y lo que se contesta.</summary>
public sealed class VoiceCommand
{
    /// <summary>Posición en el JSON, base 1.</summary>
    public required int Number { get; init; }

    /// <summary>"say" normalizado: la clave que manda VoiceAttack al reconocer la frase.</summary>
    public required string Key { get; init; }

    /// <summary>Todas las frases que la disparan.</summary>
    public required string[] Phrases { get; init; }

    /// <summary>Acción y condición, para reutilizar el reparto y el registro de los bindings.</summary>
    public required Binding Binding { get; init; }

    /// <summary>False si solo contesta (una consulta: "altitud" -> "{A:INDICATED ALTITUDE, feet|0} pies").</summary>
    public required bool HasAction { get; init; }

    /// <summary>Respuesta hablada (plantilla con valores del simulador), o null.</summary>
    public IcpLine? Reply { get; init; }

    internal bool Matched;
}

/// <summary>Qué pasó con una frase recibida de VoiceAttack.</summary>
public enum VoiceResult { Done, NoCondition, Unknown }
