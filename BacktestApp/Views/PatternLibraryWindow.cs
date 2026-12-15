using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Windowing;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BacktestApp.Views;

/// <summary>
/// Modeless library of saved patterns. The current pattern and its unsaved state are read
/// live from the builder, which may change while the window stays open.
/// </summary>
internal sealed class PatternLibraryWindow : PopupWindow<PatternDocument>
{
    private readonly PatternDefinitionStore _storage;
    private readonly Func<PatternDocument> _current;
    private readonly Func<bool> _isDirty;
    internal Func<Guid, bool>? IsPatternActive { get; init; }
    internal Action<Guid>? RemoveActive { get; init; }
    private readonly ListBox _list = new();
    private readonly WrapPanel _actions = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private SavedPatternDefinition[] _entries = [];
    private SavedPatternDefinition[] _all = [];
    private Dictionary<string, List<Guid>> _categories = [];
    private readonly ComboBox _filter = new() { MinWidth = 180 };
    private readonly ComboBox _target = new() { MinWidth = 180 };
    private readonly TextBox _name = new() { Watermark = "Nom de catégorie", Width = 180 };
    private readonly CheckBox _byCount = new() { Content = "Trier par nombre de bougies" };
    private readonly TextBlock _detail = new() { TextWrapping = TextWrapping.Wrap, MaxHeight = 62 };
    private readonly Dictionary<Guid, int> _counts = [];

    internal bool CurrentDeleted { get; private set; }

