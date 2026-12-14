using RigControl.Core.Bindings;

namespace RigControl.ViewModels;

/// <summary>A dónde se envía una acción (el prefijo de la acción en el JSON).</summary>
public enum ActionTarget { Cabin, Event, Variable, SimVar, Key, Dcs, Listen, Wait, Text }

public sealed record TargetOption(ActionTarget Value, string Label, string Help);
public sealed record GestureOption(string Value, string Label);

/// <summary>Un paso de una secuencia ("alias:b3").</summary>
public sealed class SequenceStepViewModel(string input) : ObservableObject
{
    private string _input = input;
    private int _number;
    public event Action? Changed;
    public string Number => $"{_number}.";
    internal void SetNumber(int n) { if (_number != n) { _number = n; Raise(nameof(Number)); } }
    public string Input { get => _input; set { if (Set(ref _input, value.Trim())) Changed?.Invoke(); } }
}

/// <summary>
/// Un binding en el editor. La acción se edita por partes (destino + nombre + valor) y se compone
/// en el texto del JSON ("B:NOMBRE=valor", "key:CTRL+G", "D:CONTROL VALOR"...). Una secuencia es el
/// gesto "sequence" con su lista de pasos (en el JSON: "sequence" sin "input" ni "gesture").
/// </summary>
public sealed class BindingEditViewModel : ObservableObject
{
    public static readonly TargetOption[] Targets =
    [
        new(ActionTarget.Cabin, "MSFS (cabina del avión)", "B: un control de la cabina del avión cargado: interruptores, botones, mandos. La lista sale del avión que tengas cargado en MSFS."),
        new(ActionTarget.Event, "MSFS (evento general)", "K: un evento de MSFS que vale para cualquier avión (trim, tren, autopiloto...)."),
        new(ActionTarget.Variable, "MSFS (variable del avión)", "L: una variable local del avión; la usan aviones con sistemas propios. Necesita un valor."),
        new(ActionTarget.SimVar, "MSFS (variable de simulación)", "A: escribe una variable de simulación. Solo cambian algo las que el SDK marca como modificables («settable»); si existe un B: o un K: para lo mismo, mejor ese. Necesita un valor."),
        new(ActionTarget.Key, "Teclado", "Simula una tecla o combinación en la ventana que tenga el foco."),
        new(ActionTarget.Dcs, "DCS (cabina)", "D: un control de la cabina de DCS a través de DCS-BIOS. Sin valor = pulsador (1 al pulsar, 0 al soltar)."),
        new(ActionTarget.Listen, "VoiceAttack (botón para hablar)", "VoiceAttack solo escucha mientras mantienes el botón (gesto «Mientras se mantiene»); con los demás gestos, escucha o deja de escuchar cada vez."),
        new(ActionTarget.Wait, "Espera (entre dos acciones)", "Pausa antes de la acción siguiente de la lista. Entre dos acciones hay siempre 100 ms; esto añade más."),
        new(ActionTarget.Text, "Nada (solo registro)", "No envía nada: el texto solo aparece en el registro de Ejecución."),
    ];

    public static readonly GestureOption[] Gestures =
    [
        new("press", "Al pulsar"), new("release", "Al soltar"), new("short", "Pulsación corta"),
        new("long", "Pulsación larga"), new("hold", "Mientras se mantiene"), new("double", "Doble toque"),
        new(SequenceGesture, "Secuencia (varias entradas en orden)"),
    ];

    public const string SequenceGesture = "sequence";

    private string _input = "";
    private string _gesture = "press";
    private ActionTarget _target = ActionTarget.Cabin;
    private string _name = "";
    private string _value = "";
    private string _desc = "";
    private string _repeatMs = "";
    private string _inputText = "";
    private string _kindText = "";
    private string _error = "";

    /// <summary>Se dispara con cualquier cambio que afecte al perfil (para validar y marcar "sin guardar").</summary>
    public event Action? Changed;

    /// <summary>Pasos de la secuencia (solo cuentan con el gesto "sequence").</summary>
    public System.Collections.ObjectModel.ObservableCollection<SequenceStepViewModel> Steps { get; } = [];
    /// <summary>Condición del binding (editable: ninguna, todas o alguna de varias piezas).</summary>
    public ConditionEditViewModel Condition { get; private set; } = ConditionEditViewModel.FromFile(null);

