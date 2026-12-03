using Avalonia;
using Avalonia.Media;
using System;
using System.Globalization;

namespace BacktestApp.Controls;

internal enum ChartAxisLabelVariant
{
    Standard,
    Accent,
    Neutral,
    Warning,
    Positive
}

internal readonly record struct ChartAxisLabelStyle(
    Color Background,
    Color Foreground,
    double FontSize,
    double HorizontalPadding,
    double MinimumHeight,
    double CornerRadius);

/// <summary>
/// Measures and renders every chart-axis label with a shared geometry while
/// preserving the palette differences required by each visual state.
/// </summary>
internal sealed class ChartAxisLabelRenderer
{
    private const double SharedCornerRadius = 4;

    private IBrush? _standardBackground;
    private IBrush? _standardForeground;
    private IBrush? _accentBackground;
    private IBrush? _accentForeground;
    private IBrush? _neutralBackground;
    private IBrush? _neutralForeground;
    private IBrush? _warningBackground;
    private IBrush? _warningForeground;
    private IBrush? _positiveBackground;
    private IBrush? _positiveForeground;
    private ChartAxisLabelStyle? _standardStyle;
    private ChartAxisLabelStyle? _accentStyle;
    private ChartAxisLabelStyle? _neutralStyle;
    private ChartAxisLabelStyle? _warningStyle;
    private ChartAxisLabelStyle? _positiveStyle;

    public static ChartAxisLabelRenderer Shared { get; } = new();

    public ChartAxisLabelStyle GetStyle(ChartAxisLabelVariant variant) =>
        variant switch
        {
            ChartAxisLabelVariant.Standard => _standardStyle ??= new ChartAxisLabelStyle(
                ChartPalette.Text,
                GetContrastingTextColor(ChartPalette.Text),
                10,
                5,
                15,
                SharedCornerRadius),
            ChartAxisLabelVariant.Accent => _accentStyle ??= new ChartAxisLabelStyle(
                ChartPalette.Accent,
                GetContrastingTextColor(ChartPalette.Accent),
                10,
                5,
                17,
                SharedCornerRadius),
            ChartAxisLabelVariant.Neutral => _neutralStyle ??= new ChartAxisLabelStyle(
                ChartPalette.Surface,
                GetContrastingTextColor(ChartPalette.Surface),
                10,
                8,
                22,
                SharedCornerRadius),
            ChartAxisLabelVariant.Warning => _warningStyle ??= CreateColoredStyle(
                ChartPalette.SimulatedOrderYellow),
            ChartAxisLabelVariant.Positive => _positiveStyle ??= CreateColoredStyle(
                ChartPalette.SimulatedOrderGreen),
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };

    public Size Measure(string value, ChartAxisLabelVariant variant)
    {
        ChartAxisLabelStyle style = GetStyle(variant);
        FormattedText text = CreateText(value, style, GetForeground(variant));
        return new Size(
            text.Width + style.HorizontalPadding * 2,
            Math.Max(style.MinimumHeight, text.Height + 2));
    }

    public void Draw(
        DrawingContext context,
        string value,
        Rect bounds,
        ChartAxisLabelVariant variant,
        bool centerText = false)
    {
        ChartAxisLabelStyle style = GetStyle(variant);
        FormattedText text = CreateText(value, style, GetForeground(variant));
        DrawCore(context, text, bounds, variant, style, centerText);
    }

    public Rect DrawMeasured(
        DrawingContext context,
        string value,
        ChartAxisLabelVariant variant,
        Func<Size, Rect> createBounds,
        bool centerText = false)
    {
        ArgumentNullException.ThrowIfNull(createBounds);
        ChartAxisLabelStyle style = GetStyle(variant);
        FormattedText text = CreateText(value, style, GetForeground(variant));
        var size = new Size(
            text.Width + style.HorizontalPadding * 2,
            Math.Max(style.MinimumHeight, text.Height + 2));
        Rect bounds = createBounds(size);
        DrawCore(context, text, bounds, variant, style, centerText);
        return bounds;
    }

