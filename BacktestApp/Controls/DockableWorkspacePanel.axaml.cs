using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using System;

namespace BacktestApp.Controls;

/// <summary>
/// Shared visual shell for dockable chart workspaces.
/// </summary>
public sealed partial class DockableWorkspacePanel : UserControl
{
    private string _title = string.Empty;
    private object? _panelContent;

    public DockableWorkspacePanel()
    {
        InitializeComponent();
        SetDetached(false);
        SetCollapsed(false);
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            TitleText.Text = _title;
            SetDetached(DetachIcon.IsVisible is false);
        }
    }

    public object? PanelContent
    {
        get => _panelContent;
        set
        {
            _panelContent = value;
            PanelContentPresenter.Content = value;
        }
    }

    internal event EventHandler? ToggleDetachRequested;
    internal event EventHandler? ToggleCollapseRequested;
    internal event EventHandler<PointerPressedEventArgs>? HeaderPointerPressed;

    internal void SetDetached(bool detached)
    {
        DetachIcon.IsVisible = !detached;
        AttachIcon.IsVisible = detached;
        string action = detached ? $"Attach {_title}" : $"Detach {_title}";
        ToolTip.SetTip(ToggleDetachButton, action);
        AutomationProperties.SetName(ToggleDetachButton, action);
    }

    internal void SetCollapsed(bool collapsed)
    {
        PanelContentPresenter.IsVisible = !collapsed;
        CollapseIcon.IsVisible = !collapsed;
        ExpandIcon.IsVisible = collapsed;
        string action = collapsed ? $"Expand {_title}" : $"Collapse {_title}";
        ToolTip.SetTip(ToggleCollapseButton, action);
        AutomationProperties.SetName(ToggleCollapseButton, action);
    }

    /// <summary>
    /// Hands the header commands to a floating window title bar and hides the header,
    /// so a detached panel shows a single bar. <see cref="RestoreHeaderActions"/> undoes it.
    /// </summary>
    internal Control TakeHeaderActions()
    {
        HeaderGrid.Children.Remove(HeaderActions);
        PanelHeader.IsVisible = false;
        ShellGrid.RowDefinitions[0].Height = new GridLength(0);
        return HeaderActions;
    }

    /// <summary>Puts the header commands back; their previous host must have released them.</summary>
    internal void RestoreHeaderActions()
    {
        if (HeaderActions.Parent is null && !HeaderGrid.Children.Contains(HeaderActions))
            HeaderGrid.Children.Add(HeaderActions);
        PanelHeader.IsVisible = true;
        ShellGrid.RowDefinitions[0].Height = new GridLength(32);
    }

    private void ToggleDetachButton_Click(object? sender, RoutedEventArgs e) =>
        ToggleDetachRequested?.Invoke(this, EventArgs.Empty);

    private void ToggleCollapseButton_Click(object? sender, RoutedEventArgs e) =>
        ToggleCollapseRequested?.Invoke(this, EventArgs.Empty);

    private void PanelHeader_PointerPressed(
        object? sender,
        PointerPressedEventArgs e) =>
        HeaderPointerPressed?.Invoke(this, e);
}
