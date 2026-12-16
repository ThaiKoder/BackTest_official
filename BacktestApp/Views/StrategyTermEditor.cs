using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// What an expression of a step may refer to, with the readable names of patterns,
/// drawings and steps, and the dataset's base interval that decides which timeframes a
/// source may use (null when no dataset is open: every timeframe is offered and checked
/// at launch).
/// </summary>
internal sealed record StrategyEditorScope(
    PatternPresetLibrary Presets,
    IReadOnlyDictionary<Guid, PatternDocument> Patterns,
    IReadOnlyList<StrategyStepInfo> EarlierSteps,
    int? BaseSeconds = null)
{
    internal StrategyReferenceScope References => new(Patterns, EarlierSteps);

    internal static string DrawingLabel(PatternDocument pattern, Guid drawingId)
    {
        int index = pattern.Rectangles.Select(d => d.Id).ToList().IndexOf(drawingId);
        return index < 0 ? throw new KeyNotFoundException()
            : $"{(pattern.Rectangles[index].Options.IsLine ? "Ligne" : "Rectangle")} {index + 1}";
    }

    /// <summary>Names a preset, pattern, drawing or step; unknown identifiers raise <see cref="KeyNotFoundException"/>.</summary>
    internal string Name(Guid id)
    {
        if (Patterns.TryGetValue(id, out var pattern)) return pattern.Name;
        if (EarlierSteps.FirstOrDefault(s => s.Id == id) is { } step) return step.Name;
        foreach (var candidate in Patterns.Values)
            if (candidate.Rectangles.Any(d => d.Id == id)) return DrawingLabel(candidate, id);
        return Presets.Items.FirstOrDefault(p => p.Id == id)?.Name ?? throw new KeyNotFoundException();
    }
}

/// <summary>
/// Recursive editor of a <see cref="StrategyTerm"/>, built like <see cref="PatternTermEditor"/>.
/// Price expressions are edited by the existing <see cref="PatternTermEditor"/> itself
/// (OHLC, presets, percentages, N − x, operations); this editor only adds the strategy
/// sources: time with an explicit zone, instrument, pattern objects and steps. Price
/// and candle-time sources, and latest-occurrence references, have their own timeframe
/// selector; the first entry inherits the timeframe of the step.
/// </summary>
internal sealed class StrategyTermEditor(StrategyEditorScope scope)
{
    private sealed record Choice<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly Choice<StrategyTermKind>[] Kinds =
    [
        new(StrategyTermKind.Price, "Prix (éditeur Price Action)"),
        new(StrategyTermKind.Constant, "Nombre"),
        new(StrategyTermKind.Add, "Addition +"),
        new(StrategyTermKind.Subtract, "Soustraction −"),
        new(StrategyTermKind.Multiply, "Multiplication ×"),
        new(StrategyTermKind.Divide, "Division ÷"),
        new(StrategyTermKind.Minimum, "Minimum"),
        new(StrategyTermKind.Maximum, "Maximum"),
        new(StrategyTermKind.Absolute, "Valeur absolue"),
        new(StrategyTermKind.Negate, "Opposé"),
        new(StrategyTermKind.TickSize, "Taille du tick"),
        new(StrategyTermKind.TickValue, "Valeur du tick"),
        new(StrategyTermKind.PointValue, "Valeur du point"),
        new(StrategyTermKind.CurrentTime, "Temps simulé actuel"),
        new(StrategyTermKind.OpenTime, "Ouverture de N − x"),
        new(StrategyTermKind.CloseTime, "Clôture de N − x"),
        new(StrategyTermKind.TimeOfDayOf, "Heure de la journée de…"),
        new(StrategyTermKind.HourOf, "Heure (0-23) de…"),
        new(StrategyTermKind.MinuteOf, "Minute de…"),
        new(StrategyTermKind.SecondOf, "Seconde de…"),
        new(StrategyTermKind.DayOf, "Jour du mois de…"),
        new(StrategyTermKind.DayOfWeekOf, "Jour de la semaine de…"),
        new(StrategyTermKind.DateOf, "Date de…"),
        new(StrategyTermKind.TimeOfDayConstant, "Heure fixe"),
        new(StrategyTermKind.DurationConstant, "Durée"),
        new(StrategyTermKind.TimestampConstant, "Date et heure fixes"),
        new(StrategyTermKind.DateConstant, "Date fixe"),
        new(StrategyTermKind.DayOfWeekConstant, "Jour de la semaine fixe"),
        new(StrategyTermKind.ObjectField, "Occurrence ou dessin de pattern"),
        new(StrategyTermKind.LinePriceAt, "Prix d'une ligne à un instant"),
        new(StrategyTermKind.OccurrencePrice, "Prix à la bougie d'une occurrence"),
        new(StrategyTermKind.StepValidatedAt, "Instant de validation d'une étape")
    ];