    public void DrawSurface(
        DrawingContext context,
        Rect bounds,
        ChartAxisLabelVariant variant)
    {
        ChartAxisLabelStyle style = GetStyle(variant);
        context.DrawRectangle(
            GetBackground(variant),
            null,
            new RoundedRect(bounds, style.CornerRadius));
    }

    internal static Color GetContrastingTextColor(Color background) =>
        GetContrastRatio(background, Colors.Black) >=
        GetContrastRatio(background, Colors.White)
            ? Colors.Black
            : Colors.White;

    internal static double GetContrastRatio(Color first, Color second)
    {
        double lighter = Math.Max(GetRelativeLuminance(first), GetRelativeLuminance(second));
        double darker = Math.Min(GetRelativeLuminance(first), GetRelativeLuminance(second));
        return (lighter + 0.05) / (darker + 0.05);
    }

    private void DrawCore(
        DrawingContext context,
        FormattedText text,
        Rect bounds,
        ChartAxisLabelVariant variant,
        ChartAxisLabelStyle style,
        bool centerText)
    {
        context.DrawRectangle(
            GetBackground(variant),
            null,
            new RoundedRect(bounds, style.CornerRadius));
        double textX = centerText
            ? bounds.Left + (bounds.Width - text.Width) / 2
            : bounds.Left + style.HorizontalPadding;
        context.DrawText(
            text,
            new Point(textX, bounds.Top + (bounds.Height - text.Height) / 2));
    }

    private IBrush GetBackground(ChartAxisLabelVariant variant) =>
        variant switch
        {
            ChartAxisLabelVariant.Standard => _standardBackground ??=
                new SolidColorBrush(GetStyle(variant).Background),
            ChartAxisLabelVariant.Accent => _accentBackground ??=
                new SolidColorBrush(GetStyle(variant).Background),
            ChartAxisLabelVariant.Neutral => _neutralBackground ??=
                new SolidColorBrush(GetStyle(variant).Background),
            ChartAxisLabelVariant.Warning => _warningBackground ??=
                new SolidColorBrush(GetStyle(variant).Background),
            ChartAxisLabelVariant.Positive => _positiveBackground ??=
                new SolidColorBrush(GetStyle(variant).Background),
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };

    private IBrush GetForeground(ChartAxisLabelVariant variant) =>
        variant switch
        {
            ChartAxisLabelVariant.Standard => _standardForeground ??=
                new SolidColorBrush(GetStyle(variant).Foreground),
            ChartAxisLabelVariant.Accent => _accentForeground ??=
                new SolidColorBrush(GetStyle(variant).Foreground),
            ChartAxisLabelVariant.Neutral => _neutralForeground ??=
                new SolidColorBrush(GetStyle(variant).Foreground),
            ChartAxisLabelVariant.Warning => _warningForeground ??=
                new SolidColorBrush(GetStyle(variant).Foreground),
            ChartAxisLabelVariant.Positive => _positiveForeground ??=
                new SolidColorBrush(GetStyle(variant).Foreground),
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };

    private static FormattedText CreateText(
        string value,
        ChartAxisLabelStyle style,
        IBrush foreground) =>
        new(
            value,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            style.FontSize,
            foreground);

    private static ChartAxisLabelStyle CreateColoredStyle(Color background) => new(
        background,
        GetContrastingTextColor(background),
        10,
        5,
        17,
        SharedCornerRadius);

    private static double GetRelativeLuminance(Color color) =>
        0.2126 * ToLinear(color.R) +
        0.7152 * ToLinear(color.G) +
        0.0722 * ToLinear(color.B);

    private static double ToLinear(byte component)
    {
        double value = component / 255.0;
        return value <= 0.04045
            ? value / 12.92
            : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
