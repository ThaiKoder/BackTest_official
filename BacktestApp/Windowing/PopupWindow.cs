using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.VisualTree;
using BacktestApp.Controls;
using LucideAvalonia;
using LucideAvalonia.Enum;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BacktestApp.Windowing;

/// <summary>
/// Common base of every secondary window. It applies the shared popup chrome
/// (style class <c>popup</c> in <c>App.axaml</c>), owns an independent lifetime
/// with its cancellation token and tracked resources, and runs heavy work on
/// the thread pool through a bounded per-window queue. Instances are opened
/// modelessly by <see cref="WindowManager"/>, never with <c>ShowDialog</c>.
/// </summary>
public class PopupWindow : Window
{
    internal const double TitleBarHeight = 36;

    /// <summary>
    /// Commands shown in the title bar, before the window buttons. A window whose content
    /// has its own header moves its commands here so that only one bar is displayed.
    /// </summary>
    public static readonly StyledProperty<object?> TitleBarContentProperty =
        AvaloniaProperty.Register<PopupWindow, object?>(nameof(TitleBarContent));

    /// <summary>Shows a « Réduire » button before the maximize button (hidden by default).</summary>
    public static readonly StyledProperty<bool> ShowMinimizeButtonProperty =
        AvaloniaProperty.Register<PopupWindow, bool>(nameof(ShowMinimizeButton));

    /// <summary>
    /// The title takes its own width and <see cref="TitleBarContent"/> the rest of the bar, for a
    /// content whose commands form the whole header of the window (by default the title is stretched).
    /// </summary>
    public static readonly StyledProperty<bool> StretchTitleBarContentProperty =
        AvaloniaProperty.Register<PopupWindow, bool>(nameof(StretchTitleBarContent));

    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _lifetimeToken;
    private readonly SemaphoreSlim _backgroundQueue = new(1, 1);
    private readonly List<IDisposable> _resources = [];
    private readonly object _resourcesSync = new();
    private Control? _titleBar;
    private Button? _closeButton;
    private Button? _maximizeButton;
    private Button? _minimizeButton;
    private Grid? _titleBarGrid;
    private int _ended;

    public PopupWindow()
    {
        _lifetimeToken = _lifetime.Token;
        Classes.Add("popup");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
        ExtendClientAreaTitleBarHeightHint = TitleBarHeight;
    }

    public object? TitleBarContent
    {
        get => GetValue(TitleBarContentProperty);
        set => SetValue(TitleBarContentProperty, value);
    }

    public bool ShowMinimizeButton
    {
        get => GetValue(ShowMinimizeButtonProperty);
        set => SetValue(ShowMinimizeButtonProperty, value);
    }

    public bool StretchTitleBarContent
    {
        get => GetValue(StretchTitleBarContentProperty);
        set => SetValue(StretchTitleBarContentProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StretchTitleBarContentProperty)
            ApplyTitleBarColumns();
    }

    private void ApplyTitleBarColumns()
    {
        if (_titleBarGrid is not { ColumnDefinitions.Count: >= 2 } grid)
            return;
        grid.ColumnDefinitions[0].Width = StretchTitleBarContent ? GridLength.Auto : GridLength.Star;
        grid.ColumnDefinitions[1].Width = StretchTitleBarContent ? GridLength.Star : GridLength.Auto;
    }

    /// <summary>Keeps the application <c>Window</c> styles and Fluent theme.</summary>
    protected override Type StyleKeyOverride => typeof(Window);

    /// <summary>Cancelled when the window closes, or when its opening is refused.</summary>
    internal CancellationToken Lifetime => _lifetimeToken;

    internal bool IsLifetimeEnded => Volatile.Read(ref _ended) == 1;

    internal object? ResultValue { get; private set; }

    /// <summary>Releases <paramref name="resource"/> when the window lifetime ends (immediately if it already has).</summary>
    internal T Track<T>(T resource) where T : IDisposable
    {
        ArgumentNullException.ThrowIfNull(resource);
        lock (_resourcesSync)
        {
            if (!IsLifetimeEnded)
            {
                _resources.Add(resource);
                return resource;
            }
        }
        resource.Dispose();
        return resource;
    }

    /// <summary>Runs <paramref name="cleanup"/> once when the window lifetime ends.</summary>
    internal void OnLifetimeEnded(Action cleanup) => Track(new Cleanup(cleanup));

    /// <summary>
    /// Runs <paramref name="work"/> on the thread pool. Calls from the same window are
    /// queued one at a time so a busy window occupies at most one pool thread; the
    /// continuation returns to the UI thread only while the window is open, otherwise
    /// the returned task is cancelled.
    /// </summary>
    internal Task<T> RunInBackgroundAsync<T>(Func<CancellationToken, T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        return RunQueuedAsync(token => Task.Run(() => work(token), token));
    }

    /// <summary>Same as <see cref="RunInBackgroundAsync{T}(Func{CancellationToken, T})"/> for asynchronous work.</summary>
    internal Task<T> RunAsyncInBackground<T>(Func<CancellationToken, Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        return RunQueuedAsync(token => Task.Run(() => work(token), token));
    }