    private static readonly Choice<long>[] DurationUnits =
    [
        new(1_000_000_000L, "secondes"), new(60_000_000_000L, "minutes"),
        new(3_600_000_000_000L, "heures"), new(StrategyValue.NanosecondsPerDay, "jours")
    ];

    private static readonly Choice<DayOfWeek>[] Days = Enum.GetValues<DayOfWeek>()
        .OrderBy(StrategyValue.IsoDay)
        .Select(d => new Choice<DayOfWeek>(d, CultureInfo.GetCultureInfo("fr-FR").DateTimeFormat.GetDayName(d)))
        .ToArray();

    private static readonly Choice<StrategyObjectField>[] OccurrenceFields =
        [new(StrategyObjectField.BarTime, "Instant de N"), new(StrategyObjectField.DetectedAt, "Instant de disponibilité")];

    private static readonly Choice<StrategyObjectField>[] RectangleFields =
    [
        new(StrategyObjectField.Top, "Haut"), new(StrategyObjectField.Bottom, "Bas"),
        new(StrategyObjectField.InitialTop, "Haut initial"), new(StrategyObjectField.InitialBottom, "Bas initial"),
        new(StrategyObjectField.Midpoint, "Milieu"), new(StrategyObjectField.Height, "Hauteur"),
        new(StrategyObjectField.HeightTicks, "Hauteur en ticks"), new(StrategyObjectField.Start, "Début"),
        new(StrategyObjectField.End, "Fin"), new(StrategyObjectField.Duration, "Durée"),
        new(StrategyObjectField.MidTime, "Milieu temporel")
    ];

    private static readonly Choice<StrategyObjectField>[] LineFields =
    [
        new(StrategyObjectField.Price1, "Prix 1"), new(StrategyObjectField.Price2, "Prix 2"),
        new(StrategyObjectField.Time1, "Temps 1"), new(StrategyObjectField.Time2, "Temps 2"),
        new(StrategyObjectField.MinPrice, "Prix minimum"), new(StrategyObjectField.MaxPrice, "Prix maximum"),
        new(StrategyObjectField.PriceChange, "Variation"), new(StrategyObjectField.Slope, "Pente (prix/minute)"),
        new(StrategyObjectField.Duration, "Durée")
    ];

    private static readonly Choice<StrategyLineExtension>[] Extensions =
    [
        new(StrategyLineExtension.None, "Sans prolongement"), new(StrategyLineExtension.Backward, "Prolongée en arrière"),
        new(StrategyLineExtension.Forward, "Prolongée en avant"), new(StrategyLineExtension.Both, "Prolongée des deux côtés")
    ];

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    private static T Select<T>(ComboBox box) where T : notnull =>
        box.SelectedItem is Choice<T> choice ? choice.Value : throw new InvalidOperationException("Sélection incomplète.");

    /// <summary>Formula box that received the focus last; the scenario chart inserts the characteristics it picks there.</summary>
    internal static TextBox? ActiveFormula { get; private set; }

    /// <summary>Inserts <paramref name="text"/> at the caret of a formula box, or in place of its selection.</summary>
    internal static void Insert(TextBox box, string text)
    {
        string current = box.Text ?? "";
        int start = Math.Clamp(Math.Min(box.SelectionStart, box.SelectionEnd), 0, current.Length);
        int end = Math.Clamp(Math.Max(box.SelectionStart, box.SelectionEnd), 0, current.Length);
        box.Text = current[..start] + text + current[end..];
        box.CaretIndex = start + text.Length;
        box.SelectionStart = box.SelectionEnd = box.CaretIndex;
    }

