using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Views;
using BacktestApp.Windowing;
using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace BacktestApp.Controls;

internal sealed partial class PriceActionPatternBuilderCanvas
{
    private RectangleOptions _options = new();
    // Expression and condition editors of the rectangle panel: closed with the panel or when other options load.
    private readonly PopupScope _rectangleEditors = new();

    private PopupHandle? _settings;
    // Sub-editors opened from « Paramètres » are its children, so they stay above it.
    private Avalonia.Visual SettingsOwner => _settings is { IsOpen: true } open ? open.Window : this;

    /// <summary>
    /// « Paramètres » of the hosted drawing: appearance, extensions and invalidations, previewed on the host's chart.
    /// « Appliquer » commits the drawing; any other way of closing restores the values found at opening.
    /// </summary>
    internal void OpenDrawingSettings()
    {
        if (_applyDrawing == null) return;
        if (_settings is { IsOpen: true })
        {
            _settings.Activate();
            return;
        }
        var initial = _options;
        foreach (var section in DrawingSettings.Children.OfType<Expander>()) section.IsExpanded = true;
        var error = Caption("");
        error[!TextBlock.TextProperty] = RectangleHint[!TextBlock.TextProperty];
        var dialog = new PopupWindow
        {
            Title = _options.IsLine ? "Paramètres de la ligne" : "Paramètres du rectangle", Width = 380, Height = 640
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var apply = Command("Appliquer", () => ApplyRectangle_Click(null, new()));
        apply.Name = "ApplyDrawingSettings";
        var cancel = Command("Annuler", dialog.Close);
        cancel.Name = "CancelDrawingSettings";
        actions.Children.Add(apply);
        actions.Children.Add(cancel);
        var footer = new StackPanel { Spacing = 5, Children = { error, actions } };
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        var scroll = new ScrollViewer { Content = DrawingSettings, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        dialog.Content = new DockPanel { Margin = new Thickness(14), Children = { footer, scroll } };
        dialog.Closed += (_, _) =>
        {
            scroll.Content = null; // The sections keep their controls for the next opening.
            if (_applyDrawing == null) return; // Applied or panel closed: nothing to restore.
            LoadOptions(_options with
            {
                Style = initial.Style, Left = initial.Left, Right = initial.Right, Up = initial.Up, Down = initial.Down,
                Invalidations = initial.Invalidations
            });
            DrawRectangles();
        };
        _settings = WindowManager.Open(this, dialog);
    }

    private static TextBlock Caption(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    private static Button Command(string label, Action action)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => action();
        return button;
    }

    private static ComboBox Choice(string[] choices, int index, Action<int> changed)
    {
        var input = new ComboBox { ItemsSource = choices, SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch };
        input.SelectionChanged += (_, _) => { if (input.SelectedIndex >= 0) changed(input.SelectedIndex); };
        return input;
    }

    private static TextBox Entry(string text, Action<string> changed)
    {
        var input = new TextBox { Text = text };
        input.TextChanged += (_, _) =>
        {
            string value = input.Text?.Trim() ?? "";
            if (value == text) return;
            text = value;
            changed(value);
        };
        return input;
    }

    private static int Integer(string text) => int.TryParse(text, out int n) ? n : -1;
    private static decimal Amount(string text) => decimal.TryParse(text.Replace(',', '.'),
        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)
        ? n : decimal.MinValue;

    private void OptionsChanged(RectangleOptions value)
    {
        _options = value;
        DrawRectangles();
    }

    private void LoadOptions(RectangleOptions options)
    {
        _rectangleEditors.CloseAll();
        _options = options;
        WidthModeBox.ItemsSource = new[] { "Deux bornes", "Bougies →", "Bougies ←", "Minutes →",
            "Minutes ←", "Infini →", "Infini ←", "Infini ↔" };
        HeightModeBox.ItemsSource = new[] { "Deux niveaux", "Prix ↑", "Prix ↓", "Ticks ↑", "Ticks ↓",
            "Expression ↑", "Expression ↓", "Infini ↑", "Infini ↓", "Infini ↕" };
        WidthModeBox.SelectedIndex = (int)options.Width;
        HeightModeBox.SelectedIndex = (int)options.Height;
        WidthValue.Text = options.Span == 0 ? "" : options.Span.ToString();
        HeightValue.Text = options.Distance == 0 ? "" : options.Distance.ToString();
        GeometryControls();
        StyleEditor(StyleFields, options.Style, style => OptionsChanged(_options with { Style = style }));
        Extensions();
        InvalidationEditors();
    }

    private void InitializeOptions()
    {
        WidthModeBox.SelectionChanged += (_, _) =>
        {
            if (_loadingRectangle) return;
            _pickStep = 0;
            _options = _options with { Width = (WidthMode)WidthModeBox.SelectedIndex };
            GeometryControls();
            DrawRectangles();
        };
        HeightModeBox.SelectionChanged += (_, _) =>
        {
            if (_loadingRectangle) return;
            _options = _options with { Height = (HeightMode)HeightModeBox.SelectedIndex };
            _options = _options with
            {
                Top = _options.UsesTop ? _options.Top : null,
                Bottom = _options.UsesBottom ? _options.Bottom : null,
                Size = _options.Height is HeightMode.FormulaUp or HeightMode.FormulaDown ? _options.Size : null
            };
            GeometryControls();
            DrawRectangles();
        };
        WidthValue.TextChanged += (_, _) => DrawRectangles();
        HeightValue.TextChanged += (_, _) => DrawRectangles();
    }

    private void GeometryControls()
    {
        bool line = _options.IsLine;
        AnchorMode.IsVisible = !line && _applyDrawing == null;
        LineAnchors.IsVisible = line;
        PickLineLeft.IsEnabled = _options.UsesLeft;
        PickLineRight.IsEnabled = _options.UsesRight;
        PickAnchors.IsVisible = !line || _options.Width == WidthMode.Bounds;
        AnchorInstructions.Text = !line ? "Points à sélectionner sur les bougies" :
            "Cliquez sur un point doré pour choisir l’ancrage ou le prix seul. " +
            (_options.Width == WidthMode.Bounds ? "En deux clics, A fixe le prix et B garde ce prix." :
            "La largeur détermine l’autre borne.");
        if (!line && _applyDrawing != null)
            AnchorInstructions.Text = "Reliez deux niveaux du graphique par glissement ou deux clics, dans le sens de votre choix.";
        if (line && _applyDrawing != null)
            AnchorInstructions.Text = _options.Top != null ? "Prix calculé par expression. Utilisez X de A ou X de B pour déplacer une borne." :
                Sequence.PreviousCandleCount == 0 || _options.Width != WidthMode.Bounds
                    ? "Cliquez sur un niveau pour définir le prix. Ajustez la largeur ci-dessous."
                    : "Glissez ou cliquez deux fois de gauche à droite. A fixe le prix, B fixe la fin de la ligne.";
        HeightModeBox.IsVisible = HeightLabel.IsVisible = !line;
        TopCaption.Text = line ? "Prix commun à A et B" : "Niveau supérieur";
        LeftPosition.IsVisible = _options.UsesLeft;
        RightPosition.IsVisible = _options.UsesRight;
        WidthValue.IsVisible = _options.Width is >= WidthMode.BarsRight and <= WidthMode.MinutesLeft;
        HeightValue.IsVisible = _options.Height is >= HeightMode.PriceUp and <= HeightMode.TicksDown;
        TopLevelFields.IsVisible = _options.UsesTop && _options.Top == null;
        BottomLevelFields.IsVisible = _options.UsesBottom && _options.Bottom == null;
        FormulaFields.Children.Clear();
        if (_options.UsesTop) Formula(line ? "Prix" : "Haut", _options.Top, f => _options = _options with { Top = f });
        if (_options.UsesBottom) Formula("Bas", _options.Bottom, f => _options = _options with { Bottom = f });
        if (_options.Height is HeightMode.FormulaUp or HeightMode.FormulaDown)
            Formula("Hauteur", _options.Size, f => _options = _options with { Size = f }, true);
    }

    private async Task<PatternTerm?> EditExpression(PatternTerm? initial)
    {
        // One sub-editor at a time: each result rewrites the options rendered when it was opened.
        if (_rectangleEditors.ActivateFirst()) return null;
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(Caption("Entrée = N · Décalage vers le passé"));
        var read = new PatternTermEditor(_presets).AddTerm(body, initial ?? new(PatternTermKind.Close), Guid.Empty);
        var dialog = new PopupWindow<PatternTerm>
        {
            Title = _options.IsLine ? "Prix de la ligne" : "Expression du rectangle", Width = 840, Height = 490,
            Content = new ScrollViewer { Content = body, Margin = new Thickness(14),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        var error = Caption("");
        body.Children.Add(error);
        body.Children.Add(Command("Utiliser cette expression", () =>
        {
            try
            {
                var value = read(true);
                _presets.ValidateTerms(null, "", value);
                dialog.CloseWith(value);
            }
            catch (InvalidOperationException ex) { error.Text = ex.Message; }
        }));
        body.Children.Add(Command("Annuler", () => dialog.Close()));
        return await _rectangleEditors.Add(WindowManager.Open(SettingsOwner, dialog)).Result;
    }

    private async Task<PatternRule?> EditRule(PatternRule? rule, bool tracking)
    {
        if (_rectangleEditors.ActivateFirst()) return null;
        var editor = new PatternRuleWindow(_presets, Sequence, Sequence.Candles[^1].Id,
            rule ?? PatternRule.Group([]), rule == null, tracking, true, _options.IsLine);
        return await _rectangleEditors.Add(WindowManager.Open(SettingsOwner, editor)).Result;
    }

    private string Describe(PatternTerm term) => term.Describe(id =>
        _presets.Items.FirstOrDefault(p => p.Id == id)?.Name ?? "Preset absent");

    private void Formula(string label, RectangleFormula? formula, Action<RectangleFormula?> assign, bool required = false)
    {
        void Update(RectangleFormula? value)
        {
            assign(value);
            GeometryControls();
            DrawRectangles();
        }
        var panel = FormulaFields.Children;
        panel.Add(Command(label + (formula == null ? " · Expression…" : " · Sinon…"), async () =>
        {
            if (await EditExpression(formula?.Otherwise) is { } term)
                Update(new(term, formula?.Cases ?? []));
        }));
        if (formula == null) return;
        panel.Add(Caption("Par défaut · " + Describe(formula.Otherwise)));
        if (!required) panel.Add(Command("Revenir à la bougie", () => Update(null)));
        if (!formula.Cases.IsEmpty) panel.Add(Caption("Première condition vraie, de haut en bas"));
        for (int n = 0; n < formula.Cases.Length; n++)
        {
            int index = n;
            var branch = formula.Cases[n];
            void Replace(RectangleBranch b) => Update(formula with { Cases = formula.Cases.SetItem(index, b) });
            panel.Add(Command($"Si {n + 1} · Condition…", async () =>
            {
                if (await EditRule(branch.Condition, false) is { } test) Replace(branch with { Condition = test });
            }));
            panel.Add(Caption("Alors · " + Describe(branch.Value)));
            panel.Add(Command("Modifier la valeur…", async () =>
            {
                if (await EditExpression(branch.Value) is { } value) Replace(branch with { Value = value });
            }));
            panel.Add(Command("Retirer ce cas", () => Update(formula with { Cases = formula.Cases.RemoveAt(index) })));
        }
        panel.Add(Command("+ Condition pour " + label, async () =>
        {
            if (await EditRule(null, false) is { } condition && await EditExpression(null) is { } term)
                Update(formula with { Cases = formula.Cases.Add(new(condition, term)) });
        }));
    }

    private void StyleEditor(StackPanel panel, RectangleStyle style, Action<RectangleStyle> changed)
    {
        panel.Children.Clear();
        void Set(RectangleStyle value) { style = value; changed(value); }
        void Toggle(string text, bool initial, Action<bool> set)
        {
            var box = new CheckBox { Content = text, IsChecked = initial };
            box.Click += (_, _) => set(box.IsChecked == true);
            panel.Children.Add(box);
        }
        void Field(string text, string value, Action<string> set)
        {
            panel.Children.Add(Caption(text));
            panel.Children.Add(Entry(value, set));
        }
        if (!_options.IsLine)
        {
            Toggle("Remplissage", style.ShowFill, b => Set(style with { ShowFill = b }));
            Field("Couleur du fond · #RRGGBB", style.Fill, s => Set(style with { Fill = s }));
            Field("Opacité du fond (%)", style.FillOpacity.ToString(), s => Set(style with { FillOpacity = Integer(s) }));
        }
        Toggle(_options.IsLine ? "Ligne visible" : "Bordures", style.ShowBorder, b => Set(style with { ShowBorder = b }));
        Field("Couleur du trait · #RRGGBB", style.Border, s => Set(style with { Border = s }));
        Field("Opacité du trait (%)", style.BorderOpacity.ToString(), s => Set(style with { BorderOpacity = Integer(s) }));
        Field("Épaisseur", style.Thickness.ToString(), s => Set(style with { Thickness = Amount(s) }));
        panel.Children.Add(Choice(["Continu", "Tirets", "Pointillés"], (int)style.Stroke,
            i => Set(style with { Stroke = (StrokePattern)i })));
    }

    private void Extensions()
    {
        ExtensionFields.Children.Clear();
        Extension("Gauche", true, _options.Left, e => _options = _options with { Left = e });
        Extension("Droite", true, _options.Right, e => _options = _options with { Right = e });
        if (_options.IsLine) return;
        Extension("Haut", false, _options.Up, e => _options = _options with { Up = e });
        Extension("Bas", false, _options.Down, e => _options = _options with { Down = e });
    }

    private void Extension(string label, bool horizontal, RectangleExtension value, Action<RectangleExtension> assign)
    {
        string[] labels = ["Aucun", "Bougies", "Durée en minutes", "Date UTC", "Minutes depuis N",
            "Infini", "Jusqu’à condition", "Prix", "Ticks", "Expression", "Condition + expression"];
        var modes = Enum.GetValues<ExtensionMode>().Where(m => horizontal ? m <= ExtensionMode.Until :
            m is ExtensionMode.None or ExtensionMode.Open or >= ExtensionMode.Price).ToArray();
        void Set(RectangleExtension e, bool refresh = true)
        {
            value = e;
            assign(e);
            if (refresh) Extensions();
            DrawRectangles();
        }
        var children = ExtensionFields.Children;
        children.Add(Caption(label));
        children.Add(Choice(modes.Select(m => labels[(int)m]).ToArray(), Array.IndexOf(modes, value.Mode),
            i => Set(new(modes[i]))));
        if (value.Mode == ExtensionMode.Date)
        {
            children.Add(Caption("AAAA-MM-JJ HH:mm"));
            children.Add(Entry(value.Date?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? "", s =>
                Set(value with { Date = DateTimeOffset.TryParseExact(s, DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var date) ? date : null }, false)));
        }
        if (value.Mode is ExtensionMode.Price or ExtensionMode.Ticks or ExtensionMode.Minutes or ExtensionMode.Bars or ExtensionMode.Relative)
            children.Add(Entry(value.Amount.ToString(), s => Set(value with { Amount = Amount(s) }, false)));
        if (value.Mode is ExtensionMode.Formula or ExtensionMode.Conditional)
        {
            children.Add(Command("Distance en prix…", async () =>
            {
                if (await EditExpression(value.Expression) is { } term) Set(value with { Expression = term });
            }));
            if (value.Expression != null) children.Add(Caption(Describe(value.Expression)));
        }
        if (value.Mode is ExtensionMode.Conditional or ExtensionMode.Until)
        {
            children.Add(Command(value.Condition == null ? "Définir la condition…" : "Modifier la condition…", async () =>
            {
                if (await EditRule(value.Condition, true) is { } rule) Set(value with { Condition = rule });
            }));
            children.Add(Caption("Aperçu du prolongement actif, avant arrêt."));
        }
    }

    private void InvalidationEditors()
    {
        var fields = InvalidationFields.Children;
        fields.Clear();
        fields.Add(Caption("Après la clôture de N, chaque nouvelle M clôturée pourra déclencher ces actions."));
        for (int n = 0; n < _options.Invalidations.Length; n++)
        {
            int index = n;
            var rule = _options.Invalidations[index];
            void Set(RectangleInvalidation next, bool refresh = true)
            {
                rule = next;
                OptionsChanged(_options with { Invalidations = _options.Invalidations.SetItem(index, next) });
                if (refresh) InvalidationEditors();
            }
            fields.Add(Command($"Condition {n + 1}…", async () =>
            {
                if (await EditRule(rule.Condition, true) is { } test) Set(rule with { Condition = test });
            }));
            void Toggle(string text, bool initial, Action<bool> set)
            {
                var box = new CheckBox { Content = text, IsChecked = initial };
                box.Click += (_, _) => set(box.IsChecked == true);
                fields.Add(box);
            }
            Toggle(_options.IsLine ? "Supprimer la ligne" : "Supprimer le rectangle", rule.Delete, b => Set(b
                ? new(rule.Condition, true, false, false, null)
                : rule with { Delete = false }));
            if (!rule.Delete)
            {
                Toggle("Arrêter horizontalement", rule.StopX, b => Set(rule with { StopX = b }));
                if (!_options.IsLine) Toggle("Arrêter verticalement", rule.StopY, b => Set(rule with { StopY = b }));
                Toggle("Changer l’apparence", rule.NewStyle != null, b => Set(rule with { NewStyle = b ? _options.Style : null }));
                if (rule.NewStyle != null)
                {
                    var panel = new StackPanel { Spacing = 4 };
                    fields.Add(panel);
                    StyleEditor(panel, rule.NewStyle, style => Set(rule with { NewStyle = style }, false));
                }
            }
            fields.Add(Command("Retirer cette condition", () =>
            {
                OptionsChanged(_options with { Invalidations = _options.Invalidations.RemoveAt(index) });
                InvalidationEditors();
            }));
        }
        fields.Add(Command("+ Invalidation…", async () =>
        {
            if (await EditRule(null, true) is { } condition)
            {
                OptionsChanged(_options with { Invalidations = _options.Invalidations.Add(new(condition, true, false, false, null)) });
                InvalidationEditors();
            }
        }));
    }
}
