using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.PriceAction;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionRectangleTests
{
    [AvaloniaFact]
    public void IndependentTimesPreviewAndPersistWithoutMovingThePriceAnchors()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PriceActionWorkspacePersistence(data.DirectoryPath).ForPatterns();
        var builder = new PriceActionPatternBuilderCanvas { PatternStorage = storage };
        var window = new Window { Content = builder, Width = 1100, Height = 820 };
        T Find<T>(string name) where T : Control => builder.FindControl<T>(name)!;
        void Click(string name)
        {
            var button = Find<Button>(name);
            Assert.True(button.IsEnabled, name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        double Width()
        {
            Dispatcher.UIThread.RunJobs();
            var layer = Assert.IsType<Canvas>(Find<Canvas>("PatternCanvas").Children[0]);
            return Assert.IsType<Avalonia.Controls.Shapes.Rectangle>(layer.Children[0]).Width;
        }
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            builder.Test_SetPreviousCandleCount(2);
            Find<TextBox>("PatternName").Text = "Dates";
            Click("RectanglesButton");
            Find<ComboBox>("TopCandle").SelectedIndex = 2;
            Find<ComboBox>("BottomCandle").SelectedIndex = 1;
            Find<ComboBox>("LeftUnit").SelectedIndex = 1;
            Find<ComboBox>("RightUnit").SelectedIndex = 1;
            Find<TextBox>("LeftBar").Text = "-30";
            Find<TextBox>("RightBar").Text = "60";
            const double spacing = PriceActionCandleSequenceControl.CandleSpacing;
            Assert.Equal(6 * spacing, Width());
            Find<Expander>("AxisSettings").IsExpanded = true;
            Find<TextBox>("AxisOrigin").Text = "2026-12-14 12:00";
            Find<TextBox>("AxisStep").Text = "20";
            Assert.Equal(4.5 * spacing, Width());
            Click("ApplyRectangle");
            Find<ComboBox>("RightUnit").SelectedIndex = 2;
            foreach (string bad in new[] { "2026-02-29 13:00", "2026-12-14 11:30", "2026-12-14 11:29" })
            {
                Find<TextBox>("RightBar").Text = bad;
                Dispatcher.UIThread.RunJobs();
                Assert.False(Find<Button>("ApplyRectangle").IsEnabled);
            }
            Find<TextBox>("RightBar").Text = "2026-12-14 13:00";
            Assert.Equal(4.5 * spacing, Width());
            Click("ApplyRectangle");
            Click("SavePatternButton");
            var saved = PatternDocument.Load(Assert.Single(storage.LoadAll()));
            var item = Assert.Single(saved.Rectangles);
            Assert.Equal(-30, item.LeftTime!.MinutesFromN);
            Assert.Equal(saved.PreviewAxis.Origin.AddHours(1), item.RightTime!.AbsoluteUtc);
            Assert.Equal(saved.Sequence.Candles[0].Id, item.Top.CandleId);
            Assert.Equal(saved.Sequence.Candles[1].Id, item.Bottom.CandleId);
            Assert.Equal((-1.5, 3d), item.PreviewBounds(saved.PreviewAxis));
            Click("UndoPatternButton");
            Assert.Equal(60, builder.CapturePattern().Rectangles.Single().RightTime!.MinutesFromN);
            Click("RedoPatternButton");
            Assert.Equal(item, builder.CapturePattern().Rectangles.Single());
        }
        finally { window.Close(); }
    }

    [Fact]
    public void V2BarPositionsStayIndependentOfSimulatedTime()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PriceActionWorkspacePersistence(data.DirectoryPath).ForPatterns();
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = "Ancien" };
        var id = doc.Sequence.Candles.Single().Id;
        var item = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, -3, 10,
            new(id, CandleCharacteristic.High), new(id, CandleCharacteristic.Low));
        (doc with { Version = 2, Rectangles = [item] }).Save(storage);
        var entry = Assert.Single(storage.LoadAll());
        var json = System.Text.Json.Nodes.JsonNode.Parse(entry.Json)!.AsObject();
        json.Remove("previewAxis");
        var rectangle = json["rectangles"]![0]!.AsObject();
        rectangle.Remove("leftTime");
        rectangle.Remove("rightTime");
        var loaded = PatternDocument.Load(entry with { Json = json.ToJsonString() });
        var axis = loaded.PreviewAxis with { MinutesPerBar = 60 };
        Assert.Equal((-3d, 10d), loaded.Rectangles.Single().PreviewBounds(axis));
        var mixed = item with { Right = 0, RightTime = new(null, 30) };
        Assert.Equal((-3d, 0.5), mixed.PreviewBounds(axis));
        Assert.Throws<InvalidDataException>(() => (mixed with { Right = 5 }).Validate(doc.Sequence));
        Assert.Throws<InvalidDataException>(() => mixed.PreviewBounds(axis with { MinutesPerBar = 0 }));
    }

    [Fact]
    public void StoragePreservesIndependentDrawingsAndRemapsCandleIds()
    {
        using var data = new TemporaryBinaryDataset();
        var storage = new PriceActionWorkspacePersistence(data.DirectoryPath).ForPatterns();
        var original = PatternDocument.New(new PatternPresetLibrary().Items.ToArray()) with { Name = "Essai" };
        var id = original.Sequence.Candles.Single().Id;
        var drawing = new PatternRectangle(Guid.NewGuid(), RectangleAnchors.Left, 0, 3,
            new(id, CandleCharacteristic.High), new(id, CandleCharacteristic.Low));
        var doc = original with { Rectangles = [drawing, drawing with { Id = Guid.NewGuid(), Right = 6 }] };
        doc.Save(storage);
        var loaded = PatternDocument.Load(Assert.Single(storage.LoadAll()));
        Assert.Equal(doc.Rectangles.ToArray(), loaded.Rectangles.ToArray());
        var copy = loaded.Duplicate("Copie");
        copy.Validate();
        Assert.NotEqual(id, copy.Sequence.Candles.Single().Id);
        Assert.All(copy.Rectangles, r =>
        {
            Assert.DoesNotContain(r.Id, doc.Rectangles.Select(d => d.Id));
            Assert.Equal(copy.Sequence.Candles.Single().Id, r.Top.CandleId);
            Assert.Equal(r.Top.CandleId, r.Bottom.CandleId);
        });
        Assert.Throws<InvalidDataException>(() => (doc with { Rectangles = [drawing, drawing] }).Validate());
        Assert.Throws<InvalidDataException>(() => (drawing with { Left = 3 }).Validate(doc.Sequence));
        Assert.Throws<InvalidDataException>(() => (drawing with { Top = drawing.Bottom }).Resolve(doc.Sequence));
        Assert.Throws<InvalidDataException>(() =>
            (drawing with { Top = drawing.Top with { CandleId = Guid.NewGuid() } }).Validate(doc.Sequence));
    }

    [AvaloniaFact]
    public void SixAnchorPairsUseTheCandleCanvasWithoutChangingDetection()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var window = new Window { Content = builder, Width = 1100, Height = 750 };
        T Find<T>(string name) where T : Control => builder.FindControl<T>(name)!;
        void Click(string name)
        {
            var button = Find<Button>(name);
            Assert.True(button.IsEffectivelyVisible && button.IsEnabled, name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        void Pick(int offset, bool high)
        {
            var candle = Find<PriceActionCandleSequenceControl>("CurrentCandle");
            var point = candle.ProjectLevel(-offset, high ? 70 : 30);
            var position = candle.TranslatePoint(point, window)!.Value;
            window.MouseMove(position, RawInputModifiers.None);
            window.MouseDown(position, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(position, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            builder.Test_SetPreviousCandleCount(2);
            Click("CenterButton");
            var original = builder.CapturePattern();
            Click("RectanglesButton");
            foreach (var mode in Enum.GetValues<RectangleAnchors>())
            {
                Find<ComboBox>("RectangleList").SelectedIndex = 0;
                Find<ComboBox>("AnchorMode").SelectedIndex = (int)mode;
                Find<TextBox>("LeftBar").Text = "-2";
                Find<TextBox>("RightBar").Text = "0";
                bool right = mode is RectangleAnchors.Right or RectangleAnchors.TopRightBottomLeft;
                Click("PickAnchors");
                Pick(right ? 0 : 2, mode != RectangleAnchors.Bottom);
                Pick(mode is RectangleAnchors.Left or RectangleAnchors.TopRightBottomLeft ? 2 : 0,
                    mode == RectangleAnchors.Top);
                Click("ApplyRectangle");
                var rectangle = builder.CapturePattern().Rectangles.Last();
                Assert.Equal((mode, -2, 0), (rectangle.Anchors, rectangle.Left, rectangle.Right));
                Assert.Equal((70m, 30m), rectangle.Resolve(builder.Sequence));
            }
            Assert.Equal(6, builder.CapturePattern().Rectangles.Length);
            Assert.Same(original.Conditions, builder.CapturePattern().Conditions);
            Assert.Same(original.Sequence, builder.CapturePattern().Sequence);
            builder.Test_SetPreviousCandleCount(0);
            Assert.Equal(2, builder.Sequence.PreviousCandleCount);
            Find<TextBox>("RightBar").Text = "4";
            Dispatcher.UIThread.RunJobs();
            Click("ApplyRectangle");
            Assert.Equal(4, builder.CapturePattern().Rectangles.Last().Right);
            Click("RemoveRectangle");
            Assert.Equal(5, builder.CapturePattern().Rectangles.Length);
            Click("UndoPatternButton");
            Assert.Equal(6, Assert.IsType<Canvas>(Find<Canvas>("PatternCanvas").Children[0]).Children.Count);
            Click("RedoPatternButton");
            Assert.Equal(5, Assert.IsType<Canvas>(Find<Canvas>("PatternCanvas").Children[0]).Children.Count);
        }
        finally { window.Close(); }
    }
}
