using Avalonia;
using Avalonia.Controls;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Timeframes;
using LucideAvalonia;
using LucideAvalonia.Enum;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Strategy Builder tab: create, name, edit, duplicate, delete, save and load
/// strategies, and add, edit, delete and reorder their steps. Conditions are
/// AND/OR/NOT trees of typed comparisons whose price expressions are edited by
/// Price Action Studio's own <see cref="PatternTermEditor"/>. Patterns are read from
/// the saved library and never modified. Problems are listed, never repaired
/// silently. The execution engine is not part of this view.
/// </summary>
internal sealed partial class StrategyBuilderView : UserControl
{
    /// <summary>Constructions (refonte §14–15): the selector, « Enregistrer » and the deletion only use this store.</summary>
    private readonly StrategyDefinitionStore _store;
    /// <summary>Strategy presets (the library read by the main chart's indicators), written only on explicit request.</summary>
    private readonly StrategyDefinitionStore _strategyPresets;
    private readonly StrategyResultStore _results;
    private Dictionary<Guid, DateTimeOffset> _patternVersions = [];
    private readonly PatternDefinitionStore _patternStore;
    private PatternPresetLibrary _presets = new();
    private Dictionary<Guid, PatternDocument> _patterns = [];
    private int _invalidPatterns;
    private IReadOnlyList<StrategyDocument> _saved = [];
    private StrategyDocument? _current;
    private bool _dirty;
    private bool _deletePending;
    private bool _syncing;

    // Step being edited: working copy, and whether it is not in the strategy yet.
    private StrategyStep? _step;
    private bool _stepIsNew;

    private readonly ListBox _list = new() { Name = "StrategyList", MinHeight = 120 };
    private readonly TextBox _name = new() { Name = "StrategyNameInput", Watermark = "Nom de la stratégie", MinWidth = 220 };
    private readonly TextBox _description = new() { Name = "StrategyDescriptionInput", Watermark = "Description (facultative)", MinWidth = 260 };
    private readonly StackPanel _body = new() { Name = "StrategyBody", Spacing = 6, Margin = new Thickness(16, 12, 16, 16) };
    private readonly TextBlock _status = new() { Name = "StrategyStatus", TextWrapping = TextWrapping.Wrap, FontSize = 11 };
    private readonly Button _save, _revert, _duplicate, _delete, _publishStrategy, _addIndicator;

    private sealed record Entry(Guid Id, string Label)
    {
        public override string ToString() => Label;
    }

    internal StrategyBuilderView(StrategyDefinitionStore store, PatternDefinitionStore patterns)
    {
        _strategyPresets = store;
        _store = store.Constructions();
        _results = new StrategyResultStore(System.IO.Path.GetDirectoryName(store.FilePath)!);
        _layouts = new StrategyScenarioLayoutStore(store.FilePath);
        _patternStore = patterns;
        Name = "WorkspaceStrategyBuilder";
        _revert = ButtonFor("Annuler les modifications", Revert, "RevertStrategyButton");
        _duplicate = ButtonFor("Dupliquer", Duplicate, "DuplicateStrategyButton");
        _delete = ButtonFor("Supprimer la construction", Delete, "DeleteStrategyButton");
        _publishStrategy = ButtonFor("Enregistrer comme preset de stratégie", () => PublishStrategy(), "PublishStrategyButton");
        _addIndicator = ButtonFor("Ajouter aux indicateurs", () => AddToIndicators(), "AddToIndicatorsButton");
        _save = IconButton("Enregistrer (Ctrl+S)", LucideIconNames.Save, Save, "SaveStrategyButton");

        InitializeComponent();
        BuildShell();

        _list.SelectionChanged += (_, _) => ListSelectionChanged();
        _name.TextChanged += (_, _) => EditHeader(s => s with { Name = _name.Text ?? "" });
        _description.TextChanged += (_, _) => EditHeader(s => s with { Description = _description.Text ?? "" });
        AttachedToVisualTree += (_, _) => _patternStore.CatalogChanged += PatternsChanged;
        DetachedFromVisualTree += (_, _) => _patternStore.CatalogChanged -= PatternsChanged;

        LoadPatterns();
        Reload(null);
    }

    // ───────────── test and integration surface ─────────────

    /// <summary>Closed base bars under the replay cursor, with the chart's timeframe; null when no chart is open.</summary>
    internal Func<StrategyReplayInput?>? ReplaySource { get; set; }

    /// <summary>
    /// Base interval of the open dataset and timeframe displayed by the chart, used to
    /// diagnose the timeframes of the strategy and to resolve "chart timeframe"; null
    /// without a chart (timeframes are then checked when an execution starts).
    /// </summary>
    internal Func<StrategyTimeframes?>? TimeframeSource { get; set; }

    private StrategyTimeframes? Frames => TimeframeSource?.Invoke();

    /// <summary>Visual backtest in progress, if any.</summary>
    internal StrategyReplaySession? Session { get; private set; }

    internal StrategyMarkerFilter MarkerFilter { get; private set; } = StrategyMarkerFilter.All;

    /// <summary>Attempt selected in the journal, drawn even when filtered out.</summary>
    internal int? HighlightedAttempt { get; private set; }

    /// <summary>Raised when a run starts or stops, and when the markers to draw change.</summary>
    internal event Action? SessionChanged;

    internal StrategyDocument? Current => _current;
    internal bool IsDirty => _dirty;
    internal string Status => _status.Text ?? "";
    internal IReadOnlyList<StrategyDiagnostic> Diagnostics =>
        _current?.Diagnose(_patterns, _presets, Frames) ?? [];

    // ───────────── helpers ─────────────

    private static Button ButtonFor(string label, Action click, string? name = null)
    {
        var button = new Button { Content = label, Margin = new Thickness(3), Name = name };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>Compact command with a Lucide icon; its label stays as tooltip and accessible name.</summary>
    private static Button IconButton(string label, LucideIconNames icon, Action click, string? name = null)
    {
        var lucide = new Lucide { Icon = icon, Width = 15, Height = 15, StrokeThickness = 1.6 };
        var button = new Button { Name = name, Content = lucide };
        button.Classes.Add("sb-icon");
        lucide[!Lucide.StrokeBrushProperty] = button[!ForegroundProperty];
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    private static TextBlock SectionTitle(string text)
    {
        var block = new TextBlock { Text = text };
        block.Classes.Add("section-title");
        return block;
    }

    private static TextBlock Muted(string text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11 };
        block[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("Color.Text.Secondary");
        return block;
    }

    private static TextBlock Problem(string text) =>
        new() { Text = "⚠ " + text, Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, FontSize = 11 };

    private Border Card(Control content, string? name = null)
    {
        var border = new Border { Name = name, Child = content, Padding = new Thickness(10, 6), BorderThickness = new Thickness(1) };
        border.Classes.Add("sb-card");
        return border;
    }

    private void SetStatus(string text)
    {
        _status.Text = text;
        ShowMessage(text);
    }

    /// <summary>Saved patterns completed by the local patterns of the current strategy (same lookup for both).</summary>
    private IReadOnlyDictionary<Guid, PatternDocument> Resolved => _current?.WithLocalPatterns(_patterns) ?? _patterns;

    private StrategyEditorScope ScopeFor(StrategyStep step)
    {
        var steps = _current?.Steps ?? [];
        int index = steps.Select(s => s.Id).ToList().IndexOf(step.Id);
        var earlier = (index < 0 ? steps : steps.Take(index)).Select(s => s.Info).ToArray();
        return new(_presets, Resolved, earlier, Frames?.BaseSeconds);
    }

    /// <summary>"M15", or "graphique actuel (M5)" for a step left on the chart's timeframe.</summary>
    private string TimeframeText(int? seconds) => seconds is int value
        ? value > 0 ? TimeframeCatalog.Label(value) : $"{value} s (invalide)"
        : Frames is { } frames ? $"graphique actuel ({TimeframeCatalog.Label(frames.ChartSeconds)})" : "graphique actuel";

    private string Describe(StrategyCondition condition, StrategyStep step)
    {
        var scope = ScopeFor(step);
        return condition.IsEmpty ? "aucune" : condition.Describe(scope.Name);
    }

    // ───────────── patterns ─────────────

    private void PatternsChanged()
    {
        LoadPatterns();
        if (_step == null) ShowFlow();
    }

    private void LoadPatterns()
    {
        var versions = new Dictionary<Guid, DateTimeOffset>();
        _invalidPatterns = 0;
        try
        {
            // Custom presets live in the saved patterns: they are offered to every strategy (same identifiers).
            (_patterns, _presets) = StrategyDependencies.Load(_patternStore, out _invalidPatterns, out int clashes, versions);
            if (clashes > 0)
                SetStatus($"{clashes} pattern(s) ont des presets en conflit (même nom ou même identifiant) : ces presets ne sont pas proposés aux stratégies.");
        }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error))
        {
            SetStatus($"Bibliothèque de patterns illisible : {error.Message}");
            (_patterns, _presets) = ([], PatternPresetLibrary.Union([], out _));
        }
        _patternVersions = versions;
    }

