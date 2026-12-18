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
/// Common construction (§14–18, decisions Q1 and Q3): a construction starts as a draft with one step holding a
/// local pattern (N, Both), is built on the scenario chart with the candle tools of Price Action Studio, and is
/// then defined as a pattern (published in the library) or as a strategy, without starting again. Local patterns
/// are edited by Price Action Studio's own editor and never touch the library unless published.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    /// <summary>Chart of the main window, for « Évaluer sur le graphique » in the local pattern editor.</summary>
    internal Func<CandleChartControl?>? MarketChart { get; set; }

    /// <summary>
    /// Adds a saved pattern to the main chart's indicators (as the Indicators menu does); returns an error message or
    /// null. Set by the main window; null without a chart.
    /// </summary>
    internal Func<Guid, string?>? AddPatternIndicator { get; set; }

    /// <summary>Adds a saved strategy to the main chart's indicators; returns an error message or null.</summary>
    internal Func<Guid, string?>? AddStrategyIndicator { get; set; }

    /// <summary>
    /// « Ajouter aux indicateurs » (§112, §130): the pattern published by « Définir comme pattern » or the saved
    /// strategy is shown on the main chart through the existing indicator system, with its usual settings.
    /// </summary>
    internal string? AddToIndicators()
    {
        if (_current == null || Busy()) return "Aucune construction.";
        string? error;
        if (_current.Kind == StrategyConstructionKind.Draft)
            error = "Définissez d'abord la construction comme pattern ou comme stratégie.";
        else if (_current.Kind == StrategyConstructionKind.Pattern)
        {
            var id = _current.Steps.FirstOrDefault()?.PatternId;
            error = id is not Guid pattern || !_patterns.ContainsKey(pattern) ? "Le pattern n'est pas enregistré dans la bibliothèque."
                : AddPatternIndicator == null ? "Aucun graphique principal." : AddPatternIndicator(pattern);
        }
        else
            error = _dirty ? "Enregistrez d'abord la stratégie."
                : AddStrategyIndicator == null ? "Aucun graphique principal." : AddStrategyIndicator(_current.Id);
        SetStatus(error == null ? "Ajouté aux indicateurs du graphique principal (réglages : liste des indicateurs actifs → Paramètres)."
            : $"Non ajouté aux indicateurs : {error}");
        return error;
    }

    /// <summary>Editor windows of local patterns opened from this view (tests and closing).</summary>
    internal PriceActionPatternBuilderCanvas? LocalPatternEditor { get; private set; }

    /// <summary>Test surface: an edit of the strategy as the step editor would apply it (undoable).</summary>
    internal void Test_Change(StrategyDocument strategy)
    {
        Change(strategy);
        ShowFlow();
    }

    private static string KindLabel(StrategyConstructionKind kind) => kind switch
    {
        StrategyConstructionKind.Draft => "Construction non classée",
        StrategyConstructionKind.Pattern => "Pattern",
        _ => "Stratégie"
    };

    /// <summary>
    /// New construction (§14–15): one step whose local pattern has a single Both candle N and no condition, like a
    /// new pattern of Price Action Studio. Nothing else is required: no step to configure, no trigger, no position.
    /// </summary>
    internal void NewConstruction()
    {
        if (Busy()) return;
        if (_dirty)
        {
            SetStatus("Enregistrez ou annulez les modifications avant de commencer une construction.");
            return;
        }
        var pattern = PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = "Construction" };
        var step = StrategyStep.New("N") with
        {
            PatternId = pattern.Sequence.Id, Signal = StrategySignalKind.Event, Mode = StrategyEvaluationMode.OnBarClose
        };
        var document = (StrategyDocument.New("Nouvelle construction") with
        {
            Construction = StrategyConstructionKind.Draft, Steps = [step]
        }).WithLocalPattern(pattern);
        Change(document);
        LoadLayout();
        MarkerFilter = StrategyMarkerFilter.All;
        _selectedStep = step.Id;
        RefreshList();
        RefreshHeader();
        ShowFlow();
        SetStatus("Construction non classée : une bougie N (Both). Ajoutez des bougies et des conditions, puis définissez-la " +
            "comme pattern ou comme stratégie.");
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
    private bool ReplaceLocalPattern(PatternDocument pattern, string status)
    {
        if (_current == null) return false;
        try { Change(_current.WithLocalPattern(pattern)); }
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
            SetScenarioStatus($"Bougie conservée : elle est utilisée par une condition ou un dessin du pattern ({error.Message}).");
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
        try { if (candle != null) sequence = sequence.UpdateCandle(candle); }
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

    /// <summary>« Nombre de bougies précédentes… » of the Pattern Builder (menu of N).</summary>
    internal async void OpenPreviousCandleCount(Guid stepId)
    {
        if (Busy() || !LocalStep(stepId, out _, out var pattern)) return;
        var key = ("local-count", stepId);
        if (WindowManager.TryActivate(this, key)) return;
        var dialog = WindowManager.Open(this, new PreviousCandleCountWindow(pattern.Sequence.PreviousCandleCount), key);
        if (await dialog.Result is int value) ResizeLocalPattern(stepId, value);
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

    /// <summary>« Paramètres » of the Pattern Builder: direction and the four configured prices, with its condition buttons.</summary>
    internal async void OpenCandleSettings(Guid stepId, Guid candleId)
    {
        if (Busy() || !LocalStep(stepId, out var step, out var pattern) ||
            pattern.Sequence.Candles.FirstOrDefault(c => c.Id == candleId) is not { } candle) return;
        var key = ("local-settings", stepId, candleId);
        if (WindowManager.TryActivate(this, key)) return;
        Guid patternId = step.PatternId!.Value;
        var library = PatternPresetLibrary.FromDefinitions(pattern.Presets, pattern.Conditions);
        var dialog = new CandlePreviewSettingsWindow(candle);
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
    private StrategyStep? PatternTarget() =>
        _current?.Steps.FirstOrDefault(s => s.Id == _selectedStep) ??
        (_selectedStep is Guid free && LocalStep(free, out var pseudo, out _) ? pseudo : null) ?? _current?.Steps.FirstOrDefault();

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
    /// makes it the pattern being built; the saved pattern is never changed.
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
                $"« {opened.Name} » ouvert dans l'objet de bougies (copie locale : le pattern enregistré n'est pas modifié).");
            return;
        }
        var document = step.PatternId is Guid original
            ? Retarget(_current!, step.Id, original, copy.Sequence.Id)
            : _current!.ReplaceStep(step with { PatternId = copy.Sequence.Id });
        Change(document.WithLocalPattern(copy).WithoutUnusedLocalPatterns());
        _selectedStep = step.Id;
        ShowFlow();
        SetScenarioStatus($"« {opened.Name} » ouvert dans « {step.Name} » (copie locale : le pattern enregistré n'est pas modifié).");
    }

    /// <summary>
    /// Opens the local pattern of a step in Price Action Studio's own editor (conditions with ≈, presets, the
    /// spreadsheet editor, rectangles and lines). « Enregistrer » writes it back into the step only.
    /// </summary>
    internal void EditLocalPattern(Guid stepId)
    {
        if (Busy() || !LocalStep(stepId, out var step, out var pattern)) return;
        var window = new PriceActionManagerWindow { Title = $"Pattern local · {step.Name}" };
        var editor = window.FindControl<PriceActionPatternBuilderCanvas>("PatternBuilderCanvas")!;
        editor.PatternStorage = _patternStore;
        editor.MarketChart = MarketChart;
        Guid id = pattern.Sequence.Id;
        editor.OpenLocal(pattern, edited =>
        {
            if (_current == null || !_current.IsLocalPattern(id)) return "L'étape ou son pattern local n'existe plus.";
            if (edited.Sequence.Id != id) return "Le pattern local doit garder son identifiant.";
            return ReplaceLocalPattern(edited, $"Pattern local de « {step.Name} » mis à jour.") ? null : "Modification refusée.";
        });
        LocalPatternEditor = editor;
        WindowManager.Open(this, window, ("local-pattern", id));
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
    /// Publishes the local pattern of a step in the library (§123) under new identifiers: the step keeps its own
    /// local pattern, so later local changes never alter the published one.
    /// </summary>
    internal void PublishLocalPattern(Guid stepId, string? name = null)
    {
        if (Busy() || !LocalStep(stepId, out var step, out var pattern)) return;
        name = (name ?? step.Name).Trim();
        var copy = pattern.Duplicate(name);
        try { copy.Save(_patternStore); }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error) || error is System.IO.IOException or UnauthorizedAccessException)
        {
            SetScenarioStatus($"Pattern non enregistré : {error.Message}");
            return;
        }
        LoadPatterns();
        ShowFlow();
        SetScenarioStatus($"Pattern « {name} » enregistré dans la bibliothèque. L'étape garde sa copie locale.");
    }

    /// <summary>
    /// Defines the construction as a pattern (§16–17): exactly one step, holding a local pattern, with no other
    /// condition, no reference to another step and no position. Nothing is removed to make it compatible: what
    /// prevents it is listed. The pattern is published in the library under the construction's name and the
    /// identifier of the local pattern, so that defining it again updates the same entry.
    /// </summary>
    internal IReadOnlyList<string> DefineAsPattern()
    {
        if (_current == null || Busy()) return ["Aucune construction."];
        var problems = new List<string>();
        if (_current.Steps.Length != 1) problems.Add("Un pattern est un seul groupe de bougies : gardez une seule étape.");
        var step = _current.Steps.FirstOrDefault();
        PatternDocument? pattern = null;
        if (step == null || step.PatternId is not Guid id || !_current.IsLocalPattern(id) || !Resolved.TryGetValue(id, out pattern))
            problems.Add("L'étape doit porter un pattern local (menu de l'étape : « Rendre le pattern local »).");
        else
        {
            if (!step.Validation.IsEmpty || !step.Invalidation.IsEmpty)
                problems.Add("Les conditions de stratégie de l'étape n'appartiennent pas au pattern : déplacez-les dans le pattern local.");
            if (step.Timeframe != null || step.PatternTimeframe != null)
                problems.Add("Un pattern n'a pas de timeframe : il est choisi par l'indicateur.");
        }
        if (_current.Position != null) problems.Add("Un pattern n'a pas de position : retirez le déclencheur ou définissez une stratégie.");
        if (string.IsNullOrWhiteSpace(_current.Name)) problems.Add("Nommez la construction.");
        if (problems.Count > 0 || pattern == null)
        {
            SetStatus("Définition comme pattern impossible : " + string.Join(" ", problems));
            return problems;
        }
        var published = pattern with { Name = _current.Name.Trim() };
        try
        {
            published.Save(_patternStore);
            Change(_current.WithLocalPattern(published) with { Construction = StrategyConstructionKind.Pattern });
        }
        catch (Exception error) when (PatternDefinitionStore.IsDefinitionError(error) || error is System.IO.IOException or UnauthorizedAccessException)
        {
            SetStatus($"Pattern non enregistré : {error.Message}");
            return [error.Message];
        }
        LoadPatterns();
        RefreshList();
        ShowFlow();
        SetStatus($"Construction définie comme pattern « {published.Name} » et enregistrée dans la bibliothèque (indicateur disponible). " +
            "Elle peut encore être prolongée en stratégie sans modifier ce pattern.");
        return [];
    }

    /// <summary>
    /// Defines the construction as a strategy (§16–18): the steps, the local patterns and the trigger are kept.
    /// The full diagnostic must be empty; a strategy without position stays a detection usable as an indicator.
    /// A pattern already published is never overwritten: later local changes stay in the strategy.
    /// </summary>
    internal IReadOnlyList<string> DefineAsStrategy()
    {
        if (_current == null || Busy()) return ["Aucune construction."];
        var problems = _current.Diagnose(_patterns, _presets, Frames).Select(d => d.Message).ToArray();
        if (problems.Length > 0)
        {
            SetStatus("Définition comme stratégie impossible : " + string.Join(" ", problems));
            return problems;
        }
        bool wasPattern = _current.Kind == StrategyConstructionKind.Pattern;
        var document = _current with { Construction = StrategyConstructionKind.Strategy };
        if (wasPattern && document.Steps.FirstOrDefault() is { PatternId: Guid published } first && document.IsLocalPattern(published) &&
            Resolved.TryGetValue(published, out var pattern))
        {
            // The published pattern keeps its identifier; the strategy continues with its own copy.
            var copy = pattern.Duplicate(pattern.Name);
            document = Retarget(document, first.Id, published, copy.Sequence.Id).WithLocalPattern(copy).WithoutUnusedLocalPatterns();
        }
        Change(document);
        RefreshList();
        ShowFlow();
        SetStatus(_current!.Position == null
            ? "Construction définie comme stratégie de détection (sans position) : utilisable comme indicateur."
            : "Construction définie comme stratégie.");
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
        {
            yield return Item("Modifier le pattern local… (conditions, presets, rectangles)", () => EditLocalPattern(stepId), _step == null);
            yield return Item("Enregistrer comme pattern de la bibliothèque", () => PublishLocalPattern(stepId), _step == null);
        }
        else
            yield return Item("Rendre le pattern local (prolonger sans modifier l'original)", () => MakePatternLocal(stepId),
                step.PatternId is Guid p && _patterns.ContainsKey(p) && _step == null);
    }

    /// <summary>Items of the candle menu that change a local pattern's definition (direction, historical candles).</summary>
    private IEnumerable<object> LocalCandleItems(Guid stepId, int barsAgo)
    {
        if (!LocalStep(stepId, out _, out var pattern)) yield break;
        var candle = pattern.Sequence.Candles.FirstOrDefault(c => c.BarsAgo == barsAgo);
        if (candle == null) yield break;
        var n = pattern.Sequence.Candles.Single(c => c.BarsAgo == 0).Id;
        yield return new Separator();
        // The Pattern Builder's own candle menu, on the same windows.
        if (barsAgo == 0) yield return Item("Nombre de bougies précédentes…", () => OpenPreviousCandleCount(stepId), _step == null);
        yield return Item("Paramètres", () => OpenCandleSettings(stepId, candle.Id), _step == null);
        yield return Item("Ajouter une comparaison…", () => OpenLocalConditions(stepId, candle.Id, true), _step == null);
        yield return Item($"Conditions du pattern ({pattern.Conditions.Comparisons().Count()})", () => OpenLocalConditions(stepId, n, false),
            _step == null);
        yield return new MenuItem
        {
            Header = "Direction",
            ItemsSource = new[]
            {
                (CandleDirectionConstraint.Both, "Both (bleue)"),
                (CandleDirectionConstraint.Bullish, "Bullish (verte)"),
                (CandleDirectionConstraint.Bearish, "Bearish (rouge)")
            }.Select(d => Item((candle.Direction == d.Item1 ? "✓ " : "") + d.Item2, () => SetCandleDirection(stepId, barsAgo, d.Item1))).ToArray()
        };
        yield return Item("Ajouter une bougie historique au pattern", () => ResizeLocalPattern(stepId, pattern.Sequence.PreviousCandleCount + 1));
        yield return Item($"Retirer N-{pattern.Sequence.PreviousCandleCount} du pattern",
            () => ResizeLocalPattern(stepId, pattern.Sequence.PreviousCandleCount - 1), pattern.Sequence.PreviousCandleCount > 0);
        yield return Item("Ouvrir dans Price Action Studio… (rectangles, lignes, presets)", () => EditLocalPattern(stepId), _step == null);
    }
}