    internal PatternLibraryWindow(PatternDefinitionStore storage, Func<PatternDocument> current, Func<bool> isDirty)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(isDirty);
        _storage = storage;
        _current = current;
        _isDirty = isDirty;
        Title = "Patterns enregistrés";
        Width = 780;
        Height = 580;
        MinWidth = 380;
        MinHeight = 300;
        var header = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
        WrapPanel Row(params Control[] controls)
        {
            var row = new WrapPanel();
            foreach (var control in controls)
            {
                control.Margin = new Thickness(0, 0, 8, 4);
                row.Children.Add(control);
            }
            return row;
        }
        Button Command(string text, Action action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => Run(action);
            return button;
        }
        header.Children.Add(Row(_filter, _byCount));
        header.Children.Add(Row(_name, Command("Créer une catégorie", () => SaveCategory(false)),
            Command("Renommer la catégorie filtrée", () => SaveCategory(true))));
        var assignment = Row(_target, Command("Classer la sélection", () =>
        {
            var id = Selected().Id;
            _storage.ClassifyPattern(id, _target.SelectedIndex > 0 ? (string?)_target.SelectedItem : null);
            Refresh();
            _message.Text = "Classement enregistré.";
        }));
        var footer = new StackPanel { Spacing = 8, Children = { _detail, assignment, _message, _actions } };
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        _list.Margin = new Thickness(0, 0, 0, 12);
        Content = new DockPanel { Margin = new Thickness(16), Children = { header, footer, _list } };
        _filter.SelectionChanged += (_, _) => Filter();
        _byCount.IsCheckedChanged += (_, _) => Filter();
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _entries.Length) return;
            var entry = Selected();
            _target.SelectedItem = Category(entry.Id);
            _detail.Text = entry.Description;
            ToolTip.SetTip(_detail, entry.Description);
        };
        _list.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEnabledProperty) header.IsEnabled = assignment.IsEnabled = _list.IsEnabled;
        };
        Run(() => Refresh());
    }

    private void Run(Action operation)
    {
        try { operation(); }
        catch (Exception e) when (IsDocumentError(e))
        {
            _message.Text = e.Message;
        }
    }

    internal static bool IsDocumentError(Exception e) => PatternDefinitionStore.IsDefinitionError(e);

    private void Add(string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6) };
        button.Click += (_, _) => Run(action);
        _actions.Children.Add(button);
    }

    private string Category(Guid id) =>
        _categories.FirstOrDefault(pair => pair.Value.Contains(id)).Key ?? "Sans catégorie";

    private void SaveCategory(bool rename)
    {
        if (rename && _filter.SelectedIndex < 2)
            throw new InvalidOperationException("Filtrez d’abord la catégorie à renommer.");
        var name = (_name.Text ?? "").Trim();
        _storage.SavePatternCategory(name, rename ? (string?)_filter.SelectedItem : null);
        _name.Text = "";
        Refresh(rename ? name : "Toutes les catégories");
        _target.SelectedItem = name;
        _message.Text = rename ? "Catégorie renommée." : "Catégorie créée. Sélectionnez un pattern à classer.";
    }

    private void Refresh(string? filter = null)
    {
        filter ??= _filter.SelectedItem as string;
        _all = _storage.LoadAll().ToArray();
        _categories = _storage.LoadPatternCategories();
        _counts.Clear();
        foreach (var entry in _all)
        {
            try
            {
                using var json = JsonDocument.Parse(entry.Json);
                _counts[entry.Id] = json.RootElement.GetProperty("sequence").GetProperty("candles").GetArrayLength();
            }
            catch (Exception e) when (IsDocumentError(e) || e is KeyNotFoundException)
            {
                _counts[entry.Id] = 0;
            }
        }
        string[] names = ["Sans catégorie", .. _categories.Keys.Order(StringComparer.OrdinalIgnoreCase)];
        _target.ItemsSource = names;
        _filter.ItemsSource = new[] { "Toutes les catégories" }.Concat(names).ToArray();
        _filter.SelectedItem = filter != null && names.Contains(filter) ? filter : "Toutes les catégories";
        Filter();
    }

    private void Filter()
    {
        if (_filter.SelectedIndex < 0) return;
        _entries = _all.Where(e => _filter.SelectedIndex == 0 || Category(e.Id) == (string?)_filter.SelectedItem)
            .OrderBy(e => _byCount.IsChecked == true ? _counts[e.Id] : 0).ToArray();
        _detail.Text = "";
        _list.SelectedIndex = -1;
        _list.ItemsSource = _entries.Select(e =>
        {
            string count = _counts[e.Id] switch { 0 => "?", 1 => "1 bougie", var n => $"{n} bougies" };
            var category = Category(e.Id);
            return category == count ? $"{e.Name}   ·   {count}" : $"{e.Name}   ·   {count}   ·   {category}";
        }).ToArray();
        Guid currentId = _current().Sequence.Id;
        int selected = Array.FindIndex(_entries, e => e.Id == currentId);
        if (_entries.Length > 0) _list.SelectedIndex = Math.Max(0, selected);
        Actions();
    }

    private void Actions()
    {
        _list.IsEnabled = true;
        _message.Text = _all.Length == 0 ? "Aucun pattern enregistré." :
            _entries.Length == 0 ? "Aucun pattern dans cette catégorie." : "Sélectionnez un pattern.";
        _actions.Children.Clear();
        Add("Nouveau", () => Switch(() => PatternDocument.New(_current().Presets)));
        if (_entries.Length > 0)
        {
            Add("Charger", () =>
            {
                var document = PatternDocument.Load(Selected());
                Switch(() => document);
            });
            Add("Dupliquer", () =>
            {
                var source = PatternDocument.Load(Selected());
                string name = source.Name + " (copie)";
                for (int i = 2; _all.Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)); i++)
                    name = $"{source.Name} (copie {i})";
                var copy = source.Duplicate(name);
                copy.Save(_storage);
                if (_categories.ContainsKey(Category(source.Sequence.Id)))
                    _storage.ClassifyPattern(copy.Sequence.Id, Category(source.Sequence.Id));
                Refresh();
                _list.SelectedIndex = Array.FindIndex(_entries, e => e.Id == copy.Sequence.Id);
                _message.Text = $"« {name} » enregistré. Charger pour modifier la copie.";
            });
            Add("Supprimer", () =>
            {
                var entry = Selected();
                bool active = IsPatternActive?.Invoke(entry.Id) == true;
                Confirm($"Supprimer définitivement « {entry.Name} » ?" +
                    (active ? " Ses dessins seront aussi retirés du graphique principal et de tous les graphiques associés." : ""), () =>
                {
                    if (_storage.Delete(entry.Id))
                    {
                        if (active) RemoveActive?.Invoke(entry.Id);
                        if (entry.Id == _current().Sequence.Id) CurrentDeleted = true;
                    }
                    Refresh();
                });
            });
        }
        Add("Fermer", Close);
    }

    private SavedPatternDefinition Selected() => _list.SelectedIndex >= 0
        ? _entries[_list.SelectedIndex] : throw new InvalidOperationException("Sélectionnez un pattern.");

    private void Switch(Func<PatternDocument> next)
    {
        if (_isDirty() || CurrentDeleted)
            Confirm("Remplacer le pattern en cours et abandonner les modifications non enregistrées ?", () => CloseWith(next()));
        else CloseWith(next());
    }

    private void Confirm(string question, Action action)
    {
        _list.IsEnabled = false;
        _message.Text = question;
        _actions.Children.Clear();
        Add("Annuler", Actions);
        Add("Confirmer", action);
    }
}