    /// <summary>Las acciones del binding; el panel (destino, nombre, valor) edita la elegida.</summary>
    public ActionListViewModel Actions { get; private init; } = new(null, null);

    private string _conditionText = "";
    public string ConditionText { get => _conditionText; set { if (Set(ref _conditionText, value)) Raise(nameof(TriggerDetail)); } }

    public bool IsSequence => _gesture == SequenceGesture;
    public bool IsNotSequence => !IsSequence;
    public bool HasCondition => Condition.ToFile() is not null;
    public string SequenceText => string.Join("  >  ", Steps.Select(s => s.Input.Length == 0 ? "?" : s.Input));

    public string Input { get => _input; set { if (Set(ref _input, value.Trim())) OnChanged(); } }

    public string Gesture
    {
        get => _gesture;
        set
        {
            var wasSequence = IsSequence;
            if (!Set(ref _gesture, value)) return;
            if (IsSequence && !wasSequence)
            {
                // De una entrada a secuencia: la entrada pasa a ser el primer paso.
                if (Steps.Count == 0) { AddStep(_input); AddStep(""); }
            }
            else if (wasSequence && !IsSequence && _input.Length == 0 && Steps.Count > 0)
                _input = Steps[0].Input;
            Raise(nameof(Input)); Raise(nameof(IsSequence)); Raise(nameof(IsNotSequence));
            Raise(nameof(GestureText)); Raise(nameof(TriggerDetail)); Raise(nameof(ShowRepeat));
            Raise(nameof(HasValue)); // en un hold, una tecla no lleva duración
            OnActionChanged();
        }
    }

    public SequenceStepViewModel AddStep(string input = "")
    {
        var step = new SequenceStepViewModel(input);
        step.Changed += OnChanged;
        Steps.Add(step);
        Renumber();
        OnChanged();
        return step;
    }

    public void RemoveStep(SequenceStepViewModel step)
    {
        if (!Steps.Remove(step)) return;
        Renumber();
        OnChanged();
    }

    private void Renumber()
    {
        for (var i = 0; i < Steps.Count; i++) Steps[i].SetNumber(i + 1);
    }

    public ActionTarget Target
    {
        get => _target;
        set
        {
            var hadMs = _target is ActionTarget.Wait or ActionTarget.Key;
            if (!Set(ref _target, value)) return;
            if (hadMs || value == ActionTarget.Key) Value = ""; // los milisegundos no son un valor para el simulador
            if (value == ActionTarget.Key) Name = ""; // la tecla se captura de nuevo
            if (value == ActionTarget.Wait && !int.TryParse(_value, out _)) Value = "500";
            Raise(nameof(TargetHelp)); Raise(nameof(NameLabel)); Raise(nameof(HasValue)); Raise(nameof(ValueHint));
            Raise(nameof(IsKey)); Raise(nameof(IsNotKey)); Raise(nameof(ShowRepeat));
            OnActionChanged();
        }
    }

    public string Name { get => _name; set { if (Set(ref _name, value.Trim())) OnActionChanged(); } }
    public string Value { get => _value; set { if (Set(ref _value, value.Trim())) OnActionChanged(); } }

    public string Desc { get => _desc; set { if (Set(ref _desc, value)) { Raise(nameof(Description)); OnChanged(); } } }

    /// <summary>Texto: vacío = sin repetición.</summary>
    public string RepeatMs { get => _repeatMs; set { if (Set(ref _repeatMs, value.Trim())) OnChanged(); } }

    public bool IsKey => _target == ActionTarget.Key;
    public bool IsNotKey => _target is not (ActionTarget.Key or ActionTarget.Listen or ActionTarget.Wait);
    public bool HasValue => _target is ActionTarget.Cabin or ActionTarget.Event or ActionTarget.Variable or ActionTarget.SimVar or ActionTarget.Dcs or ActionTarget.Wait
                            || _target == ActionTarget.Key && _gesture != "hold";
    /// <summary>"repeatMs" solo vale en un hold con acción de MSFS.</summary>
    public bool ShowRepeat => !Actions.IsList && _gesture == "hold" && _target is ActionTarget.Cabin or ActionTarget.Event or ActionTarget.Variable or ActionTarget.SimVar;
    public string TargetHelp => Targets.First(t => t.Value == _target).Help;

