using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LucideAvalonia;
using LucideAvalonia.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

public sealed partial class ActiveIndicatorListControl : UserControl
{
    private IReadOnlyList<(string Key, string Name)> _items = [];

    public ActiveIndicatorListControl()
    {
        InitializeComponent();
    }

    internal event Action<string>? RemoveRequested;

    internal int Test_ItemCount => _items.Count;
    internal IReadOnlyList<string> Test_ItemNames =>
        _items.Select(item => item.Name).ToArray();
    internal bool Test_IsMinimized => !ItemsScroller.IsVisible;

    internal void SetItems(IEnumerable<(string Key, string Name)> items)
    {
        _items = items.ToArray();
        ItemsPanel.Children.Clear();
        foreach ((string key, string name) in _items)
            ItemsPanel.Children.Add(CreateItem(key, name));
        IsVisible = _items.Count > 0;
    }

    private Control CreateItem(string key, string name)
    {
        var text = new TextBlock
        {
            Text = name,
            FontSize = 10,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
        };
        var closeIcon = new Lucide
        {
            Icon = LucideIconNames.X,
            Width = 11,
            Height = 11,
            StrokeThickness = 1.5,
            StrokeBrush = new Avalonia.Media.SolidColorBrush(ChartPalette.Text)
        };
        var close = new Button
        {
            Width = 22,
            Height = 20,
            Padding = new Avalonia.Thickness(0),
            Content = closeIcon,
            Tag = key
        };
        close.Classes.Add("toolbar");
        ToolTip.SetTip(close, $"Remove {name}");
        AutomationProperties.SetName(close, $"Remove {name}");
        close.Click += RemoveButton_Click;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(text);
        Grid.SetColumn(close, 1);
        row.Children.Add(close);
        return row;
    }

    private void RemoveButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
            RemoveRequested?.Invoke(key);
    }

    private void ToggleListButton_Click(object? sender, RoutedEventArgs e)
    {
        ItemsScroller.IsVisible = !ItemsScroller.IsVisible;
        ExpandedIcon.IsVisible = ItemsScroller.IsVisible;
        CollapsedIcon.IsVisible = !ItemsScroller.IsVisible;
    }
}
