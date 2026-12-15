using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using BacktestApp.Controls;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Windowing;

/// <summary>
/// Single entry point for opening secondary windows. The window that contains the
/// calling control becomes the direct parent (owner) of the new window, whatever
/// window currently has the focus. Windows are always shown modelessly and the
/// call returns a <see cref="PopupHandle"/> at once. The manager keeps the live
/// parent/child tree, closes descendants with their parent, ends each popup's
/// lifetime (cancellation, tracked resources) exactly once and forgets closed
/// windows. Avalonia has a single UI thread: opening must happen on it, while
/// queries and <see cref="PopupHandle.Close"/> are safe from any thread. The
/// registry lock only guards bookkeeping; no window code runs under it.
/// </summary>
internal static class WindowManager
{
    private static readonly object Sync = new();
    private static readonly Dictionary<Window, WindowNode> Nodes = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Opens <paramref name="window"/> as a child of the window containing <paramref name="caller"/>.
    /// A <paramref name="key"/> makes the window unique among the children of that parent
    /// (see <see cref="TryActivate"/>).
    /// </summary>
    internal static PopupHandle Open(Visual caller, PopupWindow window, object? key = null) =>
        OpenCore(caller, window, key, static w => new PopupHandle(w));

    internal static PopupHandle<TResult> Open<TResult>(Visual caller, PopupWindow<TResult> window, object? key = null) =>
        (PopupHandle<TResult>)OpenCore(caller, window, key, static w => new PopupHandle<TResult>((PopupWindow<TResult>)w));

    /// <summary>Generic form of the opening API: <c>WindowManager.Open&lt;SettingsWindow&gt;(this)</c>.</summary>
    internal static PopupHandle Open<TWindow>(Visual caller) where TWindow : PopupWindow, new() =>
        Open(caller, new TWindow());

    /// <summary>Brings back the child registered under <paramref name="key"/> in the caller's window, if it is open.</summary>
    internal static bool TryActivate(Visual caller, object key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (FindKeyedChild(caller, key) is not { } existing)
            return false;
        existing.Activate();
        return true;
    }

    /// <summary>
    /// Activates the child registered under <paramref name="key"/> in the caller's window, or
    /// creates it with <paramref name="factory"/>. Intended for windows whose closing result
    /// is not consumed; otherwise use <see cref="TryActivate"/> then <c>Open</c>.
    /// </summary>
    internal static PopupHandle OpenOrActivate(Visual caller, object key, Func<PopupWindow> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (FindKeyedChild(caller, key ?? throw new ArgumentNullException(nameof(key))) is { } existing)
        {
            existing.Activate();
            return existing;
        }
        return Open(caller, factory(), key);
    }

    /// <summary>Closes every descendant of <paramref name="parent"/> and keeps the parent open.</summary>
    internal static void CloseChildren(Window parent)
    {
        Dispatcher.UIThread.VerifyAccess();
        foreach (var child in ChildNodes(parent))
            child.Window.Close();
    }

    internal static Window? GetParent(Window window)
    {
        lock (Sync)
            return Nodes.TryGetValue(window, out var node) ? node.Parent?.Window : null;
    }

    internal static IReadOnlyList<Window> GetChildren(Window window) =>
        ChildNodes(window).Select(node => node.Window).ToArray();

    internal static bool IsRegistered(Window window)
    {
        lock (Sync)
            return Nodes.ContainsKey(window);
    }

    /// <summary>Number of open popups (root windows excluded).</summary>
    internal static int OpenPopupCount
    {
        get
        {
            lock (Sync)
                return Nodes.Values.Count(node => node.Parent is not null);
        }
    }

    /// <summary>The window hosting <paramref name="caller"/>; popup roots (menus, flyouts) resolve to their owner window.</summary>
    internal static Window? ResolveParent(Visual caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        TopLevel? top = caller as TopLevel ?? TopLevel.GetTopLevel(caller);
        while (top is PopupRoot popup)
            top = popup.ParentTopLevel;
        return top as Window;
    }

    private static PopupHandle? FindKeyedChild(Visual caller, object key)
    {
        if (ResolveParent(caller) is not { } parent)
            return null;
        lock (Sync)
        {
            if (!Nodes.TryGetValue(parent, out var node))
                return null;
            return node.Children.FirstOrDefault(child => !child.IsClosing && Equals(child.Key, key))?.Handle;
        }
    }

    private static WindowNode[] ChildNodes(Window window)
    {
        lock (Sync)
            return Nodes.TryGetValue(window, out var node) ? [.. node.Children] : [];
    }

