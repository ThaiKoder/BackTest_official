using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Views;
using MarketData.Core.PriceAction;

namespace TestUnit_DatasetTool.BackTestApp.Views;

public sealed class PriceActionCandleSequenceTests
{
    [Fact]
    public void CatalogKeepsExistingCandlesAndAddsConditionalSequence()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();

        Assert.Contains(catalog, item => item.Id == "source.candle.current");
        Assert.Contains(catalog, item => item.Id == "source.candle.select");
        PriceActionCatalogEntry sequence = Assert.Single(catalog, item =>
            item.Id == "source.candle.sequence");
        Assert.Equal(CandleSequencePreview.DefaultPreviousCandleCount,
            sequence.Parameters.Single(parameter => parameter.Key == "previousCandleCount").DefaultValue);
        PriceActionParameterMetadata count = sequence.Parameters.Single(parameter =>
            parameter.Key == "previousCandleCount");
        Assert.Equal(0, count.Minimum);
        Assert.Equal(CandleSequencePreview.MaximumPreviousCandleCount, count.Maximum);
    }

    [AvaloniaFact]
    public void SpecializedControlBuildsSharedGeometryAndDeterministicHitPayloads()
    {
        CandleSequencePreview sequence = CandleSequencePreview.Create(1);
        var control = new PriceActionCandleSequenceControl { Sequence = sequence };

        control.Test_RebuildGeometry();
        CandlePreviewGeometrySnapshot current = control.Test_Geometries.Single(item => item.BarsAgo == 0);
        CandleZoneSelection high = control.Test_Hit(current.CenterX, current.HighY)!;
        CandleZoneSelection bodyTop = control.Test_Hit(current.CenterX, current.BodyTopY)!;

        Assert.Equal(CandleInteractionZone.High, high.SelectedZone);
        Assert.Equal(CandleCharacteristic.High, high.SelectedCharacteristic);
        Assert.Equal("N", high.CandleReference);
        Assert.Equal("High(N)", high.MarketReference);
        Assert.Equal(CandleInteractionZone.BodyTop, bodyTop.SelectedZone);
        Assert.Equal(CandleCharacteristic.BodyHigh, bodyTop.SelectedCharacteristic);
        Assert.Equal(current.HighY,
            control.Test_Geometries.Single(item => item.BarsAgo == 1).HighY, 8);
        Assert.Equal(ChartPalette.Accent,
            PriceActionCandleSequenceControl.Test_Color(CandleDirectionConstraint.Both));
        Assert.Equal(ChartPalette.Positive,
            PriceActionCandleSequenceControl.Test_Color(CandleDirectionConstraint.Bullish));
        Assert.Equal(ChartPalette.Negative,
            PriceActionCandleSequenceControl.Test_Color(CandleDirectionConstraint.Bearish));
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
        Assert.DoesNotContain(changed.Test_Annotations, annotation => annotation.Label == "N");
    }

    [AvaloniaFact]
    public void PointerHoverClickAndContextMenuUseTheRenderedCandleGeometry()
    {
        var control = new PriceActionCandleSequenceControl
        {
            Sequence = CandleSequencePreview.Create(0)
        };
        var window = new Window { Width = 320, Height = 240, Content = control };
        CandleZoneSelection? clicked = null;
        control.ZoneClicked += (_, selection) => clicked = selection;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            control.Test_RebuildGeometry();
            CandlePreviewGeometrySnapshot geometry = Assert.Single(control.Test_Geometries);
            Point high = control.TranslatePoint(
                new Point(geometry.CenterX, geometry.HighY), window)!.Value;

            window.MouseMove(high, RawInputModifiers.None);
            Assert.Equal(CandleInteractionZone.High, control.Test_HoveredZone);
            window.MouseDown(high, MouseButton.Left, RawInputModifiers.None);
            Assert.Equal(CandleCharacteristic.High, clicked?.SelectedCharacteristic);

            Point body = control.TranslatePoint(
                new Point(geometry.CenterX, (geometry.BodyTopY + geometry.BodyBottomY) / 2),
                window)!.Value;
            window.MouseDown(body, MouseButton.Right, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(control.ContextMenu!.IsOpen);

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
    public void CanvasUsesSpecializedSequenceAndUndoRedoRestoresCountAndIds()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry entry = catalog.Single(item => item.Id == "source.candle.sequence");
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration node = store.Add(
            entry,
            entry.Parameters.ToDictionary(parameter => parameter.Key, parameter => parameter.DefaultValue),
            entry.DefaultDisplay);
        var canvas = new PriceActionNodeCanvas();
        canvas.Initialize(store, catalog);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, canvas.Test_CandleSequenceCount);
        Assert.Equal(6, node.CandleSequence!.Candles.Count);
        Guid currentId = node.CandleSequence.Candles.Single(candle => candle.BarsAgo == 0).Id;

        canvas.Test_SetPreviousCandleCount(node.Id, 2);
        Assert.Equal(3, Assert.Single(store.Items).CandleSequence!.Candles.Count);
        Assert.Equal(currentId, Assert.Single(store.Items).CandleSequence!.Candles
            .Single(candle => candle.BarsAgo == 0).Id);
        canvas.Test_Undo();

        Assert.Equal(6, Assert.Single(store.Items).CandleSequence!.Candles.Count);
        canvas.Test_Redo();
        Assert.Equal(3, Assert.Single(store.Items).CandleSequence!.Candles.Count);
    }

    [AvaloniaFact]
    public void CandleSettingsParticipateInUndoRedoForDirectionAndOhlc()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry entry = catalog.Single(item => item.Id == "source.candle.sequence");
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration node = store.Add(
            entry,
            entry.Parameters.ToDictionary(parameter => parameter.Key, parameter => parameter.DefaultValue),
            entry.DefaultDisplay);
        var canvas = new PriceActionNodeCanvas();
        canvas.Initialize(store, catalog);
        CandlePreviewConfiguration original = node.CandleSequence!.Candles.Single(candle =>
            candle.BarsAgo == 0);

        canvas.Test_ApplyCandleSettings(node.Id, original with
        {
            Open = 40,
            High = 90,
            Low = 20,
            Close = 70,
            Direction = CandleDirectionConstraint.Bullish,
            IsOhlcExplicitlyModified = true
        });
        CandlePreviewConfiguration changed = Assert.Single(store.Items).CandleSequence!.Candles
            .Single(candle => candle.BarsAgo == 0);
        Assert.Equal(CandleDirectionConstraint.Bullish, changed.Direction);
        Assert.Equal(90, changed.High);

        canvas.Test_Undo();
        Assert.Equal(original, Assert.Single(store.Items).CandleSequence!.Candles.Single(candle =>
            candle.BarsAgo == 0));

        canvas.Test_Redo();
        CandlePreviewConfiguration redone = Assert.Single(store.Items).CandleSequence!.Candles
            .Single(candle => candle.BarsAgo == 0);
        Assert.Equal(CandleDirectionConstraint.Bullish, redone.Direction);
        Assert.Equal(20, redone.Low);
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

    [Fact]
    public void SchemaThreeRoundTripPreservesSequenceAndRejectsInvalidOhlc()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry entry = catalog.Single(item => item.Id == "source.candle.sequence");
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration node = store.Add(
            entry,
            entry.Parameters.ToDictionary(parameter => parameter.Key, parameter => parameter.DefaultValue),
            entry.DefaultDisplay);
        CandlePreviewConfiguration current = node.CandleSequence!.Candles.Single(candle => candle.BarsAgo == 0);
        store.Update(node with
        {
            CandleSequence = node.CandleSequence.UpdateCandle(current with
            {
                Direction = CandleDirectionConstraint.Bullish
            })
        });

        string json = PriceActionWorkspaceDocumentSerializer.Export(store, catalog);
        var restored = new PriceActionConfigurationStore();
        PriceActionWorkspaceDocument document = PriceActionWorkspaceDocumentSerializer.Import(
            json, restored, catalog);

        Assert.Equal(3, document.SchemaVersion);
        CandleSequencePreview sequence = Assert.Single(restored.Items).CandleSequence!;
        Assert.Equal(node.CandleSequence.Id, sequence.Id);
        Assert.Equal(current.Id, sequence.Candles.Single(candle => candle.BarsAgo == 0).Id);
        Assert.Equal(CandleDirectionConstraint.Bullish,
            sequence.Candles.Single(candle => candle.BarsAgo == 0).Direction);

        string invalid = json.Replace("\"high\": 70", "\"high\": 1", StringComparison.Ordinal);
        Assert.Throws<System.Text.Json.JsonException>(() =>
            PriceActionWorkspaceDocumentSerializer.Import(
                invalid, new PriceActionConfigurationStore(), catalog));
    }

    [Fact]
    public void SchemaThreeRejectsNegativeBarsAgoAndDuplicateCandleIds()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry entry = catalog.Single(item => item.Id == "source.candle.sequence");
        var store = new PriceActionConfigurationStore();
        store.Add(
            entry,
            entry.Parameters.ToDictionary(parameter => parameter.Key, parameter => parameter.DefaultValue),
            entry.DefaultDisplay);
        string json = PriceActionWorkspaceDocumentSerializer.Export(store, catalog);

        System.Text.Json.Nodes.JsonObject negative =
            System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        System.Text.Json.Nodes.JsonArray negativeCandles = negative["nodes"]![0]![
            "candleSequence"]!["candles"]!.AsArray();
        negativeCandles[0]!["barsAgo"] = -1;
        Assert.Throws<System.Text.Json.JsonException>(() =>
            PriceActionWorkspaceDocumentSerializer.Import(
                negative.ToJsonString(), new PriceActionConfigurationStore(), catalog));

        System.Text.Json.Nodes.JsonObject duplicate =
            System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        System.Text.Json.Nodes.JsonArray duplicateCandles = duplicate["nodes"]![0]![
            "candleSequence"]!["candles"]!.AsArray();
        duplicateCandles[1]!["id"] = duplicateCandles[0]!["id"]!.DeepClone();
        Assert.Throws<System.Text.Json.JsonException>(() =>
            PriceActionWorkspaceDocumentSerializer.Import(
                duplicate.ToJsonString(), new PriceActionConfigurationStore(), catalog));
    }

    [Fact]
    public void WorkspaceValidatorRejectsSequenceAndCandleIdsDuplicatedAcrossNodes()
    {
        IReadOnlyList<PriceActionCatalogEntry> catalog = PriceActionWorkspaceCatalog.CreateDefault();
        PriceActionCatalogEntry entry = catalog.Single(item => item.Id == "source.candle.sequence");
        var store = new PriceActionConfigurationStore();
        PriceActionWorkspaceConfiguration first = store.Add(
            entry,
            entry.Parameters.ToDictionary(parameter => parameter.Key, parameter => parameter.DefaultValue),
            entry.DefaultDisplay);
        PriceActionWorkspaceConfiguration second = store.Add(
            entry,
            entry.Parameters.ToDictionary(parameter => parameter.Key, parameter => parameter.DefaultValue),
            entry.DefaultDisplay);
        PriceActionWorkspaceConfiguration invalid = second with
        {
            CandleSequence = first.CandleSequence
        };

        IReadOnlyList<string> errors = PriceActionWorkspaceValidator.Validate(
            [first, invalid],
            [],
            catalog,
            requireCompleteInputs: false);

        Assert.Contains("Candle sequence identifiers must be unique.", errors);
        Assert.Contains("Preview candle identifiers must be unique across the workspace.", errors);
    }
}
