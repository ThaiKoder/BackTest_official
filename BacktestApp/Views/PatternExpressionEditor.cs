using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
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
/// The text is read by <see cref="PatternExpressionSyntax"/> into the existing <see cref="PatternTerm"/>
/// tree; values are computed by <see cref="PatternPreviewEvaluator"/>. The component does not save:
/// its owner decides what to do with <see cref="Result"/>.
/// </summary>
internal sealed class PatternExpressionEditor : UserControl
{
    private static readonly FontFamily Monospace = new("Cascadia Mono, Consolas, Menlo, monospace");

    private readonly TextBox _text;
    private readonly TextBlock _highlight;
    private readonly TextBlock _diagnostic;
    private readonly TextBlock _value;
    private readonly TextBlock _selection;
    private readonly NumericUpDown _candles;
    private readonly ComboBox _anchor;
    private readonly Popup _completionPopup;
    private readonly ListBox _completionList;
    private readonly CandleSequencePreview _valueSequence;
    private PatternPresetLibrary _library;
    private PatternExpressionSyntax _syntax;
    private (int Start, int End) _caret;
    private Guid? _owner;
    private string _ownerName = "";
    private bool _inserting;

    internal PatternExpressionEditor(PatternPresetLibrary library, CandleSequencePreview valueSequence)
    {
        _library = library;
        _syntax = new PatternExpressionSyntax(library);
        _valueSequence = valueSequence;

        _text = new TextBox
        {
            Name = "ExpressionText",
            FontFamily = Monospace,
            FontSize = 14,
            AcceptsReturn = false,
            TextWrapping = TextWrapping.NoWrap,
            Watermark = "Ex. (Avg * 2 + 5) * 6 + N-1.Low",
            IsUndoEnabled = true
        };
        _highlight = new TextBlock { FontFamily = Monospace, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 0) };
        _diagnostic = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 0, 0) };
        _value = new TextBlock { Classes = { "popup-hint" }, Margin = new Thickness(2, 2, 0, 0) };

        _completionList = new ListBox
        {
            MaxHeight = 220,
            MinWidth = 240,
            ItemTemplate = new FuncDataTemplate<PatternExpressionCompletion>((item, _) => new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = item?.Label, FontFamily = Monospace },
                    new TextBlock { Text = item?.Detail, Classes = { "popup-hint" } }
                }
            })
        };
        _completionList.PointerReleased += (_, _) => AcceptCompletion();
        _completionPopup = new Popup
        {
            PlacementTarget = _text,
            Placement = PlacementMode.Bottom,
            IsLightDismissEnabled = true,
            Child = new Border
            {
                Background = new SolidColorBrush(ChartPalette.Surface),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(2),
                Child = _completionList
            }
        };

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
    internal TextBox TextBox => _text;

    /// <summary>Raised after each edit, with the new reading of the text.</summary>
    internal event Action<PatternExpressionParseResult>? Edited;

    /// <summary>Library commands requested from a gallery tile (Modifier, Dupliquer, Restaurer, Supprimer).</summary>
    internal event Action<string, PatternGalleryItem>? CommandRequested;

    internal string Text => _text.Text ?? "";

    internal PatternExpressionParseResult Result { get; private set; } = new(null, null);

    internal string? Diagnostic => _diagnostic.Text;

    internal IReadOnlyList<PatternExpressionCompletion> Completions =>
        _completionList.ItemsSource as IReadOnlyList<PatternExpressionCompletion> ?? [];

    internal bool IsCompletionOpen => _completionPopup.IsOpen;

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
        _text.Text = text;
        _caret = (text.Length, text.Length);
        _text.CaretIndex = text.Length;
        Analyze();
    }

    /// <summary>Loads a term in its textual form.</summary>
    internal void Load(PatternTerm term) => Load(_syntax.Format(term));

    internal void RefreshLibrary(PatternPresetLibrary library, params Guid[] changed)
    {
        _library = library;
        _syntax = new PatternExpressionSyntax(library);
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
                _text,
                _highlight,
                _diagnostic,
                _value,
                toolbar,
                _completionPopup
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
        // TextChanged is raised later by the dispatcher: the reading must follow the text at once.
        _text.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) Analyze();
        };
        // Suggestions follow the keyboard only: graphical insertions never open them.
        _text.AddHandler(TextInputEvent, (_, _) =>
        {
            if (!_inserting) UpdateCompletion();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        _text.AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key is Key.Back or Key.Delete && _completionPopup.IsOpen) UpdateCompletion();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        // The field loses its selection with the focus: keep the last caret for graphical insertions.
        _text.PropertyChanged += (_, e) =>
        {
            if (_text.IsFocused && (e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty ||
                                    e.Property == TextBox.CaretIndexProperty))
                _caret = (Math.Min(_text.SelectionStart, _text.SelectionEnd), Math.Max(_text.SelectionStart, _text.SelectionEnd));
        };
        _text.AddHandler(KeyDownEvent, OnTextKeyDown, RoutingStrategies.Tunnel);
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
    internal void Insert(string text) => Insert(text, text.Length);

    private void Insert(string text, int caretInInsert)
    {
        string current = Text;
        int start = Math.Clamp(_caret.Start, 0, current.Length);
        int end = Math.Clamp(_caret.End, start, current.Length);
        _text.Focus();
        _text.SelectionStart = start;
        _text.SelectionEnd = end;
        // Same path as typing: the text box records the change for undo and redo.
        _inserting = true;
        try { _text.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Text = text }); }
        finally { _inserting = false; }
        int caret = start + caretInInsert;
        _text.SelectionStart = _text.SelectionEnd = _text.CaretIndex = caret;
        _caret = (caret, caret);
        _completionPopup.IsOpen = false;
    }

    private void InsertOperator(string symbol)
    {
        string before = Text[..Math.Clamp(_caret.Start, 0, Text.Length)];
        string prefix = before.Length == 0 || before.EndsWith(' ') || before.EndsWith('(') ? "" : " ";
        Insert(prefix + symbol + " ");
    }

    private void InsertFunction(string name, int arity)
    {
        string selected = Text[Math.Clamp(_caret.Start, 0, Text.Length)..Math.Clamp(_caret.End, 0, Text.Length)];
        string text = $"{name}({selected}{(arity == 2 && selected.Length > 0 ? ", " : "")})";
        // Without selection the caret goes inside the call; otherwise to the second argument or after it.
        int caret = selected.Length == 0 ? name.Length + 1 : arity == 2 ? text.Length - 1 : text.Length;
        Insert(text, caret);
    }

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

    // ----- Completion -------------------------------------------------------------------------

    private void UpdateCompletion()
    {
        var items = _syntax.Complete(Text, _text.CaretIndex);
        _completionList.ItemsSource = items;
        _completionList.SelectedIndex = items.Count > 0 ? 0 : -1;
        _completionPopup.IsOpen = items.Count > 0;
    }

    internal void AcceptCompletion()
    {
        if (_completionList.SelectedItem is not PatternExpressionCompletion completion) return;
        _caret = (completion.Start, completion.Start + completion.Length);
        Insert(completion.Insert);
    }

    private void OnTextKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            UpdateCompletion();
            e.Handled = true;
            return;
        }
        if (!_completionPopup.IsOpen) return;
        int count = _completionList.ItemCount;
        switch (e.Key)
        {
            case Key.Down:
                _completionList.SelectedIndex = (_completionList.SelectedIndex + 1) % count;
                _completionList.ScrollIntoView(_completionList.SelectedIndex);
                e.Handled = true;
                break;
            case Key.Up:
                _completionList.SelectedIndex = (_completionList.SelectedIndex - 1 + count) % count;
                _completionList.ScrollIntoView(_completionList.SelectedIndex);
                e.Handled = true;
                break;
            case Key.Enter or Key.Tab:
                AcceptCompletion();
                e.Handled = true;
                break;
            case Key.Escape:
                _completionPopup.IsOpen = false;
                e.Handled = true;
                break;
        }
    }

    // ----- Analysis ---------------------------------------------------------------------------

    private void Analyze()
    {
        string text = Text;
        Result = _syntax.Parse(text);
        Highlight(text, Result.Diagnostic);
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
        _diagnostic.Text = valid ? "Expression valide" : problem;
        _diagnostic.Classes.Set("popup-error", !valid);
        _diagnostic.Classes.Set("popup-hint", valid);
        _value.Text = valid ? "Valeur sur N · " + ValueLabel(new PatternPreviewEvaluator(_valueSequence, _library).Number(Result.Term!, 0)) : "";
        Edited?.Invoke(Result);
    }

    // Display only: the value keeps its full decimal precision in the engine.
    private static string ValueLabel(PatternResult<decimal> result) =>
        result.Value is decimal value ? value.ToString("0.######", System.Globalization.CultureInfo.CurrentCulture) : result.Label;

    /// <summary>Validation message of the current text, null when it can be saved.</summary>
    internal string? Problem => _diagnostic.Classes.Contains("popup-error") ? _diagnostic.Text : null;

    // Coloured copy of the text: the field itself stays a plain, fully editable text box.
    private void Highlight(string text, PatternExpressionDiagnostic? diagnostic)
    {
        var inlines = new InlineCollection();
        int position = 0;
        void Plain(int end)
        {
            if (end > position) inlines.Add(new Run(text[position..end]) { Foreground = new SolidColorBrush(ChartPalette.Text) });
            position = Math.Max(position, end);
        }
        foreach (var token in _syntax.Tokenize(text))
        {
            Plain(token.Start);
            var run = new Run(token.Text) { Foreground = new SolidColorBrush(Color(token.Kind)) };
            if (token.Kind is PatternExpressionTokenKind.Preset or PatternExpressionTokenKind.Function) run.FontWeight = FontWeight.SemiBold;
            bool error = token.Kind is PatternExpressionTokenKind.Unknown or PatternExpressionTokenKind.Error ||
                         diagnostic is { Length: > 0 } d && token.Start < d.Start + d.Length && token.End > d.Start;
            if (error)
            {
                run.Foreground = new SolidColorBrush(ChartPalette.Negative);
                run.TextDecorations = TextDecorations.Underline;
            }
            inlines.Add(run);
            position = token.End;
        }
        Plain(text.Length);
        if (diagnostic is { Length: 0 } && text.Length > 0)
            inlines.Add(new Run(" ▮") { Foreground = new SolidColorBrush(ChartPalette.Negative) });
        _highlight.Inlines = inlines;
        _highlight.IsVisible = text.Length > 0;
    }

    private static Color Color(PatternExpressionTokenKind kind) => kind switch
    {
        PatternExpressionTokenKind.Number or PatternExpressionTokenKind.Percent => ChartPalette.Positive,
        PatternExpressionTokenKind.Anchor or PatternExpressionTokenKind.Price or PatternExpressionTokenKind.Tracking =>
            ChartPalette.AnnotationAccent,
        PatternExpressionTokenKind.Preset or PatternExpressionTokenKind.Function => ChartPalette.OnAccent,
        PatternExpressionTokenKind.Parameter => ChartPalette.Positive,
        _ => ChartPalette.Text
    };
}
