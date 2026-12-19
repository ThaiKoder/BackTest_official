using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using BacktestApp.Views;
using LucideAvalonia.Enum;
using MarketData.Core.PriceAction;

namespace DatasetToolTest.BackTestApp.Views;

/// <summary>
/// Strategy Builder view: the family of graphic tools, the temporal constraints of the candle settings, their labels and
/// their reference picked on the chart, and the absence of a second direction selector.
/// </summary>
public sealed class StrategyTimingViewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "strategy-timing-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Press(Control root, string label)
    {
        var button = root.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, label));
        Assert.True(button.IsEnabled, label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A real left click, in the window or in the popup that shows the control.</summary>
    private static void Tap(Control control, Point? at = null)
    {
        Dispatcher.UIThread.RunJobs();
        var root = TopLevel.GetTopLevel(control)!;
        var point = control.TranslatePoint(at ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
        root.MouseMove(point, RawInputModifiers.None);
        root.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        root.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Escape(Window window)
    {
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
    }

    private void Run(Action<Window, StrategyBuilderView> test)
    {
        var view = new StrategyBuilderView(new StrategyDefinitionStore(_root), new PatternDefinitionStore(_root));
        var window = new Window { Content = view, Width = 1600, Height = 1000 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try { test(window, view); }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    private static Guid AddObject(StrategyBuilderView view, int previous = 0)
    {
        view.AddFreeCandles();
        var id = view.Current!.Space.ObjectList[^1];
        view.ResizeLocalPattern(id, previous);
        Dispatcher.UIThread.RunJobs();
        return id;
    }

    private static CandlePreviewConfiguration Candle(StrategyBuilderView view, Guid owner, int barsAgo) =>
        view.Scenario!.Step(owner)!.Candle(barsAgo)!.Candle;

    private static CandlePreviewSettingsWindow Settings(Window window) =>
        Assert.IsType<CandlePreviewSettingsWindow>(Assert.Single(window.OwnedWindows));

    private static CandlePreviewSettingsWindow OpenSettings(Window window, StrategyBuilderView view, Guid owner, int barsAgo)
    {
        view.OpenCandleSettings(owner, Candle(view, owner, barsAgo).Id);
        Dispatcher.UIThread.RunJobs();
        return Settings(window);
    }

    private static void SetTime(Window window, StrategyBuilderView view, Guid owner, int barsAgo, string time)
    {
        var settings = OpenSettings(window, view, owner, barsAgo);
        Find<ComboBox>(settings, "TimingModeInput").SelectedIndex = 1;
        Find<TextBox>(settings, "TimingTimeInput").Text = time;
        Press(settings, "Appliquer");
        Assert.Empty(window.OwnedWindows);
    }

    private static string? Label(StrategyBuilderView view, Guid owner, int barsAgo)
    {
        view.ScenarioChart.FitAll();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();                     // The labels are those of the last frame.
        Dispatcher.UIThread.RunJobs();
        return view.ScenarioChart.TimingLabel(Candle(view, owner, barsAgo).Id)?.Text;
    }

    // ───────────── family of graphic tools ─────────────

    [AvaloniaFact]
    public void TheGraphicTools_AreOneToolbarButton_OpenedAndClosedByClickEscapeOrOutside() => Run((window, view) =>
    {
        AddObject(view);
        var menu = view.GraphicToolFamily.Menu;
        var line = Find<ToggleButton>(view, "ScenarioLineButton");
        var rectangle = Find<ToggleButton>(view, "ScenarioRectangleButton");
        var toolbar = Assert.IsType<StackPanel>(menu.Parent);
        Assert.DoesNotContain(line, toolbar.Children);                       // No permanent place in the toolbar.
        Assert.DoesNotContain(rectangle, toolbar.Children);
        Assert.Equal([line, rectangle], view.GraphicToolFamily.Tools);
        Assert.Equal(LucideIconNames.Shapes, view.GraphicToolFamily.ShownIcon);

        Tap(menu.Trigger);
        Assert.True(menu.IsOpen);
        Tap(menu.Trigger);                                                   // Second click.
        Assert.False(menu.IsOpen);
        Tap(menu.Trigger);
        Escape(window);
        Assert.False(menu.IsOpen);
        Tap(menu.Trigger);
        Assert.True(menu.IsOpen);
        Tap(view.ScenarioChart, new Point(view.ScenarioChart.Bounds.Width - 20, view.ScenarioChart.Bounds.Height / 2));
        Assert.False(menu.IsOpen);
        Assert.DoesNotContain("active", menu.Trigger.Classes);               // Opening and closing activates nothing.
    });

    [AvaloniaFact]
    public void ChoosingAGraphicTool_ActivatesIt_ClosesTheMenu_AndShowsItOnTheButton() => Run((window, view) =>
    {
        AddObject(view);
        var family = view.GraphicToolFamily;
        var line = Find<ToggleButton>(view, "ScenarioLineButton");
        var rectangle = Find<ToggleButton>(view, "ScenarioRectangleButton");
        Tap(family.Menu.Trigger);
        Tap(line);
        Assert.False(family.Menu.IsOpen);
        Assert.True(line.IsChecked);
        Assert.True(view.ScenarioChart.DrawingLine);
        Assert.Contains("active", family.Menu.Trigger.Classes);
        Assert.Equal(LucideIconNames.Minus, family.ShownIcon);
        Assert.Equal("Objets graphiques : Ligne", ToolTip.GetTip(family.Menu.Trigger));

        Tap(family.Menu.Trigger);
        Tap(rectangle);
        Assert.False(family.Menu.IsOpen);
        Assert.Equal((false, true), (line.IsChecked, rectangle.IsChecked));
        Assert.False(view.ScenarioChart.DrawingLine);
        Assert.Equal(LucideIconNames.Square, family.ShownIcon);

        Escape(window);                                                      // The tool itself is left with Escape.
        Assert.False(rectangle.IsChecked);
        Assert.DoesNotContain("active", family.Menu.Trigger.Classes);
        Assert.Equal(LucideIconNames.Shapes, family.ShownIcon);
    });

    [AvaloniaFact]
    public void AnotherToolInAFamily_ChangesNothingInTheToolbar()
    {
        var family = new ToolFamily("Family", "Objets", LucideIconNames.Shapes);
        var toolbar = new StackPanel { Children = { family.Menu } };
        var window = new Window { Content = toolbar, Width = 400, Height = 300 };
        window.Show();
        try
        {
            family.Add(new("A", LucideIconNames.Minus, "Ligne", ""));
            var added = family.Add(new("B", LucideIconNames.Circle, "Cercle", ""));
            Assert.Same(family.Menu, Assert.Single(toolbar.Children));
            Tap(family.Menu.Trigger);
            Tap(added);
            Assert.True(added.IsChecked);
            Assert.False(family.Menu.IsOpen);
            Assert.Equal(LucideIconNames.Circle, family.ShownIcon);
        }
        finally { window.Close(); }
    }

    // ───────────── candle settings ─────────────

    [AvaloniaFact]
    public void TheTemporalInputs_FollowTheMode() => Run((window, view) =>
    {
        var id = AddObject(view, 1);
        var settings = OpenSettings(window, view, id, 0);
        var mode = Find<ComboBox>(settings, "TimingModeInput");
        bool Shown(string name) => Find<Control>(settings, name).IsEffectivelyVisible;
        (bool Time, bool Date, bool Zone, bool Relative, bool Reference) State()
        {
            Dispatcher.UIThread.RunJobs();
            return (Shown("TimingTimeInput"), Shown("TimingDateInput"), Shown("TimingZoneInput"), Shown("TimingRelativeInput"),
                Shown("TimingReferenceInput"));
        }
        Assert.Equal(0, mode.SelectedIndex);
        Assert.Equal((false, false, false, false, false), State());
        mode.SelectedIndex = 1;
        Assert.Equal((true, false, true, true, false), State());
        Find<CheckBox>(settings, "TimingRelativeInput").IsChecked = true;
        Assert.Equal((true, false, true, true, true), State());
        mode.SelectedIndex = 2;
        Assert.Equal((false, true, true, false, false), State());
        mode.SelectedIndex = 3;
        Assert.Equal((true, true, true, false, false), State());

        // What is missing is said, and nothing is applied.
        var before = view.Current;
        Press(settings, "Appliquer");
        Assert.Same(settings, Settings(window));
        Assert.Contains(settings.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Indiquez une heure au format HH:mm.");
        Find<TextBox>(settings, "TimingTimeInput").Text = "20:00";
        Press(settings, "Appliquer");
        Assert.Same(before, view.Current);
        Find<CalendarDatePicker>(settings, "TimingDateInput").SelectedDate = new DateTime(2026, 12, 18);
        Press(settings, "Appliquer");
        Assert.Equal(new CandleTiming(CandleTimingMode.DateTime, StrategyTime.NewYork, new TimeOnly(20, 0), new DateOnly(2026, 12, 18)),
            Candle(view, id, 0).Timing);
        Assert.Equal("18/12/2026 20:00", Label(view, id, 0));

        settings = OpenSettings(window, view, id, 0);                        // Reopened on the saved values.
        Assert.Equal((3, "20:00"), (Find<ComboBox>(settings, "TimingModeInput").SelectedIndex, Find<TextBox>(settings, "TimingTimeInput").Text));
        Find<ComboBox>(settings, "TimingModeInput").SelectedIndex = 0;
        Press(settings, "Appliquer");
        Assert.Null(Candle(view, id, 0).Timing);
        Assert.Null(Label(view, id, 0));
    });

    [AvaloniaFact]
    public void TheDirection_IsOnlySetByClickingTheCandle_AndIsKeptByTheSettings() => Run((window, view) =>
    {
        var id = AddObject(view);
        var settings = OpenSettings(window, view, id, 0);
        Assert.DoesNotContain(settings.GetLogicalDescendants().OfType<ComboBox>(), c => c.ItemsSource is CandleDirectionConstraint[]);
        Assert.DoesNotContain(settings.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Direction");

        // The window is not modal: a direction chosen meanwhile by clicking the candle is not undone by « Appliquer ».
        view.ScenarioChart.FitAll();
        Tap(view.ScenarioChart, view.ScenarioChart.CandleCenter(id, 0));
        Assert.True(view.CandleBar.IsVisible);
        Press(view.CandleBar, "Bearish");
        Assert.Equal(CandleDirectionConstraint.Bearish, Candle(view, id, 0).Direction);
        Find<ComboBox>(settings, "TimingModeInput").SelectedIndex = 1;
        Find<TextBox>(settings, "TimingTimeInput").Text = "9:30";
        Press(settings, "Appliquer");
        var candle = Candle(view, id, 0);
        Assert.Equal((CandleDirectionConstraint.Bearish, new TimeOnly(9, 30)), (candle.Direction, candle.Timing!.Time!.Value));
    });

    // ───────────── labels, references, modes ─────────────

    [AvaloniaFact]
    public void TheLabels_FollowTheConstraints_StayAwayFromTheCandles_AndOpenTheSameSettings() => Run((window, view) =>
    {
        var id = AddObject(view, 1);
        SetTime(window, view, id, 1, "20:00");
        SetTime(window, view, id, 0, "01:00");
        Assert.Equal(("20:00", "01:00"), (Label(view, id, 1), Label(view, id, 0)));

        // Relation with N-1, chosen in the list: its order imposes « Après ».
        var settings = OpenSettings(window, view, id, 0);
        Find<CheckBox>(settings, "TimingRelativeInput").IsChecked = true;
        var reference = Find<ComboBox>(settings, "TimingReferenceInput");
        reference.SelectedItem = ((IEnumerable<CandleTimingChoice>)reference.ItemsSource!).Single();
        Assert.Equal((1, false), (Find<ComboBox>(settings, "TimingPositionInput").SelectedIndex, Find<ComboBox>(settings, "TimingPositionInput").IsEnabled));
        Press(settings, "Appliquer");
        Assert.Equal(new CandleTimingRelation(Candle(view, id, 1).Id, CandleTimingPosition.After), Candle(view, id, 0).Timing!.Relation);
        Assert.Equal("01:00 +1J", Label(view, id, 0));

        foreach (var axis in new[] { StrategyTimeAxisMode.Proportional, StrategyTimeAxisMode.Compressed })
        {
            Find<ComboBox>(view, "ScenarioTimeAxisInput").SelectedIndex = axis == StrategyTimeAxisMode.Compressed ? 1 : 0;
            Assert.Equal("01:00 +1J", Label(view, id, 0));
            foreach (int bar in new[] { 0, 1 })
                Assert.DoesNotContain(view.ScenarioChart.CandleAreas,
                    c => c.Intersects(view.ScenarioChart.TimingLabel(Candle(view, id, bar).Id)!.Value.Box));
        }

        // The reference is dynamic: changing it changes the shift shown on the candle that depends on it.
        SetTime(window, view, id, 1, "00:30");
        Assert.Equal("01:00", Label(view, id, 0));
        view.Undo();
        Assert.Equal(new TimeOnly(20, 0), Candle(view, id, 1).Timing!.Time);
        Assert.Equal("01:00 +1J", Label(view, id, 0));
        view.Redo();
        Assert.Equal("01:00", Label(view, id, 0));

        // Clicking the label opens the settings of its candle, the same window as the menu.
        var label = view.ScenarioChart.TimingLabel(Candle(view, id, 0).Id)!.Value.Box;
        Tap(view.ScenarioChart, label.Center);
        settings = Settings(window);
        Assert.Equal("01:00", Find<TextBox>(settings, "TimingTimeInput").Text);
        view.OpenCandleSettings(id, Candle(view, id, 0).Id);
        Assert.Same(settings, Settings(window));

        // N-1 is now a reference: it cannot be removed from the pattern.
        settings.Close();
        view.ResizeLocalPattern(id, 0);
        Assert.Equal(1, view.Scenario!.Step(id)!.Sequence.PreviousCandleCount);
    });

    [AvaloniaFact]
    public void AReference_IsPickedOnTheChart_AcrossObjects_AndEscapeCancels() => Run((window, view) =>
    {
        var first = AddObject(view);
        var second = AddObject(view);
        SetTime(window, view, first, 0, "01:00");
        SetTime(window, view, second, 0, "20:00");
        var chart = view.ScenarioChart;
        var settings = OpenSettings(window, view, second, 0);
        Find<CheckBox>(settings, "TimingRelativeInput").IsChecked = true;
        Find<ComboBox>(settings, "TimingPositionInput").SelectedIndex = 0;
        Press(settings, "Choisir sur le graphique");
        Assert.True(view.IsPickingReference);
        chart.Focus();
        Escape(window);
        Assert.False(view.IsPickingReference);

        Press(settings, "Choisir sur le graphique");
        chart.FitAll();
        Tap(chart, chart.CandleCenter(second, 0));                           // Itself: refused, still waiting.
        Assert.True(view.IsPickingReference);
        Tap(chart, chart.CandleCenter(first, 0));
        Assert.False(view.IsPickingReference);
        Press(settings, "Appliquer");
        Assert.Equal(new CandleTimingRelation(Candle(view, first, 0).Id, CandleTimingPosition.Before), Candle(view, second, 0).Timing!.Relation);
        Assert.Equal("20:00 −1J", Label(view, second, 0));

        // The first candle can no longer refer to the second one (cycle).
        settings = OpenSettings(window, view, first, 0);
        Assert.Empty((IEnumerable<CandleTimingChoice>)Find<ComboBox>(settings, "TimingReferenceInput").ItemsSource!);
        settings.Close();
        // Closing a window that waits for a reference stops waiting.
        settings = OpenSettings(window, view, second, 0);
        Press(settings, "Choisir sur le graphique");
        settings.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.False(view.IsPickingReference);
    });

    [AvaloniaFact]
    public void ManualMode_ShowsAndEditsTheSameConstraints_AndTheSavedConstructionKeepsThem() => Run((window, view) =>
    {
        var id = AddObject(view, 1);
        SetTime(window, view, id, 1, "20:00");
        view.SetMode(false);
        Dispatcher.UIThread.RunJobs();
        Press(view, "N");                                                    // Entry of a candle without constraint.
        var settings = Settings(window);
        Find<ComboBox>(settings, "TimingModeInput").SelectedIndex = 1;
        Find<TextBox>(settings, "TimingTimeInput").Text = "01:00";
        Press(settings, "Appliquer");
        string[] Entries() => Find<WrapPanel>(view, "CandleTimings").Children.OfType<Button>().Select(b => b.Content!.ToString()!).ToArray();
        string previous = Candle(view, id, 1).ReferenceLabel;
        Assert.Equal([$"{previous} · 20:00", "N · 01:00"], Entries());
        view.SetMode(true);
        Assert.Equal("01:00", Label(view, id, 0));
        view.Undo();
        Assert.Null(Label(view, id, 0));
        Assert.Equal([$"{previous} · 20:00", "N"], Entries());
        view.Redo();

        Find<Button>(view, "SaveStrategyButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var saved = Assert.Single(new StrategyDefinitionStore(_root).Constructions().LoadAll());
        var candles = saved.WithLocalPatterns(new Dictionary<Guid, PatternDocument>())[id].Sequence.Candles;
        Assert.Equal([new TimeOnly(20, 0), new TimeOnly(1, 0)], candles.Select(c => c.Timing!.Time!.Value));
    });

    [AvaloniaFact]
    public void TheMarketTest_FramesEachPlacedCandle()
    {
        var bars = Enumerable.Range(0, 6).Select(i => new PriceActionCandle(i * 60L, 10, 12, 9, 11, 1, true)).ToArray();
        const PatternMarketOutcome yes = PatternMarketOutcome.Detected, no = PatternMarketOutcome.NotDetected;
        var test = new PatternMarketTest([.. bars], [no, no, no, no, no, yes], 2) { Focus = 5 };
        Assert.Equal([3, 4, 5], test.FocusBars());
        test = test with { Placements = new Dictionary<int, IReadOnlyList<int>> { [5] = [0, 4, 5] } };
        Assert.Equal([0, 1, 5], test.FocusBars());
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(100, 100));
        using var context = bitmap.CreateDrawingContext();
        test.Render(context, new Rect(0, 0, 100, 100), t => t / 4d, p => 100 - (double)p * 5, 60);
    }
}
