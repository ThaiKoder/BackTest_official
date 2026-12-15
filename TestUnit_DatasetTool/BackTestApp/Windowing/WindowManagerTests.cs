using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using BacktestApp.Views;
using BacktestApp.Windowing;
using MarketData.Core.PriceAction;
using System.Diagnostics;
using static BacktestApp.Controls.PatternTermKind;

namespace DatasetToolTest.BackTestApp.Windowing;

public sealed class WindowManagerTests
{
    private static Window ShowRoot()
    {
        var root = new Window { Width = 640, Height = 480 };
        root.Show();
        Dispatcher.UIThread.RunJobs();
        return root;
    }

    private static PopupWindow Popup(string title, Control? content = null) =>
        new() { Title = title, Width = 320, Height = 240, Content = content };

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 5_000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.ElapsedMilliseconds < timeoutMs)
        {
            await Task.Delay(5);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition(), $"Condition not reached within {timeoutMs} ms.");
    }

    [AvaloniaFact]
    public void OpenReturnsAtOnceAndKeepsEveryWindowInteractive()
    {
        var root = ShowRoot();
        try
        {
            var child = new PopupWindow<int?> { Title = "child" };
            var handle = WindowManager.Open(root, child);

            Assert.True(handle.IsOpen);
            Assert.False(handle.Result.IsCompleted);
            Assert.True(root.IsEnabled);
            Assert.Same(root, child.Owner);
            Assert.Same(root, WindowManager.GetParent(child));
            Assert.Contains("popup", child.Classes);

            var sibling = WindowManager.Open(root, Popup("sibling"));
            var other = WindowManager.Open<PopupWindow>(root);
            Assert.Equal(3, root.OwnedWindows.Count);
            Assert.True(child.IsEnabled && sibling.Window.IsEnabled && other.Window.IsEnabled);

            child.CloseWith(4);
            Dispatcher.UIThread.RunJobs();
            Assert.True(handle.Result.IsCompletedSuccessfully);
            Assert.Equal(4, handle.Result.Result);
            Assert.True(sibling.IsOpen);
            Assert.True(other.IsOpen);
            Assert.True(root.IsVisible);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public void PopupChromeShowsTheLucideIconsAndTheContentCommands()
    {
        var root = ShowRoot();
        try
        {
            var command = new Button { Content = "Action" };
            var popup = new PopupWindow { Title = "chrome", Width = 320, Height = 240, TitleBarContent = command };
            WindowManager.Open(root, popup);
            Dispatcher.UIThread.RunJobs();

            var icons = popup.GetVisualDescendants().OfType<LucideAvalonia.Lucide>().ToArray();
            Assert.Equal(2, icons.Length);
            Assert.All(icons, icon =>
            {
                var image = icon.GetVisualDescendants().OfType<Image>().Single();
                Assert.True(image.Bounds.Width > 0 && image.Bounds.Height > 0);
            });
            Assert.True(command.IsEffectivelyVisible);
            Assert.True(command.Bounds.Height > 0);

            popup.CanResize = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Single(popup.GetVisualDescendants().OfType<LucideAvalonia.Lucide>(), l => l.IsEffectivelyVisible);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public void TheCallingWindowBecomesTheParentWhateverWindowHasTheFocus()
    {
        var root = ShowRoot();
        try
        {
            var callerButton = new Button();
            var settings = WindowManager.Open(root, Popup("settings", callerButton));
            root.Activate();

            var advanced = WindowManager.Open(callerButton, Popup("advanced", new TextBlock()));
            var deeper = WindowManager.Open((Control)advanced.Window.Content!, Popup("deeper"));

            Assert.Same(settings.Window, WindowManager.GetParent(advanced.Window));
            Assert.Same(settings.Window, advanced.Window.Owner);
            Assert.Same(advanced.Window, WindowManager.GetParent(deeper.Window));
            Assert.Equal([settings.Window], WindowManager.GetChildren(root));
            Assert.Equal([advanced.Window], WindowManager.GetChildren(settings.Window));
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public void ClosingAParentClosesItsDescendantsOnlyAndEndsEachLifetimeOnce()
    {
        var root = ShowRoot();
        try
        {
            var a = WindowManager.Open(root, Popup("a"));
            var b = WindowManager.Open(a.Window, Popup("b"));
            var c = WindowManager.Open(b.Window, Popup("c"));
            var sibling = WindowManager.Open(root, Popup("sibling"));
            var cleaned = new List<string>();
            foreach (var handle in new[] { a, b, c, sibling })
                handle.Window.OnLifetimeEnded(() => cleaned.Add(handle.Window.Title!));
            var tokens = new[] { a, b, c }.Select(h => h.Window.Lifetime).ToArray();

            b.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.True(a.IsOpen);
            Assert.False(b.IsOpen);
            Assert.False(c.IsOpen);
            Assert.False(tokens[0].IsCancellationRequested);
            Assert.True(tokens[1].IsCancellationRequested && tokens[2].IsCancellationRequested);
            Assert.Equal(["b", "c"], cleaned.Order());

            a.Window.Close();
            a.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.False(a.IsOpen);
            Assert.True(sibling.IsOpen);
            Assert.Equal(["a", "b", "c"], cleaned.Order());
            Assert.False(WindowManager.IsRegistered(c.Window));
            Assert.Equal([sibling.Window], WindowManager.GetChildren(root));
            Assert.True(root.IsVisible);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public void ClosingTheRootClosesTheWholeHierarchy()
    {
        var root = ShowRoot();
        var a = WindowManager.Open(root, new PopupWindow<string> { Title = "a" });
        var b = WindowManager.Open(a.Window, Popup("b"));
        var c = WindowManager.Open(b.Window, Popup("c"));
        var d = WindowManager.Open(root, Popup("d"));

        root.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.All(new PopupHandle[] { a, b, c, d }, handle =>
        {
            Assert.False(handle.IsOpen);
            Assert.True(handle.Window.IsLifetimeEnded);
            Assert.False(WindowManager.IsRegistered(handle.Window));
        });
        Assert.Null(a.Result.Result);
        Assert.False(WindowManager.IsRegistered(root));
    }

    [AvaloniaFact]
    public void OpeningFromAClosedOrClosingWindowIsRefusedWithoutSideEffects()
    {
        var root = ShowRoot();
        try
        {
            int before = WindowManager.OpenPopupCount;
            var closed = WindowManager.Open(root, Popup("closed"));
            closed.Close();
            Dispatcher.UIThread.RunJobs();

            var orphan = WindowManager.Open(closed.Window, new PopupWindow<int?>());
            Assert.False(orphan.IsOpen);
            Assert.True(orphan.Result.IsCompleted);
            Assert.Null(orphan.Result.Result);
            Assert.True(orphan.Window.Lifetime.IsCancellationRequested);

            var detached = WindowManager.Open(new Button(), Popup("detached"));
            Assert.False(detached.IsOpen);

            var closing = WindowManager.Open(root, Popup("closing"));
            PopupHandle? fromClosing = null;
            closing.Window.Closing += (_, _) => fromClosing = WindowManager.Open(closing.Window, Popup("late"));
            closing.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(fromClosing);
            Assert.False(fromClosing.IsOpen);
            Assert.False(fromClosing.Window.IsVisible);
            Assert.Equal(before, WindowManager.OpenPopupCount);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public void KeyedWindowsAreUniquePerParentAndReactivated()
    {
        var root = ShowRoot();
        try
        {
            var first = WindowManager.Open(root, Popup("tool"), "tool");
            Assert.True(WindowManager.TryActivate(root, "tool"));
            Assert.Throws<InvalidOperationException>(() => WindowManager.Open(root, Popup("again"), "tool"));
            Assert.Same(first, WindowManager.OpenOrActivate(root, "tool", () => Popup("unused")));

            // The key is scoped to its parent: a child window may reuse it.
            var nested = WindowManager.Open(first.Window, Popup("nested"), "tool");
            Assert.True(nested.IsOpen);

            first.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.False(WindowManager.TryActivate(root, "tool"));
            var reopened = WindowManager.OpenOrActivate(root, "tool", () => Popup("tool"));
            Assert.NotSame(first, reopened);
            Assert.True(reopened.IsOpen);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public async Task ClosingAndCleanupAreIdempotentAndSafeFromAnyThread()
    {
        var root = ShowRoot();
        try
        {
            var handle = WindowManager.Open(root, Popup("once"));
            int cleanups = 0;
            handle.Window.OnLifetimeEnded(() => cleanups++);
            handle.Close();
            handle.Close();
            handle.Window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, cleanups);

            handle.Window.OnLifetimeEnded(() => cleanups++);
            Assert.Equal(2, cleanups);

            var remote = WindowManager.Open(root, Popup("remote"));
            await Task.Run(remote.Close);
            await WaitUntil(() => !remote.IsOpen);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public async Task BackgroundWorkRunsOffTheUiThreadAndIsCancelledWithItsWindow()
    {
        var root = ShowRoot();
        try
        {
            var handle = WindowManager.Open(root, Popup("worker"));
            bool? onUiThread = null;
            using var started = new ManualResetEventSlim();
            var work = handle.Window.RunInBackgroundAsync(token =>
            {
                onUiThread = Dispatcher.UIThread.CheckAccess();
                started.Set();
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                token.ThrowIfCancellationRequested();
                return 1;
            });
            Assert.True(started.Wait(5_000));
            Assert.False(onUiThread);
            Assert.False(work.IsCompleted);

            handle.Close();
            Dispatcher.UIThread.RunJobs();
            await WaitUntil(() => work.IsCompleted);
            Assert.True(work.IsCanceled);

            // Work queued after the closing never starts.
            bool ran = false;
            var late = handle.Window.RunInBackgroundAsync(_ => ran = true);
            await WaitUntil(() => late.IsCompleted);
            Assert.True(late.IsCanceled);
            Assert.False(ran);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public async Task HeavyWorkInAChildDoesNotBlockTheUiThreadOrOtherWindows()
    {
        var root = ShowRoot();
        try
        {
            var busy = WindowManager.Open(root, Popup("busy"));
            var sibling = WindowManager.Open(root, Popup("sibling", new TextBlock()));
            using var release = new ManualResetEventSlim();
            var clock = Stopwatch.StartNew();
            var heavy = Enumerable.Range(0, 3).Select(_ => busy.Window.RunInBackgroundAsync(token =>
            {
                long spins = 0;
                while (!release.IsSet && !token.IsCancellationRequested) spins++;
                return spins;
            })).ToArray();
            Assert.True(clock.ElapsedMilliseconds < 200, $"Queueing took {clock.ElapsedMilliseconds} ms.");

            for (int i = 0; i < 5; i++)
            {
                var latency = Stopwatch.StartNew();
                bool handled = false;
                Dispatcher.UIThread.Post(() => handled = true);
                Dispatcher.UIThread.RunJobs();
                ((TextBlock)sibling.Window.Content!).Text = $"tick {i}";
                Assert.True(handled);
                Assert.True(latency.ElapsedMilliseconds < 200, $"UI job took {latency.ElapsedMilliseconds} ms.");
            }
            var grandChild = WindowManager.Open(sibling.Window, Popup("still responsive"));
            Assert.True(grandChild.IsOpen);
            Assert.All(heavy, task => Assert.False(task.IsCompleted));

            release.Set();
            await WaitUntil(() => heavy.All(task => task.IsCompleted));
            Assert.All(heavy, task => Assert.True(task.IsCompletedSuccessfully));
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public async Task EachWindowRunsItsBackgroundQueueOneItemAtATime()
    {
        var root = ShowRoot();
        try
        {
            var first = WindowManager.Open(root, Popup("first"));
            var second = WindowManager.Open(root, Popup("second"));
            int running = 0, maximum = 0;
            object sync = new();
            int Work(CancellationToken _)
            {
                lock (sync) maximum = Math.Max(maximum, ++running);
                Thread.Sleep(30);
                lock (sync) running--;
                return 0;
            }
            var firstQueue = Enumerable.Range(0, 4).Select(_ => first.Window.RunInBackgroundAsync(Work)).ToArray();
            await WaitUntil(() => firstQueue.All(t => t.IsCompleted));
            Assert.Equal(1, maximum);

            // Two windows do not wait for each other.
            using var gate = new ManualResetEventSlim();
            var blocked = first.Window.RunInBackgroundAsync(_ => gate.Wait(TimeSpan.FromSeconds(10)));
            var free = second.Window.RunInBackgroundAsync(_ => 42);
            await WaitUntil(() => free.IsCompleted);
            Assert.Equal(42, await free);
            Assert.False(blocked.IsCompleted);
            gate.Set();
            await WaitUntil(() => blocked.IsCompleted);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public async Task AFailureInAChildIsReportedToItsCallerAndContained()
    {
        var root = ShowRoot();
        try
        {
            var child = WindowManager.Open(root, Popup("child"));
            var sibling = WindowManager.Open(root, Popup("sibling"));
            var failing = child.Window.RunInBackgroundAsync<int>(_ => throw new InvalidOperationException("boom"));
            await WaitUntil(() => failing.IsCompleted);

            Assert.True(failing.IsFaulted);
            Assert.Equal("boom", Assert.IsType<InvalidOperationException>(failing.Exception!.InnerException).Message);
            Assert.True(child.IsOpen);
            Assert.True(sibling.IsOpen);
            var next = child.Window.RunInBackgroundAsync(_ => 7);
            await WaitUntil(() => next.IsCompleted);
            Assert.Equal(7, await next);
        }
        finally { root.Close(); }
    }

    [AvaloniaFact]
    public void PatternBuilderIgnoresAResultComputedOnAnOlderPatternRevision()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var window = new Window { Content = builder, Width = 980, Height = 620 };
        void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var current = Assert.Single(builder.Sequence.Candles);
            var comparison = new PatternRule(Guid.NewGuid(),
                new(current.Id, new(Close), ">", new(Open)), []);
            builder.ApplySettings(current, PatternRule.Group([comparison]));
            var conditions = builder.FindControl<Button>("ConditionsButton")!;
            Assert.Equal("Conditions (1)", conditions.Content);

            Click(conditions);
            var editor = Assert.IsType<PatternRuleWindow>(Assert.Single(window.OwnedWindows));
            Click(conditions);
            Assert.Same(editor, Assert.Single(window.OwnedWindows));
            Assert.True(window.IsEnabled);

            // The builder stays usable while the editor is open, and changes the pattern.
            builder.Test_SetPreviousCandleCount(2);
            Click(editor.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Supprimer")));
            Click(editor.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Appliquer")));

            Assert.Empty(window.OwnedWindows);
            Assert.Equal("Conditions (1)", conditions.Content);
            Assert.Contains("Modification ignorée", builder.FindControl<TextBlock>("PatternMessage")!.Text);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ReplacingThePatternClosesTheEditorsBoundToIt()
    {
        var builder = new PriceActionPatternBuilderCanvas();
        var window = new Window { Content = builder, Width = 980, Height = 620 };
        void Click(string name)
        {
            builder.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Click("PatternPresetsButton");
            var presets = Assert.IsType<PatternPresetWindow>(Assert.Single(window.OwnedWindows));
            Click("PatternPresetsButton");
            Assert.Same(presets, Assert.Single(window.OwnedWindows));

            builder.Test_SetPreviousCandleCount(1);
            Assert.Single(window.OwnedWindows);
            Click("UndoPatternButton");

            Assert.Empty(window.OwnedWindows);
            Assert.True(presets.IsLifetimeEnded);
            Assert.Equal(0, builder.Sequence.PreviousCandleCount);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }
}
