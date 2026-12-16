using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using BacktestApp.Windowing;
using MarketData.Core.PriceAction;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class PriceActionCandleSequenceTests
{
    [AvaloniaFact]
    public void SpecializedControlBuildsSharedGeometryAndDeterministicHitPayloads()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(1);
        var control = new PriceActionCandleSequenceControl { Sequence = sequence };

        control.Test_RebuildGeometry();
        CandlePreviewGeometrySnapshot current = control.Test_Geometries.Single(item => item.BarsAgo == 0);
        CandleZoneSelection high = control.Test_Hit(current.CenterX, current.HighY)!;
        CandleZoneSelection bodyTop = control.Test_Hit(current.CenterX, current.BodyTopY)!;

        Assert.Equal(sequence.Id, high.PresetId);
        Assert.Equal(CandleInteractionZone.High, high.SelectedZone);
        Assert.Equal(CandleCharacteristic.High, high.SelectedCharacteristic);
        Assert.Equal("N", high.CandleReference);
        Assert.Equal("High(N)", high.MarketReference);
        Assert.Equal(CandleInteractionZone.BodyTop, bodyTop.SelectedZone);
        Assert.Equal(CandleCharacteristic.BodyHigh, bodyTop.SelectedCharacteristic);
        Assert.Equal(current.HighY,
            control.Test_Geometries.Single(item => item.BarsAgo == 1).HighY, 8);
        // The colour follows the direction state: blue for Both, whatever the prices.
        CandlePreviewConfiguration candle = sequence.Candles.Single(item => item.BarsAgo == 0);
        Assert.Equal(ChartPalette.CandleBoth, PriceActionCandleSequenceControl.Test_Color(
            candle with { Direction = CandleDirectionConstraint.Both, Open = 70, Close = 40 }));
        Assert.Equal(ChartPalette.Positive, PriceActionCandleSequenceControl.Test_Color(
            candle with { Direction = CandleDirectionConstraint.Bullish }));
        Assert.Equal(ChartPalette.Negative, PriceActionCandleSequenceControl.Test_Color(
            candle with { Direction = CandleDirectionConstraint.Bearish }));
        MenuItem settings = Assert.IsType<MenuItem>(Assert.Single(control.ContextMenu!.Items));
        Assert.Equal("Paramètres", settings.Header);
    }

    [AvaloniaFact]
    public void AnnotationsAppearOnlyForExplicitChangesAndFollowDirectionPlacement()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(2);
        var initial = new PriceActionCandleSequenceControl { Sequence = sequence };
        initial.Test_RebuildGeometry();
        Assert.Empty(initial.Test_Annotations);

        CandlePreviewConfiguration bearish = sequence.Candles.Single(candle =>
            candle.BarsAgo == 2);
        sequence = sequence.UpdateCandle(bearish with
        {
            Direction = CandleDirectionConstraint.Bearish
        });
        CandlePreviewConfiguration bullish = sequence.Candles.Single(candle =>
            candle.BarsAgo == 1);
        sequence = sequence.UpdateCandle(bullish with
        {
            Direction = CandleDirectionConstraint.Bullish
        });
        var changed = new PriceActionCandleSequenceControl { Sequence = sequence };
        changed.Test_RebuildGeometry();

        Assert.Equal(2, changed.Test_Annotations.Count);
        Assert.Contains(changed.Test_Annotations, annotation =>
            annotation.Label == "N - 2" && annotation.IsAbove);
        Assert.Contains(changed.Test_Annotations, annotation =>
            annotation.Label == "N - 1" && !annotation.IsAbove);
        Assert.All(changed.Test_Annotations.Where(annotation => annotation.IsAbove), annotation =>
            Assert.True(annotation.AnnotationY < annotation.WickY - 6));
        Assert.All(changed.Test_Annotations.Where(annotation => !annotation.IsAbove), annotation =>
            Assert.True(annotation.AnnotationY >= annotation.WickY + 6));
        Assert.DoesNotContain(changed.Test_Annotations, annotation => annotation.Label == "N");
    }

    [AvaloniaFact]
    public void PointerHoverClickAndContextMenuUseTheRenderedCandleGeometry()
    {
        var control = new PriceActionCandleSequenceControl
        {
            Sequence = CandleSequencePreview.Create(1)
        };
        var window = new Window { Width = 320, Height = 240, Content = control };
        CandleZoneSelection? clicked = null;
        control.ZoneClicked += (_, selection) => clicked = selection;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            control.Test_RebuildGeometry();
            CandlePreviewGeometrySnapshot geometry = control.Test_Geometries.Single(item =>
                item.BarsAgo == 1);
            Point high = control.TranslatePoint(
                new Point(geometry.CenterX, geometry.HighY), window)!.Value;

            window.MouseMove(high, RawInputModifiers.None);
            Assert.Equal(CandleInteractionZone.High, control.Test_HoveredZone);
            window.MouseDown(high, MouseButton.Left, RawInputModifiers.None);
            Assert.Equal(CandleCharacteristic.High, clicked?.SelectedCharacteristic);

            Point low = control.TranslatePoint(
                new Point(geometry.CenterX, geometry.LowY), window)!.Value;
            window.MouseMove(low, RawInputModifiers.None);
            Assert.Equal(CandleInteractionZone.Low, control.Test_HoveredZone);

            Point bodyTop = control.TranslatePoint(
                new Point(geometry.CenterX, geometry.BodyTopY), window)!.Value;
            window.MouseMove(bodyTop, RawInputModifiers.None);
            Assert.Equal(CandleInteractionZone.BodyTop, control.Test_HoveredZone);

            Point bodyBottom = control.TranslatePoint(
                new Point(geometry.CenterX, geometry.BodyBottomY), window)!.Value;
            window.MouseMove(bodyBottom, RawInputModifiers.None);
            Assert.Equal(CandleInteractionZone.BodyBottom, control.Test_HoveredZone);

            Point body = control.TranslatePoint(
                new Point(geometry.CenterX, (geometry.BodyTopY + geometry.BodyBottomY) / 2),
                window)!.Value;
            window.MouseDown(body, MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(control.ContextMenu!.IsOpen);
            Guid? settingsCandleId = null;
            control.SettingsRequested += (_, candleId) => settingsCandleId = candleId;
            MenuItem settings = Assert.IsType<MenuItem>(Assert.Single(control.ContextMenu.Items));
            settings.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(geometry.CandleId, settingsCandleId);

            window.MouseMove(new Point(window.Bounds.Right - 2, window.Bounds.Bottom - 2),
                RawInputModifiers.None);
            Assert.Null(control.Test_HoveredZone);
        }
        finally
        {
            control.ContextMenu?.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SettingsWindowValidatesOhlcAndKeepsEachCandleIdentity()
    {
        CandlePreviewConfiguration candle = CandleSequencePreview.Create(0).Candles[0];
        var dialog = new CandlePreviewSettingsWindow(candle);

        dialog.Test_SetValues(CandleDirectionConstraint.Bearish, 70, 90, 20, 40);
        CandlePreviewConfiguration valid = dialog.Test_CreateResult()!;

        Assert.Equal(candle.Id, valid.Id);
        Assert.Equal(candle.BarsAgo, valid.BarsAgo);
        Assert.Equal(CandleDirectionConstraint.Bearish, valid.Direction);
        Assert.True(valid.IsOhlcExplicitlyModified);

        dialog.Test_SetValues(CandleDirectionConstraint.Both, 70, 50, 20, 40);
        Assert.Null(dialog.Test_CreateResult());
    }

    [AvaloniaFact]
    public async Task SettingsWindowApplyAndCancelButtonsReturnTheExpectedResult()
    {
        CandlePreviewConfiguration candle = CandleSequencePreview.Create(0).Candles[0];
        var owner = new Window { Width = 480, Height = 480 };
        try
        {
            owner.Show();
            var applyDialog = new CandlePreviewSettingsWindow(candle);
            Task<CandlePreviewConfiguration?> applyTask =
                WindowManager.Open(owner, applyDialog).Result;
            Assert.True(owner.IsEnabled);
            Assert.False(applyTask.IsCompleted);
            Dispatcher.UIThread.RunJobs();
            applyDialog.Test_SetValues(CandleDirectionConstraint.Bullish, 40, 90, 20, 70);
            Button apply = applyDialog.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Appliquer"));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            CandlePreviewConfiguration applied = Assert.IsType<CandlePreviewConfiguration>(
                await applyTask);
            Assert.Equal(CandleDirectionConstraint.Bullish, applied.Direction);
            Assert.Equal(70, applied.Close);

            var cancelDialog = new CandlePreviewSettingsWindow(candle);
            Task<CandlePreviewConfiguration?> cancelTask =
                WindowManager.Open(owner, cancelDialog).Result;
            Dispatcher.UIThread.RunJobs();
            cancelDialog.Test_SetValues(CandleDirectionConstraint.Bearish, 70, 90, 20, 40);
            Button cancel = cancelDialog.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, "Annuler"));
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(await cancelTask);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void OverlappingDojiZonesExposeEquivalentCandidatesDeterministically()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(0);
        CandlePreviewConfiguration candle = sequence.Candles[0];
        sequence = sequence.UpdateCandle(candle with
        {
            Open = 50,
            High = 50,
            Low = 50,
            Close = 50,
            IsOhlcExplicitlyModified = true
        });
        var control = new PriceActionCandleSequenceControl { Sequence = sequence };
        control.Test_RebuildGeometry();
        CandlePreviewGeometrySnapshot geometry = Assert.Single(control.Test_Geometries);

        CandleZoneSelection selection = control.Test_Hit(geometry.CenterX, geometry.HighY)!;

        Assert.Equal(CandleInteractionZone.High, selection.SelectedZone);
        Assert.Contains(CandleCharacteristic.High, selection.EquivalentCandidates);
        Assert.Contains(CandleCharacteristic.Low, selection.EquivalentCandidates);
        Assert.Contains(CandleCharacteristic.BodyHigh, selection.EquivalentCandidates);
    }
}
