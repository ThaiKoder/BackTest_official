using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using BacktestApp.Windowing;
using System;

namespace BacktestApp.Controls;

/// <summary>
/// Moves one bottom workspace panel between its main-grid row and a floating
/// window without recreating the panel or its future content.
/// </summary>
internal sealed class DockableBottomPanelController : IDisposable
{
    private readonly Window _owner;
    private readonly Grid _host;
    private readonly Control _panel;
    private readonly GridSplitter _splitter;
    private readonly RowDefinition _splitterRow;
    private readonly RowDefinition _panelRow;
    private GridLength _dockedPanelHeight;
    private Window? _floatingWindow;
    private bool _disposed;
    private bool _temporarilyCollapsed;
    private bool _isCollapsed;
    private bool _isAvailable = true;

    internal DockableBottomPanelController(
        Window owner,
        Grid host,
        Control panel,
        GridSplitter splitter,
        RowDefinition splitterRow,
        RowDefinition panelRow)
    {
        _owner = owner;
        _host = host;
        _panel = panel;
        _splitter = splitter;
        _splitterRow = splitterRow;
        _panelRow = panelRow;
        _dockedPanelHeight = panelRow.Height;
    }

    internal bool IsDetached => _floatingWindow is not null;
    internal bool IsCollapsed => _isCollapsed;
    internal Window? FloatingWindow => _floatingWindow;

    internal event EventHandler? StateChanged;

    internal void Toggle()
    {
        if (IsDetached)
            Attach();
        else
            Detach();
    }

    internal void ToggleCollapsed()
    {
        if (!_isAvailable)
            return;
        _isCollapsed = !_isCollapsed;
        if (!IsDetached)
            RestoreDockedPanel();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SetAvailable(bool available)
    {
        _isAvailable = available;
        if (!available && IsDetached)
            Attach();
        if (!IsDetached)
            RestoreDockedPanel();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void CollapseForOverlay()
    {
        if (IsDetached || _temporarilyCollapsed)
            return;

        if (!_isCollapsed && _panelRow.Height.Value > 0)
            _dockedPanelHeight = _panelRow.Height;
        _temporarilyCollapsed = true;
        _panel.IsVisible = false;
        _splitter.IsVisible = false;
        _splitterRow.Height = new GridLength(0);
        _panelRow.Height = new GridLength(0);
    }

    internal void RestoreAfterOverlay()
    {
        if (!_temporarilyCollapsed)
            return;

        _temporarilyCollapsed = false;
        if (!IsDetached)
            RestoreDockedPanel();
    }

    internal void Detach()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsDetached)
            return;

        if (!_isCollapsed && _panelRow.Height.Value > 0)
            _dockedPanelHeight = _panelRow.Height;

        _host.Children.Remove(_panel);
        _panel.IsVisible = true;
        _splitter.IsVisible = false;
        _splitterRow.Height = new GridLength(0);
        _panelRow.Height = new GridLength(0);

        double width = Math.Max(640, _owner.ClientSize.Width);
        double height = Math.Max(160, _dockedPanelHeight.Value);
        var workspace = _panel as DockableWorkspacePanel;
        var floating = new PopupWindow
        {
            Title = workspace is { Title.Length: > 0 } ? workspace.Title : "Backtest workspace",
            Width = width,
            Height = height + PopupWindow.TitleBarHeight,
            MinWidth = 480,
            MinHeight = 120 + PopupWindow.TitleBarHeight,
            CanResize = true,
            Content = _panel
        };
        // One bar only: the panel's own commands join the window title bar.
        if (workspace is not null)
            floating.TitleBarContent = workspace.TakeHeaderActions();
        _floatingWindow = floating;
        floating.Closed += FloatingWindow_Closed;
        if (!WindowManager.Open(_owner, floating).IsOpen)
        {
            // Opening refused (owner closing or hidden): keep the panel docked.
            floating.Closed -= FloatingWindow_Closed;
            ReleaseFloating(floating);
            _floatingWindow = null;
            RestoreDockedPanel();
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void Attach()
    {
        if (_floatingWindow is null)
            return;

        Window floating = _floatingWindow;
        _floatingWindow = null;
        floating.Closed -= FloatingWindow_Closed;
        ReleaseFloating(floating);
        floating.Close();
        RestoreDockedPanel();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void BeginFloatingMove(PointerPressedEventArgs e)
    {
        if (_floatingWindow is not null &&
            e.GetCurrentPoint(_panel).Properties.IsLeftButtonPressed)
        {
            _floatingWindow.BeginMoveDrag(e);
            e.Handled = true;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_floatingWindow is not null)
        {
            Window floating = _floatingWindow;
            _floatingWindow = null;
            floating.Closed -= FloatingWindow_Closed;
            ReleaseFloating(floating);
            floating.Close();
        }
    }

    private void FloatingWindow_Closed(object? sender, EventArgs e)
    {
        if (_disposed || !ReferenceEquals(sender, _floatingWindow))
            return;

        _floatingWindow!.Closed -= FloatingWindow_Closed;
        ReleaseFloating(_floatingWindow);
        _floatingWindow = null;
        RestoreDockedPanel();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gives the panel and its header commands back before the floating window goes away.</summary>
    private void ReleaseFloating(Window floating)
    {
        floating.Content = null;
        if (floating is PopupWindow popup)
            popup.TitleBarContent = null;
        (_panel as DockableWorkspacePanel)?.RestoreHeaderActions();
    }

    private void RestoreDockedPanel()
    {
        if (!_host.Children.Contains(_panel))
            _host.Children.Add(_panel);
        if (_temporarilyCollapsed || !_isAvailable)
        {
            _panel.IsVisible = false;
            _panelRow.Height = new GridLength(0);
            _splitterRow.Height = new GridLength(0);
            _splitter.IsVisible = false;
            return;
        }

        _panel.IsVisible = true;
        if (_isCollapsed)
        {
            _panelRow.Height = new GridLength(32);
            _splitterRow.Height = new GridLength(0);
            _splitter.IsVisible = false;
            return;
        }
        _panelRow.Height = _dockedPanelHeight.Value > 0
            ? _dockedPanelHeight
            : new GridLength(220);
        _splitterRow.Height = new GridLength(5);
        _splitter.IsVisible = true;
    }
}
