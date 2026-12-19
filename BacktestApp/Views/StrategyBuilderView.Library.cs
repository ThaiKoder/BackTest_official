using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Link between the construction and the pattern library: a pattern opened from the library then changed is saved
/// back to it by « Enregistrer »; another pattern of the same name is never replaced without asking.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    private readonly TextBlock _questionText = new() { Name = "ReplaceQuestion", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _question = new() { Name = "ReplacePanel", IsVisible = false, Padding = new Avalonia.Thickness(10, 6) };
    private Action? _questionYes;

    private Control QuestionPanel()
    {
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Avalonia.Thickness(12, 0, 0, 0),
            Children =
            {
                ButtonFor("Annuler", () => { CloseQuestion(); SetStatus("Remplacement annulé : rien n'a été remplacé."); }, "ReplaceCancelButton"),
                ButtonFor("Remplacer", () =>
                {
                    var yes = _questionYes;
                    CloseQuestion();
                    yes?.Invoke();
                }, "ReplaceConfirmButton")
            }
        };
        DockPanel.SetDock(buttons, Avalonia.Controls.Dock.Right);
        _question.Child = new DockPanel { Children = { buttons, _questionText } };
        _question.Classes.Add("menu-surface");
        return _question;
    }

    private string Ask(string question, Action yes)
    {
        _questionText.Text = question;
        _questionYes = yes;
        _question.IsVisible = true;
        SetStatus(question);
        return question;
    }

    private void CloseQuestion()
    {
        _question.IsVisible = false;
        _questionYes = null;
    }

    private static string ReplaceQuestion(string name) => $"« {name.Trim()} » existe déjà. Voulez-vous le remplacer ?";

    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private SavedPatternDefinition? LibraryPattern(string name) => _patternStore.LoadAll().FirstOrDefault(e => SameName(e.Name, name));

    private StrategyDocument? StrategyPresetNamed(string name) => _strategyPresets.LoadAll().FirstOrDefault(s => SameName(s.Name, name));

    private static bool IsLibraryError(Exception error) => PatternDefinitionStore.IsDefinitionError(error) ||
        StrategyDefinitionStore.IsStorageError(error) || error is System.IO.IOException or UnauthorizedAccessException;

    /// <summary>The library pattern a local one was opened from, while it still exists.</summary>
    private PatternDocument? OpenedFrom(Guid localId) =>
        _current?.Locals.FirstOrDefault(l => l.Id == localId)?.Origin is { } origin ? _patterns.GetValueOrDefault(origin.Id) : null;

    private StrategyDocument LinkOpened(StrategyDocument document, Guid localId, Guid libraryId) =>
        _patternStore.LoadAll().FirstOrDefault(e => e.Id == libraryId) is { } entry
            ? document.WithOrigin(localId, entry.Id, entry.UpdatedAtUtc) : document;

    /// <summary>Writes <paramref name="pattern"/> in place of a library pattern: same identifier, indicators and strategies follow.</summary>
    private void Overwrite(SavedPatternDefinition entry, PatternDocument pattern, string name) =>
        pattern.Duplicate(name).Replacing(entry).Save(_patternStore);

    /// <summary>
    /// Saves back the patterns opened from the library and changed here. A library pattern changed elsewhere since it
    /// was opened is replaced only after a confirmation (<paramref name="conflicts"/>); a deleted one is not recreated.
    /// </summary>
    private List<string> SaveOpenedPatterns(List<(Guid Local, string Name)> conflicts)
    {
        var messages = new List<string>();
        foreach (var local in _current!.Locals.Where(l => l.IsChanged))
        {
            var origin = local.Origin!;
            try
            {
                var entry = _patternStore.LoadAll().FirstOrDefault(e => e.Id == origin.Id);
                if (entry == null)
                {
                    messages.Add($"Le pattern d'origine de « {local.Name} » n'existe plus dans la bibliothèque.");
                    continue;
                }
                // Also the case of two changed copies of the same pattern: the first one has just been written.
                if (entry.UpdatedAtUtc != origin.Version)
                {
                    conflicts.Add((local.Id, entry.Name));
                    continue;
                }
                Overwrite(entry, local.Document(), entry.Name);
                _current = LinkOpened(_current!, local.Id, entry.Id);
                messages.Add($"Pattern « {entry.Name} » mis à jour dans la bibliothèque.");
            }
            catch (Exception error) when (IsLibraryError(error))
            {
                messages.Add($"Pattern « {local.Name} » non mis à jour dans la bibliothèque : {error.Message}");
            }
        }
        return messages;
    }

    private void ReplaceOpened(Guid localId)
    {
        if (_current?.Locals.FirstOrDefault(l => l.Id == localId) is not { Origin: { } origin } local) return;
        try
        {
            if (_patternStore.LoadAll().FirstOrDefault(e => e.Id == origin.Id) is not { } entry) return;
            Overwrite(entry, local.Document(), entry.Name);
            _current = LinkOpened(_current, localId, entry.Id);
            _store.Save(_current);
            Reload(_current.Id);
            SetStatus($"Pattern « {entry.Name} » mis à jour dans la bibliothèque.");
        }
        catch (Exception error) when (IsLibraryError(error)) { SetStatus($"Pattern non mis à jour : {error.Message}"); }
    }

    /// <summary>
    /// Changes still in an open panel (step, position, drawing) are applied before saving, never dropped silently.
    /// False when they cannot be: the panel stays open and explains why.
    /// </summary>
    private bool ApplyPendingEdits()
    {
        if (_step != null)
        {
            _editorBody.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Name is "ApplyStepButton" or "ApplyPositionButton")
                ?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (_step == null) return true;
            SetStatus("Enregistrement impossible : corrigez ou annulez l'édition en cours.");
            return false;
        }
        // Nothing drawn yet: there is nothing to lose.
        if (_drawingEditor is not { } editor || _chart.DraftShape == null) return true;
        if (_chart.DrawingOwner is Guid owner && LocalStep(owner, out _, out var pattern) &&
            pattern.Rectangles.Any(r => r.Id == editor.DraftDrawingId))
        {
            editor.ApplyDraft();
            if (_drawingEditor == null) return true;
        }
        SetStatus("Enregistrement en attente : terminez le dessin en cours (Ajouter ou Appliquer), ou annulez-le avec Échap.");
        return false;
    }
}
