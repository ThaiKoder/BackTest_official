using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionRectangleOptionsTests
{
    private readonly CandleSequencePreview _sequence = CandleSequencePreview.Create(2);
    private readonly PatternPresetLibrary _library = new();
    private Guid N => _sequence.Candles[^1].Id;
    private PatternRectangle Sample => new(Guid.NewGuid(), RectangleAnchors.Left, -2, 0,
        new(N, CandleCharacteristic.High), new(N, CandleCharacteristic.Low));
    private RectangleGeometry Resolve(RectangleOptions options) =>
        RectangleGeometry.Preview(Sample with { Options = options }, RectanglePreviewAxis.Default, _sequence, _library);
    private PatternRule Compare(PatternTerm a, string op, PatternTerm b) =>
        PatternRule.Group([new(Guid.NewGuid(), new(N, a, op, b), [])]);

    [Fact]
    public void WidthAndExtensionsPreserveInitialCoordinates()
    {
        Assert.Equal(8d, Resolve(new() { Width = WidthMode.BarsRight, Span = 10 }).Initial.Right);
        Assert.Equal(-5d, Resolve(new() { Width = WidthMode.BarsLeft, Span = 5 }).Initial.Left);
        Assert.Equal(-2d, Resolve(new() { Width = WidthMode.MinutesLeft, Span = 30 }).Initial.Left);
        Assert.Null(Resolve(new() { Width = WidthMode.OpenRight }).Initial.Right);
        var result = Resolve(new()
        {
            Left = new(ExtensionMode.Minutes, 15), Right = new(ExtensionMode.Bars, 20),
            Up = new(ExtensionMode.Ticks, 10), Down = new(ExtensionMode.Price, 3)
        });
        Assert.Equal(new RectangleBounds(-2, 0, 70, 30), result.Initial);
        Assert.Equal(new RectangleBounds(-3, 20, 72.5m, 27), result.Effective);
        var dates = Resolve(new()
        {
            Left = new(ExtensionMode.Relative, -60),
            Right = new(ExtensionMode.Date, Date: RectanglePreviewAxis.Default.Origin.AddMinutes(90))
        });
        Assert.Equal(new RectangleBounds(-4, 6, 70, 30), dates.Effective);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OppositeGapCornersRemainIndependentOfTheOpenRightEdge(bool bullish)
    {
        var old = _sequence.Candles[0];
        var shifted = bullish ? -50m : 50m;
        // Keep N fixed when Reflow aligns untouched candles with the moved historical bar.
        var configured = _sequence.UpdateCandle(_sequence.Candles[^1] with { IsOhlcExplicitlyModified = true });
        var sequence = configured.UpdateCandle(old with
        {
            Open = old.Open + shifted, High = old.High + shifted,
            Low = old.Low + shifted, Close = old.Close + shifted, IsOhlcExplicitlyModified = true
        });
        var item = Sample with
        {
            Anchors = bullish ? RectangleAnchors.TopRightBottomLeft : RectangleAnchors.TopLeftBottomRight,
            Top = new(bullish ? N : old.Id, CandleCharacteristic.Low),
            Bottom = new(bullish ? old.Id : N, CandleCharacteristic.High),
            Options = new()
            {
                Right = new(ExtensionMode.Open),
                Invalidations = [new(Compare(new(Close), "<", new(High, FromN: true, Offset: 2)), false, true, false, null)]
            }
        };
        var result = RectangleGeometry.Preview(item, RectanglePreviewAxis.Default, sequence, _library);
        Assert.Equal(0d, result.Initial.Right);
        Assert.Null(result.Effective.Right);
        Assert.Equal(10m, result.Effective.Top - result.Effective.Bottom);
    }

    [Fact]
    public void OrderedConditionalHeightUsesExistingExpressionsAndFallback()
    {
        PatternTerm PresetByName(string name) => new(Preset, Reference: _library.Items.Single(p => p.Name == name).Id);
        var condition = Compare(new(Close), ">", new(Open));
        var branch = new RectangleBranch(condition, new(Multiply, PresetByName("Body"), new(Constant, Value: 3)));
        var fallback = new PatternTerm(Multiply, PresetByName("Range"), new(Percent, Value: 50));
        var options = new RectangleOptions
        {
            Height = HeightMode.FormulaUp,
            Size = new(fallback, [branch, new(Compare(new(High), ">", new(Low)), new(Constant, Value: 7))])
        };
        Assert.Equal(60m, Resolve(options).Initial.Top);
        Assert.Equal(50m, Resolve(options with { Size = new(fallback,
            [branch with { Condition = condition with { Negated = true } }]) }).Initial.Top);
        Assert.Equal(67.5m, Resolve(new() { Height = HeightMode.TicksDown, Distance = 10 }).Initial.Bottom);
        Assert.Equal(40m, Resolve(new() { Height = HeightMode.PriceUp, Distance = 10 }).Initial.Top);
        Assert.Equal(55m, Resolve(new() { Top = new(new(Close), []) }).Initial.Top);
        Assert.Throws<InvalidDataException>(() => Resolve(options with
        {
            Size = new(new(Divide, new(High), new(Constant)), [])
        }));
    }

    [Fact]
    public void OpenLimitsCannotBecomePricesAndInvalidActionsAreRejected()
    {
        var open = new RectangleOptions { Height = HeightMode.OpenUp };
        Assert.Equal(new RectangleBounds(-2, 0, null, 30), Resolve(open).Initial);
        Assert.Equal(new RectangleBounds(null, null, null, null),
            Resolve(new() { Width = WidthMode.OpenBoth, Height = HeightMode.OpenBoth }).Effective);
        var test = Compare(new(Close), "<", new(RectangleTop));
        var stop = new RectangleInvalidation(test, false, true, false, null);
        Assert.Throws<InvalidDataException>(() => Resolve(open with { Invalidations = [stop] }));
        Assert.Throws<InvalidDataException>(() => Resolve(new() { Invalidations = [stop with { Delete = true }] }));
        Assert.Throws<InvalidDataException>(() => Resolve(open with { Up = new(ExtensionMode.Price, 2) }));
        Assert.Throws<InvalidDataException>(() => Resolve(new() { Right = new(ExtensionMode.Relative, -1) }));
        Assert.Throws<InvalidDataException>(() => Resolve(new() { Height = HeightMode.TicksUp, Distance = 0.5m }));
        Assert.Throws<InvalidDataException>(() => Resolve(new() { Width = WidthMode.BarsLeft }));
        Assert.Throws<InvalidOperationException>(() => _library.ValidateTerms(null, "", new PatternTerm(RectangleHeight)));
    }

    [Fact]
    public void TrackingRulesAndStylesSurviveStorageAndDuplication()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PriceActionWorkspacePersistence(data.DirectoryPath).ForPatterns();
        var follow = Compare(new(Close), "<", new(High, FromN: true, Offset: 2));
        var options = new RectangleOptions
        {
            Style = new("#FF5500", 22, true, "#112233", 75, true, 3, StrokePattern.Dotted),
            Right = new(ExtensionMode.Until, Condition: follow),
            Up = new(ExtensionMode.Conditional, Expression: new(Constant, Value: 5),
                Condition: Compare(new(Close), ">", new(InitialTop))),
            Invalidations = [new(Compare(new(Low), "<", new(RectangleBottom)), false, true, true, new(ShowFill: false))]
        };
        var doc = PatternDocument.New(_library.Items.ToArray()) with
        {
            Name = "Suivi", Sequence = _sequence, Rectangles = [Sample with { Options = options }]
        };
        doc.Save(storage);
        var restored = PatternDocument.Load(Assert.Single(storage.LoadAll()));
        var loaded = Assert.Single(restored.Rectangles).Options;
        Assert.Equal(options.Style, loaded.Style);
        Assert.Equal(new RectangleBounds(-2, null, 75, 30), Resolve(loaded).Effective);
        var copy = restored.Duplicate("Copie");
        copy.Validate();
        var copied = Assert.Single(copy.Rectangles).Options;
        Assert.NotEqual(follow.Id, copied.Right.Condition!.Id);
        Assert.All(copied.Rules(), rule =>
            Assert.Equal(copy.Sequence.Candles[^1].Id, rule.Comparisons().Single().CandleId));
        Assert.False(copied.Right.Condition.Comparisons().Single().Left.FromN);
        Assert.True(copied.Right.Condition.Comparisons().Single().Right.FromN);
        Assert.False(Assert.Single(copied.Invalidations).NewStyle!.ShowFill);
    }

    [AvaloniaFact]
    public async Task EditDimensionsStyleFollowAndOpenBoundsThroughPanel()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var window = new Window { Content = builder, Width = 1200, Height = 880 };
        T Find<T>(string name) where T : Control => builder.FindControl<T>(name)!;
        async Task Click(Button button)
        {
            Assert.True(button.IsEnabled);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
        Button Named(Control parent, string name) => parent.GetLogicalDescendants().OfType<Button>()
            .Single(b => Equals(b.Content, name));
        Rectangle Shape() => Assert.IsType<Rectangle>(
            Assert.IsType<Canvas>(Find<Canvas>("PatternCanvas").Children[0]).Children[0]);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await Click(Find<Button>("RectanglesButton"));
            Find<ComboBox>("WidthModeBox").SelectedIndex = (int)WidthMode.BarsRight;
            Find<TextBox>("WidthValue").Text = "5";
            Find<ComboBox>("HeightModeBox").SelectedIndex = (int)HeightMode.TicksUp;
            Find<TextBox>("HeightValue").Text = "40";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(5 * PriceActionCandleSequenceControl.CandleSpacing, Shape().Width);
            Assert.Equal(11.6, Shape().Height, 5);
            var style = Find<StackPanel>("StyleFields");
            style.Children.OfType<TextBox>().First().Text = "#FF4400";
            style.Children.OfType<ComboBox>().Single().SelectedIndex = 1;
            var extensions = Find<StackPanel>("ExtensionFields");
            extensions.Children.OfType<ComboBox>().ElementAt(1).SelectedIndex = 1;
            extensions.Children.OfType<TextBox>().Single().Text = "2";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(7 * PriceActionCandleSequenceControl.CandleSpacing, Shape().Width);
            Assert.Equal(2, Shape().StrokeDashArray!.Count);
            await Click(Named(Find<StackPanel>("InvalidationFields"), "+ Invalidation…"));
            var dialog = Assert.IsType<PatternRuleWindow>(Assert.Single(window.OwnedWindows));
            await Click(Named(dialog, "Valider la comparaison"));
            await Click(Named(dialog, "Appliquer"));
            await Click(Find<Button>("ApplyRectangle"));
            var saved = Assert.Single(builder.CapturePattern().Rectangles);
            Assert.Equal("#FF4400", saved.Options.Style.Fill);
            Assert.True(Assert.Single(saved.Options.Invalidations).Delete);
            Find<ComboBox>("HeightModeBox").SelectedIndex = (int)HeightMode.FormulaUp;
            await Click(Named(Find<StackPanel>("FormulaFields"), "Hauteur · Expression…"));
            await Click(Named(Assert.Single(window.OwnedWindows), "Utiliser cette expression"));
            await Click(Named(Find<StackPanel>("FormulaFields"), "+ Condition pour Hauteur"));
            var condition = Assert.Single(window.OwnedWindows);
            await Click(Named(condition, "Valider la comparaison"));
            await Click(Named(condition, "Appliquer"));
            await Click(Named(Assert.Single(window.OwnedWindows), "Utiliser cette expression"));
            await Click(Find<Button>("ApplyRectangle"));
            Assert.Single(Assert.Single(builder.CapturePattern().Rectangles).Options.Size!.Cases);
            Find<ComboBox>("HeightModeBox").SelectedIndex = (int)HeightMode.OpenBoth;
            await Click(Find<Button>("ApplyRectangle"));
            Assert.True(Shape().Height > Find<Canvas>("PatternCanvas").Height);
            builder.Test_SetNavigation(0.5, new Vector(0, 0));
            Assert.True(Shape().Height * 0.5 > Find<ScrollViewer>("PatternScroll").Viewport.Height);
            Assert.Equal(HeightMode.OpenBoth, Assert.Single(builder.CapturePattern().Rectangles).Options.Height);
        }
        finally { window.Close(); }
    }
}
