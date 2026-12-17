using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BacktestApp.Views;
using BacktestApp.Windowing;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

internal sealed partial class PriceActionPatternBuilderCanvas
{
    private readonly Stack<PatternDocument> _undo = new();
    private readonly Stack<PatternDocument> _redo = new();
    private string _storedName = "";
    private bool _changed;

    internal PatternDefinitionStore PatternStorage { get; set; } = PatternDefinitionStore.Shared();

    private Func<PatternDocument, string?>? _localSave;

    /// <summary>
    /// Edits a pattern owned by a strategy step (§120): the same editor, but « Enregistrer » hands the document to
    /// <paramref name="save"/> (which returns an error message or null) instead of the library, and the library
    /// button is hidden so that another pattern cannot replace it by mistake.
    /// </summary>
    internal void OpenLocal(PatternDocument document, Func<PatternDocument, string?> save)
    {
        _localSave = save;
        PatternsButton.IsVisible = false;
        OpenDefinition(document);
    }

    internal bool IsLocal => _localSave != null;

    /// <summary>Test surface: replaces the edited document as an edit (undoable), like the editor's own forms do.</summary>
    internal void Test_Edit(PatternDocument document)
    {
        RecordChange(CapturePattern());
        RestorePattern(document, switching: false);
    }

    private bool HasChanges => _changed || _storedName != (PatternName.Text ?? "").Trim();

    internal PatternDocument CapturePattern() => new(PatternDocument.CurrentVersion,
        (PatternName.Text ?? "").Trim(), _configured, _presets.Items.ToArray(), _presets.Conditions,
        _zoom, PatternScroll.Offset.X, PatternScroll.Offset.Y)
        { Rectangles = _rectangles, PreviewAxis = _previewAxis };

    private void UpdatePatternStatus(string? error = null)
    {
        UndoPatternButton.IsEnabled = _undo.Count > 0;
        RedoPatternButton.IsEnabled = _redo.Count > 0;
        PatternMessage.Text = error ?? (_storedName.Length == 0 ? "Brouillon · non enregistré" :
            HasChanges ? "Modifications non enregistrées" :
            _localSave != null ? "Pattern local enregistré dans l'étape" :
            _rectangles.IsEmpty ? "Indicateur enregistré · marqueur sur N" : "Indicateur enregistré");
        ToolTip.SetTip(PatternMessage, PatternMessage.Text);
    }

    private void RecordChange(PatternDocument before)
    {
        _undo.Push(before);
        _redo.Clear();
        _changed = true;
        _revision++;
        UpdatePatternStatus();
    }

    private void SavePattern_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var document = CapturePattern();
            foreach (var rectangle in document.Rectangles)
                GeometryFor(rectangle, document.PreviewAxis);
            if (_localSave != null)
            {
                document.ToJson();
                if (_localSave(document) is { } refused)
                {
                    UpdatePatternStatus(refused);
                    return;
                }
            }
            else document.Save(PatternStorage);
            MarketStatus.Text = "";
            ToolTip.SetTip(MarketStatus, null);
            _storedName = document.Name;
            _changed = false;
            PatternName.Text = document.Name;
            UpdatePatternStatus();
        }
        catch (Exception ex) when (PatternLibraryWindow.IsDocumentError(ex))
        {
            UpdatePatternStatus(ex.Message);
        }
    }

    private async void Patterns_Click(object? sender, RoutedEventArgs e)
    {
        var key = (this, nameof(PatternLibraryWindow));
        if (WindowManager.TryActivate(this, key)) return;
        var dialog = new PatternLibraryWindow(PatternStorage, CapturePattern, () => HasChanges)
        {
            IsPatternActive = id => PatternStorage.IsActive(id) ||
                MarketChart?.Invoke()?.RectangleSession?.Patterns.ContainsKey(id) == true,
            RemoveActive = id =>
            {
                if (MarketChart?.Invoke() is { PatternIndicators: null } chart) chart.RemoveRectangles(id);
            }
        };
        if (await WindowManager.Open(this, dialog, key).Result is { } document)
            OpenDefinition(document);
        else if (dialog.CurrentDeleted)
        {
            MarketStatus.Text = "";
            ToolTip.SetTip(MarketStatus, null);
            _storedName = "";
            _changed = true;
            UpdatePatternStatus();
        }
    }

    internal void OpenDefinition(PatternDocument document)
    {
        _storedName = document.Name;
        _undo.Clear();
        _redo.Clear();
        RestorePattern(document, switching: true);
    }

    private void RestorePattern(PatternDocument document, bool switching)
    {
        var presets = document.Validate();
        _revision++;
        _documentEditors.CloseAll();
        _presets = presets;
        _configured = document.Sequence;
        _rectangles = document.Rectangles;
        _previewAxis = document.PreviewAxis;
        CloseRectangleEditor();
        _changed = !switching;
        if (switching) PatternName.Text = document.Name;
        ConditionsButton.Content = $"Conditions ({_presets.Conditions.Comparisons().Count()})";
        UpdatePreview();
        UpdatePatternStatus();
        if (switching)
        {
            SetZoom(document.Zoom);
            UpdateLayout();
            PatternScroll.Offset = new Vector(document.OffsetX, document.OffsetY);
        }
        ShowNavigationHint();
    }

    private void UndoPattern_Click(object? sender, RoutedEventArgs e) => NavigateHistory(_undo, _redo);
    private void RedoPattern_Click(object? sender, RoutedEventArgs e) => NavigateHistory(_redo, _undo);

    private void NavigateHistory(Stack<PatternDocument> from, Stack<PatternDocument> to)
    {
        if (!from.TryPop(out var document)) return;
        to.Push(CapturePattern());
        RestorePattern(document, switching: false);
    }
}
