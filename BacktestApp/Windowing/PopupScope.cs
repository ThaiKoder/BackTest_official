using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Windowing;

/// <summary>
/// Groups the popups that depend on the same piece of state owned by a control (for
/// example the pattern being edited) so the control can close them together when that
/// state is replaced. Closed handles leave the scope automatically. UI thread only.
/// </summary>
internal sealed class PopupScope
{
    private readonly List<PopupHandle> _handles = [];

    internal int Count => _handles.Count(handle => handle.IsOpen);

    /// <summary>Activates the first open popup of the scope; false when none is open.</summary>
    internal bool ActivateFirst()
    {
        var open = _handles.FirstOrDefault(handle => handle.IsOpen);
        open?.Activate();
        return open is not null;
    }

    internal T Add<T>(T handle) where T : PopupHandle
    {
        if (!handle.IsOpen)
            return handle;
        _handles.Add(handle);
        handle.Closed.ContinueWith(
            _ => _handles.Remove(handle),
            System.Threading.CancellationToken.None,
            System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously,
            System.Threading.Tasks.TaskScheduler.Current);
        return handle;
    }

    internal void CloseAll()
    {
        foreach (var handle in _handles.ToArray())
            handle.Close();
        _handles.Clear();
    }
}
