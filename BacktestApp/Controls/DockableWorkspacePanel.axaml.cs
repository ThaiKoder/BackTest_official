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
    internal event EventHandler<PointerPressedEventArgs>? HeaderPointerPressed;

    internal void SetDetached(bool detached)
    {
        DetachIcon.IsVisible = !detached;
        AttachIcon.IsVisible = detached;
        string action = detached ? $"Attach {_title}" : $"Detach {_title}";
        ToolTip.SetTip(ToggleDetachButton, action);
        AutomationProperties.SetName(ToggleDetachButton, action);
    }

    private void ToggleDetachButton_Click(object? sender, RoutedEventArgs e) =>
        ToggleDetachRequested?.Invoke(this, EventArgs.Empty);

    private void PanelHeader_PointerPressed(
        object? sender,
        PointerPressedEventArgs e) =>
        HeaderPointerPressed?.Invoke(this, e);
}
