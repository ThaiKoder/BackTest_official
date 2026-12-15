using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core.PriceAction;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Controls;

/// <summary>Compatibilité des objets manuels avec patterns, Replay, contextes, focus et CTRL.</summary>
[Collection(CandleChartTestCollection.Name)]
public sealed class ManualDrawingCompatibilityTests
{
    private static PatternDocument PatternWithDrawings()
    {
        var doc = PatternDocument.New(new PatternPresetLibrary().Items.ToArray());
        var id = doc.Sequence.Candles.Single().Id;
        var drawings = new List<PatternRectangle>
        {
            new(Guid.NewGuid(), RectangleAnchors.Left, 0, 1,
                new(id, CandleCharacteristic.High), new(id, CandleCharacteristic.Low))
            { Options = new() { Width = WidthMode.OpenRight } },
            new(Guid.NewGuid(), RectangleAnchors.Top, 0, 0,
                new(id, CandleCharacteristic.High), new(Guid.Empty, CandleCharacteristic.Low))
            {
                Options = new()
                {
                    Kind = PatternDrawingKind.HorizontalLine, Width = WidthMode.OpenRight,
                    Style = new(ShowFill: false, Border: "#FFAA00", Thickness: 3)
                }
            }
        };
        return doc with { Name = "Manuel", Rectangles = [.. drawings] };
    }

    private static ManualLine AddLine(CandleChartControl chart, ChartPoint a, ChartPoint b)
    {
        chart.Test_Manual.ActivateTool(ManualDrawingKind.Line);
        chart.Test_Manual.CommitPoint(a, 0);
        return (ManualLine)chart.Test_Manual.CommitPoint(b, 0)!;
    }

    private static void Draw(CandleChartControl chart)
    {
        using var context = new DrawingGroup().Open();
        chart.Render(context);
    }

