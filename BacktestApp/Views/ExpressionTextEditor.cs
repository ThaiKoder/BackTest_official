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
using System;
using System.Collections.Generic;

namespace BacktestApp.Views;

/// <summary>
/// Formula field shared by the Math Preset and Indicator Preset editors: a plain, fully editable text box
/// (single line or multiline), a coloured copy of the text, the validation line and the completion popup.
/// The language (<see cref="IExpressionLanguage"/>) gives the tokens and suggestions; the owner reads the
/// text, validates it and reports the result with <see cref="ShowValidation"/>. Graphical insertions go
/// through the text box's own input path so undo and redo keep working.
/// </summary>
internal sealed class ExpressionTextEditor : UserControl
{
    internal static readonly FontFamily Monospace = new("Cascadia Mono, Consolas, Menlo, monospace");

    private readonly TextBox _text;
    private readonly TextBlock _highlight;
    private readonly TextBlock _diagnostic;
    private readonly Popup _completionPopup;
    private readonly ListBox _completionList;
    private (int Start, int End) _caret;
    private bool _inserting;

    internal ExpressionTextEditor(IExpressionLanguage language, bool multiline, string watermark, string name = "ExpressionText")
    {
        Language = language;
        _text = new TextBox
        {
            Name = name,
            FontFamily = Monospace,
            FontSize = 14,
            AcceptsReturn = multiline,
            AcceptsTab = false,
            TextWrapping = TextWrapping.NoWrap,
            Watermark = watermark,
            IsUndoEnabled = true,
            MinHeight = multiline ? 120 : 0
        };
        if (multiline) ScrollViewer.SetVerticalScrollBarVisibility(_text, ScrollBarVisibility.Auto);
        _highlight = new TextBlock { FontFamily = Monospace, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 0) };
        _diagnostic = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 0, 0) };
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
        Content = new StackPanel { Children = { _text, _highlight, _diagnostic, _completionPopup } };
        Wire();
    }

    internal IExpressionLanguage Language { get; set; }

    internal TextBox TextBox => _text;

    internal string Text => _text.Text ?? "";

    /// <summary>Raised synchronously after each change of the text.</summary>
    internal event Action<string>? TextEdited;

    internal string? Diagnostic => _diagnostic.Text;

    /// <summary>Validation message shown under the field, null when the text is valid.</summary>
    internal string? Problem => _diagnostic.Classes.Contains("popup-error") ? _diagnostic.Text : null;

    internal IReadOnlyList<PatternExpressionCompletion> Completions =>
        _completionList.ItemsSource as IReadOnlyList<PatternExpressionCompletion> ?? [];

    internal bool IsCompletionOpen => _completionPopup.IsOpen;

    /// <summary>Last caret or selection of the field, kept while the focus is elsewhere.</summary>
    internal (int Start, int End) Caret => _caret;

    /// <summary>Replaces the text and places the caret at its end.</summary>
    internal void Load(string text)
    {
        _text.Text = text;
        _caret = (text.Length, text.Length);
        _text.CaretIndex = text.Length;
    }

    /// <summary>Shows the validation of the current text and colours it, the span of the error underlined.</summary>
    internal void ShowValidation(bool valid, string? problem, string validText, PatternExpressionDiagnostic? error)
    {
        Highlight(Text, error);
        _diagnostic.Text = valid ? validText : problem;
        _diagnostic.Classes.Set("popup-error", !valid);
        _diagnostic.Classes.Set("popup-hint", valid);
    }

    private void Wire()
    {
        // TextChanged is raised later by the dispatcher: the reading must follow the text at once.
        _text.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) TextEdited?.Invoke(Text);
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
    }

    // ----- Insertion --------------------------------------------------------------------------

    /// <summary>
    /// Inserts <paramref name="text"/> at the caret, replacing the selected text if any, then gives the
    /// focus back to the field with the caret after the insertion.
    /// </summary>
    internal void Insert(string text) => Insert(text, text.Length);

    internal void Insert(string text, int caretInInsert)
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

    internal void InsertOperator(string symbol)
    {
        string before = Text[..Math.Clamp(_caret.Start, 0, Text.Length)];
        string prefix = before.Length == 0 || before.EndsWith(' ') || before.EndsWith('(') || before.EndsWith('\n') ? "" : " ";
        Insert(prefix + symbol + " ");
    }

    /// <summary>Inserts a call around the selection; without selection the caret goes inside the parentheses.</summary>
    internal void InsertFunction(string name, int arity)
    {
        string selected = Text[Math.Clamp(_caret.Start, 0, Text.Length)..Math.Clamp(_caret.End, 0, Text.Length)];
        string text = $"{name}({selected}{(arity >= 2 && selected.Length > 0 ? ", " : "")})";
        int caret = selected.Length == 0 ? name.Length + 1 : arity >= 2 ? text.Length - 1 : text.Length;
        Insert(text, caret);
    }

    // ----- Completion -------------------------------------------------------------------------

    internal void UpdateCompletion()
    {
        var items = Language.Complete(Text, _text.CaretIndex);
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

    // ----- Highlighting -----------------------------------------------------------------------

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
        foreach (var token in Language.Tokenize(text))
        {
            Plain(token.Start);
            var run = new Run(token.Text) { Foreground = new SolidColorBrush(TokenColor(token.Kind)) };
            if (token.Kind is PatternExpressionTokenKind.Preset or PatternExpressionTokenKind.Function) run.FontWeight = FontWeight.SemiBold;
            if (token.Kind == PatternExpressionTokenKind.Comment) run.FontStyle = FontStyle.Italic;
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

    internal static Color TokenColor(PatternExpressionTokenKind kind) => kind switch
    {
        PatternExpressionTokenKind.Number or PatternExpressionTokenKind.Percent => ChartPalette.Positive,
        PatternExpressionTokenKind.Anchor or PatternExpressionTokenKind.Price or PatternExpressionTokenKind.Tracking =>
            ChartPalette.AnnotationAccent,
        PatternExpressionTokenKind.Preset or PatternExpressionTokenKind.Function => ChartPalette.OnAccent,
        PatternExpressionTokenKind.Parameter => ChartPalette.Positive,
        PatternExpressionTokenKind.Variable => ChartPalette.Text,
        PatternExpressionTokenKind.Keyword => ChartPalette.AnnotationAccent,
        PatternExpressionTokenKind.Comment => ChartPalette.WithAlpha(0x99, ChartPalette.Text),
        _ => ChartPalette.Text
    };
}
