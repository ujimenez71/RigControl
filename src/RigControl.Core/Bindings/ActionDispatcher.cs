namespace RigControl.Core.Bindings;

/// <summary>Destino de las acciones K:/B:/L: (SimConnect). Send devuelve false si no se pudo enviar.</summary>
public interface ISimOutput
{
    bool IsConnected { get; }
    bool Send(ActionSpec action);

    /// <summary>Registra en el simulador lo que usa el perfil (eventos, variables).</summary>
    void Prepare(CompiledProfile profile);

    /// <summary>Conecta/reintenta y procesa mensajes. Se llama en cada ciclo; no debe bloquear.</summary>
    void Tick(long timeMs);

    /// <summary>Valores de CompiledProfile.WatchedVars que da este simulador (NaN = sin dato; vacío = ninguno).</summary>
    double[] Values => [];
}

/// <summary>
/// Reparte cada acción a su salida y la registra:
///  - key:  toque en Trigger; en un hold, tecla pulsada en INICIO y soltada en FIN.
///  - K:/B:/L:  se envían en Trigger e INICIO.
///  - D: (DCS-BIOS)  pulsador: toque (1 y 0 a los 50 ms) en Trigger, 1 en INICIO y 0 en FIN;
///    con valor: se envía en Trigger e INICIO.
///  - Con "repeatMs", un hold con K:/B:/L:/D: se reenvía cada tantos ms hasta el FIN (sin registrar
///    cada repetición).
///  - sin prefijo: solo se registra.
///  - lista ("actions"): un paso tras otro desde Tick, con su espera; si falla uno, sigue con los demás.
/// Con dryRun no se envía nada. Sin asignaciones en OnAction/Tick salvo el texto del registro.
/// </summary>
public sealed class ActionDispatcher(KeyboardOutput? keyboard, ISimOutput? sim, bool dryRun, DcsBiosOutput? dcs = null,
                                     Il2Telemetry? il2 = null, Voice.VoiceOutput? voice = null)
    : IActionSink, IDisposable
{
    private const int MaxRepeats = 16;
    private readonly Binding?[] _repeating = new Binding?[MaxRepeats];
    private readonly long[] _nextRepeat = new long[MaxRepeats];
    private double[] _values = [];

    /// <summary>
    /// Estado actual de las variables vigiladas del perfil: A:/L: de SimConnect, D: de DCS-BIOS e I: de IL-2
    /// juntas, por el índice de CompiledProfile.WatchedVars. Se actualiza en cada Tick.
    /// </summary>
    public double[] Values => _values;

    /// <summary>La última acción salió (o era simulada): para no confirmar por voz algo que no se ha enviado.</summary>
    public bool LastSent { get; private set; } = true;

    public void OnAction(Binding binding, ActionPhase phase, long timeMs)
    {
        if (binding.Steps.Length > 0)
        {
            if (phase == ActionPhase.Trigger && !StartMacro(binding, timeMs))
                ConsoleActionSink.Print(binding, phase, "(ya está en marcha: no se repite)");
            return;
        }
        ConsoleActionSink.Print(binding, phase, Execute(binding, binding.Output, phase, timeMs));
    }

    /// <summary>Envía una acción y devuelve la nota para el registro ("" = enviada sin más). Deja LastSent.</summary>
    private string Execute(Binding binding, ActionSpec a, ActionPhase phase, long timeMs)
    {
        var result = "";
        LastSent = true;

        if (a.Kind == ActionKind.Key && a.Keys is { } keys)
        {
            if (dryRun || keyboard is null) result = "(simulado)";
            else if (phase == ActionPhase.Trigger) keyboard.Tap(keys, timeMs, a.PressMs);
            else if (phase == ActionPhase.Start) keyboard.Down(keys);
            else keyboard.Up(keys);
        }
        else if (a.Kind == ActionKind.Listen)
        {
            // Solo afecta a VoiceAttack, no al simulador: vale también en simulación.
            bool? on = phase switch { ActionPhase.Start => true, ActionPhase.End => false, _ => null };
            if (voice is null || !voice.Listen(on)) { result = "(VoiceAttack no está conectado)"; LastSent = false; }
        }
        else if (a.IsExternal)
        {
            if (binding.RepeatMs > 0)
            {
                if (phase == ActionPhase.Start) StartRepeat(binding, timeMs);
                else if (phase == ActionPhase.End) StopRepeat(binding);
            }

            if (dryRun)
            {
                if (phase != ActionPhase.End || a.DcsRelease is not null)
                    result = binding.RepeatMs > 0 && phase == ActionPhase.Start ? $"(simulado, cada {binding.RepeatMs} ms)" : "(simulado)";
            }
            else if (a.Kind == ActionKind.DcsBios)
            {
                if (dcs is null || !dcs.IsActive) { result = "(enviado, pero DCS-BIOS no manda datos)"; LastSent = false; }
                var ok = phase switch
                {
                    ActionPhase.Trigger => dcs?.Send(a, tap: true) ?? false,
                    ActionPhase.Start => dcs?.Send(a, tap: false) ?? false,
                    _ => a.DcsRelease is null || (dcs?.Release(a) ?? false),
                };
                if (!ok && result.Length == 0) result = "(no se pudo enviar a DCS-BIOS)";
                LastSent &= ok;
            }
            else if (phase != ActionPhase.End)
            {
                if (sim is null || !sim.IsConnected) result = "(sin conexión con el simulador)";
                else if (!sim.Send(a)) result = "(el simulador no lo aceptó)";
                LastSent = result.Length == 0;
            }

            if (result.Length == 0 && binding.RepeatMs > 0 && phase == ActionPhase.Start)
                result = $"(repitiendo cada {binding.RepeatMs} ms)";
        }

        return result;
    }

    // ------------------------------------------------------------ listas de acciones

    private const int MaxMacros = 8;
    private readonly Binding?[] _macros = new Binding?[MaxMacros];
    private readonly int[] _macroStep = new int[MaxMacros];
    private readonly long[] _macroAt = new long[MaxMacros];
    private readonly int[] _macroFailed = new int[MaxMacros];

    /// <summary>Una lista ha terminado (todos los pasos y sus esperas): cuántos pasos no han salido.</summary>
    public Action<Binding, int>? MacroFinished { get; set; }

    /// <summary>Listas en marcha (para pruebas).</summary>
    public int ActiveMacros => _macros.Count(m => m is not null);

    /// <summary>
    /// Empieza una lista: el primer paso sale ya y los demás desde Tick. False si esa misma lista está en marcha
    /// (repetirla a medias descolocaría los interruptores) o si hay demasiadas a la vez.
    /// </summary>
    public bool StartMacro(Binding binding, long timeMs)
    {
        if (Array.IndexOf(_macros, binding) >= 0) return false;
        var slot = Array.IndexOf(_macros, null);
        if (slot < 0) return false;
        _macros[slot] = binding;
        _macroStep[slot] = 0;
        _macroFailed[slot] = 0;
        _macroAt[slot] = timeMs;
        ConsoleActionSink.Print(binding, ActionPhase.Trigger, $"({binding.Steps.Length} acciones)");
        RunMacro(slot, timeMs);
        return true;
    }

    /// <summary>Como mucho un paso por ciclo: aunque el bucle se retrase, nunca salen dos pegados.</summary>
    private void RunMacro(int slot, long timeMs)
    {
        if (_macros[slot] is not { } binding || timeMs < _macroAt[slot]) return;
        var i = _macroStep[slot];
        if (i >= binding.Steps.Length)
        {
            _macros[slot] = null;
            var failed = _macroFailed[slot];
            if (failed > 0) Log.Warning($"{binding.Trigger}: {failed} de {binding.Steps.Length} acciones no han salido.");
            MacroFinished?.Invoke(binding, failed);
            return;
        }
        var step = binding.Steps[i];
        var result = Execute(binding, step.Output, ActionPhase.Trigger, timeMs);
        if (!LastSent) _macroFailed[slot]++;
        Log.Action($"   {i + 1}/{binding.Steps.Length}  {step.Action}{(result.Length == 0 ? "" : "  " + result)}");
        _macroStep[slot] = i + 1;
        _macroAt[slot] = timeMs + step.WaitMs;
    }

    /// <summary>Al cambiar o recargar el perfil: lo que falte era de otro avión o de una versión vieja de la lista.</summary>
    private void StopMacros()
    {
        for (var i = 0; i < MaxMacros; i++)
        {
            if (_macros[i] is not { } b) continue;
            Log.Warning($"{b.Trigger}: lista interrumpida en la acción {Math.Min(_macroStep[i] + 1, b.Steps.Length)} de {b.Steps.Length} (ha cambiado el perfil).");
            _macros[i] = null;
        }
    }

    public void Tick(long timeMs)
    {
        keyboard?.Tick(timeMs);
        sim?.Tick(timeMs); // también en --dry: hace falta para saber qué avión hay ("run auto")
        dcs?.Tick(timeMs);
        il2?.Tick(timeMs);
        MergeValues();
        for (var i = 0; i < MaxMacros; i++) RunMacro(i, timeMs);

        for (var i = 0; i < MaxRepeats; i++)
        {
            var b = _repeating[i];
            if (b is null || timeMs < _nextRepeat[i]) continue;
            _nextRepeat[i] += b.RepeatMs;
            if (_nextRepeat[i] <= timeMs) _nextRepeat[i] = timeMs + b.RepeatMs; // el bucle se retrasó: no ráfagas
            if (dryRun) continue;
            if (b.Output.Kind == ActionKind.DcsBios) dcs?.Send(b.Output, tap: false);
            else if (sim is { IsConnected: true }) sim.Send(b.Output);
        }
    }

    public void ProfileLoaded(CompiledProfile profile)
    {
        // EndHolds ya ha cerrado los hold del perfil anterior; esto es solo por seguridad.
        Array.Clear(_repeating);
        StopMacros();
        sim?.Prepare(profile);
        dcs?.Prepare(profile);
        il2?.Prepare(profile);
        _values = new double[profile.WatchedVars.Length];
        MergeValues();
    }

    private void MergeValues()
    {
        var fromSim = sim?.Values ?? [];
        for (var i = 0; i < _values.Length; i++)
            _values[i] = i < fromSim.Length ? fromSim[i] : double.NaN;
        dcs?.Fill(_values);
        il2?.Fill(_values);
    }

    public void Dispose() => keyboard?.ReleaseAll();

    private void StartRepeat(Binding b, long timeMs)
    {
        for (var i = 0; i < MaxRepeats; i++)
        {
            if (_repeating[i] is not null) continue;
            _repeating[i] = b;
            _nextRepeat[i] = timeMs + b.RepeatMs;
            return;
        }
    }

    private void StopRepeat(Binding b)
    {
        for (var i = 0; i < MaxRepeats; i++)
            if (ReferenceEquals(_repeating[i], b)) _repeating[i] = null;
    }

    /// <summary>Cuántas repeticiones hay activas (para pruebas).</summary>
    public int ActiveRepeats => _repeating.Count(r => r is not null);
}