    public string NameLabel => _target switch
    {
        ActionTarget.Cabin => "Control de cabina (B:)",
        ActionTarget.Event => "Evento (K:)",
        ActionTarget.Variable => "Variable (L:)",
        ActionTarget.SimVar => "Variable de simulación (A:), con las unidades tras una coma",
        ActionTarget.Key => "Tecla (haz clic aquí y pulsa la combinación)",
        ActionTarget.Dcs => "Control de DCS-BIOS",
        ActionTarget.Listen => "No necesita nada más",
        ActionTarget.Wait => "Cuánto se espera",
        _ => "Texto para el registro",
    };

    public string ValueHint => _target switch
    {
        ActionTarget.Cabin => "Valor (vacío = 1). Interruptores: 1 encender, 0 apagar.",
        ActionTarget.Event => "Valor (opcional, número entero).",
        ActionTarget.Variable => "Valor (obligatorio).",
        ActionTarget.SimVar => "Valor (obligatorio), en las unidades de la variable. Sin unidades = \"Number\".",
        ActionTarget.Dcs => "Valor: vacío = pulsador; INC, DEC, TOGGLE o un número.",
        ActionTarget.Key => "Milisegundos que se mantiene (vacío = un toque). 700 = pulsación larga.",
        ActionTarget.Wait => $"Milisegundos (500 = medio segundo), hasta {MacroStep.MaxWaitMs}.",
        _ => "",
    };

    /// <summary>La acción elegida, compuesta tal como irá al JSON.</summary>
    public string Action => _target switch
    {
        ActionTarget.Cabin => "B:" + _name + (_value.Length > 0 ? "=" + _value : ""),
        ActionTarget.Event => "K:" + _name + (_value.Length > 0 ? "=" + _value : ""),
        ActionTarget.Variable => "L:" + _name + "=" + _value,
        ActionTarget.SimVar => "A:" + _name + "=" + _value,
        ActionTarget.Key => "key:" + _name + (_value.Length > 0 && _gesture != "hold" ? "@" + _value : ""),
        ActionTarget.Dcs => "D:" + _name + (_value.Length > 0 ? " " + _value : ""),
        ActionTarget.Listen => "voz:escuchar",
        ActionTarget.Wait => MacroStep.WaitPrefix + _value,
        _ => _name,
    };

    /// <summary>Todas las acciones, para la tabla y el resultado.</summary>
    public string ActionText => Actions.Text;

    public string AutoDescription => Actions.Description;

    private IReadOnlyList<DcsControl>? _dcsControls;

    /// <summary>Controles de DCS-BIOS del avión del perfil (los pone el editor), para describir las acciones D:.</summary>
    public IReadOnlyList<DcsControl>? DcsControls
    {
        get => _dcsControls;
        set { _dcsControls = value; Actions.DcsControls = value; Raise(nameof(AutoDescription)); Raise(nameof(Description)); }
    }
    public string Description => string.IsNullOrWhiteSpace(_desc) ? AutoDescription : _desc;
    public string GestureText => IsSequence ? "secuencia" : ProfileInspector.GestureName(ParseGesture(_gesture));

    /// <summary>Segunda línea de la columna Entrada: gesto y, si la hay, la condición.</summary>
    public string TriggerDetail => _conditionText.Length == 0 ? GestureText : $"{GestureText}  ·  si {_conditionText}";