    [AvaloniaFact]
    public void Pattern_Limit_Removal_And_New_Occurrences_Never_Touch_Manual_Lines()
    {
        using var data = new TemporaryBinaryDataset();
        var records = data.WriteNavigationDataset(1, 30);
        var store = new PatternDefinitionStore(data.DirectoryPath);
        var doc = PatternWithDrawings();
        doc.Save(store);
        var id = doc.Sequence.Id;
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(data.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        var window = new Window { Content = chart, Width = 1000, Height = 640 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            chart.Test_SetViewState(records[10].Ts / 1e9, 1, records[10].Open / 1e9, 1e-9);
            Draw(chart);
            ManualLine line = AddLine(chart,
                new ChartPoint(records[5].Ts, records[5].Open),
                new ChartPoint(records[9].Ts, records[9].High));
            ChartPoint first = line.First, second = line.Second;
            ManualStroke look = line.Stroke;

            using var indicators = new PatternChartIndicators(chart, store);
            var runtime = indicators.Add(id);
            Draw(chart);
            int occurrences = runtime.Occurrences.Count;
            Assert.True(occurrences > 3);

            // Limite d'occurrences modifiée : la ligne manuelle ne bouge pas.
            indicators.SetMaxOccurrences(id, 1);
            Draw(chart);
            indicators.SetMaxOccurrences(id, null);
            Draw(chart);
            Assert.Same(line, Assert.Single(chart.Test_Manual.Objects));

            // Nouvelle occurrence (avancement du Replay) : le tampon des occurrences change.
            chart.Test_SetReplayCutoff(records[6].Ts);
            Draw(chart);
            int early = runtime.Occurrences.Count;
            chart.Test_SetReplayCutoff(records[25].Ts);
            Draw(chart);
            Assert.NotEqual(early, runtime.Occurrences.Count);
            Assert.Same(line, Assert.Single(chart.Test_Manual.Objects));

            // Suppression du pattern : la ligne manuelle reste.
            indicators.Remove(id);
            Draw(chart);
            Assert.Same(line, Assert.Single(chart.Test_Manual.Objects));
            Assert.Equal((first, second, look), (line.First, line.Second, line.Stroke));
            Assert.Equal(ChartObjectOrigin.Manual, line.Origin);

            // Réciproquement : supprimer la ligne ne modifie pas les occurrences détectées.
            var again = indicators.Add(id);
            Draw(chart);
            int before = again.Occurrences.Count;
            chart.Test_Manual.Select(line);
            Assert.True(chart.Test_DeleteSelectedManualObject());
            Draw(chart);
            Assert.Equal(before, again.Occurrences.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Timeframe_Switch_Keeps_Lines_While_A_Dataset_Switch_Isolates_Them_And_Cancels_Drawing()
    {
        using var a = new TemporaryBinaryDataset();
        using var b = new TemporaryBinaryDataset();
        a.WriteNavigationDataset(1, 30);
        b.WriteNavigationDataset(1, 30);
        using var chart = new CandleChartControl();
        chart.Test_SetDataDirectory(a.DirectoryPath);
        chart.Test_InitializeFilesAndCandlesMode();
        var window = new Window { Content = chart, Width = 800, Height = 500 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            ManualLine line = AddLine(chart, new(1_000_000_000L, 5), new(9_000_000_000L, 8));

            // Interaction en cours + changement de timeframe (autre répertoire de cache, même dataset).
            chart.ToggleLineTool();
            chart.Test_Manual.CommitPoint(new(2_000_000_000L, 6), 0);
            Assert.True(chart.SwitchTimeframe(b.DirectoryPath, "1m"));
            Assert.False(chart.IsLineToolActive);
            Assert.Null(chart.Test_Manual.PendingFirst);
            Assert.Null(chart.Test_ManualSnap);
            Assert.Same(line, Assert.Single(chart.Test_Manual.Objects));

            // Changement de dataset pendant un déplacement : état nettoyé, ligne non transférée.
            chart.Test_Manual.Select(line);
            Assert.True(chart.Test_Manual.BeginDrag(line, 0));
            chart.Test_Manual.UpdateDrag(new(3_000_000_000L, 7));
            Assert.True(chart.SwitchTimeframe(b.DirectoryPath, "1m", preserveReplayState: false,
                drawingContext: b.DirectoryPath));
            Assert.Equal(ManualDrawingState.Idle, chart.Test_Manual.State);
            Assert.Empty(chart.Test_Manual.Objects);
            Assert.Null(chart.Test_Manual.Selected);
            Assert.Equal(new ChartPoint(1_000_000_000L, 5), line.First);   // déplacement annulé

            Assert.True(chart.SwitchTimeframe(a.DirectoryPath, "1m", preserveReplayState: false,
                drawingContext: a.DirectoryPath));
            Assert.Same(line, Assert.Single(chart.Test_Manual.Objects));
        }
        finally { window.Close(); }
    }

    private sealed class Harness : IDisposable
    {
        public TemporaryBinaryDataset Data = new();
        public CandleChartControl Chart = new();
        public Window Window;
        public List<(Key Key, bool Handled)> Keys = [];
        private static readonly long Start = new DateTimeOffset(
            2024, 1, 1, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() * 1_000_000_000L;
        public const long F = 1_000_000_000L;

        public Harness()
        {
            Data.WriteCandles("glbx-mdp3-20240101-20240101.ohlcv-1m.bin",
                new TemporaryBinaryDataset.Candle(Start, 100 * F, 110 * F, 90 * F, 105 * F, 10, 1),
                new TemporaryBinaryDataset.Candle(Start + 120_000_000_000L, 105 * F, 115 * F, 95 * F, 95 * F, 11, 1));
            File.Move(Data.WriteIndex((20240101, 20240101)), Data.PathFor("_index.bin"));
            Chart.Test_SetDataDirectory(Data.DirectoryPath);
            Window = new Window { Width = 800, Height = 520, Content = Chart };
            Window.AddHandler(InputElement.KeyDownEvent,
                (_, e) => Keys.Add((e.Key, e.Handled)), Avalonia.Interactivity.RoutingStrategies.Bubble, true);
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Chart.Test_SetViewState(Start / 1e9 + 120, 0.6, 105, 0.08);
            Chart.InvalidateVisual();
            Dispatcher.UIThread.RunJobs();
        }

        public Point Near() => new(Chart.Test_GetCandleCenterX(0) + 3, Chart.Test_PriceToY(110) - 3);
        public Point Win(Point p) => Chart.TranslatePoint(p, Window)!.Value;
        public void Key(Key key, RawInputModifiers m, PhysicalKey phys) { Window.KeyPress(key, m, phys, null); Dispatcher.UIThread.RunJobs(); }
        public void Release(Key key, RawInputModifiers m, PhysicalKey phys) { Window.KeyRelease(key, m, phys, null); Dispatcher.UIThread.RunJobs(); }
        public void Dispose() { Window.Close(); Chart.Dispose(); Data.Dispose(); }
    }

    [AvaloniaFact]
    public void Both_Ctrl_Keys_Keep_The_Snap_Until_The_Last_One_Is_Released()
    {
        using var h = new Harness();
        h.Chart.ToggleLineTool();
        Point far = new(h.Chart.Test_GetCandleCenterX(1), h.Chart.Test_PriceToY(130));
        h.Window.MouseMove(h.Win(far), RawInputModifiers.None);
        h.Window.MouseDown(h.Win(far), MouseButton.Left, RawInputModifiers.None);
        h.Window.MouseUp(h.Win(far), MouseButton.Left, RawInputModifiers.None);
        h.Window.MouseMove(h.Win(h.Near()), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(h.Chart.Test_ManualSnap);

        h.Key(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft);
        h.Key(Key.RightCtrl, RawInputModifiers.Control, PhysicalKey.ControlRight);
        Assert.NotNull(h.Chart.Test_ManualSnap);

        h.Release(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft);
        Assert.NotNull(h.Chart.Test_ManualSnap);   // l'autre CTRL est toujours maintenue
        h.Release(Key.RightCtrl, RawInputModifiers.None, PhysicalKey.ControlRight);
        Assert.Null(h.Chart.Test_ManualSnap);
    }

    [AvaloniaFact]
    public void Real_Window_Deactivation_Clears_Ctrl_Snap_And_Cancels_A_Drag()
    {
        using var h = new Harness();
        h.Chart.ToggleLineTool();
        h.Window.MouseMove(h.Win(h.Near()), RawInputModifiers.None);
        h.Key(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft);
        Assert.NotNull(h.Chart.Test_ManualSnap);

        // Désactivation réelle : le gestionnaire de WindowBase.Deactivated est invoqué par la fenêtre.
        var method = typeof(Avalonia.Controls.WindowBase).GetMethod(
            "HandleDeactivated", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Public)!;
        Assert.NotNull(method);
        method.Invoke(h.Window, null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(h.Chart.Test_Modifiers.IsControlDown);
        Assert.Null(h.Chart.Test_ManualSnap);
    }

    [AvaloniaFact]
    public void Ctrl_Alone_And_Ctrl_Shortcuts_Are_Never_Intercepted_And_Change_Nothing()
    {
        using var h = new Harness();
        ManualLine line = AddLine(h.Chart, new(1_000_000_000L, 5), new(9_000_000_000L, 8));
        ChartPoint a = line.First, b = line.Second;

        h.Key(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft);
        h.Key(Key.C, RawInputModifiers.Control, PhysicalKey.C);
        h.Key(Key.Z, RawInputModifiers.Control, PhysicalKey.Z);
        h.Release(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft);

        Assert.All(h.Keys, key => Assert.False(key.Handled));
        Assert.Same(line, Assert.Single(h.Chart.Test_Manual.Objects));
        Assert.Equal((a, b), (line.First, line.Second));
        Assert.Same(line, h.Chart.Test_Manual.Selected);   // la sélection n'est pas modifiée non plus
        Assert.Null(h.Chart.Test_ManualSnap);              // aucune accroche affichée hors dessin
        Assert.False(h.Chart.IsLineToolActive);
    }
}
