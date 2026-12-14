using RigControl.Core.Voice;
using RigControl.Core.WinWing;

namespace RigControl.Core.Bindings;

/// <summary>Valida un ProfileFile y lo compila. Acumula todos los errores en vez de parar en el primero.</summary>
public sealed class ProfileCompiler
{
    private readonly ProfileFile _file;
    private readonly List<string> _errors = [];
    private readonly List<string> _aliases = [];
    private readonly List<string> _keys = [];
    private readonly Dictionary<string, int> _aliasIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<InputRef> _inputs = [];
    private readonly List<string> _inputNames = [];
    private readonly Dictionary<InputRef, int> _slots = [];
    private readonly Dictionary<string, Condition> _layers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _layersInProgress = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Variables del simulador vigiladas (luces y condiciones "state"), sin repetir.</summary>
    private readonly List<SimVarSpec> _vars = [];
    private int _hysteresis;

    private static readonly string[] AxisNames = ["x", "y", "z", "rx", "ry", "rz", "s0", "s1"];

    private ProfileCompiler(ProfileFile file) => _file = file;

    public static (CompiledProfile? Profile, List<string> Errors) Compile(ProfileFile file)
    {
        var c = new ProfileCompiler(file);
        var profile = c.Run();
        return (c._errors.Count == 0 ? profile : null, c._errors);
    }

    /// <summary>
    /// Simulador del perfil: "sim" si lo tiene (comprobando que encaja con "aircraft"), o deducido.
    /// Público para la pantalla Perfiles, que lo muestra aunque el perfil tenga otros errores.
    /// </summary>
    public static SimKind ResolveSim(ProfileFile file, out string? error)
    {
        error = null;
        var patterns = file.Aircraft.Where(a => !string.IsNullOrWhiteSpace(a) && a.Trim() != "*").Select(a => a.Trim()).ToList();
        var dcs = patterns.Where(IsDcs).ToList();
        var il2 = patterns.Where(IsIl2).ToList();
        var msfs = patterns.Where(a => !IsDcs(a) && !IsIl2(a)).ToList();

        if (string.IsNullOrWhiteSpace(file.Sim))
        {
            var kinds = (dcs.Count > 0 ? 1 : 0) + (il2.Count > 0 ? 1 : 0) + (msfs.Count > 0 ? 1 : 0);
            if (kinds > 1)
                error = $"aircraft: mezcla aviones de varios simuladores ({string.Join(", ", patterns)}); " +
                        "haz un perfil para cada simulador.";
            return dcs.Count > 0 ? SimKind.Dcs : il2.Count > 0 ? SimKind.Il2 : msfs.Count > 0 ? SimKind.Msfs : SimKind.General;
        }

        switch (file.Sim.Trim().ToLowerInvariant())
        {
            case "msfs" or "msfs2024":
                if (dcs.Count + il2.Count > 0) error = $"sim es \"msfs\" pero aircraft tiene aviones de otro simulador: {string.Join(", ", dcs.Concat(il2))}.";
                return SimKind.Msfs;
            case "dcs":
                if (msfs.Count > 0)
                    error = $"sim es \"dcs\": los aviones van con el prefijo \"dcs:\" (p. ej. \"dcs:{msfs[0]}\"), no \"{msfs[0]}\".";
                else if (il2.Count > 0) error = $"sim es \"dcs\" pero aircraft tiene aviones de IL-2: {string.Join(", ", il2)}.";
                return SimKind.Dcs;
            case "il2" or "il-2":
                if (msfs.Count > 0)
                    error = $"sim es \"il2\": los aviones van con el prefijo \"il2:\" (p. ej. \"il2:{msfs[0]}\"), no \"{msfs[0]}\".";
                else if (dcs.Count > 0) error = $"sim es \"il2\" pero aircraft tiene aviones de DCS: {string.Join(", ", dcs)}.";
                return SimKind.Il2;
            case "general" or "any" or "*":
                if (patterns.Count > 0)
                    error = "sim es \"general\": no puede llevar aviones concretos en aircraft (solo \"*\" o nada).";
                return SimKind.General;
            default:
                error = $"sim \"{file.Sim}\" desconocido: usa \"msfs\", \"dcs\", \"il2\" o \"general\".";
                return SimKind.General;
        }

        static bool IsDcs(string a) => a.StartsWith("dcs:", StringComparison.OrdinalIgnoreCase);
        static bool IsIl2(string a) => a.StartsWith("il2:", StringComparison.OrdinalIgnoreCase);
    }

