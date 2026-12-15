using Avalonia.Controls;
using BacktestApp.Timeframes;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Timeframe combo box of the Strategy Builder (step, trigger pattern, sources and
/// occurrence references). The first entry inherits (chart timeframe or step timeframe);
/// then come the standard timeframes and the calendar periods of
/// <see cref="TimeframeCatalog"/>. When the dataset's base interval is known, a timeframe
/// that cannot be built from it is shown disabled with its reason; a saved value that
/// is unavailable or not standard stays selected as it is, never replaced.
/// </summary>
internal static class TimeframeSelector
{
    private sealed record Option(int? Seconds, string Label, bool Inherit, TimeframeAvailability? Availability);

    internal static ComboBox Create(string name, int? current, string inheritLabel, int? baseSeconds)
    {
        var options = new List<Option> { new(null, inheritLabel, true, null) };
        options.AddRange(TimeframeCatalog.Choices(baseSeconds).Select(choice =>
            new Option(choice.Seconds, choice.Label, false,
                baseSeconds != null || choice.Seconds == null ? choice.Availability : null)));
        if (current is int saved && options.All(o => o.Seconds != saved))
            options.Add(new(saved, saved > 0 ? TimeframeCatalog.Label(saved) : $"{saved} s", false,
                saved > 0 ? TimeframeCatalog.Availability(saved, baseSeconds)
                    : TimeframeAvailability.Unavailable("Intervalle invalide.")));
        int selected = current == null ? 0 : options.FindIndex(o => !o.Inherit && o.Seconds == current);
        var items = options.Select((option, index) =>
        {
            bool unavailable = option.Availability is { IsAvailable: false };
            var item = new ComboBoxItem
            {
                Content = unavailable ? $"{option.Label} — indisponible" : option.Label,
                // The saved choice stays selectable so that it is shown, and diagnosed, as it is.
                IsEnabled = !unavailable || index == selected,
                Tag = option
            };
            if (unavailable) ToolTip.SetTip(item, option.Availability!.Value.Reason);
            return item;
        }).ToArray();
        return new ComboBox { Name = name, ItemsSource = items, SelectedIndex = selected, MinWidth = 200 };
    }

    /// <summary>Selected timeframe in seconds; null for the inherited entry.</summary>
    internal static int? Value(ComboBox box) =>
        box.SelectedItem is ComboBoxItem { Tag: Option option } ? option.Seconds : null;

    /// <summary>Selects the entry of <paramref name="seconds"/> (tests and keyboard-free automation).</summary>
    internal static bool Select(ComboBox box, int? seconds)
    {
        var items = box.ItemsSource?.OfType<ComboBoxItem>().ToArray() ?? [];
        int index = Array.FindIndex(items, item => item.Tag is Option option && option.Seconds == seconds &&
            option.Inherit == (seconds == null));
        if (index < 0 || !items[index].IsEnabled) return false;
        box.SelectedIndex = index;
        return true;
    }

    /// <summary>Labels of the entries, with their availability suffix.</summary>
    internal static IReadOnlyList<string> Labels(ComboBox box) =>
        box.ItemsSource?.OfType<ComboBoxItem>().Select(item => item.Content as string ?? "").ToArray() ?? [];
}
