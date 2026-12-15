using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LucideAvalonia;
using LucideAvalonia.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

/// <summary>One row of the active indicator list; <see cref="CanDuplicate"/> offers another instance of the same definition.</summary>
internal sealed record ActiveIndicatorItem(string Key, string Name, bool CanDuplicate = false);

public sealed partial class ActiveIndicatorListControl : UserControl
{
    private IReadOnlyList<ActiveIndicatorItem> _items = [];

    public ActiveIndicatorListControl()
    {
        InitializeComponent();
    }

    internal event Action<string>? RemoveRequested;

    /// <summary>Right click → Paramètres: opens the common settings window of the instance.</summary>
    internal event Action<string>? SettingsRequested;

    /// <summary>Right click → Dupliquer l'instance: adds an independent instance of the same definition.</summary>
    internal event Action<string>? DuplicateRequested;

    internal int Test_ItemCount => _items.Count;
    internal IReadOnlyList<string> Test_ItemNames =>
        _items.Select(item => item.Name).ToArray();
    internal IReadOnlyList<string> Test_ItemKeys =>
        _items.Select(item => item.Key).ToArray();
    internal bool Test_IsMinimized => !ItemsScroller.IsVisible;

    internal void SetItems(IEnumerable<(string Key, string Name)> items) =>
        SetItems(items.Select(item => new ActiveIndicatorItem(item.Key, item.Name)));

    internal void SetItems(IEnumerable<ActiveIndicatorItem> items)
    {
        _items = items.ToArray();
        ItemsPanel.Children.Clear();
        foreach (var item in _items)
            ItemsPanel.Children.Add(CreateItem(item));
        IsVisible = _items.Count > 0;
    }

    internal ContextMenu? Test_ContextMenu(string key) =>
        ItemsPanel.Children.OfType<Control>().FirstOrDefault(row => Equals(row.Tag, key))?.ContextMenu;

    private ContextMenu CreateMenu(ActiveIndicatorItem item)
    {
        MenuItem Entry(string header, string name, Action<string>? handler)
        {
            var entry = new MenuItem { Header = header, Name = name, Tag = item.Key };
            entry.Click += (_, _) => handler?.Invoke(item.Key);
            return entry;
        }
        var menu = new ContextMenu();
        menu.Items.Add(Entry("Paramètres…", "IndicatorSettingsMenuItem", SettingsRequested));
        if (item.CanDuplicate) menu.Items.Add(Entry("Dupliquer l'instance", "DuplicateIndicatorMenuItem", DuplicateRequested));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("Supprimer", "RemoveIndicatorMenuItem", RemoveRequested));
        return menu;
    }

    private Control CreateItem(ActiveIndicatorItem item)
    {
        string key = item.Key, name = item.Name;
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
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Tag = key,
            Background = Avalonia.Media.Brushes.Transparent,
            ContextMenu = CreateMenu(item)
        };
        ToolTip.SetTip(text, $"{name} — clic droit pour les paramètres");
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