    private CompiledProfile Run()
    {
        var t = _file.Timing;
        if (t.LongMs <= 0 || t.DoubleMs <= 0 || t.SequenceMs <= 0)
            _errors.Add("timing: longMs, doubleMs y sequenceMs deben ser mayores que 0.");

        if (_file.Aircraft.Any(string.IsNullOrWhiteSpace))
            _errors.Add("aircraft: no puede haber nombres vacíos (usa \"*\" como comodín).");

        var sim = ResolveSim(_file, out var simError);
        if (simError is not null) _errors.Add(simError);

        if (_file.AxisHysteresis is < 0 or > 20)
            _errors.Add("axisHysteresis: debe estar entre 0 y 20 (% del recorrido).");
        _hysteresis = PercentToRaw(Math.Clamp(_file.AxisHysteresis, 0, 20));

        foreach (var (alias, key) in _file.Devices)
        {
            if (alias.Contains(':'))
            {
                _errors.Add($"devices: el alias \"{alias}\" no puede contener ':'.");
                continue;
            }
            _aliasIndex[alias] = _aliases.Count;
            _aliases.Add(alias);
            _keys.Add(key.ToUpperInvariant());
        }

        foreach (var name in _file.Layers.Keys)
            ResolveLayer(name);

        var lights = CompileLights();

        var bindings = new List<Binding>();
        for (var i = 0; i < _file.Bindings.Count; i++)
        {
            var b = CompileBinding(_file.Bindings[i], i + 1);
            if (b is not null) bindings.Add(b);
        }

        var icp = CompileIcp(sim);
        var voice = CompileVoice(sim);
        CheckVarsMatchSim(sim);

        return new CompiledProfile
        {
            Name = string.IsNullOrWhiteSpace(_file.Name) ? "(sin nombre)" : _file.Name,
            Timing = t,
            AxisHysteresis = _hysteresis,
            Sim = sim,
            Aircraft = [.. _file.Aircraft.Select(a => a.Trim().Replace('/', '\\').ToLowerInvariant())],
            Lights = lights,
            Icp = icp,
            Voice = voice,
            WatchedVars = [.. _vars],
            DeviceAliases = [.. _aliases],
            DeviceKeys = [.. _keys],
            Inputs = [.. _inputs],
            InputNames = [.. _inputNames],
            Bindings = [.. bindings],
        };
    }

