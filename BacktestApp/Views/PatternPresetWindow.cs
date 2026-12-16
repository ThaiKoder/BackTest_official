using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Windowing;
using MarketData.Core.PriceAction;
using System;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Modeless editor of the mathematical presets, built around <see cref="PatternExpressionEditor"/>: the
/// name, the expression text, the candle chart and the preset gallery. Each successful save is applied to
/// the shared library at once and announced through <see cref="Changing"/> and <see cref="Changed"/>.
/// </summary>
internal sealed class PatternPresetWindow : PopupWindow
{
    private readonly PatternPresetLibrary _library;
    private readonly Func<Guid, bool>? _usedByRectangle;
    private readonly PatternExpressionSyntax _syntax;
    private readonly TextBox _name;
    private readonly TextBlock _title;
    private readonly TextBlock _error;
    private readonly WrapPanel _actions;
    private readonly WrapPanel _toolbar;
    private PatternPreset _edited;
    private string _loadedText = "";
    private bool _isNew;

    /// <summary>Raised before a change is attempted, so the owner can capture an undo snapshot.</summary>
    internal event Action? Changing;

    /// <summary>Raised after a change was applied to the library.</summary>
    internal event Action? Changed;

    internal PatternPresetWindow(PatternPresetLibrary library, CandleSequencePreview sequence,
        Func<Guid, bool>? usedByRectangle = null)
    {
        _usedByRectangle = usedByRectangle;
        _library = library;
        _syntax = new PatternExpressionSyntax(library);
        _edited = library.Items.First();
        Title = "Presets mathématiques";
        Width = 1180;
        Height = 780;
        MinWidth = 760;
        MinHeight = 560;

        Editor = new PatternExpressionEditor(library, sequence);
        Editor.CommandRequested += OnCommand;
        _name = new TextBox { Name = "PresetName", Watermark = "Nom du preset", MinWidth = 220 };
        _name.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) Editor.SetOwner(_isNew ? null : _edited.Id, _name.Text ?? "");
        };
        _title = new TextBlock { Classes = { "popup-hint" }, VerticalAlignment = VerticalAlignment.Center };
        _error = new TextBlock { Classes = { "popup-error" }, TextWrapping = TextWrapping.Wrap };
        _toolbar = new WrapPanel();
        _actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };

        var nameRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        var label = new TextBlock { Text = "Nom", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        Grid.SetColumn(_name, 1);
        Grid.SetColumn(_title, 2);
        _title.Margin = new Thickness(12, 0, 0, 0);
        nameRow.Children.Add(label);
        nameRow.Children.Add(_name);
        nameRow.Children.Add(_title);
        var header = new StackPanel { Children = { _toolbar, nameRow } };
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(_actions, Avalonia.Controls.Dock.Right);
        footer.Children.Add(_actions);
        footer.Children.Add(_error);
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(18), Children = { header, footer, Editor } };

        Open(_edited, isNew: false);
    }

    internal PatternExpressionEditor Editor { get; }

    /// <summary>The preset loaded in the editor (a draft until it is saved).</summary>
    internal PatternPreset Edited => _edited;

    internal bool IsDirty => _isNew || (_name.Text ?? "") != _edited.Name || Editor.Text != _loadedText;

    private static Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 6) };
        button.Click += (_, _) => action();
        return button;
    }

    private void Open(PatternPreset preset, bool isNew, string? text = null)
    {
        _edited = preset;
        _isNew = isNew;
        _name.Text = preset.Name;
        try { _loadedText = text ?? _syntax.Format(preset.Expression); }
        catch (InvalidOperationException exception)
        {
            _loadedText = "";
            _error.Text = exception.Message;
        }
        Editor.SetOwner(isNew ? null : preset.Id, preset.Name);
        Editor.Load(_loadedText);
        _title.Text = isNew ? "Nouveau preset, non enregistré" : _library.IsDefault(preset.Id) ? "Preset par défaut" : "Preset personnalisé";
        ShowEditing();
    }

    private void ShowEditing()
    {
        _toolbar.Children.Clear();
        _toolbar.Children.Add(ActionButton("Nouveau", () => Leave(() =>
            Open(new PatternPreset(Guid.NewGuid(), "", new(PatternTermKind.Close)), isNew: true, text: ""))));
        if (!_isNew)
        {
            _toolbar.Children.Add(ActionButton("Dupliquer", () => Duplicate(_edited)));
            if (_library.IsDefault(_edited.Id))
                _toolbar.Children.Add(ActionButton("Restaurer", () => Restore(_edited.Id)));
            _toolbar.Children.Add(ActionButton("Supprimer", () => ConfirmRemoval(_edited)));
        }
        var missing = _library.MissingDefaults.ToArray();
        if (missing.Length > 0)
        {
            var choices = new ComboBox { ItemsSource = missing, SelectedIndex = 0, Margin = new Thickness(0, 0, 6, 6) };
            _toolbar.Children.Add(choices);
            _toolbar.Children.Add(ActionButton("Rétablir le preset supprimé", () =>
            {
                if (choices.SelectedItem is PatternPreset original) Restore(original.Id);
            }));
        }
        _toolbar.Children.Add(ActionButton("Fermer", Close));
        _actions.Children.Clear();
        _actions.Children.Add(ActionButton("Annuler", () => Open(_isNew ? _library.Items.First() : Current(_edited.Id), false)));
        _actions.Children.Add(ActionButton("Enregistrer", Save));
    }

    private PatternPreset Current(Guid id) => _library.Items.FirstOrDefault(p => p.Id == id) ?? _library.Items.First();

    // Unsaved changes are never discarded silently.
    private void Leave(Action next)
    {
        if (!IsDirty || (_isNew && (_name.Text ?? "").Length == 0 && Editor.Text.Length == 0))
        {
            _error.Text = "";
            next();
            return;
        }
        _error.Text = "Modifications non enregistrées.";
        _actions.Children.Clear();
        _actions.Children.Add(ActionButton("Continuer l'édition", () =>
        {
            _error.Text = "";
            ShowEditing();
        }));
        _actions.Children.Add(ActionButton("Abandonner les modifications", () =>
        {
            _error.Text = "";
            next();
        }));
    }

    private bool TryChange(Action change, params Guid[] changed)
    {
        try
        {
            Changing?.Invoke();
            change();
            Changed?.Invoke();
            Editor.RefreshLibrary(_library, changed);
            _error.Text = "";
            return true;
        }
        catch (InvalidOperationException exception)
        {
            _error.Text = exception.Message;
            return false;
        }
    }

    private void Save()
    {
        string problem = Editor.Problem ?? "";
        if (Editor.Result.Term is not { } parsed)
        {
            _error.Text = problem.Length > 0 ? problem : "Expression invalide.";
            return;
        }
        // An unchanged text keeps the stored tree object itself.
        var expression = !_isNew && Editor.Text == _loadedText ? _edited.Expression : parsed;
        var preset = _edited with { Name = _name.Text ?? "", Expression = expression };
        if (TryChange(() => _library.Save(preset), preset.Id))
            Open(Current(preset.Id), false);
    }

    private void Duplicate(PatternPreset preset) => Leave(() =>
    {
        Open(preset with { Id = Guid.NewGuid(), Name = preset.Name + " (copie)" }, isNew: true);
    });

    private void Restore(Guid id) => Leave(() =>
    {
        if (TryChange(() => _library.Restore(id), id)) Open(Current(id), false);
    });

    private void OnCommand(string command, PatternGalleryItem item)
    {
        if (item.PresetId is not Guid id) return;
        var preset = Current(id);
        switch (command)
        {
            case "Modifier":
                Leave(() => Open(preset, false));
                break;
            case "Dupliquer":
                Duplicate(preset);
                break;
            case "Restaurer":
                Restore(id);
                break;
            case "Supprimer":
                ConfirmRemoval(preset);
                break;
        }
    }

    private void ConfirmRemoval(PatternPreset preset)
    {
        _error.Text = $"Supprimer « {preset.Name} » ?";
        _actions.Children.Clear();
        _actions.Children.Add(ActionButton("Annuler", () =>
        {
            _error.Text = "";
            ShowEditing();
        }));
        _actions.Children.Add(ActionButton("Confirmer", () =>
        {
            bool removed = TryChange(() =>
            {
                if (_usedByRectangle?.Invoke(preset.Id) == true)
                    throw new InvalidOperationException("Preset utilisé par un dessin.");
                _library.Remove(preset.Id);
            }, preset.Id);
            if (removed && (preset.Id == _edited.Id || _isNew))
                Open(_library.Items.First(), false);
            else
                ShowEditing();
        }));
    }
}
