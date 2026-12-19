using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using LucideAvalonia.Enum;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

internal sealed partial class StrategyBuilderView
{
    /// <summary>
    /// Graphic objects that can be drawn, in menu order. A new one is a new entry here: the toolbar keeps its single
    /// « Objets graphiques » button.
    /// </summary>
    private static readonly (PatternDrawingKind Kind, ToolFamilyItem Tool)[] GraphicTools =
    [
        (PatternDrawingKind.HorizontalLine, new("ScenarioLineButton", LucideIconNames.Minus, "Ligne",
            "Créer une ligne horizontale sur les bougies locales. Cliquez une ligne existante pour la configurer.")),
        (PatternDrawingKind.Rectangle, new("ScenarioRectangleButton", LucideIconNames.Square, "Rectangle",
            "Créer un rectangle sur les bougies locales. Cliquez un rectangle existant pour le configurer."))
    ];

    private readonly ToolFamily _graphicTools = new("ToolGraphicsButton", "Objets graphiques", LucideIconNames.Shapes);
    private ToggleButton? _activeDrawingTool;
    private readonly DockPanel _drawingPanel = new() { Name = "ScenarioDrawingPanel", IsVisible = false, Width = 310 };
    private PriceActionPatternBuilderCanvas? _drawingEditor;

    internal ToolFamily GraphicToolFamily => _graphicTools;

    private Control GraphicToolMenu()
    {
        foreach (var (kind, item) in GraphicTools)
        {
            var tool = _graphicTools.Add(item);
            tool.IsCheckedChanged += (_, _) => ToggleDrawing(tool, kind);
        }
        return _graphicTools.Menu;
    }