    private Binding? CompileBinding(BindingFile f, int number)
    {
        var where = $"binding #{number}";
        var errorsBefore = _errors.Count;

        if (string.IsNullOrWhiteSpace(f.Action) && f.Actions is null) _errors.Add($"{where}: falta \"action\" (o \"actions\").");
        var (output, steps, actionText) = CompileAction(f.Action, f.Actions, where);

        Gesture gesture;
        int[] inputs;
        string trigger;

        if (f.Sequence is not null)
        {
            if (f.Input is not null || f.Gesture is not null)
                _errors.Add($"{where}: una secuencia no lleva \"input\" ni \"gesture\".");
            if (f.Sequence.Count < 2)
                _errors.Add($"{where}: una secuencia necesita al menos 2 pasos (para uno, usa \"press\").");

            gesture = Gesture.Sequence;
            inputs = [.. f.Sequence.Select(s => ParseInput(s, where))];
            trigger = $"secuencia {string.Join(" > ", f.Sequence)}";
        }
        else
        {
            if (f.Input is null)
            {
                _errors.Add($"{where}: falta \"input\" (o \"sequence\").");
                return null;
            }

            if (!TryParseGesture(f.Gesture, out gesture))
                _errors.Add($"{where}: gesto \"{f.Gesture}\" desconocido (press, release, short, long, hold, double).");

            inputs = [ParseInput(f.Input, where)];
            trigger = $"{f.Input} {gesture.ToString().ToLowerInvariant()}";
        }

        if (f.Actions is not null && gesture == Gesture.Hold)
            _errors.Add($"{where}: con \"actions\" no vale \"hold\" (al soltar no habría nada que deshacer); usa \"press\".");

        if (output is { PressMs: > 0 } && gesture == Gesture.Hold)
            _errors.Add($"{where}: con \"hold\" la tecla dura lo que mantengas el botón; quita \"@{output.PressMs}\" o usa otro gesto.");

        if (f.RepeatMs is { } repeat)
        {
            if (gesture != Gesture.Hold)
                _errors.Add($"{where}: \"repeatMs\" solo vale con \"gesture\": \"hold\".");
            else if (output is not null && !output.IsExternal)
                _errors.Add($"{where}: \"repeatMs\" solo vale con acciones K:, B:, L:, A: o D: (un key: mantenido ya es una tecla pulsada).");
            if (repeat is < 20 or > 2000)
                _errors.Add($"{where}: \"repeatMs\" debe estar entre 20 y 2000.");
        }

        var when = f.When is null ? null : CompileCondition(f.When, where);

        if (_errors.Count > errorsBefore) return null;
        return new Binding
        {
            Number = number, Gesture = gesture, Inputs = inputs, When = when,
            Action = actionText, Output = output!, Steps = steps, Trigger = trigger, RepeatMs = f.RepeatMs ?? 0,
            Description = string.IsNullOrWhiteSpace(f.Desc) ? null : f.Desc.Trim(),
        };
    }

    /// <summary>"action" (una) o "actions" (lista en orden, con "espera:ms" en medio) -> lo que se envía y su texto.</summary>
    private (ActionSpec? Output, MacroStep[] Steps, string Text) CompileAction(string? action, List<string>? actions, string where)
    {
        if (actions is null)
        {
            if (string.IsNullOrWhiteSpace(action)) return (null, [], "");
            var single = ActionSpec.Parse(action, out var error);
            if (error is not null) _errors.Add($"{where}: {error}");
            return (single, [], action);
        }

        if (!string.IsNullOrWhiteSpace(action)) _errors.Add($"{where}: pon \"action\" o \"actions\", no las dos.");
        var steps = new List<MacroStep>();
        for (var i = 0; i < actions.Count; i++)
        {
            var text = (actions[i] ?? "").Trim();
            var at = $"{where}: acción {i + 1} de la lista";
            if (text.Length == 0) { _errors.Add($"{at}: está vacía."); continue; }
            if (text.StartsWith(MacroStep.WaitPrefix, StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(text[MacroStep.WaitPrefix.Length..], out var ms) || ms is < 1 or > MacroStep.MaxWaitMs)
                    _errors.Add($"{at}: se espera \"espera:500\" (milisegundos, de 1 a {MacroStep.MaxWaitMs}).");
                else if (steps.Count == 0) _errors.Add($"{at}: la lista no puede empezar por una espera.");
                else steps[^1] = steps[^1] with { WaitMs = steps[^1].WaitMs + ms };
                continue;
            }
            var spec = ActionSpec.Parse(text, out var stepError);
            if (stepError is not null) _errors.Add($"{at}: {stepError}");
            else if (spec!.Kind == ActionKind.Listen) _errors.Add($"{at}: \"{text}\" no vale dentro de una lista.");
            else steps.Add(new MacroStep(spec, text, MacroStep.GapMs + Math.Max(0, spec.PressMs - KeyboardOutput.TapMs))); // el siguiente, con la tecla ya suelta
        }
        if (actions.Count == 0) _errors.Add($"{where}: \"actions\" está vacía.");
        return (new ActionSpec { Kind = ActionKind.Macro }, [.. steps], string.Join("  →  ", actions.Select(a => a?.Trim())));
    }

