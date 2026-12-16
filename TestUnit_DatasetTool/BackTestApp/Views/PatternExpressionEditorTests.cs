using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PatternExpressionEditorTests
{
    private static PatternPreset Named(PatternPresetLibrary library, string name) =>
        library.Items.Single(p => p.Name == name);

    private static void Click(Window window, Control control, Point? at = null)
    {
        var point = control.TranslatePoint(at ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, string label)
    {
        window.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static (Window Window, PatternExpressionEditor Editor) Host(PatternPresetLibrary library)
    {
        var editor = new PatternExpressionEditor(library, PatternIllustrationBuilder.Candles(20));
        var window = new Window { Width = 1180, Height = 760, Content = editor };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, editor);
    }

    [AvaloniaFact]
    public void HybridConstruction_KeyboardGalleryAndChart_BuildsTheExpectedPresetFromTheToolbar()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var owner = new Window { Content = builder, Width = 900, Height = 600 };
        try
        {
            owner.Show();
            Dispatcher.UIThread.RunJobs();
            builder.FindControl<Button>("PatternPresetsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<PatternPresetWindow>(Assert.Single(owner.OwnedWindows));
            var editor = window.Editor;
            // Avg is an existing capability: a period-3 average of the body, created through the editor itself.
            Press(window, "Nouveau");
            window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "PresetName").Text = "Avg";
            editor.Load("avg(Body, 3)");
            Press(window, "Enregistrer");
            var avg = Assert.Single(window.GetLogicalDescendants().OfType<PatternPresetGallery>()).VisibleItems
                .Single(i => i.Name == "Avg");

            Press(window, "Nouveau");
            var name = window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "PresetName");
            name.Focus();
            window.KeyTextInput("opMath");
            editor.TextBox.Focus();
            window.KeyTextInput("(");
            editor.Gallery.Search = "Avg";
            Dispatcher.UIThread.RunJobs();
            Click(window, editor.Gallery.Tile("Avg"));
            editor.Gallery.Search = "";
            editor.TextBox.Focus();
            window.KeyTextInput(" * 2 + 5) * 6 + ");
            Click(window, editor.Chart, editor.Chart.CandlePoint(1));
            Assert.Equal(1, editor.Chart.SelectedBar);
            Assert.Equal("(Avg * 2 + 5) * 6 + ", editor.Text);
            var low = editor.Chart.Targets.Single(t => t.BarsAgo == 1 && t.Names.SequenceEqual(new[] { "Low" }));
            Click(window, editor.Chart, editor.Chart.TargetPoint(low));

            Assert.Equal("(Avg * 2 + 5) * 6 + N-1.Low", editor.Text);
            Assert.Null(editor.Problem);
            Press(window, "Enregistrer");

            var saved = Assert.IsType<PatternPresetWindow>(Assert.Single(owner.OwnedWindows)).Edited;
            Assert.Equal("opMath", saved.Name);
            // Parentheses required by precedence are structure, not Group nodes.
            PatternTerm average = new(Preset, Reference: avg.PresetId);
            Assert.Equal(new PatternTerm(Add,
                new(Multiply, new(Add, new(Multiply, average, new(Constant, Value: 2)), new(Constant, Value: 5)),
                    new(Constant, Value: 6)),
                new(Low, FromN: true, Offset: 1)), saved.Expression);
            Assert.Contains(editor.Gallery.VisibleItems, i => i.Name == "opMath" && i.PresetId == saved.Id);
            Assert.Equal("(Avg * 2 + 5) * 6 + N-1.Low", editor.Text);
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void Insert_AtCaretOrOverSelection_KeepsTheRestAndSupportsUndo()
    {
        var (window, editor) = Host(new PatternPresetLibrary());
        try
        {
            editor.Load("(Body * 2 + 5) * 6 +");
            editor.TextBox.Focus();
            editor.TextBox.CaretIndex = 1;
            Dispatcher.UIThread.RunJobs();
            editor.Insert("N-1.");
            Assert.Equal("(N-1.Body * 2 + 5) * 6 +", editor.Text);
            Assert.Equal(5, editor.TextBox.CaretIndex);

            editor.TextBox.SelectionStart = 10;
            editor.TextBox.SelectionEnd = 11;
            Dispatcher.UIThread.RunJobs();
            // Clicking the chart moves the focus away; the remembered selection is still replaced.
            window.Focus();
            editor.Insert("Range");
            Assert.Equal("(N-1.Body Range 2 + 5) * 6 +", editor.Text);

            editor.TextBox.Undo();
            Assert.Equal("(N-1.Body * 2 + 5) * 6 +", editor.Text);
            editor.TextBox.Redo();
            Assert.Equal("(N-1.Body Range 2 + 5) * 6 +", editor.Text);

            editor.Load("(Body * 2 + 5) * 6 +");
            editor.Insert(" N-1.Low");
            Assert.Equal("(Body * 2 + 5) * 6 + N-1.Low", editor.Text);
            Assert.Null(editor.Problem);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Toolbar_InsertsOperatorsAndWrapsTheSelectionInFunctions()
    {
        var (window, editor) = Host(new PatternPresetLibrary());
        try
        {
            editor.Load("High");
            Press(window, "×");
            window.KeyTextInput("2");
            Press(window, "−");
            Press(window, "(");
            window.KeyTextInput("Low");
            Press(window, ")");
            Assert.Equal("High * 2 - (Low)", editor.Text);

            editor.Load("Close - Open");
            editor.TextBox.Focus();
            editor.TextBox.SelectAll();
            Dispatcher.UIThread.RunJobs();
            Press(window, "abs");
            Assert.Equal("abs(Close - Open)", editor.Text);
            Press(window, "÷");
            Press(window, "max");
            window.KeyTextInput("1, Range");
            Assert.Equal("abs(Close - Open) / max(1, Range)", editor.Text);
            Assert.Null(editor.Problem);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Chart_EveryCharacteristic_InsertsItsReferenceOnBullishAndBearishCandles()
    {
        var library = new PatternPresetLibrary();
        var (window, editor) = Host(library);
        try
        {
            var chart = editor.Chart;
            chart.PreviousCandles = 5;
            Dispatcher.UIThread.RunJobs();
            var picked = new List<string>();
            chart.ReferencePicked += picked.Add;
            foreach (int bar in new[] { 0, 1, 5 })
            {
                var candle = PatternIllustrationBuilder.Candles(5).Candles.Single(c => c.BarsAgo == bar);
                bool bullish = candle.Close > candle.Open;
                string[] Names(decimal top, decimal bottom, PatternAnnotationKind kind) => chart.Targets
                    .Single(t => t.BarsAgo == bar && t.Annotation.Kind == kind && t.Annotation.Top == top && t.Annotation.Bottom == bottom)
                    .Names.ToArray();
                decimal bodyHigh = Math.Max(candle.Open, candle.Close), bodyLow = Math.Min(candle.Open, candle.Close);
                Assert.Equal(new[] { "High" }, Names(candle.High, candle.High, PatternAnnotationKind.Level));
                Assert.Equal(new[] { "Low" }, Names(candle.Low, candle.Low, PatternAnnotationKind.Level));
                Assert.Equal(new[] { bullish ? "Close" : "Open", "BodyHigh" }, Names(bodyHigh, bodyHigh, PatternAnnotationKind.Level));
                Assert.Equal(new[] { bullish ? "Open" : "Close", "BodyLow" }, Names(bodyLow, bodyLow, PatternAnnotationKind.Level));
                Assert.Equal(new[] { "Midpoint" }, Names((candle.High + candle.Low) / 2, (candle.High + candle.Low) / 2, PatternAnnotationKind.Level));
                Assert.Equal(new[] { "BodyMidpoint" }, Names((candle.Open + candle.Close) / 2, (candle.Open + candle.Close) / 2, PatternAnnotationKind.Level));
                Assert.Equal(new[] { "Range" }, Names(candle.High, candle.Low, PatternAnnotationKind.Measure));
                Assert.Contains("Body", Names(bodyHigh, bodyLow, PatternAnnotationKind.Measure));
                Assert.Equal(new[] { "UpperWick" }, Names(candle.High, bodyHigh, PatternAnnotationKind.Measure));
                Assert.Equal(new[] { "LowerWick" }, Names(bodyLow, candle.Low, PatternAnnotationKind.Measure));

                foreach (var target in chart.Targets.Where(t => t.BarsAgo == bar && t.Names.Count == 1))
                {
                    picked.Clear();
                    Click(window, chart, chart.TargetPoint(target));
                    string prefix = bar == 0 ? "N." : $"N-{bar}.";
                    Assert.Equal(prefix + target.Names[0], Assert.Single(picked));
                    Assert.Equal(bar, chart.SelectedBar);
                }
                // A shared body edge asks which characteristic to insert.
                var shared = chart.Targets.First(t => t.BarsAgo == bar && t.Names.Count > 1);
                picked.Clear();
                Click(window, chart, chart.TargetPoint(shared));
                Assert.Empty(picked);
                var menu = Assert.IsType<ContextMenu>(chart.ContextMenu);
                Assert.True(menu.IsOpen);
                var choice = menu.Items.OfType<MenuItem>().Last();
                choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal((bar == 0 ? "N." : $"N-{bar}.") + shared.Names[^1], Assert.Single(picked));
                menu.Close();
            }
            chart.AnchorAtN = false;
            picked.Clear();
            chart.Pick(1, "Low");
            chart.Pick(0, "Body");
            Assert.Equal(new[] { "E-1.Low", "Body" }, picked);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Chart_SelectionAndHistory_FollowClicksAndReferencedCandles()
    {
        var (window, editor) = Host(new PatternPresetLibrary());
        try
        {
            var chart = editor.Chart;
            Assert.Equal(CandleSequencePreview.DefaultPreviousCandleCount, chart.PreviousCandles);
            Assert.Null(chart.SelectedBar);
            Click(window, chart, chart.CandlePoint(3));
            Assert.Equal(3, chart.SelectedBar);
            Click(window, chart, chart.CandlePoint(3));
            Assert.Null(chart.SelectedBar);

            editor.Load("N-12.High - Low");
            Assert.Equal(12, chart.PreviousCandles);
            Assert.Contains(chart.Targets, t => t.BarsAgo == 12 && t.Names.Contains("High"));
            chart.PreviousCandles = 40;
            Assert.Contains(chart.Targets, t => t.BarsAgo == 40);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Gallery_InsertionUsesTheSelectedCandleOnlyForRelativeItems()
    {
        var library = new PatternPresetLibrary();
        var syntax = new PatternExpressionSyntax(library);
        library.Save(new PatternPreset(Guid.NewGuid(), "AverageBody3", syntax.Parse("(N.Body + N-1.Body + N-2.Body) / 3").Term!));
        var (window, editor) = Host(library);
        try
        {
            editor.Gallery.Refresh(library);
            var items = editor.Gallery.VisibleItems.ToDictionary(i => i.Name);
            editor.InsertItem(items["Body"]);
            editor.Insert(" + ");
            editor.Chart.SelectBar(2);
            editor.InsertItem(items["Body"]);
            editor.Insert(" + ");
            editor.InsertItem(items["Low"]);
            editor.Insert(" + ");
            editor.InsertItem(items["AverageBody3"]);
            editor.Insert(" + ");
            editor.InsertItem(items["ATR"]);

            Assert.Equal("Body + N-2.Body + N-2.Low + AverageBody3 + N-2.ATR", editor.Text);
            Assert.Null(editor.Problem);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Gallery_GeneratesThumbnailsFromDefinitionsAndFiltersByName()
    {
        var library = new PatternPresetLibrary();
        var syntax = new PatternExpressionSyntax(library);
        void Add(string name, string text) => library.Save(new PatternPreset(Guid.NewGuid(), name, syntax.Parse(text).Term!));
        Add("AverageBody3", "(N.Body + N-1.Body + N-2.Body) / 3");
        Add("HighestHigh3", "max(N.High, max(N-1.High, N-2.High))");
        Add("Ecart", "N.High - N-2.Low");
        Add("opMath", "(AverageBody3 * 2 + 5) * 6 + N-1.Low");
        Add("Constante", "param(k, 2) * 1.5");
        var (window, editor) = Host(library);
        try
        {
            var gallery = editor.Gallery;
            gallery.Refresh(library);
            var candles = PatternIllustrationBuilder.Candles(20).Candles.ToDictionary(c => c.BarsAgo);
            Assert.Equal(4 + library.Items.Count(), gallery.VisibleItems.Count());
            Assert.Equal(new[] { "Open", "High", "Low", "Close" }, gallery.VisibleItems.Take(4).Select(i => i.Name));

            var high = Assert.Single(gallery.Thumbnail("High").Annotations);
            Assert.Equal((PatternAnnotationKind.Level, candles[0].High), (high.Kind, high.Price));
            var body = Assert.Single(gallery.Thumbnail("Body").Annotations);
            Assert.Equal((PatternAnnotationKind.Measure, Math.Max(candles[0].Open, candles[0].Close), Math.Min(candles[0].Open, candles[0].Close)),
                (body.Kind, body.Top, body.Bottom));
            Assert.Single(gallery.Thumbnail("Body").Candles);
            var midpoint = Assert.Single(gallery.Thumbnail("Midpoint").Annotations);
            var bodyMidpoint = Assert.Single(gallery.Thumbnail("BodyMidpoint").Annotations);
            Assert.NotEqual(midpoint.Price, bodyMidpoint.Price);
            Assert.Equal((candles[0].High + candles[0].Low) / 2, midpoint.Price);

            var average = gallery.Thumbnail("AverageBody3");
            Assert.Equal(3, average.Candles.Count);
            Assert.Equal(new[] { 0, 1, 2 }, average.Annotations.Select(a => a.BarsAgo).OrderBy(b => b));
            Assert.All(average.Annotations, a => Assert.Equal(PatternAnnotationKind.Measure, a.Kind));

            var highest = Assert.Single(gallery.Thumbnail("HighestHigh3").Annotations);
            Assert.True(highest.Wide);
            Assert.Equal(new[] { 0, 1, 2 }.Max(b => candles[b].High), highest.Price);

            var spread = Assert.Single(gallery.Thumbnail("Ecart").Annotations);
            Assert.Equal((candles[0].High, candles[2].Low, 2), (spread.Top, spread.Bottom, spread.Sources!.Count));

            var window14 = gallery.Thumbnail("AverageRange");
            Assert.True(window14.IsCondensed);
            Assert.Equal(14, window14.CandleCount);
            Assert.Equal(15, gallery.Thumbnail("ATR").CandleCount);

            var complex = gallery.Thumbnail("opMath");
            Assert.NotNull(complex.Note);
            Assert.Contains(complex.Annotations, a => a.Kind == PatternAnnotationKind.Level && a.BarsAgo == 1 && a.Price == candles[1].Low);
            Assert.Equal(3, complex.Candles.Count);

            var constant = gallery.Thumbnail("Constante");
            Assert.Empty(constant.Candles);
            Assert.Equal("param(k, 2) * 1.5", constant.Note);

            gallery.Search = "wick";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(new[] { "LowerWick", "LowerWickPercentage", "LowerWickToBodyRatio", "TotalWicks", "UpperWick",
                "UpperWickPercentage", "UpperWickToBodyRatio" }, gallery.VisibleItems.Select(i => i.Name));
            gallery.Search = "";
            Assert.Equal(4 + library.Items.Count(), gallery.VisibleItems.Count());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Gallery_StatesAndRefresh_FollowTheEditedPresetAndItsDependents()
    {
        var library = new PatternPresetLibrary();
        var (window, editor) = Host(library);
        try
        {
            var gallery = editor.Gallery;
            var body = Named(library, "Body");
            editor.SetOwner(body.Id, body.Name);
            Assert.Contains("selected", gallery.Tile("Body").Classes);
            Assert.Contains("circulaire", PatternPresetGallery.Unavailable(gallery.Tile("RelativeBodySize")));
            Assert.Null(PatternPresetGallery.Unavailable(gallery.Tile("Range")));
            var invoked = new List<string>();
            gallery.ItemInvoked += item => invoked.Add(item.Name);
            Click(window, gallery.Tile("RelativeBodySize"));
            Click(window, gallery.Tile("High"));
            Assert.Equal(new[] { "High" }, invoked);

            var range = gallery.Thumbnail("Range");
            var before = gallery.Thumbnail("AverageBody");
            library.Save(body with { Expression = new(Subtract, new(High), new(Low)) });
            editor.RefreshLibrary(library, body.Id);
            Assert.Same(range, gallery.Thumbnail("Range"));
            Assert.NotSame(before, gallery.Thumbnail("AverageBody"));
            Assert.Equal(gallery.Thumbnail("Range").Annotations[0] with { Label = "" },
                gallery.Thumbnail("Body").Annotations[0] with { Label = "" });

            var custom = new PatternPreset(Guid.NewGuid(), "Nouveau preset", new(Multiply, new(Preset, Reference: body.Id), new(Constant, Value: 2)));
            library.Save(custom);
            editor.RefreshLibrary(library, custom.Id);
            Assert.Contains(gallery.VisibleItems, i => i.PresetId == custom.Id);
            library.Remove(custom.Id);
            editor.RefreshLibrary(library, custom.Id);
            Assert.DoesNotContain(gallery.VisibleItems, i => i.PresetId == custom.Id);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Completion_KeyboardOpensSuggestionsFromTheCatalogue()
    {
        var (window, editor) = Host(new PatternPresetLibrary());
        try
        {
            editor.TextBox.Focus();
            window.KeyTextInput("2 * N-1.");
            Assert.True(editor.IsCompletionOpen);
            Assert.Equal(new[] { "Open", "High", "Low", "Close" }, editor.Completions.Take(4).Select(c => c.Label));
            window.KeyTextInput("Up");
            Assert.Equal("UpperWick", editor.Completions[0].Label);
            editor.AcceptCompletion();
            Assert.Equal("2 * N-1.UpperWick", editor.Text);
            Assert.False(editor.IsCompletionOpen);

            // Graphical insertions never open the suggestions.
            editor.Insert(" + Low");
            Assert.False(editor.IsCompletionOpen);
            Assert.Null(editor.Problem);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Diagnostics_IncompleteTextStaysEditableAndIsNotSaved()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var owner = new Window { Content = builder, Width = 900, Height = 600 };
        try
        {
            owner.Show();
            Dispatcher.UIThread.RunJobs();
            builder.FindControl<Button>("PatternPresetsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<PatternPresetWindow>(Assert.Single(owner.OwnedWindows));
            var edited = window.Edited;
            string original = window.Editor.Text;

            window.Editor.Load("(ATR * 2 +");
            Assert.Equal("Expression incomplète : opérande attendu.", window.Editor.Problem);
            Press(window, "Enregistrer");
            Assert.Equal("(ATR * 2 +", window.Editor.Text);
            Assert.Equal(edited, window.Edited);

            window.Editor.Load("Foo + 1");
            Assert.Equal("Référence inconnue « Foo ».", window.Editor.Problem);
            window.Editor.Load(window.Edited.Name + " * 2");
            Assert.Contains("circulaire", window.Editor.Problem);
            Press(window, "Annuler");
            Assert.Equal(original, window.Editor.Text);
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void ExistingPresets_OpenedAndSavedWithoutChange_KeepTheirTreeAndValues()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var owner = new Window { Content = builder, Width = 900, Height = 600 };
        try
        {
            owner.Show();
            Dispatcher.UIThread.RunJobs();
            builder.FindControl<Button>("PatternPresetsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var window = Assert.IsType<PatternPresetWindow>(Assert.Single(owner.OwnedWindows));
            var library = new PatternPresetLibrary();
            var sequence = PatternIllustrationBuilder.Candles(20);
            var items = window.Editor.Gallery.VisibleItems.Where(i => !i.IsPrice).ToArray();
            Assert.Equal(23, items.Length);
            foreach (var item in items)
            {
                window.Editor.Gallery.Tile(item.Name).ContextMenu!.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "Modifier"))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var before = window.Edited;
                Assert.Equal(item.PresetId, before.Id);
                Assert.Null(window.Editor.Problem);
                Press(window, "Enregistrer");
                Assert.Same(before.Expression, window.Edited.Expression);
                Assert.Equal(before.Name, window.Edited.Name);
                // A reparsed text gives the same tree and the same value with the existing engine.
                var reparsed = new PatternExpressionSyntax(library).Parse(window.Editor.Text).Term!;
                Assert.Equal(before.Expression, reparsed);
                Assert.Equal(new PatternPreviewEvaluator(sequence, library).Number(before.Expression, 0),
                    new PatternPreviewEvaluator(sequence, library).Number(reparsed, 0));
            }
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close();
            owner.Close();
        }
    }
}
