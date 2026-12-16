using Avalonia.Media;
using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BacktestApp.Controls;

/// <summary>
/// Contrat JSON d'un Fibonacci (ancrages, verrouillage et paramètres), avec les
/// conventions des documents de l'application : camelCase, énumérations en texte,
/// membres inconnus refusés et couleurs en « #AARRGGBB ». Aucun stockage des dessins
/// n'existe encore : ce contrat est le point d'entrée prévu pour lui.
/// </summary>
internal static class ManualFibonacciSerialization
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private sealed record StrokeDto(string Color, double Thickness, StrokePattern Pattern);

    private sealed record LevelDto(double Ratio, bool Enabled, StrokeDto Stroke, double Opacity, bool ShowRatio, bool ShowPrice);

    private sealed record StyleDto(
        LevelDto[] Levels,
        FibonacciExtension Extension,
        bool FillBetweenLevels,
        double FillOpacity,
        FibonacciLabelHorizontal LabelHorizontal,
        FibonacciLabelVertical LabelVertical,
        bool ShowTrendLine,
        StrokeDto TrendLineStroke,
        bool Reversed);

    private sealed record FibonacciDto(
        int Version,
        Guid Id,
        string ContextKey,
        long FirstTimestampNs,
        long FirstPriceFixed,
        long SecondTimestampNs,
        long SecondPriceFixed,
        long CreatedAtDataTimestampNs,
        int PriceDecimals,
        bool IsLocked,
        StyleDto Style);

    public static string Serialize(ManualFibonacci fib) => JsonSerializer.Serialize(new FibonacciDto(
        CurrentVersion, fib.Id, fib.ContextKey,
        fib.First.TimestampNs, fib.First.PriceFixed, fib.Second.TimestampNs, fib.Second.PriceFixed,
        fib.CreatedAtDataTimestampNs, fib.PriceDecimals, fib.IsLocked, ToDto(fib.Style)), Options);

    /// <summary>Restaure un Fibonacci identique (identifiant compris) ; rejette une version ou un ratio invalide.</summary>
    public static ManualFibonacci Deserialize(string json)
    {
        FibonacciDto dto = JsonSerializer.Deserialize<FibonacciDto>(json, Options)
                           ?? throw new JsonException("Empty Fibonacci document.");
        if (dto.Version != CurrentVersion) throw new JsonException($"Unsupported Fibonacci version {dto.Version}.");
        return new ManualFibonacci(
            dto.Id, dto.ContextKey,
            new ChartPoint(dto.FirstTimestampNs, dto.FirstPriceFixed),
            new ChartPoint(dto.SecondTimestampNs, dto.SecondPriceFixed),
            dto.CreatedAtDataTimestampNs, dto.PriceDecimals)
        {
            IsLocked = dto.IsLocked,
            Style = FromDto(dto.Style ?? throw new JsonException("Missing Fibonacci style."))
        };
    }

    public static string SerializeStyle(FibonacciStyle style) => JsonSerializer.Serialize(ToDto(style), Options);

    public static FibonacciStyle DeserializeStyle(string json) =>
        FromDto(JsonSerializer.Deserialize<StyleDto>(json, Options) ?? throw new JsonException("Empty Fibonacci style."));

    private static StyleDto ToDto(FibonacciStyle s) => new(
        s.Levels.Select(l => new LevelDto(l.Ratio, l.Enabled, ToDto(l.Stroke), l.Opacity, l.ShowRatio, l.ShowPrice)).ToArray(),
        s.Extension, s.FillBetweenLevels, s.FillOpacity, s.LabelHorizontal, s.LabelVertical,
        s.ShowTrendLine, ToDto(s.TrendLineStroke), s.Reversed);

    private static FibonacciStyle FromDto(StyleDto s) => new(
        (s.Levels ?? throw new JsonException("Missing Fibonacci levels.")).Select(FromDto).ToImmutableArray(),
        s.Extension, s.FillBetweenLevels, Math.Clamp(s.FillOpacity, 0, 1), s.LabelHorizontal, s.LabelVertical,
        s.ShowTrendLine, FromDto(s.TrendLineStroke), s.Reversed);

    private static FibonacciLevel FromDto(LevelDto l) => FibonacciLevel.IsValidRatio(l.Ratio)
        ? new FibonacciLevel(l.Ratio, l.Enabled, FromDto(l.Stroke), Math.Clamp(l.Opacity, 0, 1), l.ShowRatio, l.ShowPrice)
        : throw new JsonException($"Invalid Fibonacci ratio {l.Ratio}.");

    private static StrokeDto ToDto(ManualStroke s) => new(s.Color.ToString(), s.Thickness, s.Pattern);

    private static ManualStroke FromDto(StrokeDto s) =>
        new(Color.Parse(s?.Color ?? throw new JsonException("Missing stroke.")), Math.Max(0.5, s.Thickness), s.Pattern);
}