    internal Task RunInBackgroundAsync(Action<CancellationToken> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        return RunInBackgroundAsync(token =>
        {
            work(token);
            return true;
        });
    }

    private async Task<T> RunQueuedAsync<T>(Func<CancellationToken, Task<T>> start)
    {
        CancellationToken token = _lifetimeToken;
        await _backgroundQueue.WaitAsync(token);
        try
        {
            T result = await start(token);
            token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            _backgroundQueue.Release();
        }
    }

    internal void SetResult(object? result) => ResultValue = result;

    /// <summary>
    /// Ends the lifetime once: cancels the token, then disposes tracked resources in
    /// reverse order. Failures are logged and do not stop the remaining cleanups.
    /// </summary>
    internal void EndLifetime()
    {
        if (Interlocked.Exchange(ref _ended, 1) == 1)
            return;

        DetachChrome();
        try
        {
            _lifetime.Cancel();
        }
        catch (AggregateException exception)
        {
            DebugMessage.Write($"PopupWindow '{Title}': cancellation callback failed: {exception}");
        }

        IDisposable[] resources;
        lock (_resourcesSync)
        {
            resources = [.. _resources];
            _resources.Clear();
        }
        for (int i = resources.Length - 1; i >= 0; i--)
        {
            try
            {
                resources[i].Dispose();
            }
            catch (Exception exception)
            {
                DebugMessage.Write($"PopupWindow '{Title}': resource cleanup failed: {exception}");
            }
        }
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        DetachChrome();
        _titleBar = e.NameScope.Find<Control>("PART_PopupTitleBar");
        _closeButton = e.NameScope.Find<Button>("PART_PopupCloseButton");
        _maximizeButton = e.NameScope.Find<Button>("PART_PopupMaximizeButton");
        _minimizeButton = e.NameScope.Find<Button>("PART_PopupMinimizeButton");
        _titleBarGrid = e.NameScope.Find<Grid>("PART_PopupTitleBarGrid");
        ApplyTitleBarColumns();
        // Bound here: the shared template targets Window, which has no TitleBarContent.
        if (e.NameScope.Find<ContentPresenter>("PART_PopupTitleBarContent") is { } commands)
            commands[!ContentPresenter.ContentProperty] = this[!TitleBarContentProperty];
        if (_minimizeButton is not null)
        {
            _minimizeButton[!IsVisibleProperty] = this[!ShowMinimizeButtonProperty];
            _minimizeButton.Content = ChromeIcon(LucideIconNames.Minus, 12);
            _minimizeButton.Click += MinimizeButton_Click;
        }
        if (_titleBar is not null)
            _titleBar.PointerPressed += TitleBar_PointerPressed;
        if (_closeButton is not null)
        {
            _closeButton.Content = ChromeIcon(LucideIconNames.X, 12);
            _closeButton.Click += CloseButton_Click;
        }
        if (_maximizeButton is not null)
        {
            _maximizeButton.Content = ChromeIcon(LucideIconNames.Square, 11);
            _maximizeButton.Click += MaximizeButton_Click;
        }
    }

    // Same icons as the main window chrome, set as local values so that Lucide's own
    // style does not override them (template values have a lower priority).
    private Lucide ChromeIcon(LucideIconNames icon, double size)
    {
        var lucide = new Lucide { Icon = icon, Width = size, Height = size, StrokeThickness = 1.5 };
        lucide.Bind(Lucide.StrokeBrushProperty, this.GetResourceObservable("Color.Text.Secondary"));
        return lucide;
    }

    private void DetachChrome()
    {
        if (_titleBar is not null)
            _titleBar.PointerPressed -= TitleBar_PointerPressed;
        if (_closeButton is not null)
            _closeButton.Click -= CloseButton_Click;
        if (_maximizeButton is not null)
            _maximizeButton.Click -= MaximizeButton_Click;
        if (_minimizeButton is not null)
            _minimizeButton.Click -= MinimizeButton_Click;
        _titleBar = null;
        _closeButton = null;
        _maximizeButton = null;
        _minimizeButton = null;
        _titleBarGrid = null;
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (e.ClickCount == 2 && CanResize)
            ToggleMaximized();
        else
            BeginMoveDrag(e);
        e.Handled = true;
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();

    private void MaximizeButton_Click(object? sender, RoutedEventArgs e) => ToggleMaximized();

    private void MinimizeButton_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void ToggleMaximized() => WindowState = WindowState == WindowState.Maximized
        ? WindowState.Normal
        : WindowState.Maximized;

    private sealed class Cleanup(Action action) : IDisposable
    {
        private Action? _action = action ?? throw new ArgumentNullException(nameof(action));

        public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
    }
}

/// <summary>A popup that produces a typed result, read through <see cref="PopupHandle{TResult}.Result"/>.</summary>
public class PopupWindow<TResult> : PopupWindow
{
    /// <summary>Records <paramref name="result"/> and closes the window.</summary>
    internal void CloseWith(TResult result)
    {
        SetResult(result);
        Close(result);
    }
}