    /// <summary>
    /// Price expression edited both as a formula, with the syntax of the mathematical preset editor
    /// (<see cref="PatternExpressionSyntax"/>: <c>(Avg * 2 + 5) * 6 + N-1.Low</c>), and as the existing
    /// tree of <see cref="PatternTermEditor"/>. A valid formula rebuilds the tree; an invalid one stays in the
    /// box with its diagnostic and never changes the tree; « ↻ » rewrites the formula from the tree.
    /// </summary>
    private Func<bool, PatternTerm> AddPrice(Panel parent, PatternTerm initial, Action<Func<bool, PatternTerm>> replaced)
    {
        var syntax = new PatternExpressionSyntax(scope.Presets);
        var tree = new StackPanel();
        var formula = new TextBox
        {
            Name = "StrategyFormulaInput", MinWidth = 320, Margin = new Thickness(0, 2),
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
            Watermark = "Formule, ex. N-1.Low - 2 * 0.25 ou Body > …", Text = syntax.Format(initial)
        };
        var diagnostic = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        Func<bool, PatternTerm> reader = new PatternTermEditor(scope.Presets).AddTerm(tree, initial, Guid.Empty);
        bool syncing = false;
        formula.GotFocus += (_, _) => ActiveFormula = formula;
        formula.TextChanged += (_, _) =>
        {
            if (syncing) return;
            var parsed = syntax.Parse(formula.Text ?? "");
            if (parsed.Term is { } term)
            {
                diagnostic.Text = "Formule valide : l'arbre ci-dessous est à jour.";
                diagnostic.Foreground = Brushes.Gray;
                tree.Children.Clear();
                reader = new PatternTermEditor(scope.Presets).AddTerm(tree, term, Guid.Empty);
                replaced(v => reader(v));
            }
            else
            {
                diagnostic.Text = $"Brouillon conservé, arbre inchangé : {parsed.Diagnostic?.Message}";
                diagnostic.Foreground = Brushes.IndianRed;
            }
        };
        var refresh = new Button { Content = "↻", Margin = new Thickness(3, 0) };
        ToolTip.SetTip(refresh, "Réécrire la formule depuis l'arbre");
        refresh.Click += (_, _) =>
        {
            try
            {
                syncing = true;
                formula.Text = syntax.Format(reader(false));
                diagnostic.Text = "";
            }
            catch (InvalidOperationException error) { diagnostic.Text = error.Message; }
            finally { syncing = false; }
        };
        parent.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            Children = { Label("Formule"), formula, refresh }
        });
        parent.Children.Add(diagnostic);
        parent.Children.Add(tree);
        return v => reader(v);
    }

    /// <summary>
    /// Adds the editor of <paramref name="initial"/> to <paramref name="parent"/> and returns its reader.
    /// The reader throws <see cref="InvalidOperationException"/> on incomplete input when asked to validate.
    /// </summary>
    internal Func<bool, StrategyTerm> AddTerm(Panel parent, StrategyTerm initial)
    {
        var kind = new ComboBox
        {
            ItemsSource = Kinds, SelectedItem = Kinds.FirstOrDefault(k => k.Value == initial.Kind) ?? Kinds[0], MinWidth = 220
        };
        var options = new WrapPanel { Orientation = Orientation.Horizontal };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 3) };
        row.Children.Add(kind);
        row.Children.Add(options);
        parent.Children.Add(row);
        var children = new StackPanel { Margin = new Thickness(24, 0, 0, 0) };
        parent.Children.Add(children);

        var number = new NumericUpDown { Value = initial.Number, Width = 150, Margin = new Thickness(3, 0) };
        var text = new TextBox { Width = 170, Margin = new Thickness(3, 0) };
        var zone = new ComboBox
        {
            ItemsSource = StrategyTime.SupportedZones, SelectedItem = initial.Zone, PlaceholderText = "Fuseau (obligatoire)",
            MinWidth = 170, Margin = new Thickness(3, 0)
        };
        var unit = new ComboBox { ItemsSource = DurationUnits, SelectedIndex = 1, Margin = new Thickness(3, 0) };
        var day = new ComboBox
        {
            ItemsSource = Days, SelectedItem = Days.FirstOrDefault(d => d.Value == initial.Day) ?? Days[0], Margin = new Thickness(3, 0)
        };
        var offset = new NumericUpDown { Minimum = 0, Maximum = 10_000, Value = initial.Offset, Width = 110, Margin = new Thickness(3, 0) };
        var back = new NumericUpDown { Minimum = 0, Maximum = 10_000, Value = initial.Occurrence?.Back ?? 0, Width = 110 };
        var live = new CheckBox { Content = "État actuel (sinon capturé)", IsChecked = initial.Live, Margin = new Thickness(3, 0) };
        var extension = new ComboBox
        {
            ItemsSource = Extensions, SelectedItem = Extensions.First(e => e.Value == initial.Extension), Margin = new Thickness(3, 0)
        };
        var steps = scope.EarlierSteps.Select((s, i) => new Choice<Guid>(s.Id, $"Étape {i + 1} · {s.Name}")).ToArray();
        var step = new ComboBox
        {
            ItemsSource = steps, PlaceholderText = steps.Length == 0 ? "Aucune étape précédente" : "Choisir l'étape",
            SelectedItem = steps.FirstOrDefault(s => s.Value == initial.Occurrence?.StepId), Margin = new Thickness(3, 0)
        };

        // Occurrence: latest occurrence of a saved pattern, or the occurrence retained by an earlier step.
        var references = scope.Patterns.Values.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new Choice<StrategyOccurrenceReference>(new(p.Sequence.Id), $"{p.Name} · occurrence récente"))
            .Concat(scope.EarlierSteps.Select((s, i) => (s, i)).Where(x => x.s.PatternId is Guid id && scope.Patterns.ContainsKey(id))
                .Select(x => new Choice<StrategyOccurrenceReference>(StrategyTerm.FromStep(x.s.Id, x.s.PatternId!.Value),
                    $"Étape {x.i + 1} · {x.s.Name} · occurrence retenue ({scope.Patterns[x.s.PatternId!.Value].Name})")))
            .ToArray();
        var reference = new ComboBox
        {
            ItemsSource = references, PlaceholderText = references.Length == 0 ? "Aucun pattern enregistré" : "Choisir l'occurrence",
            MinWidth = 240, Margin = new Thickness(3, 0),
            SelectedItem = references.FirstOrDefault(r => initial.Occurrence is { } o &&
                r.Value.Selector == o.Selector && r.Value.PatternId == o.PatternId && r.Value.StepId == o.StepId)
        };
        var sourceFrame = TimeframeSelector.Create("TermTimeframeInput", initial.Timeframe, "Timeframe de l'étape", scope.BaseSeconds);
        var referenceFrame = TimeframeSelector.Create("ReferenceTimeframeInput", initial.Occurrence?.Timeframe,
            "Timeframe de l'étape", scope.BaseSeconds);
        var drawing = new ComboBox { MinWidth = 150, PlaceholderText = "Choisir le dessin", Margin = new Thickness(3, 0) };
        var field = new ComboBox { MinWidth = 150, PlaceholderText = "Choisir la caractéristique", Margin = new Thickness(3, 0) };
        var backRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { Label("rang depuis la plus récente"), back } };

        PatternDocument? Pattern() => reference.SelectedItem is Choice<StrategyOccurrenceReference> r &&
            scope.Patterns.TryGetValue(r.Value.PatternId, out var p) ? p : null;

        Guid? wantedDrawing = initial.DrawingId;
        StrategyObjectField wantedField = initial.Field;
        void RefreshDrawings(bool linesOnly)
        {
            var pattern = Pattern();
            var items = new List<Choice<Guid?>>();
            if (!linesOnly) items.Add(new(null, "(l'occurrence)"));
            if (pattern != null)
                items.AddRange(pattern.Rectangles.Where(d => !linesOnly || d.Options.IsLine)
                    .Select(d => new Choice<Guid?>(d.Id, StrategyEditorScope.DrawingLabel(pattern, d.Id))));
            drawing.ItemsSource = items;
            drawing.SelectedItem = items.FirstOrDefault(i => i.Value == wantedDrawing) ?? (linesOnly ? null : items[0]);
            backRow.IsVisible = referenceFrame.IsVisible = reference.SelectedItem is Choice<StrategyOccurrenceReference>
            { Value.Selector: StrategyOccurrenceSelector.Latest };
        }
        void RefreshFields()
        {
            var pattern = Pattern();
            var selected = drawing.SelectedItem as Choice<Guid?>;
            var shape = selected?.Value is Guid id ? pattern?.Rectangles.FirstOrDefault(d => d.Id == id) : null;
            var items = shape == null ? OccurrenceFields : shape.Options.IsLine ? LineFields : RectangleFields;
            field.ItemsSource = items;
            field.SelectedItem = items.FirstOrDefault(i => i.Value == wantedField) ?? items[0];
        }
        reference.SelectionChanged += (_, _) =>
        {
            RefreshDrawings(Select<StrategyTermKind>(kind) == StrategyTermKind.LinePriceAt);
            RefreshFields();
        };
        drawing.SelectionChanged += (_, _) =>
        {
            if (drawing.SelectedItem is Choice<Guid?> d) wantedDrawing = d.Value;
            RefreshFields();
        };
        field.SelectionChanged += (_, _) =>
        {
            if (field.SelectedItem is Choice<StrategyObjectField> f) wantedField = f.Value;
        };

        // Initial texts of the constants, shown in their explicit zone.
        switch (initial.Kind)
        {
            case StrategyTermKind.TimestampConstant:
                zone.SelectedItem = StrategyTime.Utc;
                text.Text = StrategyTime.FormatUtc(initial.Nanoseconds).Replace(" UTC", "");
                break;
            case StrategyTermKind.TimeOfDayConstant:
                text.Text = StrategyTime.FormatTimeOfDay(initial.Nanoseconds);
                break;
            case StrategyTermKind.DateConstant:
                text.Text = initial.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                break;
            case StrategyTermKind.DurationConstant:
                var best = DurationUnits.Reverse().FirstOrDefault(u => initial.Nanoseconds % u.Value == 0) ?? DurationUnits[0];
                unit.SelectedItem = best;
                number.Value = (decimal)initial.Nanoseconds / best.Value;
                break;
        }

        Func<bool, StrategyTerm>? left = null, right = null;
        Func<bool, PatternTerm>? price = null;
        StrategyTermKind? previous = null;
        StrategyTerm Read(Func<bool, StrategyTerm>? reader, StrategyTerm fallback)
        {
            try { return reader?.Invoke(false) ?? fallback; }
            catch (InvalidOperationException) { return fallback; }
        }

        void Refresh()
        {
            var selected = Select<StrategyTermKind>(kind);
            options.Children.Clear();
            switch (selected)
            {
                case StrategyTermKind.Constant: options.Children.Add(number); break;
                case StrategyTermKind.DurationConstant: options.Children.Add(number); options.Children.Add(unit); break;
                case StrategyTermKind.TimestampConstant:
                    text.Watermark = "aaaa-mm-jj hh:mm[:ss]";
                    options.Children.Add(text); options.Children.Add(Label("dans le fuseau")); options.Children.Add(zone);
                    break;
                case StrategyTermKind.TimeOfDayConstant:
                    text.Watermark = "hh:mm[:ss]";
                    options.Children.Add(text); options.Children.Add(zone);
                    break;
                case StrategyTermKind.DateConstant:
                    text.Watermark = "aaaa-mm-jj";
                    options.Children.Add(text); options.Children.Add(zone);
                    break;
                case StrategyTermKind.DayOfWeekConstant: options.Children.Add(day); break;
                case StrategyTermKind.Price:
                    options.Children.Add(Label("en")); options.Children.Add(sourceFrame);
                    break;
                case StrategyTermKind.OpenTime or StrategyTermKind.CloseTime:
                    options.Children.Add(Label("N −")); options.Children.Add(offset);
                    options.Children.Add(Label("en")); options.Children.Add(sourceFrame);
                    break;
                case StrategyTermKind.ObjectField:
                    options.Children.Add(reference); options.Children.Add(backRow); options.Children.Add(referenceFrame);
                    options.Children.Add(drawing);
                    options.Children.Add(field); options.Children.Add(live);
                    break;
                case StrategyTermKind.LinePriceAt:
                    options.Children.Add(reference); options.Children.Add(backRow); options.Children.Add(referenceFrame);
                    options.Children.Add(drawing); options.Children.Add(extension); options.Children.Add(live);
                    break;
                case StrategyTermKind.OccurrencePrice:
                    options.Children.Add(reference); options.Children.Add(backRow); options.Children.Add(referenceFrame);
                    break;
                case StrategyTermKind.StepValidatedAt: options.Children.Add(step); break;
            }
            if (StrategyTerm.IsCalendarReading(selected)) options.Children.Add(zone);
            if (selected is StrategyTermKind.ObjectField or StrategyTermKind.LinePriceAt or StrategyTermKind.OccurrencePrice)
            {
                RefreshDrawings(selected == StrategyTermKind.LinePriceAt);
                RefreshFields();
            }

            // Sub-expressions are rebuilt only when their structure changes, keeping what was typed.
            bool usesPrice = selected is StrategyTermKind.Price or StrategyTermKind.OccurrencePrice;
            int arity = StrategyTerm.Arity(selected);
            if (previous is { } old && StrategyTerm.Arity(old) == arity &&
                (old is StrategyTermKind.Price or StrategyTermKind.OccurrencePrice) == usesPrice &&
                (old == StrategyTermKind.LinePriceAt) == (selected == StrategyTermKind.LinePriceAt) &&
                !StrategyTerm.IsCalendarReading(old) == !StrategyTerm.IsCalendarReading(selected))
            {
                previous = selected;
                return;
            }
            var first = Read(left, initial.Left ?? StrategyTerm.Of(new PatternTerm(PatternTermKind.Close)));
            var second = Read(right, initial.Right ?? StrategyTerm.Of(new PatternTerm(PatternTermKind.Open)));
            PatternTerm currentPrice;
            try { currentPrice = price?.Invoke(false) ?? initial.Price ?? new PatternTerm(PatternTermKind.Close); }
            catch (InvalidOperationException) { currentPrice = new PatternTerm(PatternTermKind.Close); }
            children.Children.Clear();
            price = null;
            left = right = null;
            if (usesPrice) price = AddPrice(children, currentPrice, value => price = value);
            else if (selected == StrategyTermKind.LinePriceAt || StrategyTerm.IsCalendarReading(selected))
            {
                children.Children.Add(Label(selected == StrategyTermKind.LinePriceAt ? "À l'instant :" : "De l'instant :"));
                left = AddTerm(children, first.Kind is StrategyTermKind.CurrentTime or StrategyTermKind.OpenTime or
                    StrategyTermKind.CloseTime or StrategyTermKind.TimestampConstant ? first : StrategyTerm.CloseOf());
            }
            else if (arity > 0)
            {
                left = AddTerm(children, first);
                if (arity == 2) right = AddTerm(children, second);
            }
            previous = selected;
        }
        Refresh();
        kind.SelectionChanged += (_, _) => Refresh();

        return validate =>
        {
            var selected = Select<StrategyTermKind>(kind);
            string? Zone()
            {
                if (zone.SelectedItem is string z) return z;
                if (validate) throw new InvalidOperationException("Choisissez explicitement le fuseau horaire.");
                return StrategyTime.Utc;
            }
            T Parse<T>(Func<string, T> parse, T fallback, string expected)
            {
                try { return parse((text.Text ?? "").Trim()); }
                catch (FormatException) when (!validate) { return fallback; }
                catch (FormatException) { throw new InvalidOperationException($"Format attendu : {expected}."); }
            }
            StrategyOccurrenceReference Reference()
            {
                if (reference.SelectedItem is not Choice<StrategyOccurrenceReference> r)
                    return validate ? throw new InvalidOperationException("Choisissez l'occurrence.") : new(Guid.Empty);
                return r.Value.Selector == StrategyOccurrenceSelector.Latest
                    ? r.Value with { Back = (int)(back.Value ?? 0), Timeframe = TimeframeSelector.Value(referenceFrame) }
                    : r.Value;
            }
            Guid Drawing()
            {
                if (drawing.SelectedItem is Choice<Guid?> { Value: Guid id }) return id;
                return validate ? throw new InvalidOperationException("Choisissez le dessin.") : Guid.Empty;
            }
            var invariant = CultureInfo.InvariantCulture;
            switch (selected)
            {
                case StrategyTermKind.Price:
                    return StrategyTerm.Of(price!(validate)).In(TimeframeSelector.Value(sourceFrame));
                case StrategyTermKind.Constant:
                    return StrategyTerm.Const(number.Value ?? (validate ? throw new InvalidOperationException("Renseignez le nombre.") : 0));
                case StrategyTermKind.DurationConstant:
                {
                    decimal amount = number.Value ?? (validate ? throw new InvalidOperationException("Renseignez la durée.") : 0);
                    decimal nanoseconds = amount * Select<long>(unit);
                    if (validate && decimal.Truncate(nanoseconds) != nanoseconds)
                        throw new InvalidOperationException("Durée plus fine que la nanoseconde.");
                    return new(StrategyTermKind.DurationConstant, Nanoseconds: (long)decimal.Truncate(nanoseconds));
                }
                case StrategyTermKind.TimestampConstant:
                {
                    string z = Zone()!;
                    var local = Parse(s => DateTime.ParseExact(s, ["yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss"], invariant,
                        DateTimeStyles.None), DateTime.UnixEpoch, "aaaa-mm-jj hh:mm");
                    try { return new(StrategyTermKind.TimestampConstant, Nanoseconds: StrategyTime.FromLocal(local, z)); }
                    catch (InvalidOperationException) when (!validate) { return new(StrategyTermKind.TimestampConstant); }
                }
                case StrategyTermKind.TimeOfDayConstant:
                {
                    var time = Parse(s => TimeSpan.ParseExact(s, [@"hh\:mm", @"hh\:mm\:ss", @"h\:mm"], invariant),
                        TimeSpan.Zero, "hh:mm");
                    if (validate && time >= TimeSpan.FromDays(1)) throw new InvalidOperationException("Heure hors de la journée.");
                    return StrategyTerm.Clock(time.Hours, time.Minutes, Zone()!, time.Seconds);
                }
                case StrategyTermKind.DateConstant:
                    return StrategyTerm.OnDate(Parse(s => DateOnly.ParseExact(s, "yyyy-MM-dd", invariant),
                        new DateOnly(1970, 1, 1), "aaaa-mm-jj"), Zone()!);
                case StrategyTermKind.DayOfWeekConstant:
                    return StrategyTerm.On(Select<DayOfWeek>(day));
                case StrategyTermKind.OpenTime:
                    return StrategyTerm.OpenOf((int)(offset.Value ?? 0)).In(TimeframeSelector.Value(sourceFrame));
                case StrategyTermKind.CloseTime:
                    return StrategyTerm.CloseOf((int)(offset.Value ?? 0)).In(TimeframeSelector.Value(sourceFrame));
                case StrategyTermKind.ObjectField:
                {
                    var occurrence = Reference();
                    var target = drawing.SelectedItem as Choice<Guid?>;
                    var member = field.SelectedItem is Choice<StrategyObjectField> f ? f.Value
                        : validate ? throw new InvalidOperationException("Choisissez la caractéristique.") : StrategyObjectField.BarTime;
                    return target?.Value is Guid id
                        ? StrategyTerm.Object(occurrence, id, member, live.IsChecked == true)
                        : StrategyTerm.OccurrenceField(occurrence, member);
                }
                case StrategyTermKind.LinePriceAt:
                    return StrategyTerm.LineAt(Reference(), Drawing(), left!(validate), live.IsChecked == true,
                        Select<StrategyLineExtension>(extension));
                case StrategyTermKind.OccurrencePrice:
                    return StrategyTerm.AtOccurrence(Reference(), price!(validate));
                case StrategyTermKind.StepValidatedAt:
                    return step.SelectedItem is Choice<Guid> s ? StrategyTerm.StepTime(s.Value)
                        : validate ? throw new InvalidOperationException("Choisissez l'étape.") : StrategyTerm.StepTime(Guid.Empty);
            }
            if (StrategyTerm.IsCalendarReading(selected)) return StrategyTerm.Read(selected, left!(validate), Zone()!);
            int arity = StrategyTerm.Arity(selected);
            return arity switch
            {
                1 => StrategyTerm.Unary(selected, left!(validate)),
                2 => StrategyTerm.Binary(selected, left!(validate), right!(validate)),
                _ => new StrategyTerm(selected)
            };
        };
    }
}