    // ---------------------------------------------------------------- luces

    /// <summary>Índice de una variable vigilada (la añade si no estaba). Luces y condiciones comparten la lista.</summary>
    private int VarIndex(SimVarSpec spec)
    {
        var i = _vars.FindIndex(v => v.Name.Equals(spec.Name, StringComparison.OrdinalIgnoreCase) &&
                                     v.Unit.Equals(spec.Unit, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) return i;
        _vars.Add(spec);
        return _vars.Count - 1;
    }

    /// <summary>D: solo en perfiles de DCS (o generales); A:/L: solo en los de MSFS (o generales).</summary>
    private void CheckVarsMatchSim(SimKind sim)
    {
        if (sim == SimKind.Msfs && _vars.FirstOrDefault(v => v.IsDcs) is { } d)
            _errors.Add($"{d.Name}: es un control de DCS-BIOS y el perfil es de MSFS.");
        if (sim == SimKind.Dcs && _vars.FirstOrDefault(v => v.IsMsfs) is { } m)
            _errors.Add($"{m.Name}: es una variable de MSFS y el perfil es de DCS (usa \"D:CONTROL\").");
        if (sim is SimKind.Msfs or SimKind.Dcs && _vars.FirstOrDefault(v => v.IsIl2) is { } i)
            _errors.Add($"{i.Name}: es una variable de IL-2 y el perfil es de {AutoProfileSource.SimLabel(sim)}.");
        if (sim == SimKind.Il2 && _vars.FirstOrDefault(v => !v.IsIl2) is { } o)
            _errors.Add($"{o.Name}: no es de IL-2 y el perfil es de IL-2 (usa \"I:VARIABLE\": {string.Join(", ", Il2Telemetry.Vars.Select(x => x.Name))}).");
    }

    /// <summary>"lights": { "NombreLuz": "condición" | ["condición", ...] } -> reglas (las variables van a _vars).</summary>
    private LightRule[] CompileLights()
    {
        var rules = new List<LightRule>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in _file.Lights)
        {
            var where = $"lights.{name}";
            var led = BravoLed.None;
            WinWingLight? winwing = null;
            if (name.Contains(':'))
            {
                winwing = WinWingPanel.FindLight(name);
                if (winwing is null)
                {
                    _errors.Add($"{where}: luz de WinWing desconocida. Valen: {string.Join(", ", WinWingPanel.LightNames)}.");
                    continue;
                }
            }
            else if (!Enum.TryParse(name, ignoreCase: true, out led) || led == BravoLed.None || !Enum.IsDefined(led))
            {
                _errors.Add($"{where}: luz desconocida. Valen las del Bravo ({string.Join(", ", Enum.GetNames<BravoLed>().Skip(1))}) " +
                            "y las de los WinWing (\"pto2:GEAR_NOSE\"...; lista con RigProbe winwing luces).");
                continue;
            }
            var ruleName = winwing?.Name ?? Enum.GetName(led)!;
            if (!seen.Add(ruleName))
            {
                _errors.Add($"{where}: la luz está repetida.");
                continue;
            }

            List<string> texts;
            if (value.ValueKind == System.Text.Json.JsonValueKind.String) texts = [value.GetString()!];
            else if (value.ValueKind == System.Text.Json.JsonValueKind.Array &&
                     value.EnumerateArray().All(e => e.ValueKind == System.Text.Json.JsonValueKind.String))
                texts = [.. value.EnumerateArray().Select(e => e.GetString()!)];
            else
            {
                _errors.Add($"{where}: se espera una condición (texto) o una lista de condiciones.");
                continue;
            }
            if (texts.Count == 0)
            {
                _errors.Add($"{where}: la lista de condiciones está vacía.");
                continue;
            }

            var conditions = new List<LightCondition>();
            foreach (var text in texts)
            {
                if (LightParser.TryParse(text, VarIndex, out var c, out var error)) conditions.Add(c);
                else _errors.Add($"{where}: {error}");
            }
            if (conditions.Count == texts.Count)
                rules.Add(new LightRule(led, ruleName, [.. conditions], string.Join(" Y ", texts), winwing));
        }

        return [.. rules];
    }

