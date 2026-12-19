using Avalonia.Controls;
using BacktestApp.Controls;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Temporal constraints of the candles: the references offered by the candle settings, their choice on the chart and the
/// entries of the « Manuel » mode. Every access point opens the same <see cref="CandlePreviewSettingsWindow"/>.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    // Settings window waiting for the reference candle to be clicked on the chart.
    private CandlePreviewSettingsWindow? _referencePick;

    internal bool IsPickingReference => _referencePick != null;

    /// <summary>
    /// Candles that can be the reference of <paramref name="candle"/>: those of its own sequence; for a step, those of the
    /// local patterns of the steps before it; for a free object, those of every other local object. A saved
    /// pattern is never a reference, as its candles are not part of the construction.
    /// </summary>
    private CandleTimingChoice[] TimingChoices(Guid ownerId, CandleSequencePreview sequence, CandlePreviewConfiguration candle)
    {
        if (_current == null) return [];
        int index = _current.IndexOf(ownerId);
        var owners = _current.Steps.Select((s, i) => (s.Id, Name: $"Étape {i + 1} · {s.Name}")).Take(index < 0 ? _current.Steps.Length : index);
        if (index < 0) owners = owners.Concat(_current.Space.ObjectList.Where(o => o != ownerId).Select(o => (Id: o, Name: NameOfObject(o))));
        var others = owners.Select(o => (o.Name, Sequence: LocalStep(o.Id, out _, out var pattern) ? pattern.Sequence : null))
            .Where(o => o.Sequence != null && o.Sequence.Id != sequence.Id).ToArray();
        var candles = others.SelectMany(o => o.Sequence!.Candles).Concat(sequence.Candles).DistinctBy(c => c.Id).ToDictionary(c => c.Id);
        return [.. CandleTimingChoice.InSequence(candle, sequence, candles.GetValueOrDefault),
            .. others.SelectMany(o => o.Sequence!.Candles.Where(c => CandleTimingChoice.IsPossible(candle, c.Id, candles.GetValueOrDefault))
                .Select(c => new CandleTimingChoice(c.Id, $"{o.Name} · {c.ReferenceLabel}")))];
    }

    private void PickReference(CandlePreviewSettingsWindow dialog)
    {
        SetMode(true);
        CloseDrawingPanel();
        _selectTool.IsChecked = _compare.IsChecked = false;
        _relink = null;
        _referencePick = dialog;
        (TopLevel.GetTopLevel(this) as Window)?.Activate();
        _chart.Focus();
        SetScenarioStatus("Cliquez la bougie de référence sur le graphique. Échap pour annuler.");
    }

    /// <summary>A candle clicked while a reference is being chosen; the choice goes on when it cannot be one.</summary>
    private bool ReferencePicked(Guid ownerId, Guid candleId)
    {
        if (_referencePick is not { } dialog) return false;
        if (dialog.Timing?.SelectReference(candleId) != true)
        {
            SetScenarioStatus("Cette bougie ne peut pas servir de référence : choisissez une bougie locale, d'une étape précédente, " +
                "qui ne dépend pas déjà de celle-ci. Échap pour annuler.");
            return true;
        }
        _referencePick = null;
        SetScenarioStatus("Bougie de référence choisie : appliquez les paramètres de la bougie.");
        dialog.Activate();
        return true;
    }

    /// <summary>Stops waiting for a reference; false when none was expected.</summary>
    private bool CancelReferencePick()
    {
        if (_referencePick == null) return false;
        _referencePick = null;
        SetScenarioStatus("Choix de la référence annulé.");
        return true;
    }

    /// <summary>« Manuel » mode: one entry per candle, showing its temporal constraint and opening its settings.</summary>
    private Control? CandleTimingEntries(Guid ownerId)
    {
        if (!LocalStep(ownerId, out _, out var pattern)) return null;
        var candles = Resolved.Values.SelectMany(p => p.Sequence.Candles).DistinctBy(c => c.Id).ToDictionary(c => c.Id);
        var panel = new WrapPanel { Name = "CandleTimings" };
        foreach (var candle in pattern.Sequence.Candles)
        {
            string label = CandleTimingRules.Label(candle, candles.GetValueOrDefault);
            var button = ButtonFor(label.Length == 0 ? candle.ReferenceLabel : $"{candle.ReferenceLabel} · {label}",
                () => OpenCandleSettings(ownerId, candle.Id));
            button.IsEnabled = _step == null;
            ToolTip.SetTip(button, label.Length == 0 ? "Paramètres de la bougie (aucune contrainte temporelle)" : "Paramètres de la bougie");
            panel.Children.Add(button);
        }
        return panel;
    }
}
