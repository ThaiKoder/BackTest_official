using Avalonia.Controls;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Windowing;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Common construction (refonte §6, §14): a construction starts in a free workspace with one free candle object (N,
/// Both), is built on the scenario chart with the candle tools of Price Action Studio, and its parts are published
/// as pattern or strategy presets only on explicit request. Local patterns are edited on the chart and never touch the
/// library unless published.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    /// <summary>Chart of the main window, on which « Tester sur le marché » evaluates and shows the pattern.</summary>
    internal Func<CandleChartControl?>? MarketChart { get; set; }

    /// <summary>Adds a saved strategy to the main chart's indicators; returns an error message or null.</summary>
    internal Func<Guid, string?>? AddStrategyIndicator { get; set; }

    /// <summary>
    /// « Ajouter aux indicateurs » (§112, §130): the strategy preset published from this construction (same
    /// identifier, « Enregistrer comme preset de stratégie ») is shown on the main chart through the existing
    /// indicator system. Patterns are added from Price Action Studio's indicator menu, their reference place.
    /// </summary>
    internal string? AddToIndicators()
    {
        if (_current == null || Busy()) return "Aucune construction.";
        string? error;
        bool published;
        try { published = _strategyPresets.LoadAll().Any(s => s.Id == _current.Id); }
        catch (Exception storage) when (StrategyDefinitionStore.IsStorageError(storage)) { published = false; }
        error = !published ? "Enregistrez d'abord la construction comme preset de stratégie."
            : AddStrategyIndicator == null ? "Aucun graphique principal." : AddStrategyIndicator(_current.Id);
        SetStatus(error == null ? "Ajouté aux indicateurs du graphique principal (réglages : liste des indicateurs actifs → Paramètres)."
            : $"Non ajouté aux indicateurs : {error}");
        return error;
    }

    /// <summary>Test surface: an edit of the strategy as the step editor would apply it (undoable).</summary>
    internal void Test_Change(StrategyDocument strategy)
    {
        Change(strategy);
        ShowFlow();
    }

    /// <summary>
    /// « Nouvelle construction » (refonte §6), the only way to start: a free workspace holding one free candle object
    /// (a single Both candle N, like a new pattern of Price Action Studio), initially unselected. No step, trigger, position nor
    /// kind is asked for; the construction may stay incomplete and still be saved.
    /// </summary>
    internal void NewConstruction()
    {
        if (Busy()) return;
        if (_dirty)
        {
            SetStatus("Enregistrez ou annulez les modifications avant de commencer une construction.");
            return;
        }
        var empty = StrategyDocument.New("Nouvelle construction") with { Construction = StrategyConstructionKind.Draft };
        var result = StrategyConstructionEditor.AddCandles(empty, "Bougies 1");
        Change(result.Document);
        LoadLayout();
        MarkerFilter = StrategyMarkerFilter.All;
        _selectedStep = null;
        _selection = StrategySelection.Empty;
        _creationPanel.IsVisible = false;
        RefreshList();
        RefreshHeader();
        ShowFlow();
        SetStatus("Nouvelle construction : une bougie N (Both) libre. Ajoutez des bougies et des comparaisons, sélectionnez-les " +
            "puis créez un pattern, une étape ou une stratégie.");
    }

    /// <summary>
    /// Each opening of the window starts on a new construction, which is not « modified » until the user edits it:
    /// choosing another one asks nothing. Work that would be lost (unsaved changes, step being edited) and a run
    /// in progress are kept as they are.
    /// </summary>
    internal void StartFresh()
    {
        if (_dirty || _step != null || Session != null || IsFastRunning) return;
        CancelPick();
        NewConstruction();
        _undoStack.Clear();
        _redoStack.Clear();
        RefreshUndoButtons();
        _dirty = false;
        LoadResults(); // None yet: the journal of the previous construction is left behind.
        RefreshHeader();
        ShowFlow();
    }

    /// <summary>
    /// A step built by hand like a pattern (§116): a new local pattern with a single Both candle N, added after the
    /// other steps. No saved pattern is needed; the step is then edited with the Pattern Builder's candle menu.
    /// </summary>
    internal void AddCandleStep()
    {
        if (_current == null || Busy()) return;
        string name = $"Étape {_current.Steps.Length + 1}";
        var pattern = PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = name };
        var step = StrategyStep.New(name) with
        {
            PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event, Mode = StrategyEvaluationMode.OnBarClose
        };
        Change(_current.AddStep(step).WithLocalPattern(pattern));
        _selectedStep = step.Id;
        ShowFlow();
        SetScenarioStatus($"« {name} » ajoutée : une bougie N (Both) à construire comme un pattern (clic droit sur la bougie).");
    }

    private bool LocalStep(Guid stepId, out StrategyStep step, out PatternDocument pattern)
    {
        step = null!;
        pattern = null!;
        // A free candle object (refonte §7) is edited like the local pattern of a step: same identifier for both.
        var found = _current?.Steps.FirstOrDefault(s => s.Id == stepId) ??
            (_current?.Space.ObjectList.Contains(stepId) == true ? StrategyStep.New(NameOfObject(stepId)) with { Id = stepId, PatternId = stepId } : null);
        if (found is not { PatternId: Guid id } || !_current!.IsLocalPattern(id) || !Resolved.TryGetValue(id, out var document)) return false;
        step = found;
        pattern = document;
        return true;
    }

    /// <summary>Replaces the local pattern of a step (same identifier), after the pattern's own validation.</summary>
    private bool ReplaceLocalPattern(PatternDocument pattern, string status, Guid? openedFrom = null)
    {
        if (_current == null) return false;
        try
        {
            var document = _current.WithLocalPattern(pattern);
            Change(openedFrom is Guid library ? LinkOpened(document, pattern.Sequence.Id, library) : document);
        }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error))
        {
            SetScenarioStatus($"Modification refusée : {error.Message}");
            return false;
        }
        ShowFlow();
        SetScenarioStatus(status);
        return true;
    }

    /// <summary>Direction of a candle of a local pattern (Both blue, Bullish green, Bearish red), as in Price Action Studio.</summary>
    internal void SetCandleDirection(Guid stepId, int barsAgo, CandleDirectionConstraint direction)
    {
        if (Busy() || !LocalStep(stepId, out _, out var pattern) ||
            pattern.Sequence.Candles.FirstOrDefault(c => c.BarsAgo == barsAgo) is not { } candle) return;
        if (candle.Direction == direction) return;
        CandleSequencePreview sequence;
        try { sequence = pattern.Sequence.UpdateCandle(candle with { Direction = direction }); }
        catch (ArgumentException error)
        {
            SetScenarioStatus($"Direction refusée : {error.Message}");
            return;
        }
        ReplaceLocalPattern(pattern with { Sequence = sequence },
            $"{candle.ReferenceLabel} : {direction} (définition du pattern local, prise en compte par la détection).");
    }

    /// <summary>
    /// Number of historical candles of a local pattern (§19): a business change, unlike the illustrative candles
    /// of the layout. A candle read by a condition is never removed.
    /// </summary>
    internal void ResizeLocalPattern(Guid stepId, int previousCandles)
    {
        if (Busy() || !LocalStep(stepId, out _, out var pattern) || previousCandles == pattern.Sequence.PreviousCandleCount) return;
        // Same checks as the Pattern Builder: a candle read by a condition or by a drawing is never removed.
        if (pattern.Conditions.Comparisons().Any(c => c.RequiredHistory(pattern.Sequence) > previousCandles))
        {
            SetScenarioStatus("Réduction impossible · bougie utilisée dans Conditions");
            return;
        }
        CandleSequencePreview sequence;
        try
        {
            sequence = pattern.Sequence.Resize(previousCandles);
            var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
            foreach (var rectangle in pattern.Rectangles)
            {
                rectangle.Validate(sequence);
                rectangle.Options.Validate(sequence, library, [rectangle.Id]);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.IO.InvalidDataException)
        {
            SetScenarioStatus($"Bougie conservée : elle est utilisée par une condition, un dessin ou une relation temporelle du pattern ({error.Message}).");
            return;
        }
        ReplaceLocalPattern(pattern with { Sequence = sequence }, previousCandles > pattern.Sequence.PreviousCandleCount
            ? $"Pattern local : {previousCandles} bougie(s) précédente(s)."
            : $"Pattern local : {previousCandles} bougie(s) précédente(s) (bougies les plus anciennes retirées).");
    }

    /// <summary>The local pattern of a step as it is now (it may have changed while a window was open).</summary>
    private PatternDocument? CurrentLocal(Guid stepId, Guid patternId) =>
        LocalStep(stepId, out var step, out var pattern) && step.PatternId == patternId ? pattern : null;

    /// <summary>Applies conditions edited in the Pattern Builder's rule window (presets created there included).</summary>
    private bool ApplyLocalConditions(Guid stepId, Guid patternId, PatternPresetLibrary library, PatternRule root,
        CandlePreviewConfiguration? candle = null)
    {
        if (CurrentLocal(stepId, patternId) is not { } current)
        {
            SetScenarioStatus("L'étape ou son pattern local a changé : modification abandonnée.");
            return false;
        }
        var sequence = current.Sequence;
        // The window has no direction input: the one set meanwhile on the chart is kept.
        try
        {
            if (candle != null)
                sequence = sequence.UpdateCandle(candle with { Direction = sequence.Candles.FirstOrDefault(c => c.Id == candle.Id)?.Direction ?? candle.Direction });
        }
        catch (ArgumentException error)
        {
            SetScenarioStatus($"Paramètres refusés : {error.Message}");
            return false;
        }
        return ReplaceLocalPattern(current with
        {
            Presets = library.Items.ToArray(), Conditions = root, Sequence = PatternDocument.Link(sequence, root)
        }, candle != null ? $"{candle.ReferenceLabel} : paramètres appliqués au pattern local."
            : $"Conditions du pattern local : {root.Comparisons().Count()} comparaison(s).");
    }

    /// <summary>« Ajouter une comparaison… » and « Conditions du pattern » of the Pattern Builder.</summary>
    internal async void OpenLocalConditions(Guid stepId, Guid candleId, bool create)
    {
        if (Busy() || !LocalStep(stepId, out var step, out var pattern)) return;
        var key = ("local-conditions", stepId);
        if (WindowManager.TryActivate(this, key)) return;
        Guid patternId = step.PatternId!.Value;
        var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
        var original = library.Conditions;
        var editor = WindowManager.Open(this, new PatternRuleWindow(library, pattern.Sequence, candleId, original, create), key);
        if (await editor.Result is { } root && !ReferenceEquals(root, original))
            ApplyLocalConditions(stepId, patternId, library, root);
    }

    /// <summary>
    /// « Paramètres » of the Pattern Builder: the four configured prices and the temporal constraint, with its condition
    /// buttons. The direction is set by clicking the candle on the chart, never here.
    /// </summary>
    internal async void OpenCandleSettings(Guid stepId, Guid candleId)
    {
        if (Busy() || !LocalStep(stepId, out var step, out var pattern) ||
            pattern.Sequence.Candles.FirstOrDefault(c => c.Id == candleId) is not { } candle) return;
        var key = ("local-settings", stepId, candleId);
        if (WindowManager.TryActivate(this, key)) return;
        Guid patternId = step.PatternId!.Value;
        var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
        var dialog = new CandlePreviewSettingsWindow(candle, TimingChoices(stepId, pattern.Sequence, candle), showDirection: false, PickReference,
            CandleTimingRules.DefaultZone(pattern.Sequence, _current!.WithLocalPatterns(new Dictionary<Guid, PatternDocument>()).Values.SelectMany(p => p.Sequence.Candles)));
        dialog.Closed += (_, _) => { if (_referencePick == dialog) CancelReferencePick(); };
        var draft = library.Conditions;
        void AddAction(string label, bool create)
        {
            var button = new Button { Content = label, Margin = new Avalonia.Thickness(2) };
            button.Click += async (_, _) =>
            {
                if (WindowManager.TryActivate(dialog, nameof(PatternRuleWindow))) return;
                if (dialog.CreateResult() is not { } pending) return;
                var rules = WindowManager.Open(dialog,
                    new PatternRuleWindow(library, pattern.Sequence.UpdateCandle(pending), candleId, draft, create), nameof(PatternRuleWindow));
                draft = await rules.Result ?? draft;
            };
            dialog.ConditionActions.Children.Add(button);
        }
        AddAction("Ajouter une comparaison…", true);
        AddAction("Conditions du pattern", false);
        if (await WindowManager.Open(this, dialog, key).Result is { } updated)
            ApplyLocalConditions(stepId, patternId, library, draft, updated);
    }

    /// <summary>
    /// The step the Price Action Studio buttons act on: the selected step or free candle object, otherwise the first
    /// step.
    /// </summary>
    private StrategyStep? PatternTarget()
    {
        StrategyStep? Free(Guid? id) => id is Guid free && LocalStep(free, out var pseudo, out _) ? pseudo : null;
        // The selected step or free object, then the free object selected on the chart, then the first step or object.
        return _current?.Steps.FirstOrDefault(s => s.Id == _selectedStep) ?? Free(_selectedStep) ??
            Free(_selection.Items.Where(e => e.Kind == StrategyElementKind.Candles).Select(e => (Guid?)e.Id).FirstOrDefault()) ??
            _current?.Steps.FirstOrDefault() ?? Free(_current?.Space.ObjectList.Select(o => (Guid?)o).FirstOrDefault());
    }

    private string NameOfObject(Guid objectId) =>
        Resolved.TryGetValue(objectId, out var pattern) ? pattern.Name : "Bougies";

    /// <summary>
    /// « Presets mathématiques » of Price Action Studio: the same window on the presets of the target step's local
    /// pattern, with its changes applied live (undoable), exactly as in Price Action Studio. As there, the window
    /// always opens: a saved pattern is first made local (the saved one is never changed) and, with no step to
    /// target, a construction is started.
    /// </summary>
    internal void OpenPatternPresets()
    {
        if (Busy()) return;
        if (_current == null || PatternTarget() is null)
        {
            if (_dirty) { SetStatus("Enregistrez ou annulez les modifications avant de démarrer une construction."); return; }
            NewConstruction();
        }
        if (PatternTarget() is { PatternId: Guid id } saved && !_current!.IsLocalPattern(id)) MakePatternLocal(saved.Id);
        if (PatternTarget() is not { } target || !LocalStep(target.Id, out var step, out var pattern))
        {
            SetScenarioStatus("Presets mathématiques : l'étape ciblée n'a pas de pattern à éditer.");
            return;
        }
        Guid stepId = step.Id, patternId = step.PatternId!.Value;
        var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
        bool IsPresetReferenced(Guid id) =>
            pattern.Rectangles.Select(r => r.Options).SelectMany(r => r.Terms()).SelectMany(t => t.Nodes()).Any(t => t.Reference == id);
        WindowManager.OpenOrActivate(this, ("local-presets", stepId), () =>
        {
            var window = new PatternPresetWindow(library, pattern.Sequence, IsPresetReferenced);
            window.Changed += () =>
            {
                if (CurrentLocal(stepId, patternId) is not { } current || current.Presets.SequenceEqual(library.Items)) return;
                ReplaceLocalPattern(current with { Presets = library.Items.ToArray(), Conditions = library.Conditions },
                    $"Presets mathématiques du pattern local de « {step.Name} » mis à jour.");
            };
            return window;
        });
    }

    /// <summary>
    /// « Patterns… » of Price Action Studio: the same library window (search, categories, rename, delete, new). The
    /// pattern opened there becomes the target step's pattern, as a local copy, as opening it in Price Action Studio
    /// makes it the pattern being built; « Enregistrer » then saves its changes back to the library.
    /// </summary>
    internal async void OpenPatternLibrary()
    {
        if (Busy()) return;
        var key = (this, nameof(PatternLibraryWindow));
        if (WindowManager.TryActivate(this, key)) return;
        PatternDocument Capture() =>
            PatternTarget() is { PatternId: Guid id } && Resolved.TryGetValue(id, out var document) ? document
                : PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var dialog = new PatternLibraryWindow(_patternStore, Capture, () => _dirty)
        {
            IsPatternActive = id => _patternStore.IsActive(id) ||
                MarketChart?.Invoke()?.RectangleSession?.Patterns.ContainsKey(id) == true,
            RemoveActive = id =>
            {
                if (MarketChart?.Invoke() is { PatternIndicators: null } chart) chart.RemoveRectangles(id);
            }
        };
        if (await WindowManager.Open(this, dialog, key).Result is { } opened) OpenPatternInConstruction(opened);
    }

    /// <summary>Makes <paramref name="opened"/> the target step's pattern (a local copy), or starts a construction with it.</summary>
    internal void OpenPatternInConstruction(PatternDocument opened)
    {
        if (Busy()) return;
        if (_current == null || PatternTarget() is not { } step)
        {
            if (_dirty) { SetStatus("Enregistrez ou annulez les modifications avant d'ouvrir un pattern."); return; }
            NewConstruction();
            if (_current == null || PatternTarget() is null) return;
            step = PatternTarget()!;
        }
        var copy = opened.Duplicate(opened.Name);
        if (_current!.Space.ObjectList.Contains(step.Id))
        {
            // A free candle object keeps its identifier: its content becomes the opened pattern.
            ReplaceLocalPattern(copy with { Sequence = copy.Sequence with { Id = step.Id } },
                $"« {opened.Name} » ouvert dans l'objet de bougies : « Enregistrer » mettra à jour le pattern de la bibliothèque.", opened.Sequence.Id);
            return;
        }
        var document = step.PatternId is Guid original
            ? Retarget(_current!, step.Id, original, copy.Sequence.Id)
            : _current!.ReplaceStep(step with { PatternId = copy.Sequence.Id });
        Change(LinkOpened(document.WithLocalPattern(copy).WithoutUnusedLocalPatterns(), copy.Sequence.Id, opened.Sequence.Id));
        _selectedStep = step.Id;
        ShowFlow();
        SetScenarioStatus($"« {opened.Name} » ouvert dans « {step.Name} » : « Enregistrer » mettra à jour le pattern de la bibliothèque.");
    }

    /// <summary>
    /// Makes the trigger pattern of a step local (§18, §120, scenario J): an independent copy with new identifiers
    /// is stored in the strategy and the step and the references to its occurrence use it; the saved pattern and
    /// the other strategies are never changed.
    /// </summary>
    internal void MakePatternLocal(Guid stepId)
    {
        if (_current == null || Busy() || _current.Steps.FirstOrDefault(s => s.Id == stepId) is not { PatternId: Guid original } step ||
            _current.IsLocalPattern(original) || !_patterns.TryGetValue(original, out var pattern)) return;
        var copy = pattern.Duplicate(pattern.Name);
        Change(Retarget(_current, stepId, original, copy.Sequence.Id).WithLocalPattern(copy));
        ShowFlow();
        SetScenarioStatus($"« {step.Name} » utilise maintenant une copie locale de « {pattern.Name} » : le pattern enregistré " +
            "n'est pas modifié. Ajoutez des bougies, des conditions ou des étapes.");
    }

    /// <summary>
    /// Publishes the local pattern of a step in the library (§123): the step keeps its own local pattern, so later
    /// local changes never alter the published one. The library pattern it was opened from is updated; another one of
    /// the same name is replaced only after a confirmation.
    /// </summary>
    internal void PublishLocalPattern(Guid stepId, string? name = null, bool replace = false)
    {
        if (Busy() || !LocalStep(stepId, out var step, out var pattern)) return;
        name = (name ?? OpenedFrom(pattern.Sequence.Id)?.Name ?? step.Name).Trim();
        bool update;
        try
        {
            var entry = LibraryPattern(name);
            update = entry != null;
            if (entry == null) pattern.Duplicate(name).Save(_patternStore);
            else if (!replace && OpenedFrom(pattern.Sequence.Id)?.Sequence.Id != entry.Id)
            {
                Ask(ReplaceQuestion(entry.Name), () => PublishLocalPattern(stepId, name, replace: true));
                return;
            }
            else
            {
                Overwrite(entry, pattern, entry.Name);
                _current = LinkOpened(_current!, pattern.Sequence.Id, entry.Id);
                _dirty = true;
                RefreshHeader();
            }
        }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error) || error is System.IO.IOException or UnauthorizedAccessException)
        {
            SetScenarioStatus($"Pattern non enregistré : {error.Message}");
            return;
        }
        LoadPatterns();
        ShowFlow();
        SetScenarioStatus($"Pattern « {name} » {(update ? "mis à jour" : "enregistré")} dans la bibliothèque. L'étape garde sa copie locale.");
    }

    /// <summary>Label of the publication command: it names the library pattern that would be updated.</summary>
    private string PublicationLabel(Guid stepId) =>
        LocalStep(stepId, out _, out var pattern) && OpenedFrom(pattern.Sequence.Id) is { } opened
            ? $"Mettre à jour « {opened.Name} » dans la bibliothèque" : "Enregistrer comme pattern de la bibliothèque";

    /// <summary>
    /// « Enregistrer comme preset de stratégie » (refonte §14): the whole construction, once its diagnostic is empty,
    /// is written to the strategy presets under the construction's identifier, without its free workspace and unused
    /// local patterns. Publishing again is the explicit update of that preset; saving the construction never is.
    /// </summary>
    internal IReadOnlyList<string> PublishStrategy()
    {
        if (_current == null || Busy()) return ["Aucune construction."];
        var problems = _current.Diagnose(_patterns, _presets, Frames).Select(d => d.Message).ToList();
        if (string.IsNullOrWhiteSpace(_current.Name)) problems.Add("Nommez la construction.");
        if (problems.Count > 0)
        {
            SetStatus("Preset de stratégie non enregistré : " + string.Join(" ", problems));
            return problems;
        }
        try
        {
            if (StrategyPresetNamed(_current.Name) is { } other && other.Id != _current.Id)
                problems.Add($"Un autre preset s'appelle déjà « {other.Name} » : renommez la construction.");
        }
        catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error)) { problems.Add(error.Message); }
        if (problems.Count > 0)
        {
            SetStatus("Preset de stratégie non enregistré : " + string.Join(" ", problems));
            return problems;
        }
        var preset = (_current with
        {
            Name = _current.Name.Trim(), Construction = StrategyConstructionKind.Strategy, Workspace = null
        }).WithoutUnusedLocalPatterns();
        bool update;
        try
        {
            update = _strategyPresets.LoadAll().Any(s => s.Id == preset.Id);
            _strategyPresets.Save(preset);
        }
        catch (Exception error) when (StrategyDefinitionStore.IsStorageError(error))
        {
            SetStatus($"Preset de stratégie non enregistré : {error.Message}");
            return [error.Message];
        }
        SetStatus((update ? $"Preset de stratégie « {preset.Name} » mis à jour." : $"Preset de stratégie « {preset.Name} » enregistré.") +
            " La construction reste indépendante : ses modifications ultérieures ne changent pas ce preset." +
            (preset.Position == null ? " Sans position, c'est une stratégie de détection utilisable comme indicateur." : ""));
        return [];
    }

    /// <summary>The step and every reference to its occurrence use <paramref name="replacement"/> instead of <paramref name="original"/>.</summary>
    private static StrategyDocument Retarget(StrategyDocument strategy, Guid stepId, Guid original, Guid replacement)
    {
        StrategyTerm Rewrite(StrategyTerm term) => term.MapReferences(reference =>
            reference.Selector == StrategyOccurrenceSelector.Step && reference.StepId == stepId && reference.PatternId == original
                ? reference with { PatternId = replacement } : reference);
        var steps = strategy.Steps.Select(s => (s.Id == stepId ? s with { PatternId = replacement } : s) with
        {
            Validation = s.Validation.Map(Rewrite), Invalidation = s.Invalidation.Map(Rewrite)
        }).ToImmutableArray();
        var position = strategy.Position is { } plan ? plan with
        {
            EntryPrice = plan.EntryPrice == null ? null : Rewrite(plan.EntryPrice), StopLoss = Rewrite(plan.StopLoss),
            TakeProfit = plan.TakeProfit == null ? null : Rewrite(plan.TakeProfit)
        } : null;
        return strategy with { Steps = steps, Position = position };
    }

    /// <summary>Items of the step menu for its trigger pattern (local or saved).</summary>
    private IEnumerable<MenuItem> LocalPatternItems(Guid stepId, StrategyStep step)
    {
        bool local = step.PatternId is Guid id && _current?.IsLocalPattern(id) == true;
        if (local)
            yield return Item(PublicationLabel(stepId), () => PublishLocalPattern(stepId), _step == null);
        else
            yield return Item("Rendre le pattern local (prolonger sans modifier l'original)", () => MakePatternLocal(stepId),
                step.PatternId is Guid p && _patterns.ContainsKey(p) && _step == null);
    }

    /// <summary>
    /// The candle menu of a local pattern (step or free object): the Pattern Builder's windows. Direction and
    /// historical candles are inputs of the floating bar, and the pattern's conditions are in the chart's menu.
    /// </summary>
    private IEnumerable<object> LocalCandleItems(Guid stepId, int barsAgo)
    {
        if (!LocalStep(stepId, out _, out var pattern)) yield break;
        var candle = pattern.Sequence.Candles.FirstOrDefault(c => c.BarsAgo == barsAgo);
        if (candle == null) yield break;
        bool idle = _step == null;
        yield return Item("Comparer à partir d'ici…", () => { _compare.IsChecked = true; });
        yield return Item("Paramètres", () => OpenCandleSettings(stepId, candle.Id), idle);
        yield return Item("Ajouter une comparaison…", () => OpenLocalConditions(stepId, candle.Id, true), idle);
    }

    /// <summary>« Conditions du pattern » of the step the pattern commands act on, if its pattern is local.</summary>
    private IEnumerable<object> PatternConditionItems()
    {
        if (PatternTarget() is not { } target || !LocalStep(target.Id, out var step, out var pattern)) yield break;
        var n = pattern.Sequence.Candles.Single(c => c.BarsAgo == 0).Id;
        string owner = _current!.Steps.Length + _current.Space.ObjectList.Length > 1 ? $" · {step.Name}" : "";
        yield return Item($"Conditions du pattern ({pattern.Conditions.Comparisons().Count()}){owner}",
            () => OpenLocalConditions(step.Id, n, false), _step == null);
    }
}