    /// <summary>"icp": ["línea", ...] -> líneas de la pantalla del ICP (las variables A:/L: van a _vars).</summary>
    private IcpLine[] CompileIcp(SimKind sim)
    {
        if (_file.Icp.Count > IcpTemplate.MaxLines)
            _errors.Add($"icp: la pantalla tiene {IcpTemplate.MaxLines} líneas y hay {_file.Icp.Count}.");
        var lines = new List<IcpLine>();
        for (var i = 0; i < _file.Icp.Count && i < IcpTemplate.MaxLines; i++)
        {
            if (!IcpTemplate.TryParse(_file.Icp[i] ?? "", VarIndex, out var line, out var error))
            {
                _errors.Add($"icp, línea {i + 1}: {error}");
                continue;
            }
            if (sim is SimKind.Msfs or SimKind.Il2 && line!.Fields.FirstOrDefault(f => f.Kind == IcpFieldKind.Dcs) is { } d)
                _errors.Add($"icp, línea {i + 1}: D:{d.Text} es un control de DCS-BIOS y el perfil es de {AutoProfileSource.SimLabel(sim)}.");
            lines.Add(line!);
        }
        return [.. lines];
    }

    /// <summary>"voice": frase -> acción y/o respuesta. Dos órdenes no pueden compartir frase salvo que sea la misma con otra condición.</summary>
    private VoiceCommand[] CompileVoice(SimKind sim)
    {
        var commands = new List<VoiceCommand>();
        for (var i = 0; i < _file.Voice.Count; i++)
        {
            var f = _file.Voice[i];
            var where = $"voz #{i + 1}";
            var errorsBefore = _errors.Count;

            if (!VoicePhrases.TryExpand(f.Say ?? "", out var phrases, out var sayError)) _errors.Add($"{where}: {sayError}");

            var hasAction = !string.IsNullOrWhiteSpace(f.Action) || f.Actions is not null;
            var hasReply = !string.IsNullOrWhiteSpace(f.Reply);
            var (output, steps, actionText) = hasAction ? CompileAction(f.Action, f.Actions, where)
                : (new ActionSpec { Kind = ActionKind.Print }, [], "(contestar)");
            if (!hasAction && !hasReply) _errors.Add($"{where}: falta \"action\" (o \"reply\", si solo tiene que contestar).");

            IcpLine? reply = null;
            if (hasReply)
            {
                if (!IcpTemplate.TryParse(f.Reply!.Trim(), VarIndex, out reply, out var replyError)) _errors.Add($"{where}: respuesta {replyError}");
                else if (sim is SimKind.Msfs or SimKind.Il2 && reply!.Fields.FirstOrDefault(x => x.Kind == IcpFieldKind.Dcs) is { } d)
                    _errors.Add($"{where}: D:{d.Text} es un control de DCS-BIOS y el perfil es de {AutoProfileSource.SimLabel(sim)}.");
            }

            var when = f.When is null ? null : CompileCondition(f.When, where);
            if (_errors.Count > errorsBefore) continue;

            var key = VoicePhrases.Normalize(f.Say!);
            foreach (var other in commands)
            {
                if (other.Key == key)
                {
                    if ((other.Binding.When?.Canonical ?? "") == (when?.Canonical ?? ""))
                        _errors.Add($"{where}: la frase \"{key}\" ya está en la #{other.Number} con la misma condición.");
                }
                else if (other.Phrases.Intersect(phrases).FirstOrDefault() is { } shared)
                    _errors.Add($"{where}: \"{shared}\" también dispara la #{other.Number}; VoiceAttack solo haría caso a una.");
            }
            commands.Add(new VoiceCommand
            {
                Number = i + 1, Key = key, Phrases = phrases, HasAction = hasAction, Reply = reply,
                Binding = new Binding
                {
                    Number = i + 1, Gesture = Gesture.Press, Inputs = [], When = when, Output = output!, Steps = steps,
                    Action = actionText, Trigger = $"voz «{phrases[0]}»",
                    Description = string.IsNullOrWhiteSpace(f.Desc) ? null : f.Desc.Trim(),
                },
            });
        }
        return [.. commands];
    }

