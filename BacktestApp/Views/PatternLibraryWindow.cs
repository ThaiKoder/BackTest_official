using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BacktestApp.Controls;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BacktestApp.Views;

internal sealed class PatternLibraryWindow : Window
{
    private readonly PriceActionWorkspacePersistence _storage;
    private readonly PatternDocument _current;
    private readonly bool _dirty;
    private readonly ListBox _list = new();
    private readonly WrapPanel _actions = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private SavedPriceActionWorkspace[] _entries = [];

    internal bool CurrentDeleted { get; private set; }

    internal PatternLibraryWindow(PriceActionWorkspacePersistence storage, PatternDocument current, bool dirty)
    {
        _storage = storage;
        _current = current;
        _dirty = dirty;
        Title = "Patterns enregistrés";
        Width = 620;
        Height = 440;
        MinWidth = 380;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var footer = new StackPanel { Spacing = 10, Children = { _message, _actions } };
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        _list.Margin = new Thickness(0, 0, 0, 12);
        Content = new DockPanel { Margin = new Thickness(16), Children = { footer, _list } };
        Run(Refresh);
    }

    private void Run(Action operation)
    {
        try { operation(); }
        catch (Exception e) when (IsDocumentError(e))
        {
            _message.Text = e.Message;
        }
    }

    internal static bool IsDocumentError(Exception e) => e is InvalidDataException or IOException or
        UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or OverflowException;

    private void Add(string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6) };
        button.Click += (_, _) => Run(action);
        _actions.Children.Add(button);
    }

    private void Refresh()
    {
        _entries = _storage.LoadAll().ToArray();
        _list.ItemsSource = _entries.Select(e => e.Name).ToArray();
        int selected = Array.FindIndex(_entries, e => e.Id == _current.Sequence.Id);
        if (_entries.Length > 0) _list.SelectedIndex = Math.Max(0, selected);
        Actions();
    }

    private void Actions()
    {
        _list.IsEnabled = true;
        _message.Text = _entries.Length == 0 ? "Aucun pattern enregistré." : "Sélectionnez un pattern.";
        _actions.Children.Clear();
        Add("Nouveau", () => Switch(() => PatternDocument.New(_current.Presets)));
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
                for (int i = 2; _entries.Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)); i++)
                    name = $"{source.Name} (copie {i})";
                var copy = source.Duplicate(name);
                copy.Save(_storage);
                Refresh();
                _list.SelectedIndex = Array.FindIndex(_entries, e => e.Id == copy.Sequence.Id);
                _message.Text = $"« {name} » enregistré. Charger pour modifier la copie.";
            });
            Add("Supprimer", () =>
            {
                var entry = Selected();
                Confirm($"Supprimer définitivement « {entry.Name} » ?", () =>
                {
                    if (_storage.Delete(entry.Id) && entry.Id == _current.Sequence.Id) CurrentDeleted = true;
                    Refresh();
                });
            });
        }
        Add("Fermer", Close);
    }

    private SavedPriceActionWorkspace Selected() => _list.SelectedIndex >= 0
        ? _entries[_list.SelectedIndex] : throw new InvalidOperationException("Sélectionnez un pattern.");

    private void Switch(Func<PatternDocument> next)
    {
        if (_dirty || CurrentDeleted)
            Confirm("Remplacer le pattern en cours et abandonner les modifications non enregistrées ?", () => Close(next()));
        else Close(next());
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
