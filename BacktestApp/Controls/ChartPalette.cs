using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BacktestApp.Controls;

/// <summary>
/// Centralizes colors used by code-rendered chart elements and indicators.
/// XAML controls use the matching resources declared in App.axaml.
/// </summary>
internal static class ChartPalette
{
    internal static Color Background =>
        FindThemeColor("Palette.Background", Color.FromRgb(0x0E, 0x0E, 0x0E));

    internal static Color Surface =>
        FindThemeColor("Palette.Surface", Color.FromRgb(0x1F, 0x1F, 0x1F));

    internal static Color Text =>
        FindThemeColor("Palette.Text", Color.FromRgb(0x7C, 0x7C, 0x7C));

    internal static Color Accent =>
        FindThemeColor("Palette.Accent", Color.FromRgb(0x13, 0x4E, 0xC3));

    /// <summary>
    /// Accent lightened for points, dashed levels and measures of mathematical annotations, so they
    /// stay readable on the dark background while following the theme's accent.
    /// </summary>
    internal static Color AnnotationAccent
    {
        get
        {
            Color accent = Accent;
            static byte Lighten(byte channel) => (byte)(channel + (255 - channel) * 0.4);
            return Color.FromRgb(Lighten(accent.R), Lighten(accent.G), Lighten(accent.B));
        }
    }

    /// <summary>Number (N, N-1…) of a candle modified by the user on the scenario chart: distinct from the three candle colours.</summary>
    internal static readonly Color ModifiedCandleLabel = Color.FromRgb(0xF5, 0xB7, 0x31);

    internal static Color OnAccent =>
        FindThemeColor("Palette.OnAccent", Colors.White);

    internal static Color Positive =>
        FindThemeColor("Palette.Positive", Color.FromRgb(0x08, 0x99, 0x82));

    internal static Color Negative =>
        FindThemeColor("Palette.Negative", Color.FromRgb(0xF2, 0x36, 0x45));

    /// <summary>
    /// Colour of an illustrative candle whose direction is not imposed (Both). Its luminance matches
    /// the positive and negative colours so that the three types weigh the same; it stays distinct
    /// from <see cref="AnnotationAccent"/>, which marks selectable characteristics.
    /// </summary>
    internal static Color CandleBoth =>
        FindThemeColor("Palette.CandleBoth", Color.FromRgb(0x3D, 0x7B, 0xF2));

    internal static readonly Color FvgPositive = Color.FromRgb(0x00, 0xC8, 0x78);
    internal static readonly Color FvgNegative = Color.FromRgb(0xDC, 0x46, 0x46);
    internal static readonly Color PreviousDayHigh = Color.FromRgb(0xFF, 0xD7, 0x00);
    internal static readonly Color PreviousDayLow = Color.FromRgb(0xFF, 0x8C, 0x00);
    internal static readonly Color SwingHigh = Color.FromRgb(0xFF, 0x50, 0x50);
    internal static readonly Color SwingLow = Color.FromRgb(0x50, 0xAA, 0xFF);
    internal static readonly Color SimulatedOrderYellow = Color.FromRgb(0xD6, 0xA9, 0x3A);
    internal static readonly Color SimulatedOrderGreen = Color.FromRgb(0x2D, 0xAD, 0x72);

    internal static Color WithAlpha(byte alpha, Color color) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Color FindThemeColor(string resourceKey, Color fallback) =>
        Application.Current?.FindResource(resourceKey) is Color color
            ? color
            : fallback;
}