    private static bool TryParseGesture(string? text, out Gesture gesture)
    {
        gesture = Gesture.Press;
        if (text is null) return false;
        return Enum.TryParse(text, ignoreCase: true, out gesture) && gesture != Gesture.Sequence;
    }

    // ---------------------------------------------------------- condiciones

    private Condition? ResolveLayer(string name)
    {
        if (_layers.TryGetValue(name, out var done)) return done;
        if (!_file.Layers.TryGetValue(name, out var def)) return null;

        if (!_layersInProgress.Add(name))
        {
            _errors.Add($"layers: la capa \"{name}\" forma un ciclo de referencias entre capas.");
            return null;
        }

        var inner = CompileCondition(def, $"capa \"{name}\"");
        _layersInProgress.Remove(name);
        if (inner is null) return null;

        var layer = new LayerCondition(name, inner);
        _layers[name] = layer;
        return layer;
    }

    private Condition? CompileCondition(ConditionFile c, string where)
    {
        var set = (c.Input is not null ? 1 : 0) + (c.Layer is not null ? 1 : 0) + (c.State is not null ? 1 : 0) +
                  (c.All is not null ? 1 : 0) + (c.Any is not null ? 1 : 0) + (c.Not is not null ? 1 : 0);
        if (set != 1)
        {
            _errors.Add($"{where}: cada condición debe tener exactamente una de input, layer, state, all, any o not.");
            return null;
        }

        if (c.State is not null)
        {
            if (!LightParser.TryParse(c.State, VarIndex, out var state, out var error))
            {
                _errors.Add($"{where}: {error}");
                return null;
            }
            return new StateCondition(state, c.State.Trim());
        }

        if (c.Input is not null)
        {
            var slot = ParseInput(c.Input, where);
            return slot < 0 ? null : new InputHeldCondition(slot, _inputNames[slot]);
        }

        if (c.Layer is not null)
        {
            if (!_file.Layers.ContainsKey(c.Layer))
            {
                _errors.Add($"{where}: la capa \"{c.Layer}\" no existe.");
                return null;
            }
            return ResolveLayer(c.Layer);
        }

        if (c.Not is not null)
        {
            var inner = CompileCondition(c.Not, where);
            return inner is null ? null : new NotCondition(inner);
        }

        var list = (c.All ?? c.Any)!;
        if (list.Count == 0)
        {
            _errors.Add($"{where}: \"all\"/\"any\" no puede estar vacío.");
            return null;
        }

        var items = list.Select(i => CompileCondition(i, where)).ToArray();
        if (items.Any(i => i is null)) return null;
        return c.All is not null ? new AllCondition(items!) : new AnyCondition(items!);
    }

    // -------------------------------------------------------------- entradas

