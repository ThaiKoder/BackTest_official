using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BacktestApp.IndicatorPresets;

internal enum IndicatorParameterType
{
    Integer,
    Float,
    Boolean,
    Enum,
    Series,
    Timeframe,
    Timestamp,
    Session,
    ResetPeriod
}

/// <summary>
/// A declared parameter of a preset. <see cref="Default"/> is stored as invariant text: a number, <c>true</c>,
/// a choice, an expression for a series (<c>Close</c>), seconds for a timeframe, an ISO-8601 UTC instant for
/// a timestamp, a period name for a session or a reset period. Parameters are positional when the preset is
/// called from another one, in their declaration order.
/// </summary>
internal sealed record IndicatorParameter(
    string Name,
    IndicatorParameterType Type,
    string Default,
    string Description = "",
    double? Minimum = null,
    double? Maximum = null,
    double? Step = null,
    IReadOnlyList<string>? Choices = null)
{
    internal static IReadOnlyList<string> SessionChoices { get; } = ["Session", "Rth"];

    /// <summary>Values offered by the generated control (enumerations, sessions and reset periods).</summary>
    internal IReadOnlyList<string> AllowedValues => Type switch
    {
        IndicatorParameterType.Enum => Choices ?? [],
        IndicatorParameterType.Session => SessionChoices,
        IndicatorParameterType.ResetPeriod => Enum.GetNames<IndicatorResetPeriod>(),
        IndicatorParameterType.Boolean => ["true", "false"],
        _ => Choices ?? []
    };

    internal static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}

internal enum IndicatorPlotKind
{
    Line,
    Histogram,
    Area,
    Scatter,
    Candlestick,
    HorizontalLine,
    FillBetween
}

internal enum IndicatorLineStyle
{
    Solid,
    Dashed,
    Dotted
}

/// <summary>
/// One output series and its representation, independent of the formula. <see cref="Pane"/> is empty for the
/// main candle chart (overlay); any other name is a separate panel shared by the outputs with the same name.
/// <see cref="FillTo"/> is the second boundary of a <see cref="IndicatorPlotKind.FillBetween"/>;
/// <see cref="ColorCondition"/> switches to <see cref="AlternateColor"/> on the bars where it is true.
/// </summary>
internal sealed record IndicatorOutput(
    string Name,
    string Expression,
    IndicatorPlotKind Kind = IndicatorPlotKind.Line,
    string Color = "#4F8DF7",
    double Thickness = 1.5,
    double Opacity = 1,
    IndicatorLineStyle LineStyle = IndicatorLineStyle.Solid,
    bool Visible = true,
    string Pane = "",
    double? ScaleMinimum = null,
    double? ScaleMaximum = null,
    string FillTo = "",
    string ColorCondition = "",
    string AlternateColor = "")
{
    internal bool IsOverlay => string.IsNullOrWhiteSpace(Pane);

    /// <summary>Levels and fills draw around series: they are not returned when the preset is called.</summary>
    internal bool IsSeries => Kind is not (IndicatorPlotKind.HorizontalLine or IndicatorPlotKind.FillBetween);
}

/// <summary>
/// Declarative definition of an indicator: parameters, a script of intermediate variables and the outputs.
/// Built-in presets use exactly this format and are loaded from data; nothing distinguishes them at run time.
/// </summary>
internal sealed record IndicatorPresetDefinition(
    Guid Id,
    string Name,
    string Description,
    string Category,
    IReadOnlyList<IndicatorParameter> Parameters,
    string Script,
    IReadOnlyList<IndicatorOutput> Outputs,
    int FormatVersion = IndicatorPresetDefinition.CurrentFormatVersion,
    IReadOnlyList<string>? Dependencies = null)
{
    internal const int CurrentFormatVersion = 1;

    public override string ToString() => Name;

    /// <summary>First output returned by a call (<c>RSI(Close, 14)</c>); other outputs are read with <c>.Name</c>.</summary>
    internal IndicatorOutput? PrimaryOutput => Outputs.FirstOrDefault(o => o.IsSeries);

    /// <summary>Signature shown in the catalogue, e.g. <c>RSI(Source = Close, Length = 14)</c>.</summary>
    internal string Signature => IndicatorSyntax.Quote(Name) +
        (Parameters.Count == 0 ? "" : "(" + string.Join(", ", Parameters.Select(p => $"{p.Name} = {p.Default}")) + ")");

    internal static IndicatorPresetDefinition CreateEmpty(string name = "") => new(
        Guid.NewGuid(), name, "", "Personnalisés",
        [new IndicatorParameter("Source", IndicatorParameterType.Series, "Close", "Série d'entrée")],
        "value = Source",
        [new IndicatorOutput("Value", "value")]);
}
