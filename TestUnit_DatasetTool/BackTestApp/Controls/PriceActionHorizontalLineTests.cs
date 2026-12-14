using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;
using MarketData.Core.PriceAction;
using System.Diagnostics;
using Xunit.Abstractions;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class PriceActionHorizontalLineTests(ITestOutputHelper output)
{
    private const long Minute = 60 * MarketDataFormat.NanosecondsPerSecond;
    private static PriceActionCandle Bar(int index, int price = 100) =>
        new(index * Minute, price, price + 8, price - 5, price + 4, 10);

    private static PatternDocument Example()
    {
        var document = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var sequence = document.Sequence.Resize(3);
        var line = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Top, -3, 0,
            new(sequence.Candles[0].Id, CandleCharacteristic.High), new(Guid.Empty, CandleCharacteristic.Low))
        {
            Options = new() { Kind = PatternDrawingKind.HorizontalLine, Style = new(ShowFill: false, Border: "#FFAA00", Thickness: 3) }
        };
        return document with { Name = "Ligne", Sequence = sequence, Rectangles = [line] };
    }

    [Fact]
    public void SameWidthsForBothKindsWithNoVerticalExtensionOrSecondPrice()
    {
        var doc = Example();
        var library = doc.Validate();
        var line = doc.Rectangles.Single();
        var bars = Enumerable.Range(0, 12).Select(i => Bar(i < 6 ? i : i + 90)).ToList();
        foreach (var mode in Enum.GetValues<WidthMode>())
        {
            var a = line with { Options = line.Options with { Width = mode, Span = 2 } };
            var b = a with { Options = a.Options with { Kind = PatternDrawingKind.Rectangle },
                Bottom = new(doc.Sequence.Candles[0].Id, CandleCharacteristic.Low) };
            var preview = RectangleGeometry.Preview(a, doc.PreviewAxis, doc.Sequence, library);
            var rectangle = RectangleGeometry.Preview(b, doc.PreviewAxis, doc.Sequence, library);
            Assert.Equal(rectangle.Initial.Left, preview.Initial.Left);
            Assert.Equal(rectangle.Initial.Right, preview.Initial.Right);
            Assert.Equal(70m, preview.Initial.Top);
            Assert.Equal(preview.Effective.Top, preview.Effective.Bottom);
            Assert.Equal(RectangleTimes.Resolve(b, bars, 5, 11), RectangleTimes.Resolve(a, bars, 5, 11));
        }
        var dates = line with { Left = 0, LeftTime = new(null, -30), RightTime = new(null, 60),
            Options = line.Options with { Top = new(new(Divide, new(Add, new(High), new(Low)), new(Constant, Value: 2)), []) } };
        var session = new PatternRectangleSession(Minute);
        var runtime = session.Configure(doc with { Rectangles = [dates] });
        for (int i = 0; i < 4; i++) session.Append(Bar(i));
        var state = runtime.Layers.Values.Single().Items.Single().State;
        Assert.Equal(101.5m, state.Prices.Upper);
        Assert.Equal(-27 * Minute, state.Times.Left.Time);
        Assert.Equal(63 * Minute, state.Times.Right.Time);
        Assert.Throws<InvalidDataException>(() =>
            (line.Options with { Up = new(ExtensionMode.Open) }).Validate(doc.Sequence, library, []));
        Assert.Throws<InvalidDataException>(() => (doc with { Version = 4 }).Validate());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmationAndStopAreIndependentForEachLine(bool infiniteWidth)
    {
        var doc = Example();
        var line = doc.Rectangles.Single();
        var condition = PatternRule.Group([new(Guid.NewGuid(), new(doc.Sequence.Candles[^1].Id,
            new(Close), ">", infiniteWidth ? new(LinePrice) : new(High, FromN: true, Offset: 3)), [])]);
        var changed = new RectangleStyle(ShowFill: false, Border: "#00FF11", Stroke: StrokePattern.Dashed);
        line = line with
        {
            Options = line.Options with
            {
                Width = infiniteWidth ? WidthMode.OpenRight : WidthMode.Bounds,
                Right = infiniteWidth ? new() : new(ExtensionMode.Open),
                Invalidations = [new(condition, false, true, false, changed)]
            }
        };
        var session = new PatternRectangleSession(Minute);
        var runtime = session.Configure(doc with { Rectangles = [line] });
        var layer = runtime.Layers.Values.Single();
        session.Append(Bar(0));
        session.Append(Bar(1, 150));
        session.Append(Bar(2));
        session.Append(Bar(3) with { IsClosed = false });
        Assert.Empty(layer.Items);
        session.Append(Bar(3));
        var first = Assert.Single(layer.Items);
        Assert.Equal(4 * Minute - 1, first.Confirmation);
        Assert.Equal(0L, first.State.Times.Start.Time);
        Assert.True(first.State.Times.End.Open);
        Assert.Equal(108m, first.State.Prices.Upper);
        session.Append(Bar(4, 110) with { IsClosed = false });
        Assert.Null(first.State.Override);
        session.Append(Bar(4, 110));
        Assert.Equal(changed, first.State.Override);
        Assert.Equal(4 * Minute, first.State.Times.End.Time);
        session.Append(Bar(5, 120));
        Assert.True(layer.Items[1].State.Times.End.Open);
        Assert.Null(layer.Items[1].State.Override);
        Assert.Equal(2, runtime.Metrics.Conditions);
        session.Sync(0, 4, _ => throw new Exception(), false);
        Assert.Null(first.State.Override);
        Assert.True(first.State.Times.End.Open);
    }

    [AvaloniaFact]
    public async Task PickBothAnchorsEditPriceAndRestoreMixedDrawings()
    {
        using var data = new TemporaryBinaryDataset();
        var builder = new PriceActionPatternBuilderCanvas
        {
            PatternStorage = new PriceActionWorkspacePersistence(data.DirectoryPath).ForPatterns()
        };
        var window = new Window { Content = builder, Width = 1200, Height = 840 };
        T Find<T>(string name) where T : Control => builder.FindControl<T>(name)!;
        void Click(string name)
        {
            var button = Find<Button>(name);
            Assert.True(button.IsEffectivelyVisible && button.IsEnabled, name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        void Pick(int offset, int price)
        {
            var candle = Find<PriceActionCandleSequenceControl>("CurrentCandle");
            var point = candle.TranslatePoint(candle.ProjectLevel(-offset, price), window)!.Value;
            window.MouseMove(point, RawInputModifiers.None);
            window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
        Canvas Layer() => Assert.IsType<Canvas>(Find<Canvas>("PatternCanvas").Children[0]);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            builder.Test_SetPreviousCandleCount(3);
            Click("CenterButton");
            Click("RectanglesButton");
            Find<TextBox>("PatternName").Text = "Mixte";
            Find<TextBox>("RightBar").Text = "2";
            Dispatcher.UIThread.RunJobs();
            Click("ApplyRectangle");
            Find<ComboBox>("RectangleList").SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.False(Find<ComboBox>("HeightModeBox").IsEffectivelyVisible);
            Assert.Equal(2, Find<StackPanel>("ExtensionFields").Children.OfType<ComboBox>().Count());
            Pick(3, 55);
            Assert.True(Find<StackPanel>("AnchorChoice").IsEffectivelyVisible);
            Assert.Equal(CandleCharacteristic.BodyHigh, Find<ComboBox>("AnchorField").SelectedItem);
            Click("AnchorA");
            Assert.Equal("-3", Find<TextBox>("LeftBar").Text);
            Assert.Equal(3, Find<ComboBox>("TopCandle").SelectedIndex);
            Pick(1, 45);
            Click("AnchorB");
            Assert.Equal("-1", Find<TextBox>("RightBar").Text);
            Assert.Equal(CandleCharacteristic.BodyLow, Find<ComboBox>("TopField").SelectedItem);
            Pick(2, 70);
            Click("AnchorPrice");
            Assert.Equal(2, Find<ComboBox>("TopCandle").SelectedIndex);
            Assert.Equal("-3", Find<TextBox>("LeftBar").Text);
            Assert.Equal("-1", Find<TextBox>("RightBar").Text);
            Assert.False(Find<StackPanel>("AnchorChoice").IsVisible);
            Click("PickAnchors");
            Pick(3, 70);
            Assert.Contains("High(N - 3)", Find<TextBlock>("RectangleHint").Text);
            Pick(0, 30);
            var line = Assert.Single(Layer().Children.OfType<Line>());
            Assert.Equal(174, line.Width);
            Assert.Equal(line.StartPoint.Y, line.EndPoint.Y);
            double highY = Canvas.GetTop(line);
            Assert.Equal(2, Layer().Children.OfType<Ellipse>().Count());
            Click("PickLineLeft");
            Pick(2, 30);
            Assert.Equal(highY, Canvas.GetTop(Assert.Single(Layer().Children.OfType<Line>())));
            Click("PickLinePrice");
            Pick(1, 30);
            line = Assert.Single(Layer().Children.OfType<Line>());
            Assert.True(Canvas.GetTop(line) > highY);
            Assert.Equal(116, line.Width);
            var style = Find<StackPanel>("StyleFields");
            style.Children.OfType<TextBox>().First().Text = "#FFD900";
            style.Children.OfType<ComboBox>().Single().SelectedIndex = 2;
            await Task.Delay(30);
            Click("ApplyRectangle");
            Click("SavePatternButton");
            var loaded = PatternDocument.Load(Assert.Single(builder.PatternStorage.LoadAll()));
            Assert.Equal(2, loaded.Rectangles.Length);
            Assert.False(loaded.Rectangles[0].Options.IsLine);
            var saved = loaded.Rectangles[1];
            Assert.True(saved.Options.IsLine);
            Assert.Equal((-2, 0), (saved.Left, saved.Right));
            Assert.Equal(CandleCharacteristic.Low, saved.Top.Characteristic);
            Assert.Equal(loaded.Sequence.Candles[2].Id, saved.Top.CandleId);
            Assert.Equal(StrokePattern.Dotted, saved.Options.Style.Stroke);
            Assert.Equal("#FFD900", saved.Options.Style.Border);
            var copy = loaded.Duplicate("Copie");
            copy.Validate();
            Assert.Equal(copy.Sequence.Candles[2].Id, copy.Rectangles[1].Top.CandleId);
            Click("RemoveRectangle");
            Assert.Single(builder.CapturePattern().Rectangles);
            Click("UndoPatternButton");
            Assert.Single(Layer().Children.OfType<Line>());
            Assert.Single(Layer().Children.OfType<Rectangle>());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RenderClosedLinesAndMeasureIncrementalWork()
    {
        using var data = new TemporaryBinaryDataset();
        var bars = data.WriteNavigationDataset(1, 30);
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        var window = new Window { Content = chart, Width = 1000, Height = 640 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var doc = Example();
            var runtime = chart.ApplyRectangles(doc);
            var session = chart.RectangleSession!;
            chart.Test_SetViewState(bars[10].Ts / 1e9, 2, 10020d / MarketDataFormat.FixedPointScale,
                0.1d / MarketDataFormat.FixedPointScale);
            void Render()
            {
                using var ctx = new DrawingGroup().Open();
                chart.Render(ctx);
            }
            Render();
            Assert.True(runtime.Metrics.Drawn > 0);
            chart.InvalidateVisual();
            await Task.Delay(80);
            foreach (int count in new[] { 100, 1000, 10000 })
            {
                session.Sync(0, 0, _ => throw new Exception(), false);
                var metrics = runtime.Metrics;
                long before = metrics.Geometries;
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < count + 3; i++)
                    session.Append(Bar(i) with { TimestampNanoseconds = bars[0].Ts + i * Minute });
                clock.Stop();
                Assert.Equal(count, metrics.Geometries - before);
                Assert.Equal(count, runtime.Layers.Values.Single().Items.Count);
                chart.Test_SetViewState(bars[10].Ts / 1e9, 2, 100, 0.1);
                long drawn = metrics.Drawn;
                var render = Stopwatch.StartNew();
                for (int frame = 0; frame < 20; frame++) Render();
                render.Stop();
                Assert.InRange(metrics.Drawn - drawn, 1, count * 20L - 1);
                session.Append(Bar(count + 3) with { TimestampNanoseconds = bars[0].Ts + (count + 3) * Minute });
                Assert.Equal(count + 1, metrics.Geometries - before);
                output.WriteLine($"lines={count} close_us={clock.Elapsed.TotalMicroseconds / (count + 3):F3} render_ms={render.Elapsed.TotalMilliseconds / 20:F3}");
            }
        }
        finally { window.Close(); }
    }
}
