using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Hybrid editor of one mathematical expression: free text like a spreadsheet formula, an operator
/// toolbar, an illustrative candle chart and the preset gallery. Every graphical choice is inserted at
/// the caret (or replaces the selection) through the text box's own input path, so undo keeps working.
/// The field itself is the shared <see cref="ExpressionTextEditor"/> (also used by the Indicator Preset editor).
/// The text is read by <see cref="PatternExpressionSyntax"/> into the existing <see cref="PatternTerm"/>
/// tree; values are computed by <see cref="PatternPreviewEvaluator"/>. The component does not save:
/// its owner decides what to do with <see cref="Result"/>.
/// </summary>
internal sealed class PatternExpressionEditor : UserControl
{
    private readonly ExpressionTextEditor _field;
    private readonly TextBlock _value;
    private readonly TextBlock _selection;
    private readonly NumericUpDown _candles;
    private readonly ComboBox _anchor;
    private readonly CandleSequencePreview _valueSequence;
    private PatternPresetLibrary _library;
    private PatternExpressionSyntax _syntax;
    private Guid? _owner;
    private string _ownerName = "";

    internal PatternExpressionEditor(PatternPresetLibrary library, CandleSequencePreview valueSequence)
    {
        _library = library;
        _syntax = new PatternExpressionSyntax(library);
        _valueSequence = valueSequence;

        _field = new ExpressionTextEditor(_syntax, multiline: false, "Ex. (Avg * 2 + 5) * 6 + N-1.Low");
        _value = new TextBlock { Classes = { "popup-hint" }, Margin = new Thickness(2, 2, 0, 0) };

        Chart = new PatternExpressionChart(library);
        Gallery = new PatternPresetGallery(library);
        _candles = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 1000,
            Increment = 1,
            FormatString = "0",
            Value = Chart.PreviousCandles,
            Width = 120,
            Focusable = true
        };
        _anchor = new ComboBox { ItemsSource = new[] { "Ancre N (pattern)", "Ancre E (entrée du preset)" }, SelectedIndex = 0 };
        _selection = new TextBlock { Classes = { "popup-hint" }, VerticalAlignment = VerticalAlignment.Center };