    private static PopupHandle OpenCore(
        Visual caller, PopupWindow window, object? key, Func<PopupWindow, PopupHandle> createHandle)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(window);
        Dispatcher.UIThread.VerifyAccess();
        var handle = createHandle(window);

        Window? parent = ResolveParent(caller);
        if (parent is null || ReferenceEquals(parent, window) || !parent.IsVisible)
            return Refuse(handle, $"'{window.Title}' refused: the calling control is not in an open window.");

        WindowNode? child = null;
        lock (Sync)
        {
            if (Nodes.ContainsKey(window))
                throw new InvalidOperationException($"'{window.Title}' is already open.");
            var parentNode = RegisterRootIfNeeded(parent);
            if (key is not null && parentNode.Children.Any(c => !c.IsClosing && Equals(c.Key, key)))
                throw new InvalidOperationException($"A window is already open under the key '{key}'.");
            if (!parentNode.IsClosing)
            {
                child = new WindowNode(window, parentNode, key, handle);
                parentNode.Children.Add(child);
                Nodes.Add(window, child);
            }
        }
        if (child is null)
            return Refuse(handle, $"'{window.Title}' refused: parent '{parent.Title}' is closing.");

        window.Closing += Window_Closing;
        window.Closed += Window_Closed;
        try
        {
            window.Show(parent);
        }
        catch (Exception exception)
        {
            DebugMessage.Write($"WindowManager: '{window.Title}' could not be shown: {exception}");
            Release(child);
            throw;
        }
        return handle;
    }

    private static PopupHandle Refuse(PopupHandle handle, string reason)
    {
        DebugMessage.Write("WindowManager: " + reason);
        handle.Window.EndLifetime();
        handle.Complete(null);
        return handle;
    }

    private static WindowNode RegisterRootIfNeeded(Window window)
    {
        if (Nodes.TryGetValue(window, out var node))
            return node;
        node = new WindowNode(window, parent: null, key: null, handle: null);
        Nodes.Add(window, node);
        window.Closing += Window_Closing;
        window.Closed += Window_Closed;
        return node;
    }

    private static void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        // Another handler may still cancel: the flag only blocks new children until Closed.
        if (sender is not Window window || e.Cancel)
            return;
        lock (Sync)
        {
            if (Nodes.TryGetValue(window, out var node))
                node.IsClosing = true;
        }
        Dispatcher.UIThread.Post(() => ResetClosingIfStillOpen(window), DispatcherPriority.Background);
    }

    private static void ResetClosingIfStillOpen(Window window)
    {
        if (!window.IsVisible)
            return;
        lock (Sync)
        {
            if (Nodes.TryGetValue(window, out var node))
                node.IsClosing = false;
        }
    }

    private static void Window_Closed(object? sender, EventArgs e)
    {
        if (sender is not Window window)
            return;
        WindowNode? node;
        lock (Sync)
            Nodes.TryGetValue(window, out node);
        if (node is not null)
            Release(node);
    }

    /// <summary>
    /// Forgets <paramref name="node"/> and its subtree. Avalonia closes owned windows
    /// before their owner; any descendant still open here is closed explicitly.
    /// </summary>
    private static void Release(WindowNode node)
    {
        WindowNode[] children;
        lock (Sync)
        {
            if (node.IsReleased)
                return;
            node.IsReleased = true;
            node.IsClosing = true;
            node.Parent?.Children.Remove(node);
            Nodes.Remove(node.Window);
            children = [.. node.Children];
        }

        foreach (var child in children)
        {
            try
            {
                if (child.Window.IsVisible)
                    child.Window.Close();
            }
            catch (Exception exception)
            {
                DebugMessage.Write($"WindowManager: closing '{child.Window.Title}' failed: {exception}");
            }
            Release(child);
        }

        node.Window.Closing -= Window_Closing;
        node.Window.Closed -= Window_Closed;
        if (node.Window is PopupWindow popup)
            popup.EndLifetime();
        node.Handle?.Complete(node.Window is PopupWindow { } p ? p.ResultValue : null);
    }

    private sealed class WindowNode(Window window, WindowNode? parent, object? key, PopupHandle? handle)
    {
        internal Window Window { get; } = window;
        internal WindowNode? Parent { get; } = parent;
        internal object? Key { get; } = key;
        internal PopupHandle? Handle { get; } = handle;
        internal List<WindowNode> Children { get; } = [];
        internal bool IsClosing { get; set; }
        internal bool IsReleased { get; set; }
    }
}
