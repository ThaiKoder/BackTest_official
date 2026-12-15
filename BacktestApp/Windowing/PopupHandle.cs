using Avalonia.Threading;
using System.Threading.Tasks;

namespace BacktestApp.Windowing;

/// <summary>
/// Safe reference returned immediately by <see cref="WindowManager"/> when a popup is
/// opened. It never blocks: <see cref="Closed"/> completes when the window closes
/// (directly, through its parent or because the opening was refused).
/// </summary>
internal class PopupHandle
{
    private readonly TaskCompletionSource _closed = new();

    internal PopupHandle(PopupWindow window) => Window = window;

    internal PopupWindow Window { get; }

    internal bool IsOpen => !_closed.Task.IsCompleted;

    internal Task Closed => _closed.Task;

    /// <summary>Requests the closing of the window and its descendants; safe from any thread and repeatable.</summary>
    internal void Close()
    {
        if (!IsOpen)
            return;
        if (Dispatcher.UIThread.CheckAccess())
            Window.Close();
        else
            Dispatcher.UIThread.Post(() => Window.Close());
    }

    internal void Activate()
    {
        if (!IsOpen)
            return;
        if (Window.WindowState == Avalonia.Controls.WindowState.Minimized)
            Window.WindowState = Avalonia.Controls.WindowState.Normal;
        Window.Activate();
    }

    /// <summary>Called once by <see cref="WindowManager"/> after the bookkeeping of the closing is complete.</summary>
    internal void Complete(object? result)
    {
        // Closed first: scopes forget the handle before result consumers run.
        _closed.TrySetResult();
        OnCompleted(result);
    }

    private protected virtual void OnCompleted(object? result) { }
}

/// <summary>Handle of a popup producing a <typeparamref name="TResult"/>; the result is default when the window closes without one.</summary>
internal sealed class PopupHandle<TResult> : PopupHandle
{
    private readonly TaskCompletionSource<TResult?> _result = new();

    internal PopupHandle(PopupWindow<TResult> window) : base(window) { }

    internal new PopupWindow<TResult> Window => (PopupWindow<TResult>)base.Window;

    internal Task<TResult?> Result => _result.Task;

    private protected override void OnCompleted(object? result) =>
        _result.TrySetResult(result is TResult value ? value : default);
}
