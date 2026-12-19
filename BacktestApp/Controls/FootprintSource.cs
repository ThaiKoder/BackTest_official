using DatasetTool;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BacktestApp.Controls;

// Accessed by one background reader at a time. Retain the last tape for replay.
internal sealed class FootprintSource(string directory, string schema, string? primary)
{
    internal FootprintSource NewReader() => new(directory, schema, primary);

    private Dictionary<DateOnly, string>? _files;
    private string? _singleFile;
    private string? _path;
    private TradeTape _tape = TradeTape.Empty;

    internal FootprintBar Read(long from, long to, FootprintOptions options, CancellationToken token,
        FootprintBar? previous = null)
    {
        if (_files == null)
        {
            var paths = TradeTapeCache.SourceFiles(directory, schema);
            if (paths.Count == 1 && TradeTapeCache.SourceDate(paths[0]) == null) _singleFile = paths[0];
            _files = paths.Where(p => TradeTapeCache.SourceDate(p).HasValue)
                .ToDictionary(p => TradeTapeCache.SourceDate(p)!.Value);
        }
        var bar = previous?.Copy() ?? new FootprintBar(options.Step);
        while (from < to)
        {
            token.ThrowIfCancellationRequested();
            var day = DateOnly.FromDateTime(DateTime.UnixEpoch.AddTicks(from / 100));
            long end = Math.Min(to, IndicatorPresetChartIndicator.DayRange(day).To);
            if ((_files.GetValueOrDefault(day) ?? _singleFile) is string path)
            {
                if (_path != path)
                {
                    _tape = TradeTapeCache.Load(path, schema, token);
                    _path = path;
                }
                string? symbol = primary == "NQ front contract" ? TradeTapeCache.NqFrontSymbol(from) : primary;
                Append(bar, _tape, symbol, from, end, token);
            }
            from = end;
        }
        bar.Finish(options);
        return bar;
    }

    internal static void Append(FootprintBar bar, TradeTape tape, string? symbol, long from, long to,
        CancellationToken token = default)
    {
        int contract = string.IsNullOrEmpty(symbol) && tape.Symbols.Length == 1 ? 0 :
            Array.FindIndex(tape.Symbols, s => string.Equals(s, symbol, StringComparison.OrdinalIgnoreCase));
        if (contract < 0) return;
        for (int i = tape.LowerBound(from); i < tape.Count && tape.Timestamps[i] < to; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            if (tape.SymbolIndexes[i] == contract) bar.Add(tape[i]);
        }
    }
}
