using System.Globalization;
using RigControl.Core.Bindings;

namespace RigControl.Core.Voice;

/// <summary>
/// La parte de voz de una ejecución: recoge las frases que reconoce VoiceAttack, le pide que cambie a su perfil
/// cuando cambia el de RigControl y contesta: con la voz natural (speaker) o, si no la hay o falla, con la de Windows
/// del complemento. Todo en el hilo del bucle.
/// </summary>
public sealed class VoiceOutput(IVoiceLink link, ISpeaker? speaker = null, Func<int>? confidence = null) : IDisposable
{
    public const string NoData = "Sin datos del simulador";
    public const string NotSent = "No se ha podido enviar";
    public const string AlreadyRunning = "Ya está en marcha";
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    private CompiledProfile? _profile;
    private string _tag = "";
    private bool _hello;
    private volatile string _vaProfile = "";
    private volatile string _problem = "";

    public bool Active => _profile is { Voice.Length: > 0 };
    public bool Connected => link.Connected && _hello;

    /// <summary>Perfil activo en VoiceAttack.</summary>
    public string VoiceAttackProfile => _vaProfile;

    /// <summary>Qué hay que arreglar (falta el perfil de voz, está anticuado...); vacío = todo bien.</summary>
    public string Problem => _problem;

    /// <summary>Última frase recibida (para la pantalla Ejecución).</summary>
    public string LastPhrase { get; private set; } = "";

    public void SetProfile(CompiledProfile profile)
    {
        _profile = profile;
        _tag = VapFile.Tag(profile, confidence?.Invoke() ?? VapFile.DefaultConfidence);
        _problem = "";
        if (Active) Log.Info($"Voz: {profile.Voice.Length} orden(es).");
        Announce();
    }

    /// <summary>Pide a VoiceAttack el perfil que toca. Si el de RigControl no tiene voz, se deja el que haya.</summary>
    private void Announce()
    {
        if (_profile is not { } p || !Active || !_hello) return;
        link.Send("perfil", VapFile.Id(p).ToString(), VapFile.Title(p.Name));
        // Con un botón para hablar, se empieza sin escuchar.
        if (p.Bindings.Any(b => b.Output.Kind == ActionKind.Listen && b.Gesture == Gesture.Hold)) link.Send("escuchar", "0");
    }

    /// <summary>Siguiente frase reconocida, o null. Atiende de paso a los demás mensajes.</summary>
    public string? Next()
    {
        if (!link.Connected && _hello)
        {
            _hello = false;
            _vaProfile = "";
            Log.Info("Voz: VoiceAttack desconectado.");
        }
        while (link.TryReceive(out var m))
        {
            switch (m.Verb)
            {
                case "hola":
                    _hello = true;
                    Log.Info($"Voz: VoiceAttack {m.Arg(0)} conectado.");
                    SetVaProfile(m.Arg(1), m.Arg(2));
                    Announce();
                    break;
                case "perfil":
                    SetVaProfile(m.Arg(0), m.Arg(1));
                    break;
                case "sinperfil":
                    SetProblem($"VoiceAttack no tiene el perfil «{VapFile.Title(_profile?.Name ?? "")}»: instálalo desde la pantalla Voz.");
                    break;
                case "frase":
                    LastPhrase = m.Arg(1).Length > 0 ? m.Arg(1) : m.Arg(0);
                    return m.Arg(0);
            }
        }
        return null;
    }

    private void SetVaProfile(string name, string tag)
    {
        _vaProfile = name;
        if (!Active || _profile is null || !name.Equals(VapFile.Title(_profile.Name), StringComparison.OrdinalIgnoreCase)) return;
        if (tag == _tag) _problem = "";
        else SetProblem("Las frases o el nivel mínimo han cambiado desde que se instaló el perfil de VoiceAttack: vuelve a instalarlo desde la pantalla Voz.");
    }

    private void SetProblem(string text)
    {
        if (_problem == text) return;
        _problem = text;
        Log.Warning($"Voz: {text}");
    }

    /// <summary>
    /// Ejecuta una orden con el repartidor y contesta: enseguida si es una acción, al terminar si es una lista
    /// (ver MacroFinished).
    /// </summary>
    public void Execute(VoiceCommand command, ActionDispatcher dispatcher, in IcpContext ctx, long timeMs)
    {
        if (command.Binding.Steps.Length > 0)
        {
            if (!dispatcher.StartMacro(command.Binding, timeMs)) Say(AlreadyRunning);
            return;
        }
        dispatcher.OnAction(command.Binding, ActionPhase.Trigger, timeMs);
        Reply(command, ctx, command.HasAction && !dispatcher.LastSent ? 1 : 0);
    }

    /// <summary>Ha terminado una lista de acciones: si era de una orden de voz, contesta.</summary>
    public void MacroFinished(Binding binding, in IcpContext ctx, int failed)
    {
        foreach (var v in _profile?.Voice ?? [])
            if (ReferenceEquals(v.Binding, binding)) Reply(v, ctx, failed);
    }

    /// <summary>Contesta a una orden. Si algo no salió, se dice eso y no la confirmación.</summary>
    private void Reply(VoiceCommand command, in IcpContext ctx, int failed)
    {
        if (failed > 0)
        {
            var total = command.Binding.Steps.Length;
            Say(failed < total ? $"{NotSent} todo: {(failed == 1 ? "ha fallado 1 acción" : $"han fallado {failed} acciones")} de {total}" : NotSent);
            return;
        }
        if (command.Reply is null) return;
        Say(IcpTemplate.RenderText(command.Reply, ctx, Spanish) ?? NoData);
    }

    private void Say(string text)
    {
        if (speaker is null) link.Send("decir", text);
        else speaker.Speak(text, () => link.Send("decir", text));
    }

    /// <summary>Botón para hablar: 1 = escuchar, 0 = dejar de escuchar, null = alternar.</summary>
    public bool Listen(bool? on)
    {
        if (!Connected) return false;
        link.Send("escuchar", on switch { true => "1", false => "0", _ => "alternar" });
        return true;
    }

    public void Dispose()
    {
        speaker?.Dispose(); // antes: puede usar el enlace
        link.Dispose();
    }
}