        Content = Layout();
        Wire();
        Load("");
    }

    internal PatternExpressionChart Chart { get; }
    internal PatternPresetGallery Gallery { get; }
    internal TextBox TextBox => _field.TextBox;

    /// <summary>Raised after each edit, with the new reading of the text.</summary>
    internal event Action<PatternExpressionParseResult>? Edited;

    /// <summary>Library commands requested from a gallery tile (Modifier, Dupliquer, Restaurer, Supprimer).</summary>
    internal event Action<string, PatternGalleryItem>? CommandRequested;

    internal string Text => _field.Text;

    internal PatternExpressionParseResult Result { get; private set; } = new(null, null);

    internal string? Diagnostic => _field.Diagnostic;

    internal IReadOnlyList<PatternExpressionCompletion> Completions => _field.Completions;

    internal bool IsCompletionOpen => _field.IsCompletionOpen;

    /// <summary>Preset whose definition is edited: it cannot reference itself or its consumers.</summary>
    internal void SetOwner(Guid? id, string name)
    {
        _owner = id;
        _ownerName = name;
        Gallery.SetCurrent(id, name);
        Analyze();
    }

    /// <summary>Replaces the text and places the caret at its end.</summary>
    internal void Load(string text)
    {
        _field.Load(text);
        Analyze();
    }

    /// <summary>Loads a term in its textual form.</summary>
    internal void Load(PatternTerm term) => Load(_syntax.Format(term));

    internal void RefreshLibrary(PatternPresetLibrary library, params Guid[] changed)
    {
        _library = library;
        _syntax = new PatternExpressionSyntax(library);
        _field.Language = _syntax;
        Chart.Refresh(library);
        Gallery.Refresh(library, changed);
        Gallery.SetCurrent(_owner, _ownerName);
        Analyze();
    }

    // ----- Layout -----------------------------------------------------------------------------

    private Control Layout()
    {
        var toolbar = new WrapPanel { Margin = new Thickness(0, 8, 0, 4) };
        void Tool(string label, string tip, Action action)
        {
            var button = new Button
            {
                Content = label,
                MinWidth = 34,
                Margin = new Thickness(0, 0, 4, 4),
                Focusable = false,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) => action();
            toolbar.Children.Add(button);
        }
        Tool("+", "Addition", () => InsertOperator("+"));
        Tool("−", "Soustraction (insère -)", () => InsertOperator("-"));
        Tool("×", "Multiplication (insère *)", () => InsertOperator("*"));
        Tool("÷", "Division (insère /)", () => InsertOperator("/"));
        Tool("(", "Parenthèse ouvrante", () => Insert("("));
        Tool(")", "Parenthèse fermante", () => Insert(")"));
        Tool("%", "Pourcentage : 30% vaut 0,30", () => Insert("%"));
        Tool("abs", "Valeur absolue : abs(x)", () => InsertFunction("abs", 1));
        Tool("sign", "Signe : sign(x) vaut -1, 0 ou 1", () => InsertFunction("sign", 1));
        Tool("min", "Minimum : min(a, b)", () => InsertFunction("min", 2));
        Tool("max", "Maximum : max(a, b)", () => InsertFunction("max", 2));
        Tool("avg", "Moyenne sur une période : avg(x, période)", () => InsertFunction("avg", 2));
        Tool("param", "Paramètre nommé avec sa valeur par défaut", () => Insert("param(period, 14)"));

        var expression = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "Expression", Classes = { "popup-hint" }, Margin = new Thickness(0, 0, 0, 4) },
                _field,
                _value,
                toolbar
            }
        };

        var clear = new Button { Content = "Désélectionner", Focusable = false };
        clear.Click += (_, _) => Chart.SelectBar(null);
        var chartHeader = new WrapPanel
        {
            Children =
            {
                new TextBlock { Text = "Bougies précédentes", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) },
                WithMargin(_candles),
                WithMargin(_anchor),
                WithMargin(clear),
                _selection
            }
        };
        var chart = new DockPanel
        {
            Children =
            {
                Docked(chartHeader, Avalonia.Controls.Dock.Top),
                Docked(new TextBlock
                {
                    Text = "Cliquez une bougie pour la sélectionner, puis un point ou une mesure pour insérer sa référence.",
                    Classes = { "popup-hint" },
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0)
                }, Avalonia.Controls.Dock.Bottom),
                new ScrollViewer
                {
                    Content = Chart,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
                }
            }
        };

        var split = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("3*,8,2*"),
            Margin = new Thickness(0, 8, 0, 0)
        };
        split.ColumnDefinitions[0].MinWidth = 260;
        split.ColumnDefinitions[2].MinWidth = PatternPresetGallery.TileWidth + 24;
        var splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(splitter, 1);
        var library = new DockPanel
        {
            Children =
            {
                Docked(new TextBlock { Text = "Bibliothèque · clic : insérer · clic droit : modifier", Classes = { "popup-hint" }, Margin = new Thickness(0, 0, 0, 6) },
                    Avalonia.Controls.Dock.Top),
                Gallery
            }
        };
        Grid.SetColumn(library, 2);
        split.Children.Add(chart);
        split.Children.Add(splitter);
        split.Children.Add(library);

        var root = new DockPanel();
        root.Children.Add(Docked(expression, Avalonia.Controls.Dock.Top));
        root.Children.Add(split);
        return root;
    }

    private static Control WithMargin(Control control)
    {
        control.Margin = new Thickness(0, 0, 8, 6);
        return control;
    }

    private static Control Docked(Control control, Avalonia.Controls.Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    private void Wire()
    {
        _field.TextEdited += _ => Analyze();
        Chart.ReferencePicked += Insert;
        Chart.SelectionChanged += UpdateSelectionText;
        Gallery.ItemInvoked += InsertItem;
        Gallery.CommandRequested += (command, item) => CommandRequested?.Invoke(command, item);
        _candles.ValueChanged += (_, _) =>
        {
            if (_candles.Value is decimal count) Chart.PreviousCandles = (int)count;
        };
        _anchor.SelectionChanged += (_, _) =>
        {
            Chart.AnchorAtN = _anchor.SelectedIndex == 0;
            UpdateSelectionText();
        };
        UpdateSelectionText();
    }

    // ----- Insertion --------------------------------------------------------------------------

    /// <summary>
    /// Inserts <paramref name="text"/> at the caret, replacing the selected text if any, then gives the
    /// focus back to the field with the caret after the insertion.
    /// </summary>
    internal void Insert(string text) => _field.Insert(text);

    private void InsertOperator(string symbol) => _field.InsertOperator(symbol);

    private void InsertFunction(string name, int arity) => _field.InsertFunction(name, arity);

    /// <summary>
    /// Inserts a gallery item. With a selected candle, a price or a preset that reads the candle it is
    /// applied to is shifted to that candle (<c>N-2.Body</c>); a preset anchored on N keeps its own context.
    /// </summary>
    internal void InsertItem(PatternGalleryItem item)
    {
        string token = PatternExpressionSyntax.Token(item.IsPrice ? item.Expression.Kind : PatternTermKind.Preset, item.Name);
        bool relative = item.IsPrice || item.Expression.Nodes().Any(t =>
            t.Kind is PatternTermKind.Open or PatternTermKind.High or PatternTermKind.Low or PatternTermKind.Close
                or PatternTermKind.Preset && !t.FromN);
        Insert(Chart.SelectedBar is int bar && relative ? Chart.Reference(bar, token) : token);
    }

    private void UpdateSelectionText() =>
        _selection.Text = Chart.SelectedBar is int bar
            ? $"Bougie sélectionnée : {Chart.Label(bar)}"
            : "Aucune bougie sélectionnée : les presets s'insèrent sans décalage";

    internal void AcceptCompletion() => _field.AcceptCompletion();

    // ----- Analysis ---------------------------------------------------------------------------

    private void Analyze()
    {
        string text = Text;
        Result = _syntax.Parse(text);
        string? problem = Result.Diagnostic?.Message;
        if (Result.Term is { } term)
        {
            try
            {
                // Existing validation of the library: references, cycles, periods, rectangle levels.
                _library.ValidateTerms(_owner, _ownerName.Length == 0 ? "ce preset" : _ownerName, term);
            }
            catch (InvalidOperationException exception)
            {
                problem = exception.Message;
            }
            int deepest = term.Nodes().Where(t => t.Kind is PatternTermKind.Open or PatternTermKind.High
                or PatternTermKind.Low or PatternTermKind.Close or PatternTermKind.Preset).Select(t => t.Offset).DefaultIfEmpty(0).Max();
            Chart.EnsureVisible(deepest);
        }
        bool valid = Result.Term != null && problem == null;
        _field.ShowValidation(valid, problem, "Expression valide", Result.Diagnostic);
        _value.Text = valid ? "Valeur sur N · " + ValueLabel(new PatternPreviewEvaluator(_valueSequence, _library).Number(Result.Term!, 0)) : "";
        Edited?.Invoke(Result);
    }

    // Display only: the value keeps its full decimal precision in the engine.
    private static string ValueLabel(PatternResult<decimal> result) =>
        result.Value is decimal value ? value.ToString("0.######", System.Globalization.CultureInfo.CurrentCulture) : result.Label;

    /// <summary>Validation message of the current text, null when it can be saved.</summary>
    internal string? Problem => _field.Problem;
}