    // Lo que calcula la validación del perfil completo (nombres del catálogo, destino, errores).
    public string InputText { get => _inputText; set => Set(ref _inputText, value); }
    public string KindText { get => _kindText; set => Set(ref _kindText, value); }
    public string Error { get => _error; set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => _error.Length > 0;

    public static BindingEditViewModel FromFile(BindingFile f)
    {
        var vm = new BindingEditViewModel
        {
            _input = f.Input ?? "",
            _gesture = f.Sequence is not null ? SequenceGesture : f.Gesture?.ToLowerInvariant() ?? "press",
            Condition = ConditionEditViewModel.FromFile(f.When),
            _desc = f.Desc ?? "",
            _repeatMs = f.RepeatMs?.ToString() ?? "",
            Actions = new ActionListViewModel(f.Action, f.Actions),
        };
        foreach (var s in f.Sequence ?? []) vm.AddStep(s);
        vm.SplitAction(vm.Actions.Selected.Text);
        vm.Actions.SelectedChanged += vm.LoadSelectedAction;
        vm.Actions.Changed += () => { vm.Raise(nameof(ShowRepeat)); vm.RaiseActionText(); vm.OnChanged(); };
        vm._inputText = vm.IsSequence ? vm.SequenceText : vm._input;
        vm.Condition.Changed += () => { vm.Raise(nameof(HasCondition)); vm.OnChanged(); };
        return vm;
    }

    public BindingFile ToFile() => new()
    {
        Input = IsSequence ? null : _input,
        Gesture = IsSequence ? null : _gesture,
        Sequence = IsSequence ? [.. Steps.Select(s => s.Input)] : null,
        When = Condition.ToFile(),
        Action = Actions.IsList ? null : Action,
        Actions = Actions.Many,
        Desc = string.IsNullOrWhiteSpace(_desc) ? null : _desc.Trim(),
        RepeatMs = int.TryParse(_repeatMs, out var r) && ShowRepeat ? r : null,
    };

    public BindingEditViewModel Clone() => FromFile(ToFile());

    /// <summary>Se edita otra acción de la lista: se reparte en destino, nombre y valor.</summary>
    private void LoadSelectedAction()
    {
        SplitAction(Actions.Selected.Text);
        foreach (var p in new[] { nameof(Target), nameof(Name), nameof(Value), nameof(TargetHelp), nameof(NameLabel), nameof(HasValue),
                                  nameof(ValueHint), nameof(IsKey), nameof(IsNotKey), nameof(ShowRepeat), nameof(Action) })
            Raise(p);
    }

    /// <summary>"B:NOMBRE=1" -> destino Cabina, nombre NOMBRE, valor 1 (y así con cada prefijo).</summary>
    private void SplitAction(string action)
    {
        var a = action.Trim();
        var colon = a.IndexOf(':');
        var prefix = colon > 0 ? a[..colon].ToUpperInvariant() : "";
        var body = colon > 0 ? a[(colon + 1)..] : a;
        (string N, string V) SplitAt(char sep)
        {
            var i = body.IndexOf(sep);
            return i < 0 ? (body.Trim(), "") : (body[..i].Trim(), body[(i + 1)..].Trim());
        }

        _name = _value = "";
        switch (prefix)
        {
            case "ESPERA": _target = ActionTarget.Wait; _value = body.Trim(); break;
            case "B": _target = ActionTarget.Cabin; (_name, _value) = SplitAt('='); break;
            case "K": _target = ActionTarget.Event; (_name, _value) = SplitAt('='); break;
            case "L": _target = ActionTarget.Variable; (_name, _value) = SplitAt('='); break;
            case "A": _target = ActionTarget.SimVar; (_name, _value) = SplitAt('='); break;
            case "KEY": _target = ActionTarget.Key; (_name, _value) = SplitAt('@'); break;
            case "D": _target = ActionTarget.Dcs; (_name, _value) = SplitAt(' '); break;
            case "VOZ" when body.Trim().Equals("escuchar", StringComparison.OrdinalIgnoreCase): _target = ActionTarget.Listen; break;
            default: _target = ActionTarget.Text; _name = a; break;
        }
    }

    private static RigControl.Core.Bindings.Gesture ParseGesture(string g) =>
        Enum.TryParse<RigControl.Core.Bindings.Gesture>(g, ignoreCase: true, out var v) ? v : RigControl.Core.Bindings.Gesture.Press;

    private void OnActionChanged()
    {
        Actions.Selected.Text = Action;
        Raise(nameof(Action));
        RaiseActionText();
        OnChanged();
    }

    private void RaiseActionText()
    {
        Raise(nameof(ActionText)); Raise(nameof(AutoDescription)); Raise(nameof(Description));
    }

    private void OnChanged() => Changed?.Invoke();
}
