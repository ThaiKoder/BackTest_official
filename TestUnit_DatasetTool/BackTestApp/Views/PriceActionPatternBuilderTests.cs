using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using MarketData.Core.PriceAction;
using System.Linq;

namespace DatasetToolTest.BackTestApp.Views;

public sealed class PriceActionPatternBuilderTests
{
    [AvaloniaFact]
    public void PatternBuilderOpensWithOneCurrentBothCandle()
    {
        var manager = new PriceActionManagerWindow(new PriceActionConfigurationStore());
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();

            TabControl tabs = manager.FindControl<TabControl>("StudioCenterTabs")!;
            TabItem patternTab = tabs.Items.OfType<TabItem>()
                .Single(item => Equals(item.Header, "PATTERN BUILDER"));
            Assert.Same(patternTab, tabs.SelectedItem);

            PriceActionPatternBuilderCanvas builder = manager
                .FindControl<PriceActionPatternBuilderCanvas>("PatternBuilderCanvas")!;
            CandleSequencePreview sequence = builder.Sequence;
            CandlePreviewConfiguration candle = Assert.Single(sequence.Candles);

            Assert.Equal(0, sequence.PreviousCandleCount);
            Assert.Equal(0, candle.BarsAgo);
            Assert.Equal("N", candle.ReferenceLabel);
            Assert.Equal(CandleDirectionConstraint.Both, candle.Direction);
            Assert.False(candle.IsExplicitlyModified);
            Assert.Equal(ChartPalette.Accent,
                PriceActionCandleSequenceControl.Test_Color(candle.Direction));
        }
        finally
        {
            manager.Close();
        }
    }

    [AvaloniaFact]
    public void PatternBuilderNavigationKeepsItsOwnZoomAndOffset()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var window = new Window { Width = 900, Height = 600, Content = builder };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Button zoomIn = builder.FindControl<Button>("ZoomInButton")!;
            zoomIn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            builder.Test_SetNavigation(builder.Test_Zoom, new Vector(120, 80));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(1.1, builder.Test_Zoom, precision: 6);
            Assert.Equal(new Vector(120, 80), builder.Test_Offset);
            Assert.Single(builder.Sequence.Candles);

            Canvas surface = builder.FindControl<Canvas>("PatternCanvas")!;
            Point start = surface.TranslatePoint(new Point(300, 260), window)!.Value;
            window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(start + new Vector(20, 10),
                RawInputModifiers.LeftMouseButton);
            window.MouseMove(start + new Vector(40, 20),
                RawInputModifiers.LeftMouseButton);
            window.MouseUp(start + new Vector(40, 20), MouseButton.Left,
                RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(80, builder.Test_Offset.X, precision: 1);
            Assert.Equal(60, builder.Test_Offset.Y, precision: 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void InitialCandleUsesRealOhlcGeometryWithoutAxesOrGrid()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        PriceActionCandleSequenceControl candleControl = builder
            .GetLogicalDescendants()
            .OfType<PriceActionCandleSequenceControl>()
            .Single();

        candleControl.Test_RebuildGeometry();
        CandlePreviewGeometrySnapshot geometry = Assert.Single(candleControl.Test_Geometries);

        Assert.True(geometry.HighY < geometry.BodyTopY);
        Assert.True(geometry.BodyTopY < geometry.BodyBottomY);
        Assert.True(geometry.BodyBottomY < geometry.LowY);
        Canvas surface = builder.FindControl<Canvas>("PatternCanvas")!;
        Assert.Same(candleControl, Assert.Single(surface.Children));
    }

    [AvaloniaFact]
    public void CurrentCandleMenuConfiguresHistoricalCandlesAndPreservesStableReferences()
    {
        var manager = new PriceActionManagerWindow(new PriceActionConfigurationStore());
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            PriceActionPatternBuilderCanvas builder = manager
                .FindControl<PriceActionPatternBuilderCanvas>("PatternBuilderCanvas")!;
            PriceActionCandleSequenceControl candleControl = builder
                .GetLogicalDescendants()
                .OfType<PriceActionCandleSequenceControl>()
                .Single();
            Guid currentId = Assert.Single(builder.Sequence.Candles).Id;
            candleControl.Test_RebuildGeometry();
            CandlePreviewGeometrySnapshot current = Assert.Single(candleControl.Test_Geometries);
            Point body = candleControl.TranslatePoint(
                new Point(current.CenterX, (current.BodyTopY + current.BodyBottomY) / 2),
                manager)!.Value;

            manager.MouseDown(body, MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            MenuItem countItem = Assert.IsType<MenuItem>(
                Assert.Single(candleControl.ContextMenu!.Items));
            Assert.Equal("Nombre de bougies précédentes…", countItem.Header);
            countItem.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            PreviousCandleCountWindow dialog = Assert.IsType<PreviousCandleCountWindow>(
                Assert.Single(manager.OwnedWindows));
            dialog.Test_SetValue(3);
            Button apply = dialog.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Appliquer"));
            apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(3, builder.Sequence.PreviousCandleCount);
            Assert.Equal(new[] { 3, 2, 1, 0 },
                builder.Sequence.Candles.Select(candle => candle.BarsAgo));
            Assert.Equal(currentId,
                builder.Sequence.Candles.Single(candle => candle.BarsAgo == 0).Id);
            Guid previousId = builder.Sequence.Candles.Single(candle => candle.BarsAgo == 1).Id;

            builder.Test_SetPreviousCandleCount(5);
            Assert.Equal(previousId,
                builder.Sequence.Candles.Single(candle => candle.BarsAgo == 1).Id);
            builder.Test_SetPreviousCandleCount(1);
            Assert.Equal(currentId,
                builder.Sequence.Candles.Single(candle => candle.BarsAgo == 0).Id);
            Assert.Equal(previousId,
                builder.Sequence.Candles.Single(candle => candle.BarsAgo == 1).Id);

            candleControl.Test_RebuildGeometry();
            CandlePreviewGeometrySnapshot historical = candleControl.Test_Geometries
                .Single(geometry => geometry.BarsAgo == 1);
            Point historicalBody = candleControl.TranslatePoint(
                new Point(
                    historical.CenterX,
                    (historical.BodyTopY + historical.BodyBottomY) / 2),
                manager)!.Value;
            manager.MouseDown(historicalBody, MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(countItem.IsVisible);
            Assert.False(candleControl.ContextMenu.IsOpen);
        }
        finally
        {
            foreach (Window child in manager.OwnedWindows.ToArray())
            {
                child.Close();
            }
            manager.Close();
        }
    }

    [AvaloniaFact]
    public void PreviousCandleCountDialogRejectsFractionalValues()
    {
        var dialog = new PreviousCandleCountWindow(0);

        dialog.Test_SetValue(2.5m);

        Assert.Null(dialog.Test_CreateResult());
    }
}