    private void ToggleDrawing(ToggleButton tool, PatternDrawingKind kind)
    {
        if (tool.IsChecked != true)
        {
            if (_activeDrawingTool == tool) CloseDrawingPanel();
            return;
        }
        CloseDrawingPanel();
        var candidates = Scenario?.Drawn.Where(s => s.HasCandles && LocalStep(s.StepId, out _, out _)).ToArray() ?? [];
        if (_current == null || IsEditorOpen || candidates.Length == 0)
        {
            tool.IsChecked = false;
            SetScenarioStatus(IsEditorOpen ? "Terminez l’édition en cours." :
                "Ajoutez des bougies libres ou rendez le pattern de l’étape local pour y dessiner.");
            return;
        }
        var selected = SelectedItems.Count == 1 ? SelectedItems[0] : (StrategyElementRef?)null;
        var owner = selected?.Owner ?? (selected.HasValue ? DrawnOf(selected.Value).FirstOrDefault() : _selectedStep);
        if (owner is Guid target && target != Guid.Empty && !candidates.Any(s => s.StepId == target))
        {
            tool.IsChecked = false;
            SetScenarioStatus("Sélectionnez des bougies libres ou rendez le pattern sélectionné local avant de dessiner.");
            return;
        }
        PrepareDrawing();
        _activeDrawingTool = tool;
        var picker = new ComboBox
        {
            Name = "DrawingOwnerInput", HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8),
            PlaceholderText = "Choisir les bougies du dessin",
            ItemsSource = candidates.Select((s, i) => $"{i + 1} · {s.Name}").ToArray()
        };
        DockPanel.SetDock(picker, Avalonia.Controls.Dock.Top);
        _drawingPanel.Children.Add(picker);
        _drawingPanel.IsVisible = true;
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            // A tool only creates; an existing drawing is configured by clicking it.
            StartDrawing(candidates[picker.SelectedIndex].StepId, kind, null);
        };
        picker.SelectedIndex = candidates.Length == 1 ? 0 : Array.FindIndex(candidates, s => s.StepId == owner);
        if (picker.SelectedIndex < 0) SetScenarioStatus("Choisissez la séquence de bougies à laquelle rattacher le dessin.");
    }

    private void PrepareDrawing()
    {
        _selectTool.IsChecked = _compare.IsChecked = false;
        CancelReferencePick();
        _relink = null;
        _creationPanel.IsVisible = _selectionBar.IsVisible = _candleBar.IsVisible = false;
        _chart.Focus();
    }

    /// <summary>A drawing of a local pattern can be configured; a library pattern is never changed from here.</summary>
    private bool CanConfigureDrawing(Guid owner, Guid drawing) =>
        _current != null && !IsEditorOpen && LocalStep(owner, out _, out var pattern) &&
        pattern.Rectangles.Any(r => r.Id == drawing);

    /// <summary>Opens the configuration panel of an existing drawing (kept as is when already open on it).</summary>
    internal bool ConfigureDrawing(Guid owner, Guid drawing)
    {
        if (!CanConfigureDrawing(owner, drawing) || !LocalStep(owner, out _, out var pattern)) return false;
        if (_drawingEditor?.DraftDrawingId == drawing && _chart.DrawingOwner == owner) return true;
        CloseDrawingPanel();
        PrepareDrawing();
        _drawingPanel.IsVisible = true;
        StartDrawing(owner, pattern.Rectangles.First(r => r.Id == drawing).Options.Kind, drawing);
        return true;
    }

    /// <summary>Left click: comparisons and replacements keep picking the level instead.</summary>
    private bool DrawingClicked(Guid owner, Guid drawing) =>
        _compare.IsChecked != true && _selectTool.IsChecked != true && _relink == null && ConfigureDrawing(owner, drawing);

    private bool ShowDrawingMenu(Guid owner, Guid drawing, StrategyScenarioPoint? point, IReadOnlyList<string> names)
    {
        if (!CanConfigureDrawing(owner, drawing)) return false;
        var items = new List<object>
        {
            Item("Paramètres…", () => { if (ConfigureDrawing(owner, drawing)) _drawingEditor?.OpenDrawingSettings(); })
        };
        if (point != null && names.Count > 0)
        {
            items.Add(new Separator());
            items.AddRange(LevelItems(point, names[0]));
        }
        var menu = new ContextMenu { ItemsSource = items.ToArray() };
        _chart.ContextMenu = menu;
        menu.Open(_chart);
        return true;
    }

    private void StartDrawing(Guid owner, PatternDrawingKind kind, Guid? selected)
    {
        if (!LocalStep(owner, out _, out var pattern) || Scenario?.Step(owner) is not { } target) return;
        ClearDrawingEditor();
        var editor = _drawingEditor = new PriceActionPatternBuilderCanvas { Name = "ScenarioDrawingEditor" };
        _drawingPanel.Children.Add(editor);
        _save.IsEnabled = true;                                   // Saving applies the changed drawing first.
        _chart.DrawingOwner = owner;
        editor.HostDrawingEditor(pattern, target.Sequence, kind, selected, Preview, ApplyDrawing, CloseDrawingPanel);
        SetScenarioStatus($"Dessin sur « {target.Name} » · cliquez sur les niveaux des bougies. Échap pour annuler.");

        void Preview(PatternRectangle? drawing, RectangleGeometry? geometry)
        {
            _chart.DrawingLine = editor.IsLineDraft;
            _chart.DraftShape = drawing == null || geometry == null ? null :
                StrategyScenario.ProjectDrawing(target, drawing, geometry, "Brouillon");
            _chart.InvalidateVisual();
        }

        string? ApplyDrawing(PatternRectangle? drawing, RectanglePreviewAxis axis)
        {
            if (_current == null || !LocalStep(owner, out _, out var current) ||
                current.ToJson() != pattern.ToJson()) return "Les bougies ont changé. Rouvrez l’outil.";
            var previous = pattern.Rectangles.FirstOrDefault(r => r.Id == editor.DraftDrawingId);
            if (drawing == null && (previous == null || _current.ReferencesDrawing(previous.Id)))
                return "Suppression impossible. Une condition ou la position utilise ce dessin.";
            var drawings = drawing == null ? pattern.Rectangles.Remove(previous!)
                : previous == null ? pattern.Rectangles.Add(drawing) : pattern.Rectangles.Replace(previous, drawing);
            var updated = pattern with { Rectangles = drawings, PreviewAxis = axis };
            try { updated.Validate(); }
            catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error)) { return error.Message; }
            CloseDrawingPanel();
            return ReplaceLocalPattern(updated, drawing == null ? "Dessin supprimé." : $"Dessin appliqué à « {target.Name} ».")
                ? null : "Modification refusée.";
        }
    }

    private void PickDrawingPoint(int bar, decimal price, bool dragEnd)
    {
        if (_drawingEditor == null || _chart.DrawingOwner is not Guid owner ||
            Scenario?.Step(owner)?.Candle(bar)?.Candle is not { } candle) return;
        var field = Enum.GetValues<CandleCharacteristic>().MinBy(c => Math.Abs(candle.Value(c) - price));
        var value = candle.Value(field);
        var zone = field switch
        {
            CandleCharacteristic.High => CandleInteractionZone.High,
            CandleCharacteristic.Low => CandleInteractionZone.Low,
            _ => value == Math.Max(candle.Open, candle.Close) ? CandleInteractionZone.BodyTop : CandleInteractionZone.BodyBottom
        };
        var equivalent = Enum.GetValues<CandleCharacteristic>().Where(c => candle.Value(c) == value).ToArray();
        _drawingEditor.PickDrawingPoint(new(_drawingEditor.Sequence.Id, candle.Id, bar, candle.ReferenceLabel, zone,
            field, value, $"{field}({candle.ReferenceLabel})", equivalent), dragEnd);
    }

    private void ClearDrawingEditor()
    {
        if (_drawingEditor != null)
        {
            _drawingEditor.EndDrawingEditor();
            _drawingPanel.Children.Remove(_drawingEditor);
            _drawingEditor = null;
        }
        _chart.DrawingOwner = null;
        _chart.DrawingLine = false;
        _chart.DraftShape = null;
        _chart.InvalidateVisual();
    }

    private void CloseDrawingPanel()
    {
        if (!_drawingPanel.IsVisible) return;
        _drawingPanel.IsVisible = false;
        ClearDrawingEditor();
        _drawingPanel.Children.Clear();
        var tool = _activeDrawingTool;
        _activeDrawingTool = null;
        if (tool != null) tool.IsChecked = false;
        RefreshSave();
        PushSelection();
    }
}
