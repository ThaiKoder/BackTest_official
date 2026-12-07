using BacktestApp.Controls;
using MarketData.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Indicators;

internal sealed class PriceActionWorkspaceGraph
{
    private readonly PriceActionConfigurationStore _store = new();
    private readonly Dictionary<Guid, PriceActionGraphIndicatorAdapter> _adapters = [];
    private readonly PriceActionWorkspaceRuntime _runtime = new();

    private PriceActionWorkspaceGraph(SavedPriceActionWorkspace workspace)
    {
        Id = workspace.Id;
        Name = workspace.Name;
        PriceActionWorkspaceDocumentSerializer.Import(
            workspace.Json,
            _store,
            PriceActionWorkspaceCatalog.CreateDefault());
        foreach (PriceActionWorkspaceConfiguration configuration in _store.Items)
        {
            _adapters.Add(
                configuration.Id,
                new PriceActionGraphIndicatorAdapter(
                    configuration.Name,
                    configuration.Display));
        }
    }

    internal Guid Id { get; }
    internal string Name { get; }
    internal IEnumerable<IGraphIndicator> Indicators =>
        new IGraphIndicator[] { _runtime }.Concat(_adapters.Values);

    internal static PriceActionWorkspaceGraph Create(
        SavedPriceActionWorkspace workspace) => new(workspace);

    internal void Configure(TimeSpan timeframe)
    {
        _runtime.Configure(
            _store.Items,
            _store.Connections,
            PriceActionWorkspaceCatalog.CreateDefault(),
            _adapters,
            timeframe,
            NqFuturesContract.TickSizeFixed /
            (decimal)MarketDataFormat.FixedPointScale);
    }
}
