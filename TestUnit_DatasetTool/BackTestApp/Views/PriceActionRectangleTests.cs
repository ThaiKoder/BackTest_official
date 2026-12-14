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