    // ───────────── strategies ─────────────

    private void Reload(Guid? select)
    {
        try { _saved = _store.LoadAll(); }
        catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error))
        {
            _saved = [];
            SetStatus($"Bibliothèque de constructions illisible : {error.Message}");
        }
        _current = select is Guid id ? _saved.FirstOrDefault(s => s.Id == id) : _saved.FirstOrDefault();
        CloseQuestion();
        _dirty = false;
        _step = null;
        LoadLayout();
        MarkerFilter = _current?.Markers ?? StrategyMarkerFilter.All;
        LoadResults();
        RefreshList();
        RefreshHeader();
        ShowFlow();
    }

    private void RefreshList()
    {
        _syncing = true;
        static string Label(StrategyDocument s) => s.Name;
        var entries = _saved.Select(s => new Entry(s.Id, Label(s))).ToList();
        if (_current != null && !_saved.Any(s => s.Id == _current.Id))
            entries.Insert(0, new(_current.Id, $"{Label(_current)} (non enregistrée)"));
        // The search keeps the current entry, so that the selection never jumps.
        if (_search.Text?.Trim() is { Length: > 0 } query)
            entries = entries.Where(e => e.Id == _current?.Id || e.Label.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _list.ItemsSource = entries;
        _list.SelectedItem = entries.FirstOrDefault(e => e.Id == _current?.Id);
        _syncing = false;
    }

    private void RefreshHeader()
    {
        _syncing = true;
        _name.Text = _current?.Name ?? "";
        _description.Text = _current?.Description ?? "";
        _syncing = false;
        bool has = _current != null;
        _name.IsEnabled = _description.IsEnabled = _duplicate.IsEnabled = _delete.IsEnabled = has;
        _revert.IsEnabled = has && _dirty;
        // A construction never saved yet can be saved as it is.
        RefreshSave();
        _publishStrategy.IsEnabled = _addIndicator.IsEnabled = has;
        _delete.Content = _deletePending ? "Confirmer la suppression" : "Supprimer la construction";
        RefreshSelector();
    }

    private void RefreshSave() => _save.IsEnabled = _current != null &&
        (_dirty || _step != null || _drawingEditor != null || !_saved.Any(s => s.Id == _current.Id));

    private void ListSelectionChanged()
    {
        if (_syncing || _list.SelectedItem is not Entry entry || entry.Id == _current?.Id) return;
        // The selection stays on the current strategy until the change really happens.
        if (_dirty || _step != null) RefreshList();
        GuardUnsaved("changer de construction", () =>
        {
            _deletePending = false;
            Reload(entry.Id);
            _picker.IsOpen = false;
            SetStatus($"Construction chargée : {_current?.Name}.");
        });
    }

    private bool Busy()
    {
        if (_step == null) return false;
        SetStatus("Terminez ou annulez l'édition de l'étape.");
        return true;
    }

    private void Change(StrategyDocument strategy, bool remember = true)
    {
        if (remember) Remember();
        CloseQuestion();
        _simulated = false;
        _current = strategy;
        _dirty = true;
        _deletePending = false;
        RefreshHeader();
    }

    private void EditHeader(Func<StrategyDocument, StrategyDocument> edit)
    {
        if (_syncing || _current == null) return;
        // TextChanged is raised after the synchronisation of the inputs: an unchanged header is not an edit.
        var edited = edit(_current);
        if (edited == _current) return;
        Change(edited, remember: false);
        RefreshList();
        if (_step == null) ShowFlow();
    }

    private void Duplicate()
    {
        if (_current == null || Busy()) return;
        if (_dirty)
        {
            SetStatus("Enregistrez ou annulez les modifications avant de dupliquer.");
            return;
        }
        var original = _current;
        var copy = _current.Duplicate($"{_current.Name} (copie)");
        Change(copy);
        // The layout follows the new identifiers (steps keep their order in the copy).
        var ids = original.Steps.Select((s, i) => (s.Id, copy.Steps[i].Id)).ToDictionary(x => x.Item1, x => x.Item2);
        _layout = (_layout ?? StrategyScenarioLayout.For(original.Id)).Remap(copy.Id, ids);
        RefreshList();
        RefreshHeader();
        ShowFlow();
        SetStatus("Copie créée avec de nouveaux identifiants : enregistrez-la pour la conserver.");
    }

    private void Save()
    {
        if (_current == null || !ApplyPendingEdits()) return;
        var conflicts = new List<(Guid Local, string Name)>();
        var patterns = SaveOpenedPatterns(conflicts);
        try
        {
            _store.Save(_current);
            try { _layouts.Save((_layout ?? StrategyScenarioLayout.For(_current.Id)).Prune(_current)); }
            catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error))
            {
                SetStatus($"Construction enregistrée, disposition graphique non enregistrée : {error.Message}");
            }
            var id = _current.Id;
            int problems = Diagnostics.Count;
            Reload(id);
            SetStatus((problems == 0 ? "Construction enregistrée." : $"Construction enregistrée avec {problems} anomalie(s) à corriger avant exécution.") +
                string.Concat(patterns.Select(m => " " + m)));
            if (conflicts.Count > 0)
                Ask($"Construction enregistrée. Le pattern « {conflicts[0].Name} » de la bibliothèque a été modifié ailleurs depuis son ouverture. " +
                    "Voulez-vous le remplacer ?", () => ReplaceOpened(conflicts[0].Local));
        }
        catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error))
        {
            SetStatus($"Enregistrement impossible : {error.Message}");
        }
    }

    private void Revert()
    {
        if (_current == null) return;
        _step = null;
        var id = _current.Id;
        Reload(_saved.Any(s => s.Id == id) ? id : null);
        SetStatus("Modifications annulées.");
    }

    private void Delete()
    {
        if (_current == null || Busy()) return;
        if (!_deletePending)
        {
            _deletePending = true;
            RefreshHeader();
            SetStatus($"Cliquez de nouveau pour supprimer définitivement « {_current.Name} ».");
            return;
        }
        _deletePending = false;
        try
        {
            string name = _current.Name;
            if (_saved.Any(s => s.Id == _current.Id)) _store.Delete(_current.Id);
            _results.Delete(_current.Id);
            try { _layouts.Delete(_current.Id); }
            catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error)) { SetStatus($"Disposition non supprimée : {error.Message}"); }
            Reload(null);
            _picker.IsOpen = false;
            SetStatus($"Construction supprimée : {name}.");
        }
        catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error))
        {
            SetStatus($"Suppression impossible : {error.Message}");
        }
    }

    // ───────────── step flow ─────────────

    /// <summary>
    /// Rebuilds what depends on the strategy: the chart, the cards of the « Manuel » mode, the run menu,
    /// the journal and the anomaly indicator. The editor panel stays open while a step is edited.
    /// </summary>
    private void ShowFlow()
    {
        RefreshSave();
        CloseDrawingPanel();
        _body.Children.Clear();
        RefreshScenario();
        if (_step == null) CloseEditorPanel();
        var diagnostics = _current == null ? [] : Diagnostics;
        _runHost.Child = RunCard(_current != null && diagnostics.Count == 0);
        RefreshRunIndicator();
        RefreshJournalHost();
        RefreshAnomalies(diagnostics);
        RefreshToolStates();
        if (_current == null)
        {
            _body.Children.Add(Muted("Aucune construction. Ouvrez le sélecteur de constructions (barre supérieure) pour en créer une."));
            return;
        }
        _body.Children.Add(diagnostics.Count == 0
            ? Muted("Aucune anomalie : la stratégie peut être exécutée.")
            : new TextBlock
            {
                Text = $"{diagnostics.Count} anomalie(s) : la stratégie ne pourra pas être exécutée en l'état.",
                Foreground = Brushes.IndianRed, FontWeight = FontWeight.SemiBold, FontSize = 11
            });
        foreach (var general in diagnostics.Where(d => d.StepId == null)) _body.Children.Add(Problem(general.Message));
        if (_invalidPatterns > 0)
            _body.Children.Add(Muted($"{_invalidPatterns} pattern(s) enregistré(s) illisible(s) ignoré(s)."));

        var steps = _current.Steps;
        for (int i = 0; i < steps.Length; i++)
        {
            _body.Children.Add(StepCard(steps[i], i, diagnostics.Where(d => d.StepId == steps[i].Id).ToArray()));
            _body.Children.Add(new TextBlock { Text = "↓", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.6 });
        }
        _body.Children.Add(PositionCard());
        var add = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        add.Children.Add(ButtonFor("+ Ajouter une étape", () => EditStep(StrategyStep.New($"Étape {steps.Length + 1}"), true), "AddStepButton"));
        add.Children.Add(ButtonFor("+ Étape bougies", AddCandleStep, "AddCandleStepButton"));
        add.Children.Add(ButtonFor("+ Bougies libres", AddFreeCandles, "AddFreeCandlesButton"));
        _body.Children.Add(add);
        foreach (var card in WorkspaceCards()) _body.Children.Add(card);
        SelectStep(_selectedStep, true);
    }

    private string Trigger(StrategyStep step) => step.PatternId is Guid id
        ? $"Déclencheur : pattern {(Resolved.TryGetValue(id, out var p) ? p.Name + (_current?.IsLocalPattern(id) == true ? " (local)" : "") : "introuvable")} (événement confirmé à la clôture)"
        : $"Signal : {(step.Signal == StrategySignalKind.Event ? "événement (devient vrai)" : "état (est vrai)")}";

    private static string ModeLabel(StrategyEvaluationMode mode) => mode switch
    {
        StrategyEvaluationMode.OnBarOpen => "à l'ouverture",
        StrategyEvaluationMode.OnTime => "à chaque avance du temps",
        _ => "à la clôture"
    };

    /// <summary>Steps whose card shows its details (progressive disclosure in the « Manuel » mode).</summary>
    private readonly HashSet<Guid> _expandedSteps = [];

    private Control StepCard(StrategyStep step, int index, IReadOnlyList<StrategyDiagnostic> problems)
    {
        var panel = new StackPanel { Spacing = 2 };
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var grip = new Lucide
        {
            Icon = LucideIconNames.GripVertical, Width = 14, Height = 14, StrokeThickness = 1.6, Margin = new Thickness(0, 0, 6, 0),
            StrokeBrush = new SolidColorBrush(ChartPalette.Text, 0.55), VerticalAlignment = VerticalAlignment.Center
        };
        var name = new TextBlock
        {
            Text = $"Étape {index + 1} — {step.Name}", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        bool expanded = _expandedSteps.Contains(step.Id);
        var details = new StackPanel { Spacing = 2, IsVisible = expanded, Margin = new Thickness(20, 2, 0, 0) };
        Button? toggle = null;
        toggle = IconButton(expanded ? "Masquer les détails" : "Afficher les détails",
            expanded ? LucideIconNames.ChevronUp : LucideIconNames.ChevronDown, () =>
            {
                bool show = !details.IsVisible;
                if (show) _expandedSteps.Add(step.Id); else _expandedSteps.Remove(step.Id);
                details.IsVisible = show;
                var icon = (Lucide)toggle!.Content!;
                icon.Icon = show ? LucideIconNames.ChevronUp : LucideIconNames.ChevronDown;
                ToolTip.SetTip(toggle, show ? "Masquer les détails" : "Afficher les détails");
            }, $"ExpandStep{index + 1}");
        Button? more = null;
        more = IconButton("Plus de commandes de l'étape", LucideIconNames.Ellipsis, () => OpenStepMenu(step.Id, more!), $"StepMenu{index + 1}");
        var commands = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                toggle,
                IconButton("Modifier", LucideIconNames.Pencil, () => EditStep(step, false), $"EditStep{index + 1}"),
                IconButton("Voir sur le graphique", LucideIconNames.Crosshair, () => ShowStepOnChart(step.Id), $"ShowStep{index + 1}"),
                IconButton("Dupliquer", LucideIconNames.Copy, () => DuplicateStep(step.Id), $"DuplicateStep{index + 1}"),
                more,
                IconButton("Supprimer", LucideIconNames.Trash2, () => RemoveStep(step), $"DeleteStep{index + 1}")
            }
        };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(commands, 2);
        title.Children.Add(grip);
        title.Children.Add(name);
        title.Children.Add(commands);
        panel.Children.Add(title);
        // Essentials: trigger and timeframe, then the conditions; everything else on demand.
        var essentials = new StackPanel { Spacing = 2, Margin = new Thickness(20, 0, 0, 0) };
        essentials.Children.Add(Muted($"{Trigger(step)} · évaluation {ModeLabel(step.Mode)} · {TimeframeText(step.Timeframe)}"));
        essentials.Children.Add(new TextBlock { Text = $"Validation : {Describe(step.Validation, step)}", TextWrapping = TextWrapping.Wrap, FontSize = 11 });
        if (!step.Invalidation.IsEmpty)
            essentials.Children.Add(new TextBlock { Text = $"Invalidation : {Describe(step.Invalidation, step)}", TextWrapping = TextWrapping.Wrap, FontSize = 11 });
        if (CandleTimingEntries(step.Id) is { } timings) essentials.Children.Add(timings);
        panel.Children.Add(essentials);
        if (!string.IsNullOrWhiteSpace(step.Description)) details.Children.Add(Muted(step.Description));
        details.Children.Add(Muted($"Timeframe de l'étape : {TimeframeText(step.Timeframe)}" + (step.PatternId == null ? ""
            : step.PatternTimeframe is int pattern ? $" · pattern détecté en {TimeframeText(pattern)}" : " · pattern dans le timeframe de l'étape")));
        if (step.Invalidation.IsEmpty)
            details.Children.Add(Muted("Invalidation : aucune"));
        details.Children.Add(Muted($"Délai : {step.Timeout.Describe()} · " +
            (step.Persistent ? "persistante (doit rester vraie jusqu'à l'exécution)" : "acquise une fois validée") + " · " +
            (step.Conflict == StrategyConflictPolicy.InvalidationFirst ? "conflit : invalidation prioritaire" : "conflit : validation prioritaire")));
        var dependents = _current!.StepsReferring(step.Id).Select(s => s.Name).ToArray();
        if (dependents.Length > 0) details.Children.Add(Muted($"Référencée par : {string.Join(", ", dependents)}"));
        panel.Children.Add(details);
        foreach (var problem in problems) panel.Children.Add(Problem(problem.Message));
        var card = Card(panel, $"StepCard{index + 1}");
        card.Tag = step.Id;
        card.Background = Brushes.Transparent; // The whole card receives the pointer, not only its texts.
        card.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(card, "Cliquer pour sélectionner ; glisser verticalement pour changer l'ordre d'exécution");
        // The list and the chart select the same step. The buttons handle their own presses: they never start a drag.
        card.PointerPressed += (_, e) =>
        {
            SelectStep(step.Id, true);
            if (!e.GetCurrentPoint(card).Properties.IsLeftButtonPressed || _step != null) return;
            _cardDrag = new CardDrag(card, step, index, e.GetPosition(_body));
            e.Pointer.Capture(card);
        };
        // Children may mark these events handled: the card still follows its own drag.
        card.AddHandler(PointerMovedEvent, (_, e) => DragCard(card, e.GetPosition(_body)), handledEventsToo: true);
        card.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (_cardDrag?.Card != card) return;
            DropCard();
            e.Pointer.Capture(null);
        }, handledEventsToo: true);
        card.PointerCaptureLost += (_, _) => { if (_cardDrag?.Card == card) EndCardDrag(); };
        return card;
    }

    // ───────────── reordering the list by dragging a card ─────────────

    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(170);

    private sealed class CardDrag(Border card, StrategyStep step, int index, Point origin)
    {
        internal Border Card { get; } = card;
        internal StrategyStep Step { get; } = step;
        internal int Index { get; } = index;
        internal Point Origin { get; } = origin;
        internal bool Moving { get; set; }
        internal int Target { get; set; } = index;
        internal double Offset { get; set; }
    }

    private CardDrag? _cardDrag;

    private Border[] StepCards() => _body.Children.OfType<Border>()
        .Where(b => b.Name?.StartsWith("StepCard", StringComparison.Ordinal) == true).ToArray();

    /// <summary>Vertical translation of a card, animated or immediate (the dragged card follows the pointer).</summary>
    private static TranslateTransform Slide(Border card, bool animated)
    {
        if (card.RenderTransform is not TranslateTransform transform)
            card.RenderTransform = transform = new TranslateTransform();
        transform.Transitions = animated
            ? [new DoubleTransition { Property = TranslateTransform.YProperty, Duration = SlideDuration, Easing = new CubicEaseOut() }]
            : null;
        return transform;
    }

    /// <summary>
    /// The dragged card follows the pointer above the others; the cards it passes slide by its own height (plus the
    /// gap between cards) to open its new place, so the list shows the result before the button is released.
    /// </summary>
    private void DragCard(Border card, Point at)
    {
        if (_cardDrag is not { } drag || drag.Card != card) return;
        if (!drag.Moving && Math.Abs(at.Y - drag.Origin.Y) < 6) return;
        if (!drag.Moving)
        {
            drag.Moving = true;
            card.ZIndex = 10;
            card.Opacity = 0.92;
            card.BoxShadow = BoxShadows.Parse("0 6 18 0 #80000000");
            card.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        }
        var cards = StepCards();
        drag.Offset = at.Y - drag.Origin.Y;
        Slide(card, false).Y = drag.Offset;
        double center = card.Bounds.Center.Y + drag.Offset;
        var others = cards.Where(c => c != card).ToArray();
        drag.Target = others.Count(c => c.Bounds.Center.Y < center);
        // Distance between two consecutive slots: the card's height and the separator below it.
        double gap = card.Bounds.Height + (cards.Length > 1 ? cards[1].Bounds.Top - cards[0].Bounds.Bottom : 8);
        for (int i = 0; i < cards.Length; i++)
        {
            if (cards[i] == card) continue;
            double shift = drag.Index < drag.Target && i > drag.Index && i <= drag.Target ? -gap
                : drag.Index > drag.Target && i >= drag.Target && i < drag.Index ? gap : 0;
            var transform = Slide(cards[i], true);
            if (transform.Y != shift) transform.Y = shift;
        }
        SetStatus(drag.Target == drag.Index ? "Relâchez pour laisser l'étape à sa place."
            : $"Relâchez pour placer « {drag.Step.Name} » en position {drag.Target + 1}.");
    }

    private void DropCard()
    {
        if (_cardDrag is not { } drag) return;
        _cardDrag = null;
        if (!drag.Moving || drag.Target == drag.Index)
        {
            SettleCards(drag.Card);
            return;
        }
        // Where the dragged card is drawn now, so that its new card starts there and settles into its slot.
        double visualTop = drag.Card.Bounds.Top + drag.Offset;
        MoveStep(drag.Step, drag.Target);
        _body.UpdateLayout();
        if (StepCards().FirstOrDefault(c => c.Tag is Guid id && id == drag.Step.Id) is not { } moved) return;
        Slide(moved, false).Y = visualTop - moved.Bounds.Top;
        moved.ZIndex = 10;
        Dispatcher.UIThread.Post(() =>
        {
            Slide(moved, true).Y = 0;
            moved.ZIndex = 0;
        }, DispatcherPriority.Render);
    }

    private void EndCardDrag()
    {
        if (_cardDrag is not { } drag) return;
        _cardDrag = null;
        SettleCards(drag.Card);
    }

    /// <summary>Back to rest: every card slides to its own place.</summary>
    private void SettleCards(Border dragged)
    {
        dragged.Opacity = 1;
        dragged.BoxShadow = default;
        dragged.ZIndex = 0;
        dragged.Cursor = new Cursor(StandardCursorType.Hand);
        foreach (var card in StepCards()) Slide(card, true).Y = 0;
        SelectStep(_selectedStep, true); // Restores the selection border.
    }

    private void MoveStep(StrategyStep step, int index)
    {
        if (_current == null || index < 0 || index >= _current.Steps.Length || _current.IndexOf(step.Id) == index) return;
        Change(_current.MoveStep(step.Id, index));
        FollowOrder(step.Id);
        ShowFlow();
        int problems = Diagnostics.Count;
        SetStatus(problems == 0 ? "Étape déplacée." : $"Étape déplacée : {problems} anomalie(s) signalée(s), rien n'a été corrigé automatiquement.");
    }

    private void RemoveStep(StrategyStep step)
    {
        if (_current == null || Busy()) return;
        var dependents = _current.StepsReferring(step.Id).Where(s => s.Id != step.Id).Select(s => s.Name).ToArray();
        // Its local pattern goes with it, unless an occurrence reference still names it (reported, never rewritten).
        Change(_current.RemoveStep(step.Id).WithoutUnusedLocalPatterns());
        ShowFlow();
        SetStatus(dependents.Length == 0 ? $"Étape supprimée : {step.Name}."
            : $"Étape supprimée : {step.Name}. Références devenues invalides dans : {string.Join(", ", dependents)}.");
    }

    // ───────────── visual backtest ─────────────

    /// <summary>Commands of the visual and fast backtests, shown in the run menu of the top bar.</summary>
    private Control RunCard(bool executable)
    {
        var panel = new StackPanel { Spacing = 2 };
        if (Session == null)
        {
            var start = AsItem(ButtonFor("Exécuter sur le Replay", StartRun, "StartRunButton"));
            var fast = AsItem(ButtonFor("Backtest rapide", () => _ = RunFast(), "FastRunButton"));
            fast.IsEnabled = executable && !IsFastRunning;
            start.IsEnabled = executable && !IsFastRunning;
            panel.Children.Add(start);
            panel.Children.Add(fast);
            panel.Children.Add(Hint(_current == null ? "Aucune stratégie à exécuter."
                : executable ? "Le Replay démarre après la dernière bougie clôturée sous son curseur ; les bougies précédentes servent d'historique."
                : "Corrigez les anomalies pour exécuter la stratégie."));
            var status = Hint(FastSummary());
            status.Name = "FastStatus";
            panel.Children.Add(status);
        }
        else
        {
            panel.Children.Add(AsItem(ButtonFor("Arrêter l'exécution", StopRun, "StopRunButton")));
            var status = Hint(RunSummary());
            status.Name = "RunStatus";
            panel.Children.Add(status);
        }
        var card = new Border { Name = "RunCard", Child = panel };
        return card;

        static TextBlock Hint(string text)
        {
            var block = Muted(text);
            block.Margin = new Thickness(8, 2, 8, 4);
            return block;
        }
    }

    private string RunSummary()
    {
        if (Session is not { } session) return "";
        var runner = session.Runner;
        var steps = runner.Strategy.Steps;
        int index = runner.ActiveStepIndex;
        string waiting = runner.State.Current is { } current && current.AllStepsValidated(steps.Length)
            ? $"Tentative {current.Number} : position en cours"
            : runner.State.Current is { } active ? $"Tentative {active.Number} : attend l'étape {index + 1} — {steps[index].Name}"
            : $"En attente de l'étape 1 — {steps[0].Name}";
        var attempts = runner.Attempts;
        string frames = string.Join(" → ", runner.Timeframes.StepSeconds.Select(TimeframeCatalog.Label));
        return $"{waiting} · {runner.BarCount} bougie(s) de base · étapes {frames} · {attempts.Count} tentative(s) · " +
            $"{attempts.Count(a => a.IsInvalid)} invalide(s) · {attempts.Count(a => a.Outcome == StrategyAttemptOutcome.TakeProfit)} TP · " +
            $"{attempts.Count(a => a.Outcome == StrategyAttemptOutcome.StopLoss)} SL";
    }

    internal void StartRun()
    {
        if (_current == null || Session != null || IsFastRunning || Busy()) return;
        if (ReplaySource?.Invoke() is not { } input)
        {
            SetStatus("Ouvrez un graphique pour exécuter la stratégie sur le Replay.");
            return;
        }
        var strategy = _current;
        try
        {
            Session = StrategyReplaySession.Start((duration, from) => new StrategyRunner(strategy, _patterns, _presets,
                FuturesInstrument.Nq, duration, input.ChartTimeframeSeconds) { EvaluateFromNanoseconds = from }, input);
        }
        catch (InvalidOperationException error)
        {
            SetStatus(error.Message);
            return;
        }
        _fastRunner = null;
        Session.Changed += RefreshRun;
        SetStatus($"Exécution de « {strategy.Name} » : avancez le Replay.");
        ShowFlow();
        SessionChanged?.Invoke();
    }

    internal void StopRun()
    {
        if (Session == null) return;
        Session.Changed -= RefreshRun;
        var runner = Session.Runner;
        Session = null;
        SaveResults(runner);
        if (_step == null) ShowFlow(); else RefreshRun();
        ShowJournal(true); // The results just recorded.
        SessionChanged?.Invoke();
    }

    /// <summary>Follows the Replay: called after each step, play tick or navigation of the chart.</summary>
    internal void SyncReplay()
    {
        RefreshMarketTest();
        if (Session == null || ReplaySource?.Invoke() is not { } input) return;
        Session.Sync(input.Closed);
    }

    private void RefreshRun()
    {
        // During a run the card only offers « Arrêter »: the diagnostic is not recomputed at every bar.
        _runHost.Child = RunCard(Session != null || _current != null && Diagnostics.Count == 0);
        RefreshRunIndicator();
        RefreshJournal();
    }

    // ───────────── position ─────────────

    private string DescribeTerm(StrategyTerm term)
    {
        var scope = new StrategyEditorScope(_presets, Resolved, _current!.Steps.Select(s => s.Info).ToArray(), Frames?.BaseSeconds);
        return term.Describe(scope.Name);
    }

    private Control PositionCard()
    {
        var panel = new StackPanel { Spacing = 3 };
        panel.Children.Add(new TextBlock { Text = "Exécution de la position", FontWeight = FontWeight.SemiBold });
        if (_current!.Position is { } plan)
        {
            if (!_current.Steps.IsEmpty)
                panel.Children.Add(Muted($"Prix calculés dans le timeframe de la dernière étape ({TimeframeText(_current.Steps[^1].Timeframe)}) ; " +
                    "ordres exécutés sur la série de base."));
            panel.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = $"{(plan.Direction == StrategyDirection.Long ? "Achat" : "Vente")} · quantité {plan.Quantity} · " +
                    (plan.Entry == StrategyEntryKind.Limit ? $"limite {DescribeTerm(plan.EntryPrice!)}" : "au marché à l'ouverture suivante")
            });
            panel.Children.Add(new TextBlock { Text = $"SL : {DescribeTerm(plan.StopLoss)}", TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock
            {
                Text = plan.TakeProfit is { } tp ? $"TP : {DescribeTerm(tp)}" : $"TP : {plan.RiskReward} × risque (RR)",
                TextWrapping = TextWrapping.Wrap
            });
            if (plan.MinimumRiskReward is decimal minimum) panel.Children.Add(Muted($"RR minimum : {minimum}"));
            if (plan.LimitExpiryBars is int expiry) panel.Children.Add(Muted($"Expiration de l'ordre limite : {expiry} bougie(s)"));
        }
        else panel.Children.Add(Muted("Aucune position : la tentative se termine quand toutes les étapes sont validées."));
        var buttons = new WrapPanel { Children = { ButtonFor("Configurer la position", EditPosition, "EditPositionButton") } };
        if (_current.Position != null)
            buttons.Children.Add(ButtonFor("Retirer la position", RemovePosition, "RemovePositionButton"));
        panel.Children.Add(buttons);
        return Card(panel, "PositionCard");
    }

    /// <summary>Removes the position: the attempt then ends when every step is validated.</summary>
    internal void RemovePosition()
    {
        if (_current?.Position == null || Busy()) return;
        Change(_current with { Position = null });
        ShowFlow();
        SetStatus("Position retirée.");
    }

    private void EditPosition()
    {
        if (_current == null || Busy()) return;
        _step = StrategyStep.New("Position"); // Blocks the strategy switch while editing.
        var plan = _current.Position ?? new StrategyPositionPlan(StrategyDirection.Long, StrategyEntryKind.MarketNextOpen, null,
            StrategyTerm.Of(new PatternTerm(PatternTermKind.Low)), null, RiskReward: 2);
        var scope = new StrategyEditorScope(_presets, Resolved, _current.Steps.Select(s => s.Info).ToArray(), Frames?.BaseSeconds);
        var editor = new StrategyTermEditor(scope);
        var body = OpenEditor("Position", () => { _step = null; ShowFlow(); });
        body.Children.Add(Muted("Prix calculés à la validation de la dernière étape, alignés sur le tick. Aucun ordre n'agit avant la bougie suivante."));
        var direction = new ComboBox { Name = "PositionDirectionInput", ItemsSource = new[] { "Achat (long)", "Vente (short)" },
            SelectedIndex = plan.Direction == StrategyDirection.Short ? 1 : 0 };
        var entry = new ComboBox { Name = "PositionEntryInput", ItemsSource = new[] { "Au marché, ouverture suivante", "Ordre limite" },
            SelectedIndex = plan.Entry == StrategyEntryKind.Limit ? 1 : 0 };
        var quantity = new NumericUpDown { Name = "PositionQuantityInput", Minimum = 1, Maximum = 10_000, Value = plan.Quantity, Width = 120 };
        body.Children.Add(Row("Direction", direction));
        body.Children.Add(Row("Entrée", entry));
        body.Children.Add(Row("Quantité (contrats)", quantity));
        var limitPanel = new StackPanel { IsVisible = entry.SelectedIndex == 1 };
        limitPanel.Children.Add(new TextBlock { Text = "Prix limite" });
        var limit = editor.AddTerm(limitPanel, plan.EntryPrice ?? StrategyTerm.Of(new PatternTerm(PatternTermKind.Close)));
        var expiry = new NumericUpDown { Minimum = 0, Maximum = 100_000, Value = plan.LimitExpiryBars ?? 0, Width = 120 };
        limitPanel.Children.Add(Row("Expiration en bougies (0 = aucune)", expiry));
        entry.SelectionChanged += (_, _) => limitPanel.IsVisible = entry.SelectedIndex == 1;
        body.Children.Add(limitPanel);
        body.Children.Add(new TextBlock { Text = "Stop loss" });
        var stop = editor.AddTerm(body, plan.StopLoss);
        var targetMode = new ComboBox { ItemsSource = new[] { "Multiple du risque (RR)", "Expression" },
            SelectedIndex = plan.TakeProfit != null ? 1 : 0 };
        var rr = new NumericUpDown { Minimum = 0, Maximum = 1000, Value = plan.RiskReward ?? 2, Width = 120, Increment = 0.5m };
        var targetPanel = new StackPanel { IsVisible = targetMode.SelectedIndex == 1 };
        var target = editor.AddTerm(targetPanel, plan.TakeProfit ?? StrategyTerm.Of(new PatternTerm(PatternTermKind.High)));
        targetMode.SelectionChanged += (_, _) =>
        {
            targetPanel.IsVisible = targetMode.SelectedIndex == 1;
            rr.IsVisible = targetMode.SelectedIndex == 0;
        };
        rr.IsVisible = targetMode.SelectedIndex == 0;
        body.Children.Add(Row("Take profit", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { targetMode, rr } }));
        body.Children.Add(targetPanel);
        var minimum = new NumericUpDown { Minimum = 0, Maximum = 1000, Value = plan.MinimumRiskReward ?? 0, Width = 120, Increment = 0.5m };
        body.Children.Add(Row("RR minimum (0 = aucun)", minimum));
        var error = new TextBlock { Name = "PositionError", Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(error);
        body.Children.Add(new WrapPanel
        {
            Children =
            {
                ButtonFor("Annuler", () => { _step = null; ShowFlow(); }, "CancelPositionButton"),
                ButtonFor("Appliquer la position", () =>
                {
                    try
                    {
                        bool isLimit = entry.SelectedIndex == 1;
                        var built = new StrategyPositionPlan(
                            direction.SelectedIndex == 1 ? StrategyDirection.Short : StrategyDirection.Long,
                            isLimit ? StrategyEntryKind.Limit : StrategyEntryKind.MarketNextOpen,
                            isLimit ? limit(true) : null, stop(true),
                            targetMode.SelectedIndex == 1 ? target(true) : null,
                            targetMode.SelectedIndex == 0 ? rr.Value : null,
                            (int)(quantity.Value ?? 0),
                            minimum.Value is > 0 ? minimum.Value : null,
                            isLimit && expiry.Value is > 0 ? (int)expiry.Value.Value : null);
                        var candidate = _current! with { Position = built };
                        var problems = candidate.Diagnose(_patterns, _presets, Frames).Where(d => d.Message.StartsWith("Position ·")).ToArray();
                        if (problems.Length != 0) throw new InvalidOperationException(string.Join(" ", problems.Select(p => p.Message)));
                        _step = null;
                        Change(candidate);
                        ShowFlow();
                        SetStatus("Position configurée.");
                    }
                    catch (InvalidOperationException exception) { error.Text = exception.Message; }
                }, "ApplyPositionButton")
            }
        });
    }

    // ───────────── step editor ─────────────

    private void EditStep(StrategyStep step, bool isNew)
    {
        // The cards stay visible beside the editor: an edit in progress is never replaced silently.
        if (Busy()) return;
        _pendingStart = null;
        _step = step;
        _stepIsNew = isNew;
        ShowStepEditor();
    }

    private static readonly (StrategyEvaluationMode Mode, string Label)[] Modes =
    [
        (StrategyEvaluationMode.OnBarClose, "À la clôture de N"),
        (StrategyEvaluationMode.OnBarOpen, "À l'ouverture de N (seuls Open(N) et l'heure d'ouverture)"),
        (StrategyEvaluationMode.OnTime, "À chaque avance du temps simulé")
    ];

    private void ShowStepEditor()
    {
        var step = _step!;
        var scope = ScopeFor(step);
        var body = OpenEditor(_stepIsNew ? "Nouvelle étape" : $"Modifier l'étape · {step.Name}", () => { _step = null; ShowFlow(); });

        var name = new TextBox { Name = "StepNameInput", Text = step.Name, Watermark = "Nom de l'étape", MinWidth = 220 };
        name.TextChanged += (_, _) => Update(s => s with { Name = name.Text ?? "" });
        var description = new TextBox { Text = step.Description, Watermark = "Description (facultative)", MinWidth = 300 };
        description.TextChanged += (_, _) => Update(s => s with { Description = description.Text ?? "" });
        body.Children.Add(new WrapPanel { Children = { name, description } });

        var patternItems = new List<(Guid? Id, string Label)> { (null, "Aucun (conditions uniquement)") };
        patternItems.AddRange(_patterns.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => ((Guid?)p.Sequence.Id, p.Name)));
        if (step.PatternId is Guid local && _current?.IsLocalPattern(local) == true && Resolved.TryGetValue(local, out var own))
            patternItems.Add((local, $"{own.Name} (pattern local)"));
        else if (step.PatternId is Guid missing && !_patterns.ContainsKey(missing))
            patternItems.Add((missing, "Pattern introuvable (supprimé)"));
        var pattern = new ComboBox
        {
            Name = "StepPatternInput", ItemsSource = patternItems.Select(p => p.Label).ToArray(), MinWidth = 240,
            SelectedIndex = Math.Max(0, patternItems.FindIndex(p => p.Id == step.PatternId))
        };
        var signal = new ComboBox
        {
            ItemsSource = new[] { "État (la condition est vraie)", "Événement (la condition devient vraie)" },
            SelectedIndex = step.Signal == StrategySignalKind.Event ? 1 : 0, IsEnabled = step.PatternId == null
        };
        var mode = new ComboBox
        {
            ItemsSource = Modes.Select(m => m.Label).ToArray(), SelectedIndex = Array.FindIndex(Modes, m => m.Mode == step.Mode),
            IsEnabled = step.PatternId == null
        };
        pattern.SelectionChanged += (_, _) =>
        {
            if (_step == null) return;
            var id = patternItems[Math.Max(0, pattern.SelectedIndex)].Id;
            _step = _step! with
            {
                PatternId = id,
                PatternTimeframe = id != null ? _step.PatternTimeframe : null,
                Signal = id != null ? StrategySignalKind.Event : _step.Signal,
                Mode = id != null ? StrategyEvaluationMode.OnBarClose : _step.Mode
            };
            ShowStepEditor();
        };
        signal.SelectionChanged += (_, _) =>
            Update(s => s with { Signal = signal.SelectedIndex == 1 ? StrategySignalKind.Event : StrategySignalKind.State });
        mode.SelectionChanged += (_, _) => Update(s => s with { Mode = Modes[Math.Max(0, mode.SelectedIndex)].Mode });
        body.Children.Add(Row("Pattern déclencheur", pattern));
        if (step.PatternId != null)
            body.Children.Add(Muted("Une détection de pattern est un événement confirmé à la clôture ; l'occurrence est retenue pour les étapes suivantes."));
        body.Children.Add(Row("Signal", signal));
        body.Children.Add(Row("Évaluation", mode));

        var frames = Frames;
        var timeframe = TimeframeSelector.Create("StepTimeframeInput", step.Timeframe,
            frames is { } known ? $"Graphique actuel ({TimeframeCatalog.Label(known.ChartSeconds)})" : "Graphique actuel",
            frames?.BaseSeconds);
        timeframe.SelectionChanged += (_, _) => Update(s => s with { Timeframe = TimeframeSelector.Value(timeframe) });
        body.Children.Add(Row("Timeframe de l'étape", timeframe));
        body.Children.Add(Muted("N, l'ouverture et la clôture de l'étape et son délai en bougies suivent ce timeframe. " +
            "« Graphique actuel » est figé au lancement d'une exécution ; un timeframe explicite rend le résultat indépendant du graphique."));
        if (step.PatternId != null)
        {
            var patternFrame = TimeframeSelector.Create("PatternTimeframeInput", step.PatternTimeframe, "Timeframe de l'étape",
                frames?.BaseSeconds);
            patternFrame.SelectionChanged += (_, _) => Update(s => s with { PatternTimeframe = TimeframeSelector.Value(patternFrame) });
            body.Children.Add(Row("Timeframe du pattern", patternFrame));
        }

        var persistent = new CheckBox
        {
            Content = "Persistante : la validation doit rester vraie jusqu'à l'exécution (sinon elle reste acquise)",
            IsChecked = step.Persistent
        };
        persistent.Click += (_, _) => Update(s => s with { Persistent = persistent.IsChecked == true });
        body.Children.Add(persistent);
        var conflict = new ComboBox
        {
            ItemsSource = new[] { "Invalidation prioritaire", "Validation prioritaire" },
            SelectedIndex = step.Conflict == StrategyConflictPolicy.ValidationFirst ? 1 : 0
        };
        conflict.SelectionChanged += (_, _) => Update(s => s with
        {
            Conflict = conflict.SelectedIndex == 1 ? StrategyConflictPolicy.ValidationFirst : StrategyConflictPolicy.InvalidationFirst
        });
        body.Children.Add(Row("Validation et invalidation simultanées", conflict));
        body.Children.Add(TimeoutEditor(step.Timeout));

        body.Children.Add(SectionTitle("CONDITIONS DE VALIDATION"));
        RenderCondition(body, step.Validation, true, true, scope);
        body.Children.Add(SectionTitle("CONDITIONS D'INVALIDATION"));
        body.Children.Add(Muted("Vides : l'étape attend sans échouer. Une donnée indisponible ou une erreur n'invalide jamais la tentative."));
        RenderCondition(body, step.Invalidation, false, true, scope);

        var preview = _current!.Steps.Any(s => s.Id == step.Id) ? _current.ReplaceStep(step)
            : _current.AddStep(step);
        foreach (var problem in preview.Diagnose(_patterns, _presets, Frames).Where(d => d.StepId == step.Id))
            body.Children.Add(Problem(problem.Message));
        body.Children.Add(new WrapPanel
        {
            Children =
            {
                ButtonFor("Annuler", () => { _step = null; ShowFlow(); }, "CancelStepButton"),
                ButtonFor(_stepIsNew ? "Ajouter l'étape" : "Appliquer", ApplyStep, "ApplyStepButton")
            }
        });
    }

    private void Update(Func<StrategyStep, StrategyStep> edit)
    {
        if (_step != null) _step = edit(_step);
    }

    /// <summary>A labelled input of an editor, sized for the side panel (the label wraps, the input keeps its width).</summary>
    private static Control Row(string label, Control input)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,8,*") };
        grid.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 11 });
        input.HorizontalAlignment = HorizontalAlignment.Left;
        if (input is ComboBox combo) combo.MaxWidth = 260;
        Grid.SetColumn(input, 2);
        grid.Children.Add(input);
        return grid;
    }

    private Control TimeoutEditor(StrategyTimeout timeout)
    {
        var kinds = new[] { "Illimité", "Bougies", "Durée (minutes)", "Jusqu'au (UTC, aaaa-mm-jj hh:mm)" };
        var kind = new ComboBox { ItemsSource = kinds, SelectedIndex = (int)timeout.Kind };
        var value = new NumericUpDown { Minimum = 0, Width = 140 };
        var until = new TextBox { Width = 170, Watermark = "aaaa-mm-jj hh:mm" };
        void Load()
        {
            if (_step == null) return;
            var current = _step.Timeout;
            value.IsVisible = current.Kind is StrategyTimeoutKind.Bars or StrategyTimeoutKind.Duration;
            until.IsVisible = current.Kind == StrategyTimeoutKind.Until;
            value.Value = current.Kind switch
            {
                StrategyTimeoutKind.Bars => current.Value,
                StrategyTimeoutKind.Duration => current.Value / 60_000_000_000m,
                _ => value.Value
            };
            if (current.Kind == StrategyTimeoutKind.Until) until.Text = StrategyTime.FormatUtc(current.Value).Replace(" UTC", "");
        }
        Load();
        kind.SelectionChanged += (_, _) =>
        {
            var selected = (StrategyTimeoutKind)Math.Max(0, kind.SelectedIndex);
            Update(s => s with { Timeout = new(selected, selected == StrategyTimeoutKind.Bars ? 10 :
                selected == StrategyTimeoutKind.Duration ? 30 * 60_000_000_000L : 0) });
            Load();
        };
        value.ValueChanged += (_, _) =>
        {
            if (_step == null) return;
            var current = _step.Timeout;
            decimal amount = value.Value ?? 0;
            if (current.Kind == StrategyTimeoutKind.Bars) _step = _step with { Timeout = current with { Value = (long)amount } };
            else if (current.Kind == StrategyTimeoutKind.Duration)
                _step = _step with { Timeout = current with { Value = (long)(amount * 60_000_000_000m) } };
        };
        until.TextChanged += (_, _) =>
        {
            if (_step?.Timeout.Kind != StrategyTimeoutKind.Until) return;
            if (DateTime.TryParseExact(until.Text?.Trim(), ["yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"],
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var utc))
                _step = _step with { Timeout = new(StrategyTimeoutKind.Until, StrategyTime.FromLocal(utc, StrategyTime.Utc)) };
            else _step = _step with { Timeout = new(StrategyTimeoutKind.Until, -1) };
        };
        return Row("Durée maximale d'attente (temps simulé)", new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Children = { kind, value, until }
        });
    }

    private void ApplyStep()
    {
        if (_current == null || _step == null) return;
        var step = _step with { Name = _step.Name.Trim() };
        if (step.Timeout.Kind == StrategyTimeoutKind.Until && step.Timeout.Value < 0)
        {
            SetStatus("Date limite invalide : format aaaa-mm-jj hh:mm (UTC).");
            return;
        }
        Change(_stepIsNew ? _current.AddStep(step) : _current.ReplaceStep(step));
        if (_stepIsNew) PlaceNewStep(step.Id);
        _step = null;
        _selectedStep = step.Id;
        ShowFlow();
        int problems = Diagnostics.Count(d => d.StepId == step.Id);
        SetStatus(problems == 0 ? $"Étape « {step.Name} » appliquée." : $"Étape « {step.Name} » appliquée avec {problems} anomalie(s).");
    }

    // ───────────── condition trees ─────────────

    private void SetCondition(bool validation, StrategyCondition root)
    {
        _step = validation ? _step! with { Validation = root } : _step! with { Invalidation = root };
        ShowStepEditor();
    }

    private void RenderCondition(Panel parent, StrategyCondition node, bool validation, bool isRoot, StrategyEditorScope scope)
    {
        StrategyCondition Root() => validation ? _step!.Validation : _step!.Invalidation;
        var row = new WrapPanel();
        parent.Children.Add(row);
        var not = new CheckBox { Content = "NOT", IsChecked = node.Negated, Margin = new Thickness(3) };
        not.Click += (_, _) => SetCondition(validation, Root().Replace(node with { Negated = not.IsChecked == true }));
        row.Children.Add(not);
        string part = validation ? "Validation" : "Invalidation";
        if (node.Comparison is { } comparison)
        {
            row.Children.Add(new TextBlock
            {
                Text = comparison.Describe(scope.Name), VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, MaxWidth = 700, Margin = new Thickness(3)
            });
            row.Children.Add(ButtonFor("Modifier", () => EditComparison(validation, node.Id, node, scope)));
            row.Children.Add(ButtonFor("Supprimer", () => SetCondition(validation, Root().Remove(node.Id))));
            return;
        }
        var operation = new ComboBox { ItemsSource = new[] { "AND", "OR" }, SelectedIndex = node.UseOr ? 1 : 0, Margin = new Thickness(3) };
        operation.SelectionChanged += (_, _) => SetCondition(validation, Root().Replace(node with { UseOr = operation.SelectedIndex == 1 }));
        row.Children.Add(operation);
        row.Children.Add(ButtonFor("+ Comparaison", () => EditComparison(validation, node.Id, null, scope),
            isRoot ? $"Add{part}ComparisonButton" : null));
        row.Children.Add(ButtonFor("+ Groupe", () => SetCondition(validation,
            Root().Replace(node with { Children = node.Children.Add(StrategyCondition.None()) }))));
        if (!isRoot) row.Children.Add(ButtonFor("Supprimer le groupe", () => SetCondition(validation, Root().Remove(node.Id))));
        var panel = new StackPanel { Spacing = 2 };
        var border = new Border { BorderThickness = new Thickness(2, 0, 0, 1), Padding = new Thickness(16, 4), Child = panel };
        border[!Border.BorderBrushProperty] = new DynamicResourceExtension("Color.Surface.Elevated");
        parent.Children.Add(border);
        if (node.Children.IsEmpty) panel.Children.Add(Muted(isRoot ? "Aucune condition." : "Groupe vide (vrai)."));
        foreach (var child in node.Children) RenderCondition(panel, child, validation, false, scope);
    }

    private void EditComparison(bool validation, Guid target, StrategyCondition? existing, StrategyEditorScope scope)
    {
        var step = _step!;
        var body = OpenEditor(validation ? "Comparaison de validation" : "Comparaison d'invalidation", ShowStepEditor);
        body.Children.Add(Muted("Entrée et N désignent ici la même bougie : la bougie évaluée · décalage vers le passé · chaque lecture calendaire porte son fuseau explicite."));
        var editor = new StrategyTermEditor(scope);
        body.Children.Add(new TextBlock { Text = "Expression gauche" });
        var left = editor.AddTerm(body, existing?.Comparison?.Left ?? StrategyTerm.Of(new PatternTerm(PatternTermKind.Close)));
        var op = new ComboBox
        {
            Name = "ComparisonOperatorInput", ItemsSource = StrategyComparison.Operators,
            SelectedItem = existing?.Comparison?.Operator ?? ">", Width = 100
        };
        body.Children.Add(op);
        body.Children.Add(new TextBlock { Text = "Expression droite" });
        var right = editor.AddTerm(body, existing?.Comparison?.Right ?? StrategyTerm.Of(new PatternTerm(PatternTermKind.Open)));
        var error = new TextBlock { Name = "ComparisonError", Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(error);
        body.Children.Add(new WrapPanel
        {
            Children =
            {
                ButtonFor("Retour", ShowStepEditor, "CancelComparisonButton"),
                ButtonFor("Valider la comparaison", () =>
                {
                    try
                    {
                        var comparison = new StrategyComparison(left(true), (string)op.SelectedItem!, right(true));
                        StrategyExpressionEvaluator.Check(comparison, scope.Presets, step.Mode, scope.References);
                        StrategyCondition Root() => validation ? _step!.Validation : _step!.Invalidation;
                        var root = existing != null
                            ? Root().Replace(existing with { Comparison = comparison })
                            : Root().Replace(Root().Nodes().First(n => n.Id == target) is var group
                                ? group with { Children = group.Children.Add(StrategyCondition.Leaf(comparison)) } : group);
                        SetCondition(validation, root);
                    }
                    catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
                    {
                        error.Text = exception.Message;
                    }
                }, "ApplyComparisonButton")
            }
        });
    }
}
