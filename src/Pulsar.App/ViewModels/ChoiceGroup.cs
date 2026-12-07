using System.Windows.Input;

namespace Pulsar.App.ViewModels;

public sealed class ChoiceViewModel : ViewModelBase
{
    private bool _isSelected;
    public ChoiceViewModel(string label, object value) { Label = label; Value = value; }
    public string Label { get; }
    public object Value { get; }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

/// <summary>Sélecteur à choix unique (boutons « pilule »), thématisable et sans contrôle système clair sur fond noir.</summary>
public sealed class ChoiceGroup : ViewModelBase
{
    private object? _selected;

    public ChoiceGroup(IEnumerable<(string Label, object Value)> items, object? selected)
    {
        Items = items.Select(i => new ChoiceViewModel(i.Label, i.Value)).ToList();
        SelectCommand = new RelayCommand(p => { if (p is ChoiceViewModel c) Select(c.Value); });
        Mark(selected);
        _selected = selected;
    }

    public IReadOnlyList<ChoiceViewModel> Items { get; }
    public ICommand SelectCommand { get; }
    public bool IsEnabled { get; init; } = true;

    public object? SelectedValue => _selected;

    public event Action<object>? Changed;

    public void Select(object value)
    {
        if (!IsEnabled || Equals(_selected, value)) return;
        _selected = value;
        Mark(value);
        Changed?.Invoke(value);
    }

    /// <summary>Met à jour la sélection affichée sans déclencher <see cref="Changed"/> (ex. rejet d'une valeur).</summary>
    public void SetSilently(object? value) { _selected = value; Mark(value); }

    private void Mark(object? value)
    {
        foreach (var i in Items) i.IsSelected = Equals(i.Value, value);
    }
}
