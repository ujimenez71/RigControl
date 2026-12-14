using System.Collections.ObjectModel;
using RigControl.Core.Bindings;

namespace RigControl.ViewModels;

/// <summary>Una acción de la lista, tal como va al JSON ("D:BATT_SW 1", "espera:500").</summary>
public sealed class ActionStepViewModel(ActionListViewModel owner, string text) : ObservableObject
{
    private string _text = text;
    private int _number;

    public ActionListViewModel Owner { get; } = owner;
    public string Number => $"{_number}.";
    public string Text { get => _text; internal set { if (Set(ref _text, value)) Raise(nameof(Description)); } }
    public bool IsWait => _text.StartsWith(MacroStep.WaitPrefix, StringComparison.OrdinalIgnoreCase);
    public string Description => _text.Trim().Length == 0 ? "(sin acción)" : ActionDescriber.Describe(_text, Owner.DcsControls);

    internal void SetNumber(int n) { if (_number != n) { _number = n; Raise(nameof(Number)); } }
    internal void RefreshDescription() => Raise(nameof(Description));
}

/// <summary>
/// Las acciones de un botón o de una orden de voz, en orden. Siempre hay al menos una y una elegida, que es la que
/// edita el panel; con una sola se guarda como "action" y con varias como "actions".
/// </summary>
public sealed class ActionListViewModel : ObservableObject
{
    private ActionStepViewModel _selected;
    private IReadOnlyList<DcsControl>? _dcsControls;

    public ActionListViewModel(string? action, List<string>? actions)
    {
        foreach (var a in actions is { Count: > 0 } ? actions : [action ?? ""]) Items.Add(new ActionStepViewModel(this, a ?? ""));
        _selected = Items[0];
        Renumber();
    }

    public ObservableCollection<ActionStepViewModel> Items { get; } = [];

    /// <summary>Se han añadido, quitado o movido acciones.</summary>
    public event Action? Changed;

    /// <summary>Se edita otra acción de la lista.</summary>
    public event Action? SelectedChanged;

    public ActionStepViewModel Selected
    {
        get => _selected;
        set
        {
            if (value is null || ReferenceEquals(value, _selected)) return; // la lista pone null al quitar una fila
            _selected = value;
            Raise(nameof(Selected));
            SelectedChanged?.Invoke();
        }
    }

    public bool IsList => Items.Count > 1;

    /// <summary>Texto para las tablas.</summary>
    public string Text => string.Join("  →  ", Items.Select(i => i.Text));
    public string Description => string.Join("  →  ", Items.Select(i => i.Description));

    public IReadOnlyList<DcsControl>? DcsControls
    {
        get => _dcsControls;
        set { _dcsControls = value; foreach (var i in Items) i.RefreshDescription(); }
    }

    public string? Single => IsList || Items[0].Text.Trim().Length == 0 ? null : Items[0].Text.Trim();
    public List<string>? Many => IsList ? [.. Items.Select(i => i.Text.Trim())] : null;

    /// <summary>Añade detrás de la elegida y pasa a editarla.</summary>
    public void Add(string text)
    {
        var item = new ActionStepViewModel(this, text);
        Items.Insert(Items.IndexOf(_selected) + 1, item);
        Renumber();
        Selected = item;
        Changed?.Invoke();
    }

    public void Remove(ActionStepViewModel item)
    {
        if (!IsList) return;
        var i = Items.IndexOf(item);
        if (i < 0) return;
        // Primero se elige otra: si no, la lista se quedaría un momento sin elegida.
        if (ReferenceEquals(item, _selected)) Selected = Items[i == 0 ? 1 : i - 1];
        Items.RemoveAt(i);
        Renumber();
        Changed?.Invoke();
    }

    public void Move(ActionStepViewModel item, int delta)
    {
        var from = Items.IndexOf(item);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= Items.Count) return;
        Items.Move(from, to);
        Renumber();
        Changed?.Invoke();
    }

    private void Renumber()
    {
        for (var i = 0; i < Items.Count; i++) Items[i].SetNumber(i + 1);
        Raise(nameof(IsList));
    }
}
