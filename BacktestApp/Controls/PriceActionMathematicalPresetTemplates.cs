using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Controls;

public enum CommonMathematicalPreset
{
    Range,
    Body,
    BodyHigh,
    BodyLow,
    UpperWick,
    LowerWick,
    Midpoint,
    BodyMidpoint,
    TotalWicks,
    BodyPercentage,
    UpperWickPercentage,
    LowerWickPercentage,
    UpperWickToBodyRatio,
    LowerWickToBodyRatio,
    ClosePosition,
    OpenPosition,
    Direction,
    AverageBody,
    AverageRange,
    RelativeBodySize,
    RelativeRangeSize,
    TrueRange,
    ATR
}

internal static class PriceActionMathematicalPresetTemplates
{
    private const string CurrentCandleId = "source.candle.current";
    private const string ConstantId = "source.number.constant";
    private const string NumericOperatorId = "operator.numeric";
    private const string UnaryOperatorId = "operator.numeric.unary";
    private const string NumericLagId = "window.number.lag";
    private const string RollingWindowId = "window.number.rolling";
    private const string NamedPresetId = "preset.numeric.named";

    internal static PriceActionWorkspaceConfiguration Add(
        PriceActionConfigurationStore store,
        IReadOnlyList<PriceActionCatalogEntry> catalog,
        CommonMathematicalPreset template)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(catalog);
        PriceActionWorkspaceConfiguration[] previousItems = store.Items.ToArray();
        PriceActionWorkspaceConnection[] previousConnections = store.Connections.ToArray();
        try
        {
            var builder = new TemplateBuilder(store, catalog, template);
            return builder.Build();
        }
        catch
        {
            store.Replace(previousItems, previousConnections);
            throw;
        }
    }

    private readonly record struct Output(Guid NodeId, string Key);

    private sealed class TemplateBuilder
    {
        private readonly PriceActionConfigurationStore _store;
        private readonly IReadOnlyList<PriceActionCatalogEntry> _catalog;
        private readonly CommonMathematicalPreset _template;
        private readonly PriceActionWorkspaceConfiguration _candle;

        internal TemplateBuilder(
            PriceActionConfigurationStore store,
            IReadOnlyList<PriceActionCatalogEntry> catalog,
            CommonMathematicalPreset template)
        {
            _store = store;
            _catalog = catalog;
            _template = template;
            _candle = AddNode(CurrentCandleId, $"{template} OHLC");
        }

        internal PriceActionWorkspaceConfiguration Build()
        {
            Output expression = _template switch
            {
                CommonMathematicalPreset.Range => Range(),
                CommonMathematicalPreset.Body => Body(),
                CommonMathematicalPreset.BodyHigh => BodyHigh(),
                CommonMathematicalPreset.BodyLow => BodyLow(),
                CommonMathematicalPreset.UpperWick => UpperWick(),
                CommonMathematicalPreset.LowerWick => LowerWick(),
                CommonMathematicalPreset.Midpoint => Midpoint(),
                CommonMathematicalPreset.BodyMidpoint => BodyMidpoint(),
                CommonMathematicalPreset.TotalWicks =>
                    Binary(UpperWick(), LowerWick(), NumericBuilderOperation.Add, "Total wicks"),
                CommonMathematicalPreset.BodyPercentage => Percentage(Body(), Range(), "Body percentage"),
                CommonMathematicalPreset.UpperWickPercentage =>
                    Percentage(UpperWick(), Range(), "Upper wick percentage"),
                CommonMathematicalPreset.LowerWickPercentage =>
                    Percentage(LowerWick(), Range(), "Lower wick percentage"),
                CommonMathematicalPreset.UpperWickToBodyRatio =>
                    Binary(UpperWick(), Body(), NumericBuilderOperation.Divide, "Upper wick / body"),
                CommonMathematicalPreset.LowerWickToBodyRatio =>
                    Binary(LowerWick(), Body(), NumericBuilderOperation.Divide, "Lower wick / body"),
                CommonMathematicalPreset.ClosePosition =>
                    Percentage(Binary(Close, Low, NumericBuilderOperation.Subtract, "Close - Low"),
                        Range(), "Close position"),
                CommonMathematicalPreset.OpenPosition =>
                    Percentage(Binary(Open, Low, NumericBuilderOperation.Subtract, "Open - Low"),
                        Range(), "Open position"),
                CommonMathematicalPreset.Direction =>
                    Unary(Binary(Close, Open, NumericBuilderOperation.Subtract, "Close - Open"),
                        UnaryNumericOperation.Sign, "Direction sign"),
                CommonMathematicalPreset.AverageBody => RollingAverage(Body(), "Average body"),
                CommonMathematicalPreset.AverageRange => RollingAverage(Range(), "Average range"),
                CommonMathematicalPreset.RelativeBodySize =>
                    Binary(Body(), RollingAverage(Body(), "Average body"),
                        NumericBuilderOperation.Divide, "Relative body size"),
                CommonMathematicalPreset.RelativeRangeSize =>
                    Binary(Range(), RollingAverage(Range(), "Average range"),
                        NumericBuilderOperation.Divide, "Relative range size"),
                CommonMathematicalPreset.TrueRange => TrueRange(),
                CommonMathematicalPreset.ATR => RollingAverage(TrueRange(), "ATR"),
                _ => throw new ArgumentOutOfRangeException(nameof(_template))
            };

            PriceActionWorkspaceConfiguration preset = AddNode(
                NamedPresetId,
                _template.ToString(),
                new Dictionary<string, object?> { ["description"] = Description(_template) });
            Connect(expression, preset, "expression");
            return preset;
        }

        private Output Open => new(_candle.Id, CandleBuilderOutputKeys.Open);
        private Output High => new(_candle.Id, CandleBuilderOutputKeys.High);
        private Output Low => new(_candle.Id, CandleBuilderOutputKeys.Low);
        private Output Close => new(_candle.Id, CandleBuilderOutputKeys.Close);

        private Output Range() =>
            Binary(High, Low, NumericBuilderOperation.Subtract, "High - Low");

        private Output SignedBody() =>
            Binary(Close, Open, NumericBuilderOperation.Subtract, "Close - Open");

        private Output Body() =>
            Unary(SignedBody(), UnaryNumericOperation.Absolute, "Absolute body");

        private Output BodyHigh() =>
            Binary(Open, Close, NumericBuilderOperation.Maximum, "Body high");

        private Output BodyLow() =>
            Binary(Open, Close, NumericBuilderOperation.Minimum, "Body low");

        private Output UpperWick() =>
            Binary(High, BodyHigh(), NumericBuilderOperation.Subtract, "Upper wick");

        private Output LowerWick() =>
            Binary(BodyLow(), Low, NumericBuilderOperation.Subtract, "Lower wick");

        private Output Midpoint() =>
            Binary(
                Binary(High, Low, NumericBuilderOperation.Add, "High + Low"),
                Constant(2, "Divisor 2"),
                NumericBuilderOperation.Divide,
                "Range midpoint");

        private Output BodyMidpoint() =>
            Binary(
                Binary(Open, Close, NumericBuilderOperation.Add, "Open + Close"),
                Constant(2, "Divisor 2"),
                NumericBuilderOperation.Divide,
                "Body midpoint");

        private Output TrueRange()
        {
            Output previousClose = Lag(Close, 1, "Previous close");
            Output highGap = Unary(
                Binary(High, previousClose, NumericBuilderOperation.Subtract, "High - previous close"),
                UnaryNumericOperation.Absolute,
                "Absolute high gap");
            Output lowGap = Unary(
                Binary(Low, previousClose, NumericBuilderOperation.Subtract, "Low - previous close"),
                UnaryNumericOperation.Absolute,
                "Absolute low gap");
            return Binary(
                Range(),
                Binary(highGap, lowGap, NumericBuilderOperation.Maximum, "Maximum price gap"),
                NumericBuilderOperation.Maximum,
                "True range");
        }

        private Output Percentage(Output numerator, Output denominator, string name) =>
            Binary(
                Binary(numerator, denominator, NumericBuilderOperation.Divide, $"{name} ratio"),
                Constant(100, "Percentage multiplier"),
                NumericBuilderOperation.Multiply,
                name);

        private Output Constant(decimal value, string name)
        {
            PriceActionWorkspaceConfiguration node = AddNode(
                ConstantId,
                name,
                new Dictionary<string, object?> { ["value"] = value });
            return new Output(node.Id, "value");
        }

        private Output Unary(Output value, UnaryNumericOperation operation, string name)
        {
            PriceActionWorkspaceConfiguration node = AddNode(
                UnaryOperatorId,
                name,
                new Dictionary<string, object?> { ["operation"] = operation });
            Connect(value, node, "value");
            return new Output(node.Id, "result");
        }

        private Output Lag(Output value, int barsAgo, string name)
        {
            PriceActionWorkspaceConfiguration node = AddNode(
                NumericLagId,
                name,
                new Dictionary<string, object?> { ["barsAgo"] = barsAgo });
            Connect(value, node, "value");
            return new Output(node.Id, "result");
        }

        private Output RollingAverage(Output value, string name)
        {
            PriceActionWorkspaceConfiguration node = AddNode(
                RollingWindowId,
                name,
                new Dictionary<string, object?>
                {
                    ["lookback"] = 14,
                    ["operation"] = RollingNumericOperation.Average
                });
            Connect(value, node, "value");
            return new Output(node.Id, "result");
        }

        private Output Binary(
            Output left,
            Output right,
            NumericBuilderOperation operation,
            string name)
        {
            PriceActionWorkspaceConfiguration node = AddNode(
                NumericOperatorId,
                name,
                new Dictionary<string, object?> { ["operation"] = operation });
            Connect(left, node, "left");
            Connect(right, node, "right");
            return new Output(node.Id, "result");
        }

        private PriceActionWorkspaceConfiguration AddNode(
            string catalogId,
            string name,
            IReadOnlyDictionary<string, object?>? overrides = null)
        {
            PriceActionCatalogEntry entry = _catalog.Single(item => item.Id == catalogId);
            Dictionary<string, object?> parameters = entry.Parameters.ToDictionary(
                item => item.Key,
                item => item.DefaultValue,
                StringComparer.Ordinal);
            if (overrides is not null)
            {
                foreach ((string key, object? value) in overrides)
                {
                    parameters[key] = value;
                }
            }
            return _store.Add(
                entry,
                parameters,
                entry.DefaultDisplay with { IsVisible = false },
                name: name);
        }

        private void Connect(Output source, PriceActionWorkspaceConfiguration target, string input) =>
            _store.AddConnection(new PriceActionWorkspaceConnection(
                source.NodeId,
                source.Key,
                target.Id,
                input), _catalog);
    }

    private static string Description(CommonMathematicalPreset template) => template switch
    {
        CommonMathematicalPreset.Range => "High - Low",
        CommonMathematicalPreset.Body => "abs(Close - Open)",
        CommonMathematicalPreset.BodyHigh => "max(Open, Close)",
        CommonMathematicalPreset.BodyLow => "min(Open, Close)",
        CommonMathematicalPreset.UpperWick => "High - BodyHigh",
        CommonMathematicalPreset.LowerWick => "BodyLow - Low",
        CommonMathematicalPreset.Midpoint => "(High + Low) / 2",
        CommonMathematicalPreset.BodyMidpoint => "(Open + Close) / 2",
        CommonMathematicalPreset.TotalWicks => "UpperWick + LowerWick",
        CommonMathematicalPreset.BodyPercentage => "Body / Range * 100",
        CommonMathematicalPreset.UpperWickPercentage => "UpperWick / Range * 100",
        CommonMathematicalPreset.LowerWickPercentage => "LowerWick / Range * 100",
        CommonMathematicalPreset.UpperWickToBodyRatio => "UpperWick / Body",
        CommonMathematicalPreset.LowerWickToBodyRatio => "LowerWick / Body",
        CommonMathematicalPreset.ClosePosition => "(Close - Low) / Range * 100",
        CommonMathematicalPreset.OpenPosition => "(Open - Low) / Range * 100",
        CommonMathematicalPreset.Direction => "sign(Close - Open)",
        CommonMathematicalPreset.AverageBody => "average(Body, period)",
        CommonMathematicalPreset.AverageRange => "average(Range, period)",
        CommonMathematicalPreset.RelativeBodySize => "Body / AverageBody",
        CommonMathematicalPreset.RelativeRangeSize => "Range / AverageRange",
        CommonMathematicalPreset.TrueRange =>
            "max(Range, abs(High - PreviousClose), abs(Low - PreviousClose))",
        CommonMathematicalPreset.ATR => "average(TrueRange, period)",
        _ => throw new ArgumentOutOfRangeException(nameof(template))
    };
}
