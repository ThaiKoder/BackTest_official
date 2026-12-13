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
            Assert.Equal(new[] { "Nombre de bougies précédentes…", "Paramètres", "Ajouter une comparaison…", "Ajouter un filtre…" },
                candleControl.ContextMenu!.Items.OfType<MenuItem>().Where(item => item.IsVisible).Select(item => item.Header));
            MenuItem countItem = candleControl.ContextMenu.Items
                .OfType<MenuItem>()
                .Single(item => Equals(item.Header, "Nombre de bougies précédentes…"));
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
            Assert.True(candleControl.ContextMenu.IsOpen);
            Assert.Equal(new[] { "Paramètres", "Ajouter une comparaison…", "Ajouter un filtre…" },
                candleControl.ContextMenu.Items
                .OfType<MenuItem>().Where(item => item.IsVisible).Select(item => item.Header));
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

    [AvaloniaFact]
    public void DirectionModesUpdateColorPositionAndAnnotationsDeterministically()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        builder.Test_SetPreviousCandleCount(2);
        PriceActionCandleSequenceControl candleControl = builder
            .GetLogicalDescendants()
            .OfType<PriceActionCandleSequenceControl>()
            .Single();
        Guid middleId = builder.Sequence.Candles.Single(candle => candle.BarsAgo == 1).Id;

        builder.ApplySettings(builder.ConfiguredCandle(middleId) with { Direction = CandleDirectionConstraint.Bullish });
        CandlePreviewConfiguration oldest = builder.Sequence.Candles.Single(candle =>
            candle.BarsAgo == 2);
        CandlePreviewConfiguration bullish = builder.Sequence.Candles.Single(candle =>
            candle.BarsAgo == 1);
        CandlePreviewConfiguration current = builder.Sequence.Candles.Single(candle =>
            candle.BarsAgo == 0);
        Assert.True(bullish.Close > bullish.Open);
        Assert.Equal(CandleSequencePreview.DirectionStep,
            Center(bullish) - Center(oldest));
        Assert.Equal(Center(bullish), Center(current));
        Assert.Equal(ChartPalette.Positive,
            PriceActionCandleSequenceControl.Test_Color(bullish.Direction));
        candleControl.Test_RebuildGeometry();
        CandlePreviewGeometrySnapshot oldestGeometry = candleControl.Test_Geometries
            .Single(geometry => geometry.BarsAgo == 2);
        CandlePreviewGeometrySnapshot middleGeometry = candleControl.Test_Geometries
            .Single(geometry => geometry.BarsAgo == 1);
        CandlePreviewGeometrySnapshot currentGeometry = candleControl.Test_Geometries
            .Single(geometry => geometry.BarsAgo == 0);
        Assert.True(middleGeometry.HighY < oldestGeometry.HighY);
        Assert.Equal(middleGeometry.HighY, currentGeometry.HighY, precision: 6);
        var bullishAnnotation = Assert.Single(candleControl.Test_Annotations);
        Assert.Equal("N - 1", bullishAnnotation.Label);
        Assert.False(bullishAnnotation.IsAbove);

        builder.ApplySettings(builder.ConfiguredCandle(middleId) with { Direction = CandleDirectionConstraint.Bearish });
        CandlePreviewConfiguration bearish = builder.Sequence.Candles.Single(candle =>
            candle.BarsAgo == 1);
        current = builder.Sequence.Candles.Single(candle => candle.BarsAgo == 0);
        Assert.True(bearish.Close < bearish.Open);
        Assert.Equal(-CandleSequencePreview.DirectionStep,
            Center(bearish) - Center(oldest));
        Assert.Equal(Center(bearish), Center(current));
        Assert.Equal(ChartPalette.Negative,
            PriceActionCandleSequenceControl.Test_Color(bearish.Direction));
        candleControl.Test_RebuildGeometry();
        middleGeometry = candleControl.Test_Geometries.Single(geometry => geometry.BarsAgo == 1);
        currentGeometry = candleControl.Test_Geometries.Single(geometry => geometry.BarsAgo == 0);
        Assert.True(middleGeometry.HighY > oldestGeometry.HighY);
        Assert.Equal(middleGeometry.HighY, currentGeometry.HighY, precision: 6);
        Assert.True(Assert.Single(candleControl.Test_Annotations).IsAbove);

        builder.ApplySettings(builder.ConfiguredCandle(middleId) with { Direction = CandleDirectionConstraint.Both });
        CandlePreviewConfiguration restored = builder.Sequence.Candles.Single(candle =>
            candle.BarsAgo == 1);
        current = builder.Sequence.Candles.Single(candle => candle.BarsAgo == 0);
        Assert.Equal(Center(oldest), Center(restored));
        Assert.Equal(Center(restored), Center(current));
        Assert.Equal(ChartPalette.Accent,
            PriceActionCandleSequenceControl.Test_Color(restored.Direction));
        candleControl.Test_RebuildGeometry();
        Assert.Empty(candleControl.Test_Annotations);
    }

    [AvaloniaFact]
    public void SettingsApplyTheSelectedDirectionToTheTargetCandle()
    {
        var manager = new PriceActionManagerWindow(new PriceActionConfigurationStore());
        try
        {
            manager.Show();
            Dispatcher.UIThread.RunJobs();
            PriceActionPatternBuilderCanvas builder = manager
                .FindControl<PriceActionPatternBuilderCanvas>("PatternBuilderCanvas")!;
            builder.Test_SetPreviousCandleCount(1);
            PriceActionCandleSequenceControl candleControl = builder
                .GetLogicalDescendants()
                .OfType<PriceActionCandleSequenceControl>()
                .Single();
            candleControl.Test_RebuildGeometry();
            CandlePreviewGeometrySnapshot historical = candleControl.Test_Geometries
                .Single(geometry => geometry.BarsAgo == 1);
            Point body = candleControl.TranslatePoint(
                new Point(
                    historical.CenterX,
                    (historical.BodyTopY + historical.BodyBottomY) / 2),
                manager)!.Value;

            manager.MouseDown(body, MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            MenuItem settingsItem = candleControl.ContextMenu!.Items
                .OfType<MenuItem>()
                .Single(item => Equals(item.Header, "Paramètres"));
            settingsItem.RaiseEvent(
                new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            CandlePreviewSettingsWindow dialog = Assert.IsType<CandlePreviewSettingsWindow>(
                Assert.Single(manager.OwnedWindows));
            Assert.Contains("N - 1", dialog.Title, StringComparison.Ordinal);
            dialog.GetLogicalDescendants().OfType<ComboBox>().Single().SelectedItem =
                CandleDirectionConstraint.Bearish;
            Button apply = dialog.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Appliquer"));
            apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();

            CandlePreviewConfiguration updated = builder.Sequence.Candles.Single(candle =>
                candle.BarsAgo == 1);
            Assert.Equal(CandleDirectionConstraint.Bearish, updated.Direction);
            Assert.True(updated.Close < updated.Open);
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
    public void ZoneClicksFollowZoomScrollAndDirectionWithoutStartingPan()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        builder.Test_SetPreviousCandleCount(2);
        var window = new Window { Width = 900, Height = 600, Content = builder };
        var control = builder.GetLogicalDescendants().OfType<PriceActionCandleSequenceControl>().Single();
        var clicks = new List<(Guid Pattern, CandleZoneSelection Selection)>();
        builder.ZoneClicked += (pattern, selection) => clicks.Add((pattern, selection));
        try
        {
            window.Show();
            builder.Test_SetNavigation(1.4, new Vector(150, 100));
            Dispatcher.UIThread.RunJobs();
            Vector offset = builder.Test_Offset;
            Guid id = builder.Sequence.Candles[1].Id;
            foreach (var (mode, top, bottom) in new[]
            {
                (CandleDirectionConstraint.Both, CandleCharacteristic.BodyHigh, CandleCharacteristic.BodyLow),
                (CandleDirectionConstraint.Bullish, CandleCharacteristic.Close, CandleCharacteristic.Open),
                (CandleDirectionConstraint.Bearish, CandleCharacteristic.Open, CandleCharacteristic.Close)
            })
            {
                builder.ApplySettings(builder.ConfiguredCandle(id) with { Direction = mode });
                Dispatcher.UIThread.RunJobs();
                var candle = builder.Sequence.Candles[1];
                var g = control.Test_Geometries[1];
                double edge = PriceActionCandleSequenceControl.BodyWidth / 2;
                foreach (var (zone, characteristic, x, y) in new[]
                {
                    (CandleInteractionZone.High, CandleCharacteristic.High, 3d, g.HighY),
                    (CandleInteractionZone.Low, CandleCharacteristic.Low, 0d, g.LowY),
                    (CandleInteractionZone.BodyTop, top, -edge, g.BodyTopY),
                    (CandleInteractionZone.BodyBottom, bottom, edge, g.BodyBottomY)
                })
                {
                    Point point = control.TranslatePoint(new Point(g.CenterX + x, y), window)!.Value;
                    window.MouseMove(point);
                    Assert.Equal(zone, control.Test_HoveredZone);
                    window.MouseDown(point, MouseButton.Left);
                    Point gap = control.TranslatePoint(new Point(g.CenterX + 29, y), window)!.Value;
                    window.MouseMove(gap, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(gap, MouseButton.Left);
                    Assert.Null(control.Test_HoveredZone);
                    Assert.Equal(offset, builder.Test_Offset);
                    var (pattern, selection) = Assert.Single(clicks);
                    Assert.Equal(builder.Sequence.Id, pattern);
                    Assert.Equal(id, selection.CandleId);
                    Assert.Equal(1, selection.BarsAgo);
                    Assert.Equal("N - 1", selection.CandleReference);
                    Assert.Equal(zone, selection.SelectedZone);
                    Assert.Equal(characteristic, selection.SelectedCharacteristic);
                    Assert.Equal(candle.Value(characteristic), selection.PreviewValue);
                    Assert.Equal($"{characteristic}(N - 1)", selection.MarketReference);
                    Assert.Contains(selection.MarketReference, builder.FindControl<TextBlock>("ZoomText")!.Text);
                    clicks.Clear();
                }
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FlatCandleKeepsAllFourCandidatesAtTheSamePrice()
    {
        var control = new PriceActionCandleSequenceControl();
        var sequence = CandleSequencePreview.Create(0);
        var flat = sequence.Candles[0] with { Open = 50, High = 50, Low = 50, Close = 50 };
        control.Sequence = sequence.UpdateCandle(flat);
        var g = Assert.Single(control.Test_Geometries);
        Assert.Equal(g.HighY, g.BodyBottomY);
        var click = control.Test_Hit(g.CenterX, g.HighY)!;
        Assert.Equal(CandleInteractionZone.High, click.SelectedZone);
        Assert.Equal(new[] { CandleCharacteristic.High, CandleCharacteristic.Low,
            CandleCharacteristic.BodyHigh, CandleCharacteristic.BodyLow }, click.EquivalentCandidates);
    }

    [AvaloniaFact]
    public void SettingsValidateApplyAndCancelForTheClickedCandle()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        builder.Test_SetPreviousCandleCount(2);
        var window = new Window { Width = 900, Height = 600, Content = builder };
        var control = builder.GetLogicalDescendants().OfType<PriceActionCandleSequenceControl>().Single();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            CandleSequencePreview initial = builder.Sequence;
            void RightClick(Point local)
            {
                Point point = control.TranslatePoint(local, window)!.Value;
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Right);
                window.MouseUp(point, MouseButton.Right);
                Dispatcher.UIThread.RunJobs();
            }
            CandlePreviewSettingsWindow OpenSettings(int barsAgo)
            {
                var geometry = control.Test_Geometries.Single(g => g.BarsAgo == barsAgo);
                RightClick(new Point(geometry.CenterX, geometry.HighY));
                Assert.True(control.ContextMenu!.IsOpen);
                var item = control.ContextMenu.Items.OfType<MenuItem>()
                    .Single(menu => menu.IsVisible && Equals(menu.Header, "Paramètres"));
                item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.IsType<CandlePreviewSettingsWindow>(Assert.Single(window.OwnedWindows));
                Assert.Empty(dialog.GetLogicalDescendants().OfType<CheckBox>());
                return dialog;
            }
            static void Click(Window dialog, string label)
            {
                dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, label))
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }

            var history = OpenSettings(1);
            Assert.Equal("Paramètres · N - 1", history.Title);
            history.Test_SetValues(CandleDirectionConstraint.Bearish, 74, 60, 20, 42);
            Click(history, "Appliquer");
            Assert.Same(history, Assert.Single(window.OwnedWindows));
            Assert.Same(initial, builder.Sequence);
            history.Test_SetValues(CandleDirectionConstraint.Bearish, 74, 90, 20, 42);
            Click(history, "Appliquer");
            var applied = builder.Sequence;
            var changed = applied.Candles[1];
            Assert.Equal(initial.Candles[1].Id, changed.Id);
            Assert.Equal(CandleDirectionConstraint.Bearish, changed.Direction);
            Assert.Equal((74m, 90m, 20m, 42m), (changed.Open, changed.High, changed.Low, changed.Close));
            Assert.Equal(initial.Candles[0], applied.Candles[0]);
            Assert.Equal("N - 1", Assert.Single(control.Test_Annotations).Label);
            Assert.Equal(Center(changed), Center(applied.Candles[2]));

            var current = OpenSettings(0);
            Assert.Equal("Paramètres · N", current.Title);
            current.Test_SetValues(CandleDirectionConstraint.Bullish, 40, 90, 20, 70);
            Click(current, "Annuler");
            Assert.Same(applied, builder.Sequence);
            Assert.Empty(window.OwnedWindows);
            RightClick(new Point(10, 10));
            Assert.False(control.ContextMenu!.IsOpen);
        }
        finally
        {
            foreach (Window child in window.OwnedWindows.ToArray())
            {
                child.Close();
            }
            window.Close();
        }
    }

    private static decimal Center(CandlePreviewConfiguration candle) =>
        (candle.High + candle.Low) / 2m;
}
