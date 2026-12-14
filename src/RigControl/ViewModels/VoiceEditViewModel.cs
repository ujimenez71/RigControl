using RigControl.Core.Bindings;
using RigControl.Core.Voice;

namespace RigControl.ViewModels;

/// <summary>Una orden de voz en el editor: frases, acción (texto del JSON, con sugerencias), condición y respuesta.</summary>
public sealed class VoiceEditViewModel : ObservableObject
{
    private string _say = "";
    private string _reply = "";
    private string _desc = "";
    private string _error = "";
    private IReadOnlyList<DcsControl>? _dcsControls;

    /// <summary>Cualquier cambio que afecte al perfil.</summary>
    public event Action? Changed;

    /// <summary>Ha cambiado el texto de la acción: hay que filtrar otra vez las sugerencias.</summary>
    public event Action? ActionEdited;

    public ConditionEditViewModel Condition { get; private init; } = ConditionEditViewModel.FromFile(null);

    public string Say
    {
        get => _say;
        set { if (Set(ref _say, value ?? "")) { Raise(nameof(SayText)); Raise(nameof(PhrasesText)); Changed?.Invoke(); } }
    }

    /// <summary>Las acciones de la orden; el campo de texto edita la elegida.</summary>
    public ActionListViewModel Actions { get; private init; } = new(null, null);

    public string Action
    {
        get => Actions.Selected.Text;
        set
        {
            if (Actions.Selected.Text == (value ?? "")) return;
            Actions.Selected.Text = value ?? "";
            RaiseAction();
            Changed?.Invoke();
            ActionEdited?.Invoke();
        }
    }

    public string ActionText => Actions.Text;

    private void RaiseAction()
    {
        Raise(nameof(Action)); Raise(nameof(ActionText)); Raise(nameof(Description)); Raise(nameof(ActionHelp));
    }

    public string Reply { get => _reply; set { if (Set(ref _reply, value ?? "")) { Raise(nameof(Description)); Changed?.Invoke(); } } }
    public string Desc { get => _desc; set { if (Set(ref _desc, value ?? "")) { Raise(nameof(Description)); Changed?.Invoke(); } } }

    public IReadOnlyList<DcsControl>? DcsControls
    {
        get => _dcsControls;
        set { _dcsControls = value; Actions.DcsControls = value; Raise(nameof(Description)); Raise(nameof(ActionHelp)); }
    }

    public string SayText => _say.Trim().Length == 0 ? "(sin frase)" : _say.Trim();

    /// <summary>Lo que se puede decir, ya desarrollado ("3 frases: sube el tren · recoge el tren · ...").</summary>
    public string PhrasesText
    {
        get
        {
            if (_say.Trim().Length == 0 || !VoicePhrases.TryExpand(_say, out var all, out _)) return "";
            var shown = string.Join("  ·  ", all.Take(6));
            return all.Length == 1 ? $"Se dice: {shown}" : $"{all.Length} frases: {shown}{(all.Length > 6 ? "  ·  …" : "")}";
        }
    }

    public string ActionHelp => Action.Trim().Length > 0 ? ActionDescriber.Describe(Action.Trim(), _dcsControls) : Actions.IsList ? "Escribe la acción." : "Sin acción: solo contesta.";

    public string Description => _desc.Trim().Length > 0 ? _desc.Trim()
        : Actions.IsList || Action.Trim().Length > 0 ? Actions.Description
        : _reply.Trim().Length > 0 ? $"Contesta: {_reply.Trim()}" : "";

    public string ConditionText => Condition.ToFile() is null ? "" : "con condición";

    public string Error { get => _error; set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => _error.Length > 0;

    public static VoiceEditViewModel FromFile(VoiceFile f)
    {
        var vm = new VoiceEditViewModel
        {
            _say = f.Say ?? "", _reply = f.Reply ?? "", _desc = f.Desc ?? "",
            Condition = ConditionEditViewModel.FromFile(f.When),
            Actions = new ActionListViewModel(f.Action, f.Actions),
        };
        vm.Actions.SelectedChanged += () => { vm.RaiseAction(); vm.ActionEdited?.Invoke(); };
        vm.Actions.Changed += () => { vm.RaiseAction(); vm.Changed?.Invoke(); };
        vm.Condition.Changed += () => { vm.Raise(nameof(ConditionText)); vm.Changed?.Invoke(); };
        return vm;
    }

    public VoiceFile ToFile() => new()
    {
        Say = _say.Trim(),
        When = Condition.ToFile(),
        Action = Actions.Single,
        Actions = Actions.Many,
        Desc = Empty(_desc),
        Reply = Empty(_reply),
    };

    private static string? Empty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