    /// <summary>Convierte "alias:b12", "alias:hat1.up" o "alias:z>90" en un hueco del motor. Devuelve -1 si hay error.</summary>
    private int ParseInput(string text, string where)
    {
        var colon = text.IndexOf(':');
        if (colon <= 0)
        {
            _errors.Add($"{where}: entrada \"{text}\" mal formada; se espera \"alias:b12\", \"alias:hat1.up\" o \"alias:z>90\".");
            return -1;
        }

        var alias = text[..colon];
        var part = text[(colon + 1)..].ToLowerInvariant();

        if (!_aliasIndex.TryGetValue(alias, out var device))
        {
            _errors.Add($"{where}: el dispositivo \"{alias}\" no está declarado en \"devices\".");
            return -1;
        }

        InputRef input;
        if (part.IndexOfAny(['<', '>', '=']) > 0)
        {
            if (!TryParseAxisZone(part, device, text, where, out input)) return -1;
        }
        else if (part.StartsWith("hat"))
        {
            var dot = part.IndexOf('.');
            if (dot < 0 || !int.TryParse(part[3..dot], out var hat) || hat is < 1 or > 4 ||
                !TryParseHatDirection(part[(dot + 1)..], out var kind))
            {
                _errors.Add($"{where}: hat \"{text}\" no válido; se espera hat1..hat4 con .up/.right/.down/.left.");
                return -1;
            }
            input = new InputRef(device, kind, hat - 1);
        }
        else if (part.StartsWith('b') && int.TryParse(part[1..], out var button) && button is >= 1 and <= 128)
        {
            input = new InputRef(device, InputKind.Button, button - 1);
        }
        else
        {
            _errors.Add($"{where}: entrada \"{text}\" no válida; los botones van de b1 a b128.");
            return -1;
        }

        if (_slots.TryGetValue(input, out var slot)) return slot;

        slot = _inputs.Count;
        _slots[input] = slot;
        _inputs.Add(input);
        _inputNames.Add($"{_aliases[device]}:{part}");
        return slot;
    }

    /// <summary>"z>90" (90..100 %), "z<10" (0..10 %) o "z=40..60". Porcentajes con punto decimal.</summary>
    private bool TryParseAxisZone(string part, int device, string text, string where, out InputRef input)
    {
        input = default;
        var op = part.IndexOfAny(['<', '>', '=']);
        var axis = Array.IndexOf(AxisNames, part[..op]);
        var arg = part[(op + 1)..];

        double lo = 0, hi = 100;
        var ok = part[op] switch
        {
            '>' => TryParsePercent(arg, out lo),
            '<' => TryParsePercent(arg, out hi),
            _ => arg.Split("..") is [var a, var b] && TryParsePercent(a, out lo) && TryParsePercent(b, out hi),
        };

        if (axis < 0 || !ok)
        {
            _errors.Add($"{where}: zona de eje \"{text}\" no válida; se espera p. ej. \"alias:z>90\", \"alias:z<10\" o " +
                        $"\"alias:z=40..60\" (ejes {string.Join(", ", AxisNames)}; porcentajes de 0 a 100).");
            return false;
        }

        var rawLo = PercentToRaw(lo);
        var rawHi = PercentToRaw(hi);
        if (rawLo >= rawHi)
        {
            _errors.Add($"{where}: zona de eje \"{text}\" vacía: el límite inferior debe ser menor que el superior.");
            return false;
        }
        if (!AxisZone.IsReachable(rawLo, rawHi, _hysteresis))
        {
            _errors.Add($"{where}: zona de eje \"{text}\" demasiado estrecha para la histéresis " +
                        $"({_file.AxisHysteresis}% por cada borde interior); ensánchala o baja \"axisHysteresis\".");
            return false;
        }

        input = new InputRef(device, InputKind.AxisZone, axis, rawLo, rawHi);
        return true;
    }

    private static bool TryParsePercent(string text, out double value) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value)
        && value is >= 0 and <= 100;

    private static int PercentToRaw(double percent) => (int)Math.Round(percent * AxisZone.Max / 100);

    private static bool TryParseHatDirection(string text, out InputKind kind)
    {
        kind = text switch
        {
            "up" => InputKind.HatUp,
            "right" => InputKind.HatRight,
            "down" => InputKind.HatDown,
            "left" => InputKind.HatLeft,
            _ => InputKind.Button,
        };
        return kind != InputKind.Button;
    }
}
