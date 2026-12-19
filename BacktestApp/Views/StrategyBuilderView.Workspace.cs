using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Free construction on the scenario chart (refonte §7–14): free candle objects, a generic selection (click,
/// Ctrl+click, rectangle, groups), the contextual bar shown after a selection and its compact creation popups.
/// Every command goes through <see cref="StrategyConstructionEditor"/>, is applied by <c>Change</c> (one undoable
/// action) and publishes presets only when explicitly asked.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    private StrategySelection _selection = StrategySelection.Empty;
    private readonly TextBlock _selectionText = new() { Name = "SelectionSummary", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
    private readonly Button _createPattern = new() { Name = "CreatePatternButton", Content = "Créer un pattern" };
    private readonly Button _createStep = new() { Name = "CreateStepButton", Content = "Créer une étape" };
    private readonly Button _createStrategy = new() { Name = "CreateStrategyButton", Content = "Créer une stratégie" };
    private readonly Button _duplicateSelection = new() { Name = "DuplicateSelectionButton", Content = "Dupliquer" };
    private readonly Button _dissociateSelection = new() { Name = "DissociateSelectionButton", Content = "Dissocier" };
    private readonly Button _deleteSelection = new() { Name = "DeleteSelectionButton", Content = "Supprimer" };
    private readonly Border _selectionBar = new() { Name = "SelectionBar", IsVisible = false };
    private readonly StackPanel _selectionActions = new() { Orientation = Orientation.Horizontal };
    private readonly Border _candleBar = new() { Name = "CandleBar", IsVisible = false };
    private readonly Decorator _barDirection = new();
    private readonly NumericUpDown _barHistory = new()
    {
        Name = "PreviousCandlesInput", Minimum = 0, Maximum = int.MaxValue, Increment = 1, FormatString = "0", Width = 110,
        ShowButtonSpinner = true
    };
    private (Guid Step, int Bar)? _barCandle;

    // Compact creation popup: name, the two independent choices, dependencies and the strategy-only option.
    private readonly Border _creationPanel = new() { Name = "CreationPanel", IsVisible = false };
    private readonly TextBlock _creationTitle = MenuTitle("");
    private readonly TextBox _creationName = new() { Name = "CreationNameInput", Width = 240 };
    private readonly CheckBox _creationRegroup = new() { Name = "CreationRegroupInput", Content = "Regrouper dans la construction", IsChecked = true };
    private readonly CheckBox _creationPreset = new() { Name = "CreationPresetInput", Content = "Enregistrer dans les presets" };
    private readonly CheckBox _creationInclude = new() { Name = "CreationIncludeInput", Content = "Inclure les dépendances" };
    private readonly CheckBox _creationStructure = new() { Name = "CreationStructureInput", Content = "Une étape par objet de bougies libre" };
    private readonly TextBlock _creationProblems = new() { Name = "CreationProblems", TextWrapping = TextWrapping.Wrap, MaxWidth = 300 };
    private readonly Button _creationConfirm = new() { Name = "CreationConfirmButton", Content = "Valider" };
    private readonly Button _creationCancel = new() { Name = "CreationCancelButton", Content = "Annuler" };
    private CreationKind _creationKind;

    private enum CreationKind { Pattern, Step, Strategy }

    /// <summary>The selection of the construction (elements of the model, not drawn identifiers).</summary>
    internal StrategySelection ConstructionSelection => _selection;

    internal Border SelectionBar => _selectionBar;

    /// <summary>The bar of the clicked candle: direction and historical candles, at the top of the chart.</summary>
    internal Border CandleBar => _candleBar;

    internal Border CreationPanel => _creationPanel;

    /// <summary>The chart with the contextual bar and the creation popup above it.</summary>
    private Control WorkspaceOverlay()
    {
        // Look of the Strategy Builder (StrategyBuilderStyles.axaml): menu surfaces and entries, no local colour.
        foreach (var button in new[] { _createPattern, _createStep, _createStrategy, _duplicateSelection, _dissociateSelection, _deleteSelection,
                     _creationCancel, _creationConfirm })
        {
            AsItem(button).Classes.Add("menu-item");
            button.HorizontalAlignment = HorizontalAlignment.Left;
            ToolTip.SetShowOnDisabled(button, true);
        }
        _deleteSelection.Classes.Add("danger");
        _selectionText.Classes.Add("sb-status");
        _creationProblems.Classes.Add("popup-error");
        _createPattern.Click += (_, _) => OpenCreation(CreationKind.Pattern);
        _createStep.Click += (_, _) => OpenCreation(CreationKind.Step);
        _createStrategy.Click += (_, _) => OpenCreation(CreationKind.Strategy);
        _duplicateSelection.Click += (_, _) => DuplicateSelection();
        _dissociateSelection.Click += (_, _) => DissociateSelection();
        _deleteSelection.Click += (_, _) => DeleteSelection();
        _barHistory.ValueChanged += (_, e) => ResizeFromBar(e.NewValue);
        _selectionActions.Children.AddRange([_createPattern, _createStep, _createStrategy, Separator(), _duplicateSelection,
            _dissociateSelection, _deleteSelection]);
        _selectionBar.Child = Movable("SelectionBarGrip", _selectionText, _selectionActions);
        Style(_selectionBar);
        MakeMovable(_selectionBar, _creationPanel);

        var direction = Muted("Direction");
        var history = Muted("Bougies précédentes");
        direction.VerticalAlignment = history.VerticalAlignment = VerticalAlignment.Center;
        _marketBar.Child = Movable("MarketTestBarGrip", MarketTestInputs());
        Style(_marketBar);
        // Below the candle bar, so that both can be shown.
        _marketBar.VerticalAlignment = VerticalAlignment.Top;
        _marketBar.Margin = new Thickness(0, StrategyScenarioChart.HeaderHeight + 56, 0, 0);
        MakeMovable(_marketBar);
        _candleBar.Child = Movable("CandleBarGrip", direction, _barDirection, history, _barHistory);
        Style(_candleBar);
        // Same bar, at the top: below the step headers, which stay reachable.
        _candleBar.VerticalAlignment = VerticalAlignment.Top;
        _candleBar.Margin = new Thickness(0, StrategyScenarioChart.HeaderHeight + 8, 0, 0);
        MakeMovable(_candleBar);

        _creationRegroup.IsCheckedChanged += (_, _) => RefreshCreation();
        _creationPreset.IsCheckedChanged += (_, _) => RefreshCreation();
        _creationInclude.IsCheckedChanged += (_, _) => RefreshCreation();
        _creationStructure.IsCheckedChanged += (_, _) => RefreshCreation();
        _creationName.TextChanged += (_, _) => RefreshCreation();
        _creationConfirm.Click += (_, _) => ConfirmCreation();
        _creationCancel.Click += (_, _) => _creationPanel.IsVisible = false;
        _creationPanel.Child = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                _creationTitle,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Muted("Nom"), _creationName } },
                _creationRegroup, _creationPreset, _creationInclude, _creationStructure, _creationProblems,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { _creationCancel, _creationConfirm } }
            }
        };
        Style(_creationPanel);
        _creationPanel.Padding = new Thickness(10);
        // Above the bar, which stays visible to show what the popup applies to.
        _creationPanel.Margin = new Thickness(0, 0, 0, SelectionBarBottom + 44);

        _chart.ElementClicked += (id, additive) => SelectElement(id, additive);
        _chart.ComponentsSelected += SelectComponents;
        _chart.SelectedCandleChanged += RefreshSelectionBar;
        return new Panel { Children = { _chart, _selectionBar, _candleBar, _marketBar, _creationPanel, LevelTicketHost() } };

        // At the bottom of the chart, above the time axis and the candle names (N, N-1…): the headers of the steps
        // (drawn at the top, where a right click opens their menu) are never covered.
        static void Style(Border border)
        {
            border.HorizontalAlignment = HorizontalAlignment.Center;
            border.VerticalAlignment = VerticalAlignment.Bottom;
            border.Margin = new Thickness(0, 0, 0, SelectionBarBottom);
            border.Classes.Add("menu-surface");
        }

        // A bar's content: its drag handle, then its controls.
        static StackPanel Movable(string gripName, params Control[] content)
        {
            var grip = new Border
            {
                Name = gripName, Background = Brushes.Transparent, Padding = new Thickness(4, 0),
                Cursor = new Cursor(StandardCursorType.SizeAll), Child = Muted("⠿"), VerticalAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(grip, "Glisser pour déplacer la barre");
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { grip } };
            row.Children.AddRange(content);
            return row;
        }

        static Border Separator()
        {
            var line = new Border { Width = 1, Height = 18, Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center };
            line.Classes.Add("sb-separator");
            return line;
        }
    }

    // ───────────── floating bar: position and candle inputs ─────────────

    private const double SelectionBarBottom = StrategyScenarioChart.AxisHeight + 32;

    /// <summary>Drags a bar (and the popup that follows it) inside the chart; the position is kept for the session.</summary>
    private static void MakeMovable(Border bar, Control? follower = null)
    {
        var offset = new TranslateTransform();
        bar.RenderTransform = offset;
        if (follower != null) follower.RenderTransform = offset;
        Point? last = null;
        // Buttons and inputs handle their own presses: only the grip and the empty parts of the bar start a drag.
        bar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed || bar.Parent is not Visual host) return;
            last = e.GetPosition(host);
            e.Pointer.Capture(bar);
            e.Handled = true;
        };
        bar.PointerMoved += (_, e) =>
        {
            if (last is not { } from || bar.Parent is not Visual host) return;
            var to = e.GetPosition(host);
            Move(offset.X + to.X - from.X, offset.Y + to.Y - from.Y);
            last = to;
        };
        bar.PointerReleased += (_, e) => { last = null; e.Pointer.Capture(null); };
        bar.PointerCaptureLost += (_, _) => last = null;
        // A wider bar or a smaller chart never leaves it out of reach.
        bar.LayoutUpdated += (_, _) => { if (bar.IsVisible) Move(offset.X, offset.Y); };

        void Move(double x, double y)
        {
            if (bar.Parent is not Visual host) return;
            var at = bar.Bounds;
            x = Math.Clamp(x, Math.Min(0, -at.Left), Math.Max(0, host.Bounds.Width - at.Right));
            y = Math.Clamp(y, Math.Min(0, -at.Top), Math.Max(0, host.Bounds.Height - at.Bottom));
            if (x != offset.X) offset.X = x;
            if (y != offset.Y) offset.Y = y;
        }
    }

    /// <summary>
    /// The candle whose direction and history the bar edits: the selected candle of a local pattern, unless another
    /// element or several elements are selected.
    /// </summary>
    private (Guid Step, int Bar)? BarCandle(IReadOnlyList<StrategyElementRef> items)
    {
        if (items.Count > 1) return null;
        (Guid Step, int Bar)? target = _chart.SelectedCandle is { } selected ? (selected.StepId, selected.BarsAgo) : null;
        if (items.Count == 1)
        {
            if (items[0] is { Kind: StrategyElementKind.Candle, Owner: Guid owner })
                target = Scenario?.Step(owner)?.Candles.FirstOrDefault(c => c.Candle.Id == items[0].Id) is { } candle
                    ? (owner, candle.BarsAgo) : null;
            else if (target is { } current && !DrawnOf(items[0]).Contains(current.Step)) return null;
        }
        return target is { } found && LocalStep(found.Step, out _, out _) ? found : null;
    }

    private void RefreshCandleInputs((Guid Step, int Bar)? target)
    {
        _barCandle = target;
        if (target is not { } t || !LocalStep(t.Step, out _, out var pattern)) return;
        // A candle removed by a shorter history leaves N as the edited candle.
        var candle = pattern.Sequence.Candles.FirstOrDefault(c => c.BarsAgo == t.Bar)
            ?? pattern.Sequence.Candles.Single(c => c.BarsAgo == 0);
        _barDirection.Child = Segments("CandleDirectionInput", new[]
        {
            (CandleDirectionConstraint.Both, "Both"), (CandleDirectionConstraint.Bullish, "Bullish"), (CandleDirectionConstraint.Bearish, "Bearish")
        }, candle.Direction, d => SetCandleDirection(t.Step, candle.BarsAgo, d));
        _barHistory.Value = pattern.Sequence.PreviousCandleCount;
        _barDirection.IsEnabled = _barHistory.IsEnabled = _step == null;
    }

    private void ResizeFromBar(decimal? value)
    {
        if (value is not decimal count || _barCandle is not { } target || !LocalStep(target.Step, out _, out var pattern) ||
            (int)count == pattern.Sequence.PreviousCandleCount) return;
        ResizeLocalPattern(target.Step, (int)count);
        RefreshSelectionBar();                                          // Shows the real value again after a refusal.
    }

    // ───────────── selection ─────────────

    /// <summary>The model element drawn under <paramref name="drawnId"/>: a step or a free candle object.</summary>
    private StrategyElementRef? ElementOf(Guid drawnId)
    {
        if (_current == null || drawnId == Guid.Empty) return null;
        if (_current.IndexOf(drawnId) >= 0) return StrategyElementRef.Step(drawnId);
        return _current.Space.ObjectList.Contains(drawnId) ? StrategyElementRef.Candles(drawnId) : null;
    }

    /// <summary>A click on the chart: an element (Ctrl adds or removes it), or the background (clears the selection).</summary>
    internal void SelectElement(Guid drawnId, bool additive)
    {
        if (_current == null) return;
        if (ElementOf(drawnId) is { } hit) _selection = _selection.Click(_current, hit, additive);
        else if (!additive) _selection = StrategySelection.Empty;
        if (_selection.IsEmpty || additive && _selectedStep is Guid active && !_selection.Items.SelectMany(DrawnOf).Contains(active))
            SelectStep(null, true);
        _creationPanel.IsVisible = false;
        PushSelection();
    }

    /// <summary>A rectangle drawn on the chart: every step and free object it touches.</summary>
    internal void SelectInside(IEnumerable<Guid> drawnIds, bool additive)
    {
        if (_current == null) return;
        _selection = _selection.Rectangle(_current, drawnIds.Select(ElementOf).OfType<StrategyElementRef>(), additive);
        SelectStep(null, true);
        _creationPanel.IsVisible = false;
        PushSelection();
    }

    private void SelectComponents(IReadOnlyList<StrategyElementRef> hits, bool additive, bool click)
    {
        if (_current == null) return;
        if (hits.Count == 0) { SelectElement(Guid.Empty, additive); return; }
        // A header selects its container. The selection tool addresses the actual shapes inside it.
        _selection = click ? _selection.Click(_current, hits[0], additive, direct: true)
            : _selection.Rectangle(_current, hits, additive, direct: true);
        SelectStep(null, true);
        _creationPanel.IsVisible = false;
        PushSelection();
    }

    /// <summary>Enters a group of the selection: its components become selectable one by one (Échap leaves).</summary>
    internal void EnterSelectedGroup()
    {
        if (_selection.Items.IsDefaultOrEmpty || _selection.Items[0].Kind != StrategyElementKind.Group) return;
        _selection = _selection.Enter(_selection.Items[0]);
        PushSelection();
        SetScenarioStatus("Groupe ouvert : ses composants se sélectionnent un à un (clic hors du groupe ou Échap pour sortir).");
    }

    /// <summary>The drawn entries (steps, free objects) of an element, groups included.</summary>
    private IEnumerable<Guid> DrawnOf(StrategyElementRef element)
    {
        if (_current == null) yield break;
        switch (element.Kind)
        {
            case StrategyElementKind.Step:
                yield return element.Id;
                break;
            case StrategyElementKind.Candles:
                yield return _current.Space.OwnerStep(_current, element.Id)?.Id ?? element.Id;
                break;
            case StrategyElementKind.Group when _current.Space.Group(element.Id) is { } group:
                foreach (var member in group.Members)
                foreach (var id in DrawnOf(member)) yield return id;
                break;
        }
    }

    /// <summary>Shows the selection and the groups on the chart and refreshes the contextual bar.</summary>
    private void PushSelection()
    {
        if (_current == null)
        {
            _selection = StrategySelection.Empty;
            _chart.SelectedElements = [];
            _chart.SelectedComponents = new HashSet<StrategyElementRef>();
            _chart.Groups = [];
            _selectionBar.IsVisible = _candleBar.IsVisible = _creationPanel.IsVisible = false;
            RefreshMarketTest();
            return;
        }
        _selection = _selection.Prune(_current);
        _selection = _selection with { Items = [.. _selection.Items.Where(e => e.Kind switch
        {
            StrategyElementKind.Candle => e.Owner is Guid id && Scenario?.Step(id)?.Candles.Any(c => c.Candle.Id == e.Id) == true,
            StrategyElementKind.Drawing => Scenario?.Objects.Any(o => o.StepId == e.Owner && o.DrawingId == e.Id) == true,
            _ => true
        })] };
        var items = _selection.Items.IsDefault ? [] : _selection.Items;
        _chart.SelectedElements = items.SelectMany(DrawnOf).ToHashSet();
        _chart.SelectedComponents = StrategyConstructionEditor.Expand(_current, items)
            .Where(e => e.Kind is StrategyElementKind.Candle or StrategyElementKind.Drawing or StrategyElementKind.Comparison or StrategyElementKind.Position)
            .ToHashSet();
        _chart.Groups = _current.Space.GroupList.Select(g => new StrategyScenarioGroupOutline(g.Id, g.Kind, g.Name,
            g.Members.SelectMany(DrawnOf).Distinct().ToArray(), items.Contains(StrategyElementRef.Group(g.Id)))).ToArray();
        RefreshSelectionBar();
        RefreshMarketTest();
        _chart.InvalidateVisual();
    }

    private void RefreshSelectionBar()
    {
        var items = _selection.Items.IsDefault ? [] : _selection.Items;
        var target = _current == null ? null : BarCandle(items);
        RefreshCandleInputs(target);
        _candleBar.IsVisible = !_drawingPanel.IsVisible && target != null;
        _selectionBar.IsVisible = !_drawingPanel.IsVisible && _current != null && items.Length > 0;
        _selectionText.IsVisible = items.Length > 1;                    // A single element is not named.
        if (!_selectionBar.IsVisible || _current == null) return;
        _selectionText.Text = $"{items.Length} éléments";
        bool idle = _step == null;
        string busy = "Terminez l'édition en cours.";
        var targets = CreationTargets();
        Set(_createPattern, idle && StrategyElements.All(_current, targets, StrategyElementCapabilities.Pattern),
            idle ? "Un pattern se crée à partir d'objets de bougies libres." : busy);
        Set(_createStep, idle && StrategyElements.All(_current, targets, StrategyElementCapabilities.Step),
            idle ? "Une étape se crée à partir d'objets de bougies libres ou d'un groupe pattern." : busy);
        // Free candles may join a strategy only through the explicit « une étape par objet » of the popup.
        var document = _current;
        Set(_createStrategy, idle && targets.All(e => (StrategyElements.Capabilities(document, e) &
                (StrategyElementCapabilities.Strategy | StrategyElementCapabilities.Step)) != 0),
            idle ? "Une stratégie se crée à partir d'étapes (et de la position)." : busy);
        bool single = items.Length == 1;
        Set(_duplicateSelection, idle && single && StrategyElements.All(_current, items, StrategyElementCapabilities.Duplicate),
            idle ? "Sélectionnez un seul élément duplicable." : busy);
        Set(_dissociateSelection, idle && single && StrategyElements.All(_current, items, StrategyElementCapabilities.Dissociate),
            idle ? "Sélectionnez un seul groupe ou une seule étape." : busy);
        Set(_deleteSelection, idle && StrategyElements.All(_current, items, StrategyElementCapabilities.Delete), busy);
        _createPattern.IsVisible = _createPattern.IsEnabled;
        _createStep.IsVisible = _createStep.IsEnabled;
        _createStrategy.IsVisible = _createStrategy.IsEnabled;

        static void Set(Button button, bool enabled, string reason)
        {
            button.IsEnabled = enabled;
            ToolTip.SetTip(button, enabled ? null : reason);
        }
    }

    private string Describe(StrategyElementRef element)
    {
        if (_current == null) return "";
        string label = StrategyElements.Describe(element.Kind).Label;
        string? name = element.Kind switch
        {
            StrategyElementKind.Step => _current.Steps.FirstOrDefault(s => s.Id == element.Id)?.Name,
            StrategyElementKind.Candles => Resolved.TryGetValue(element.Id, out var pattern) ? pattern.Name : null,
            StrategyElementKind.Group => _current.Space.Group(element.Id)?.Name,
            StrategyElementKind.Drawing => Scenario?.Objects.FirstOrDefault(o => o.StepId == element.Owner && o.DrawingId == element.Id)?.Label,
            StrategyElementKind.Candle when element.Owner is Guid id && Scenario?.Step(id)?.Candles.FirstOrDefault(c => c.Candle.Id == element.Id) is { } candle
                => candle.BarsAgo == 0 ? "N" : $"N−{candle.BarsAgo}",
            _ => null
        };
        return name == null ? label : $"{label} · {name}";
    }

    private IReadOnlyList<StrategyElementRef> SelectedItems => _selection.Items.IsDefault ? [] : _selection.Items;

    private long StartOf(Guid drawnId) => Scenario?.Step(drawnId)?.StartNanoseconds ?? 0;

    // ───────────── free candle objects ─────────────

    /// <summary>« Ajouter des bougies »: a free candle object (one Both candle N), selected for the next command.</summary>
    internal void AddFreeCandles()
    {
        if (Busy()) return;
        if (_current == null)
        {
            if (_dirty) { SetStatus("Enregistrez ou annulez les modifications avant de démarrer une construction."); return; }
            var draft = StrategyDocument.New("Nouvelle construction") with { Construction = StrategyConstructionKind.Draft };
            Change(draft);
            LoadLayout();
            RefreshList();
            RefreshHeader();
        }
        int count = _current!.Space.ObjectList.Length + 1;
        var result = StrategyConstructionEditor.AddCandles(_current, $"Bougies {count}");
        SelectStep(null, true);
        _creationPanel.IsVisible = false;
        Apply(result, "Objet ajouté. Utilisez Sélectionner pour créer un pattern, une étape ou une stratégie.", keepSelection: false);
    }

    // ───────────── creation popups ─────────────

    // Drawings belong to their pattern. A candle within an existing step cannot be removed
    // from that step implicitly. Show the proposed owners before asking for confirmation.
    private IReadOnlyList<StrategyElementRef> CreationTargets()
    {
        if (_current == null) return [];
        var document = _current;
        return SelectedItems.Select(element =>
        {
            if (element.Kind is not (StrategyElementKind.Candle or StrategyElementKind.Drawing) ||
                element.Owner is not Guid owner) return element;
            if (document.IndexOf(owner) >= 0) return StrategyElementRef.Step(owner);
            var whole = StrategyElementRef.Candles(owner);
            if (document.Space.GroupOf(whole) is { } group) return StrategyElementRef.Group(group.Id);
            return element.Kind == StrategyElementKind.Drawing || Scenario?.Objects.Any(o => o.StepId == owner) == true
                ? whole : element;
        }).Distinct().ToArray();
    }

    private IReadOnlyList<string> MissingForCreation(CreationKind kind)
    {
        var targets = CreationTargets();
        var reasons = targets.Except(SelectedItems).Select(e => $"Inclure aussi « {Describe(e)} » en entier.").ToList();
        if (kind == CreationKind.Strategy && _current != null)
            reasons.AddRange(StrategyConstructionEditor.Dependencies(_current, targets).Select(d => d.Reason).Distinct());
        return reasons;
    }

    private void OpenCreation(CreationKind kind)
    {
        if (_current == null || Busy() || SelectedItems.Count == 0) return;
        _creationKind = kind;
        _creationTitle.Text = kind switch
        {
            CreationKind.Pattern => "Créer un pattern",
            CreationKind.Step => "Créer une étape",
            _ => "Créer une stratégie"
        };
        _creationName.Text = kind switch
        {
            CreationKind.Pattern => OpenedSelection()?.Name ?? "Pattern",
            CreationKind.Step => $"Étape {_current.Steps.Length + 1}",
            _ => string.IsNullOrWhiteSpace(_current.Name) ? "Stratégie" : _current.Name
        };
        bool options = kind != CreationKind.Step;
        _creationRegroup.IsVisible = _creationPreset.IsVisible = options;
        _creationRegroup.IsChecked = true;
        _creationPreset.IsChecked = false;
        _creationInclude.IsChecked = false;
        _creationStructure.IsChecked = false;
        _creationStructure.IsVisible = kind == CreationKind.Strategy && StrategyConstructionEditor.Expand(_current, CreationTargets())
            .Any(e => e.Kind == StrategyElementKind.Candle || e.Kind == StrategyElementKind.Candles && _current.Space.ObjectList.Contains(e.Id));
        _creationInclude.IsVisible = MissingForCreation(kind).Count > 0;
        _creationPanel.IsVisible = true;
        RefreshCreation();
    }

    /// <summary>Validation stays disabled while the choices cannot succeed (neither option, no name, missing dependencies).</summary>
    private void RefreshCreation()
    {
        if (_current == null || !_creationPanel.IsVisible) return;
        var problems = new List<string>();
        string name = _creationName.Text ?? "";
        if (_creationKind == CreationKind.Step)
        {
            if (string.IsNullOrWhiteSpace(name)) problems.Add("Donnez un nom.");
        }
        else if (new StrategyCreationOptions(name, _creationRegroup.IsChecked == true, _creationPreset.IsChecked == true).Problem is string problem)
            problems.Add(problem);
        if (_creationInclude.IsChecked != true) problems.AddRange(MissingForCreation(_creationKind));
        _creationConfirm.IsEnabled = problems.Count == 0;
        CloseQuestion();
        _creationProblems.Text = string.Join(" ", problems);
        _creationProblems.IsVisible = problems.Count > 0;
    }

    /// <summary>The library pattern the only selected candle object was opened from: the one to update.</summary>
    private PatternDocument? OpenedSelection() =>
        CreationTargets() is [{ Kind: StrategyElementKind.Candles } only] ? OpenedFrom(only.Id) : null;

    private void ConfirmCreation()
    {
        string name = _creationName.Text ?? "";
        var options = new StrategyCreationOptions(name, _creationRegroup.IsChecked == true, _creationPreset.IsChecked == true);
        var problems = _creationKind switch
        {
            CreationKind.Pattern => CreatePatternFromSelection(options, _creationInclude.IsChecked == true),
            CreationKind.Step => CreateStepFromSelection(name, includeDependencies: _creationInclude.IsChecked == true),
            _ => CreateStrategyFromSelection(options, _creationInclude.IsChecked == true, _creationStructure.IsChecked == true)
        };
        if (problems.Count == 0) _creationPanel.IsVisible = false;
        else
        {
            _creationProblems.Text = string.Join(" ", problems);
            _creationProblems.IsVisible = true;
        }
    }

    /// <summary>« Créer un pattern » on the selection; returns the reasons of a refusal (nothing is changed then).</summary>
    internal IReadOnlyList<string> CreatePatternFromSelection(StrategyCreationOptions options, bool includeDependencies = false,
        bool replace = false)
    {
        if (_current == null || Busy()) return ["Aucune construction."];
        if (!includeDependencies && MissingForCreation(CreationKind.Pattern) is { Count: > 0 } missing) return missing;
        var opened = OpenedSelection();
        Guid? local = opened == null ? null : CreationTargets()[0].Id;
        bool updates = opened != null && SameName(opened.Name, options.Name);
        if (options.SaveAsPreset && !replace && !updates && Existing(() => LibraryPattern(options.Name)?.Name) is string taken)
            return AskReplace(taken, () => CreatePatternFromSelection(options, includeDependencies, replace: true));
        var result = StrategyConstructionEditor.FromSelection(_current, CreationTargets(), StartOf, options.Regroup,
            (document, items, start) => StrategyConstructionEditor.CreatePattern(document, items, options, start));
        var problems = Apply(result, options.Regroup
            ? $"Pattern « {options.Name.Trim()} » regroupé dans la construction{(options.SaveAsPreset ? " et enregistré dans les presets" : "")}."
            : $"Pattern « {options.Name.Trim()} » enregistré dans les presets ; la construction est inchangée.");
        if (problems.Count == 0 && options.SaveAsPreset && updates)
        {
            _current = LinkOpened(_current, local!.Value, opened!.Sequence.Id);
            _dirty = true;
            RefreshHeader();
        }
        return problems;
    }

    private static string? Existing(Func<string?> find)
    {
        try { return find(); }
        catch (Exception error) when (IsLibraryError(error)) { return null; }       // Explained when saving.
    }

    /// <summary>Asks before replacing a preset; confirmed, the creation is done on the selection it was asked for.</summary>
    private IReadOnlyList<string> AskReplace(string name, Func<IReadOnlyList<string>> create)
    {
        var selection = SelectedItems.ToArray();
        return [Ask(ReplaceQuestion(name), () =>
        {
            if (!SelectedItems.SequenceEqual(selection)) { SetStatus("La sélection a changé : recommencez la création."); return; }
            if (create().Count == 0) _creationPanel.IsVisible = false;
        })];
    }

    /// <summary>« Créer une étape » on the selection (free objects or a pattern group).</summary>
    internal IReadOnlyList<string> CreateStepFromSelection(string name, Guid? after = null, bool includeDependencies = false)
    {
        if (_current == null || Busy()) return ["Aucune construction."];
        if (!includeDependencies && MissingForCreation(CreationKind.Step) is { Count: > 0 } missing) return missing;
        var result = StrategyConstructionEditor.FromSelection(_current, CreationTargets(), StartOf, true,
            (document, items, start) => StrategyConstructionEditor.CreateStep(document, items, name, start, after));
        var problems = Apply(result, $"Étape « {name.Trim()} » créée : validée par la détection de son pattern à la clôture. " +
            "Ajoutez ses conditions avec « Modifier… ».");
        if (problems.Count == 0 && result.Created is { } created) _selectedStep = created.Id;
        return problems;
    }

    /// <summary>« Créer une stratégie » on the selection (steps and position), with its dependencies when asked.</summary>
    internal IReadOnlyList<string> CreateStrategyFromSelection(StrategyCreationOptions options, bool includeDependencies = false,
        bool structureObjects = false, bool replace = false)
    {
        if (_current == null || Busy()) return ["Aucune construction."];
        if (!includeDependencies && MissingForCreation(CreationKind.Strategy) is { Count: > 0 } missing) return missing;
        if (options.SaveAsPreset && !replace && Existing(() => StrategyPresetNamed(options.Name)?.Name) is string taken)
            return AskReplace(taken, () => CreateStrategyFromSelection(options, includeDependencies, structureObjects, replace: true));
        var selection = includeDependencies ? StrategyConstructionEditor.IncludeDependencies(_current, CreationTargets()) : [.. CreationTargets()];
        var result = StrategyConstructionEditor.FromSelection(_current, selection, StartOf, options.Regroup,
            (document, items, start) => StrategyConstructionEditor.CreateStrategy(document, items, options, _patterns, _presets, start, structureObjects));
        return Apply(result, options.Regroup
            ? $"Stratégie « {options.Name.Trim()} » regroupée dans la construction{(options.SaveAsPreset ? " et enregistrée dans les presets" : "")}."
            : $"Stratégie « {options.Name.Trim()} » enregistrée dans les presets ; la construction est inchangée.");
    }

    internal IReadOnlyList<string> DuplicateSelection()
    {
        if (_current == null || Busy() || SelectedItems.Count != 1) return ["Sélectionnez un seul élément."];
        var element = SelectedItems[0];
        var result = StrategyConstructionEditor.Duplicate(_current, element, out _);
        return Apply(result, $"{Describe(element)} dupliqué (copie indépendante, nouveaux identifiants).");
    }

    internal IReadOnlyList<string> DissociateSelection()
    {
        if (_current == null || Busy() || SelectedItems.Count != 1) return ["Sélectionnez un seul groupe ou une seule étape."];
        var element = SelectedItems[0];
        string label = Describe(element);
        var result = StrategyConstructionEditor.Dissociate(_current, element);
        return Apply(result, $"{label} dissocié : ses composants sont conservés.", keepSelection: false);
    }

    internal IReadOnlyList<string> DeleteSelection()
    {
        if (_current == null || Busy() || SelectedItems.Count == 0) return ["Rien n'est sélectionné."];
        var result = StrategyConstructionEditor.Delete(_current, SelectedItems);
        return Apply(result, $"{SelectedItems.Count} élément(s) supprimé(s).", keepSelection: false);
    }

    /// <summary>
    /// Applies a construction command: the document (one undoable change), then the presets explicitly asked for,
    /// written to the existing libraries. A refusal changes nothing and is explained.
    /// </summary>
    private IReadOnlyList<string> Apply(StrategyConstructionResult result, string message, bool keepSelection = true)
    {
        if (_current == null) return ["Aucune construction."];
        if (!result.Succeeded)
        {
            SetScenarioStatus("Refusé : " + string.Join(" ", result.Problems));
            return result.Problems;
        }
        var published = new List<string>();
        try
        {
            if (result.PatternPreset is { } pattern)
            {
                if (LibraryPattern(pattern.Name) is { } entry) Overwrite(entry, pattern, entry.Name);
                else pattern.Save(_patternStore);
                LoadPatterns();
                published.Add($"pattern « {pattern.Name} »");
            }
            if (result.StrategyPreset is { } strategy)
            {
                // A replaced preset (confirmed) keeps its identifier: the indicators showing it follow.
                _strategyPresets.Save(strategy with { Id = StrategyPresetNamed(strategy.Name)?.Id ?? strategy.Id });
                published.Add($"stratégie « {strategy.Name} »");
            }
        }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error) || StrategyDefinitionStore.IsStorageError(error) ||
            error is System.IO.IOException or UnauthorizedAccessException)
        {
            SetScenarioStatus($"Preset non enregistré : {error.Message}");
            return [error.Message];
        }
        if (!ReferenceEquals(result.Document, _current)) Change(result.Document);
        _selection = !keepSelection ? StrategySelection.Empty : result.Created is { } created ? new([created]) : _selection;
        RefreshList();
        ShowFlow();
        SetScenarioStatus(message + (published.Count > 0 ? $" Presets : {string.Join(", ", published)}." : ""));
        return [];
    }

    // ───────────── menu of a free object ─────────────

    /// <summary>
    /// Settings, placement, duplication and deletion. Creation belongs to the selection bar.
    /// </summary>
    private void OpenObjectMenu(Guid objectId, Control target)
    {
        if (_current == null || !_current.Space.ObjectList.Contains(objectId) || OpenGroupMenu(objectId, target)) return;
        var element = StrategyElementRef.Candles(objectId);
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                MenuInput("Nom", ObjectName(objectId)),
                Item("Placer automatiquement", () => ChangeLayout(l => l.With(l.Step(objectId) with { StartNanoseconds = null, ShiftY = 0 }),
                    "Position automatique rétablie.")),
                Item("Dupliquer", () => { _selection = new([element]); DuplicateSelection(); }, _step == null),
                Item("Supprimer", () => { _selection = new([element]); DeleteSelection(); }, _step == null)
            }
        };
        target.ContextMenu = menu;
        menu.Open(target);
    }

    /// <summary>Name of a free object, applied with Entrée or when the input is left.</summary>
    private TextBox ObjectName(Guid objectId)
    {
        var input = new TextBox { Name = "ObjectNameInput", Text = NameOfObject(objectId), Width = 180, IsEnabled = _step == null };
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            RenameObject(objectId, input.Text);
            e.Handled = true;
        };
        input.LostFocus += (_, _) => RenameObject(objectId, input.Text);
        return input;
    }

    internal void RenameObject(Guid objectId, string? name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0 || _step != null || !LocalStep(objectId, out _, out var pattern) || pattern.Name == name) return;
        ReplaceLocalPattern(pattern with { Name = name }, $"Objet renommé « {name} ».");
    }

    // ───────────── groups ─────────────

    /// <summary>The selected group (not entered) drawn under <paramref name="drawnId"/>, if any.</summary>
    private StrategyElementRef? SelectedGroupAt(Guid drawnId) =>
        _current != null && SelectedItems.Count == 1 && SelectedItems[0] is { Kind: StrategyElementKind.Group } group &&
        DrawnOf(group).Contains(drawnId) ? group : null;

    /// <summary>
    /// Right click on a selected group (refonte §16): modify (enter it), duplicate, dissociate, save in the presets,
    /// delete — the same commands as the contextual bar. Returns false when no selected group is there.
    /// </summary>
    private bool OpenGroupMenu(Guid drawnId, Control target)
    {
        if (SelectedGroupAt(drawnId) is not { } element) return false;
        bool idle = _step == null;
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                new MenuItem { Header = Describe(element), IsEnabled = false },
                Item("Modifier (entrer dans le groupe)", EnterSelectedGroup),
                Item("Dupliquer", () => DuplicateSelection(), idle),
                Item("Dissocier", () => DissociateSelection(), idle),
                Item("Enregistrer dans les presets", () => PublishSelectedGroup(), idle),
                Item("Supprimer", () => DeleteSelection(), idle)
            }
        };
        target.ContextMenu = menu;
        menu.Open(target);
        return true;
    }

    /// <summary>A double click on a selected group enters it (refonte §8); returns false when no selected group is there.</summary>
    internal bool EnterGroupAt(Guid drawnId)
    {
        if (SelectedGroupAt(drawnId) == null) return false;
        EnterSelectedGroup();
        return true;
    }

    /// <summary>« Enregistrer dans les presets » of the selected group: an independent copy, the construction unchanged.</summary>
    internal IReadOnlyList<string> PublishSelectedGroup()
    {
        if (_current == null || Busy() || SelectedItems.Count != 1 || SelectedItems[0].Kind != StrategyElementKind.Group)
            return ["Sélectionnez un groupe."];
        string label = Describe(SelectedItems[0]);
        var result = StrategyConstructionEditor.PublishGroup(_current, SelectedItems[0].Id, _patterns, _presets);
        return Apply(result, $"{label} enregistré dans les presets (copie indépendante) ; la construction est inchangée.");
    }

    // ───────────── Manuel mode ─────────────

    /// <summary>
    /// The free part of the construction in the Manuel mode (refonte §22): free candle objects and groups, from the same
    /// document and through the same commands as the chart, so a change made in one mode is at once in the other.
    /// </summary>
    private IEnumerable<Control> WorkspaceCards()
    {
        if (_current == null || _current.Space.ObjectList.IsEmpty && _current.Space.GroupList.IsEmpty) yield break;
        yield return SectionTitle("CONSTRUCTION LIBRE");
        bool idle = _step == null;
        foreach (var id in _current.Space.ObjectList)
        {
            var element = StrategyElementRef.Candles(id);
            var panel = new StackPanel { Spacing = 3 };
            panel.Children.Add(new TextBlock { Text = Describe(element), FontWeight = FontWeight.SemiBold });
            if (Resolved.TryGetValue(id, out var pattern))
                panel.Children.Add(Muted($"{pattern.Sequence.Candles.Count} bougie(s) · {pattern.Conditions.Comparisons().Count()} condition(s) de pattern"));
            if (CandleTimingEntries(id) is { } timings) panel.Children.Add(timings);
            panel.Children.Add(new WrapPanel
            {
                Children =
                {
                    Command("Conditions…", () =>
                    {
                        if (LocalStep(id, out _, out var local))
                            OpenLocalConditions(id, local.Sequence.Candles.Single(c => c.BarsAgo == 0).Id, false);
                    }),
                    Command("Créer une étape", () => { _selection = new([element]); CreateStepFromSelection(NameOfObject(id)); }),
                    Command("Dupliquer", () => { _selection = new([element]); DuplicateSelection(); }),
                    Command("Supprimer", () => { _selection = new([element]); DeleteSelection(); })
                }
            });
            yield return Card(panel, "FreeObjectCard");
        }
        foreach (var group in _current.Space.GroupList)
        {
            var element = StrategyElementRef.Group(group.Id);
            var panel = new StackPanel { Spacing = 3 };
            panel.Children.Add(new TextBlock { Text = Describe(element), FontWeight = FontWeight.SemiBold });
            panel.Children.Add(Muted("Composants : " + string.Join(", ", group.Members.Select(Describe))));
            panel.Children.Add(new WrapPanel
            {
                Children =
                {
                    Command("Dissocier", () => { _selection = new([element]); DissociateSelection(); }),
                    Command("Enregistrer dans les presets", () => { _selection = new([element]); PublishSelectedGroup(); }),
                    Command("Dupliquer", () => { _selection = new([element]); DuplicateSelection(); }),
                    Command("Supprimer", () => { _selection = new([element]); DeleteSelection(); })
                }
            });
            yield return Card(panel, "GroupCard");
        }

        Button Command(string label, Action action)
        {
            var button = ButtonFor(label, action);
            button.IsEnabled = idle;
            return button;
        }
    }
}
