using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using MarketData.Core;
using System;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// SL, TP and limit entry of the position from a characteristic of the construction (refonte §20): the main chart's
/// own order ticket (<see cref="OrderTicketControl"/>) is reused in its dynamic-reference mode, not a second popup.
/// The picked characteristic stays a reference read at the last step; the ticket only chooses the direction, the
/// entry type and the offsets in ticks. The result goes through the position checks of the diagnostic and is one
/// undoable change; dragging the levels on the chart keeps working as before.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    private readonly OrderTicketControl _levelTicket = new()
    {
        Name = "StrategyLevelTicket", Width = 390, Height = 675, HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), ZIndex = 20
    };

    // The characteristic and the level the open ticket was asked for.
    private (StrategyScenarioPoint Point, string Name, string Level)? _ticketTarget;

    /// <summary>The ticket shown over the scenario chart (tests).</summary>
    internal OrderTicketControl LevelTicket => _levelTicket;

    private OrderTicketControl LevelTicketHost()
    {
        _levelTicket.SubmitRequested += (_, _) => ApplyLevelTicket();
        _levelTicket.CloseRequested += (_, _) => _ticketTarget = null;
        return _levelTicket;
    }

    /// <summary>
    /// « Définir le SL… », « Définir le TP… » or « Définir une entrée limite… » on a characteristic: the ticket opens
    /// with the position's direction and entry type, the asked exit enabled at 0 tick from the reference.
    /// </summary>
    internal void OpenLevelTicket(string level, StrategyScenarioPoint point, string name)
    {
        if (_current == null || Busy()) return;
        var plan = _current.Position;
        var side = plan?.Direction == StrategyDirection.Short ? SimulatedOrderSide.Sell : SimulatedOrderSide.Buy;
        var type = level == "Entry" || plan?.Entry == StrategyEntryKind.Limit ? OrderTicketType.Limit : OrderTicketType.Market;
        string label = $"{Scenario?.Step(point.StepId)?.Name} · {Reference(point, name)}";
        long price = (long)decimal.Round(point.Value * MarketDataFormat.FixedPointScale, 0, MidpointRounding.AwayFromZero);
        _ticketTarget = (point, name, level);
        _levelTicket.OpenForReference(side, type, label, price, stopLoss: level == "SL", takeProfit: level == "TP");
        SetScenarioStatus($"{level} depuis {label} : réglez la direction, le type d'entrée et le décalage en ticks, puis APPLY.");
    }

    /// <summary>APPLY of the ticket: the levels it enables become expressions of the picked reference.</summary>
    internal string? ApplyLevelTicket()
    {
        if (_ticketTarget is not { } target) return "Aucun niveau en cours.";
        var direction = _levelTicket.SelectedSide == SimulatedOrderSide.Sell ? StrategyDirection.Short : StrategyDirection.Long;
        var error = ApplyLevels(target.Point, target.Name, target.Level, direction, _levelTicket.SelectedType,
            _levelTicket.EnabledStopLossTicks, _levelTicket.EnabledTakeProfitTicks);
        if (error == null)
        {
            _ticketTarget = null;
            _levelTicket.Close();
        }
        return error;
    }

    /// <summary>
    /// The position levels from one dynamic reference: the SL <paramref name="stopTicks"/> ticks beyond it against
    /// the trade, the TP <paramref name="takeTicks"/> ticks beyond it with the trade (null: unchanged), a limit entry
    /// on it (<paramref name="entryTicks"/> signed ticks away). The reference is read at the last step, as every level
    /// of the trigger.
    /// </summary>
    internal string? ApplyLevels(StrategyScenarioPoint point, string name, string level, StrategyDirection direction, OrderTicketType type,
        int? stopTicks, int? takeTicks, int entryTicks = 0)
    {
        if (_current == null || Busy()) return "Terminez l'édition en cours.";
        if (_current.Steps.IsEmpty) return Refuse("ajoutez d'abord une étape.");
        StrategyTerm reference;
        try { reference = TermFor((point, name), _current.Steps[^1]); }
        catch (InvalidOperationException error) { return Refuse(error.Message); }
        if (_current.Position is not { } plan && stopTicks is not int)
            return Refuse("le Stop Loss crée le déclencheur : activez-le d'abord.");

        StrategyTerm Offset(int ticks) => ticks == 0 ? reference : StrategyTerm.Binary(ticks > 0 ? StrategyTermKind.Add : StrategyTermKind.Subtract,
            reference, StrategyTerm.Binary(StrategyTermKind.Multiply, StrategyTerm.Const(Math.Abs(ticks)), new StrategyTerm(StrategyTermKind.TickSize)));
        int against = direction == StrategyDirection.Long ? -1 : 1;
        var next = (_current.Position ?? new StrategyPositionPlan(direction, StrategyEntryKind.MarketNextOpen, null, reference, null, RiskReward: 2))
            with { Direction = direction };
        if (stopTicks is int stop) next = next with { StopLoss = Offset(against * stop) };
        if (takeTicks is int take) next = next with { TakeProfit = Offset(-against * take), RiskReward = null };
        if (type == OrderTicketType.Limit && (level == "Entry" || next.Entry != StrategyEntryKind.Limit))
            next = next with { Entry = StrategyEntryKind.Limit, EntryPrice = Offset(entryTicks) };
        else if (type == OrderTicketType.Market)
            next = next with { Entry = StrategyEntryKind.MarketNextOpen, EntryPrice = null };

        var candidate = _current with { Position = next };
        var problems = candidate.Diagnose(_patterns, _presets, Frames).Where(d => d.Message.StartsWith("Position ·")).ToArray();
        if (problems.Length != 0) return Refuse(string.Join(" ", problems.Select(p => p.Message)));
        Change(candidate);
        ShowFlow();
        SetScenarioStatus($"Position mise à jour depuis {Reference(point, name)} (référence dynamique lue à la dernière étape) : " +
            $"SL {next.StopLoss.Describe(NameOf)}" + (next.TakeProfit is { } tp ? $", TP {tp.Describe(NameOf)}" : "") +
            (next.EntryPrice is { } entry ? $", entrée limite {entry.Describe(NameOf)}" : ", entrée au marché") + ".");
        return null;

        string Refuse(string message)
        {
            SetScenarioStatus($"{level} non défini : {message}");
            return message;
        }
    }
}
