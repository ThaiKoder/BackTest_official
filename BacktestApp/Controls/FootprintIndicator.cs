using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Indicators;
using DatasetTool;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BacktestApp.Controls;

internal sealed partial class FootprintIndicator : IGraphIndicator
{
    public string Name => "Footprint";
    internal FootprintOptions Options { get; private set; } = new();
    private FootprintSource? _source;
    private CancellationTokenSource _generation = new();
    private readonly Dictionary<long, (long End, FootprintBar Bar)> _cache = new();
    private readonly List<(long Start, long End)> _missing = [];
    private bool _busy, _hasData;
    private string? _error;
    private long _duration, _left, _right;
    private Point? _pointer;
    private string? _tip;
    internal string? HoverText => _tip;
    private Action? _refresh;

    internal void Connect(string? directory, string? schema, string? symbol, Action? refresh)
    {
        Clear();
        ClearNumbers();
        Options = Options with { Schema = schema };
        if (Options.Mode == FootprintMode.Icebergs && !Options.CanDetectIcebergs ||
            Options.Mode == FootprintMode.Absorption && !Options.CanAbsorb)
            Options.Mode = FootprintMode.Imbalances;
        _refresh = refresh;
        _source = directory != null && schema != null && TradeTapeCache.IsSupported(schema)
            ? new(directory, schema, symbol) : null;
    }

    internal void Configure(FootprintOptions options)
    {
        options = options with { Schema = Options.Schema };
        if (options.Mode == FootprintMode.Icebergs && !options.CanDetectIcebergs ||
            options.Mode == FootprintMode.Absorption && !options.CanAbsorb) return;
        if (options.Step != Options.Step || options.Stack != Options.Stack || options.Ratio != Options.Ratio ||
            options.UsesSignals != Options.UsesSignals || options.Tick != Options.Tick || options.Detection != Options.Detection)
        {
            Clear();
            _source = _source?.NewReader();
        }
        Options = options;
        _absorptionPen = null;
        _icebergBrush = null;
        _brushes.Clear();
        _labels.Clear();
        ClearNumbers();
        _refresh?.Invoke();
    }

    private void Clear()
    {
        if (_busy) _source = _source?.NewReader();
        _generation.Cancel();
        _generation.Dispose();
        _generation = new();
        _cache.Clear();
        _missing.Clear();
        _error = null;
        _busy = false;
    }

    // The chart replays its ring on navigation. Keep completed bars across these resets.
    public void Reset() { }
    public void OnCandle(long ts, long open, long high, long low, long close, uint volume, byte sym, double priceScale) { }

    internal void BeginFrame(long duration, Point? pointer)
    {
        if (_duration != duration)
        {
            _duration = duration;
            _cache.Clear();
        }
        _missing.Clear();
        _left = long.MaxValue;
        _right = long.MinValue;
        _hasData = false;
        _pointer = pointer;
        _tip = null;
    }

    internal FootprintBar? GetBar(long start, long? cutoff)
    {
        if (_source == null || _error != null) return null;
        _left = Math.Min(_left, start);
        _right = Math.Max(_right, start);
        long end = start + _duration;
        if (cutoff is long cursor && cursor < end) end = cursor + 1;
        if (end <= start) return null;
        if (!_cache.TryGetValue(start, out var item) || item.End != end)
        {
            if (!_busy) _missing.Add((start, end));
            return null;
        }
        if (item.Bar.Poc == null) return null;
        _hasData = true;
        return item.Bar;
    }

    private async Task LoadAsync(FootprintSource source)
    {
        _busy = true;
        var token = _generation.Token;
        var options = Options;
        var duration = _duration;
        var jobs = _missing.ToArray();
        // Keep the worker away from the UI dictionary, including during rewind.
        var previous = Array.ConvertAll(jobs, job => _cache.GetValueOrDefault(job.Start));
        try
        {
            var bars = await Task.Run(() =>
            {
                var result = new FootprintBar[jobs.Length];
                for (int i = 0; i < jobs.Length; i++)
                {
                    var (start, end) = jobs[i];
                    var prior = previous[i];
                    bool extend = prior.End > start && prior.End < end && prior.Bar != null;
                    result[i] = source.Read(extend ? prior.End : start, end, options, token, extend ? prior.Bar : null);
                }
                return result;
            }, token).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                if (token.IsCancellationRequested) return;
                _busy = false;
                if (duration == _duration)
                {
                    for (int i = 0; i < jobs.Length; i++) _cache[jobs[i].Start] = (jobs[i].End, bars[i]);
                    if (_cache.Count > 8192)
                    {
                        // Drop only off-screen bars. Removing entries during enumeration
                        // is supported by Dictionary on .NET 8.
                        foreach (long start in _cache.Keys)
                            if (start < _left || start > _right) _cache.Remove(start);
                    }
                }
                _refresh?.Invoke();
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (token.IsCancellationRequested) return;
                _busy = false;
                _error = ex.Message;
                _refresh?.Invoke();
            });
        }
    }

    public void Render(DrawingContext ctx, Rect plot, Func<long, double> tsToX, Func<double, double> priceToY)
    {
        if (!_busy && _missing.Count > 0 && _source != null) _ = LoadAsync(_source);
        string? status = _error ?? (_source == null ? "Source Trades, MBO ou MBP-10 requise" :
            _busy ? "Chargement des transactions…" : !_hasData ? "Aucune transaction disponible" : null);
        if (_tip != null || status != null)
        {
            var label = Label(_tip ?? $"Footprint · {status}", 12);
            var anchor = _tip != null && _pointer is Point p ? p : plot.TopLeft;
            double x = Math.Max(plot.Left, Math.Min(anchor.X + 14, plot.Right - label.Width - 18));
            double y = Math.Max(plot.Top, Math.Min(anchor.Y + 16, plot.Bottom - label.Height - 14));
            ctx.FillRectangle(Brushes.Black, new Rect(x, y, label.Width + 16, label.Height + 12), 5);
            ctx.DrawText(label, new Point(x + 8, y + 6));
        }
    }
}
