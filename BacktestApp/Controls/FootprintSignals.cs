using MarketData.Core.Trades;
using System;
using System.Collections.Generic;

namespace BacktestApp.Controls;

internal sealed record FootprintDetection
{
    internal int Volume { get; set; } = 100;
    internal int Dominance { get; set; } = 300;
    internal int BreakTicks { get; set; } = 1;
    internal int RejectTicks { get; set; } = 2;
    internal int WindowMs { get; set; } = 3000;
    internal int Score { get; set; } = 60;
    internal bool Adaptive { get; set; } = true;
    internal int Refills { get; set; } = 3;
    internal int IceVolume { get; set; } = 100;
    internal int DelayMs { get; set; } = 250;
    internal int Tolerance { get; set; } = 20;
    internal int Multiple { get; set; } = 300;
    internal int IceScore { get; set; } = 70;
    internal bool Native { get; set; } = true;
    internal bool Synthetic { get; set; } = true;
}

internal enum FlowState { Forming, Confirmed, Invalidated, Native, Synthetic }

internal sealed record FlowSignal(long Time, long Price, bool Bid, FlowState State, int Score,
    long Executed, int Attempts, int Refills, long Duration, ulong Order = 0, long Displayed = 0)
{
    internal string Describe()
    {
        string kind = State switch
        {
            FlowState.Native => "Iceberg natif potentiel",
            FlowState.Synthetic => "Iceberg synthétique potentiel",
            FlowState.Confirmed => "Absorption estimée · rejet observé",
            FlowState.Invalidated => "Absorption invalidée",
            _ => "Absorption possible · en formation"
        };
        var utc = DateTime.UnixEpoch.AddTicks(Time / 100);
        return $"{kind} · {(Bid ? "acheteuse" : "vendeuse")}\n{utc:HH:mm:ss.fff} UTC · {Price / 1e9:0.#########} · score {Score}/100" +
            $"\nExécuté {Executed} · {Duration / 1e6:0.#} ms · {Refills} recharges" +
            (Order == 0 ? $" · {Attempts} impacts" : $"\nDernier ID {Order} · taille initiale {Displayed}");
    }
}

// One independent episode per exact price, before any visual grouping.
// The window starts at the first impact. A rejection must follow qualification.
internal sealed class AbsorptionDetector(FootprintDetection settings, long tick)
{
    private sealed class Episode
    {
        internal long Start, Bid, Ask;
        internal int Sells, Buys, BidRefills, AskRefills;
        internal FlowSignal? Candidate;
    }

    private readonly Dictionary<long, Episode> _active = new();
    private readonly List<long> _retired = [];
    private readonly Stack<Episode> _pool = new();
    private double _mean;
    private long _lastPrice;
    private long _nextExpiry;

    internal void Refill(long price, bool bid, long time)
    {
        if (!_active.TryGetValue(price, out var item) || time - item.Start > settings.WindowMs * 1_000_000L) return;
        if (bid) item.BidRefills++;
        else item.AskRefills++;
    }

    internal void Process(in TradePrint trade, Action<FlowSignal> emit)
    {
        long time = trade.TimestampNs;
        long price = trade.Price;
        long window = settings.WindowMs * 1_000_000L;
        if (_lastPrice != price || time >= _nextExpiry)
        {
            _lastPrice = price;
            _nextExpiry = long.MaxValue;
            foreach (var (level, episode) in _active)
            {
                bool expired = time - episode.Start > window;
                if (episode.Candidate is { } signal)
                {
                    long movement = signal.Bid ? price - level : level - price;
                    bool rejected = movement >= settings.RejectTicks * tick;
                    if (expired || rejected || movement < -settings.BreakTicks * tick)
                    {
                        bool confirmed = rejected && !expired;
                        int recharges = signal.Bid ? episode.BidRefills : episode.AskRefills;
                        int finalScore = Math.Min(100, signal.Score + 15 +
                            Math.Min(10, recharges * 5) - Math.Min(10, signal.Refills * 5));
                        if ((confirmed ? finalScore : signal.Score) >= settings.Score)
                            emit(signal with
                            {
                                Time = time, Duration = time - episode.Start,
                                State = confirmed ? FlowState.Confirmed : FlowState.Invalidated,
                                Score = confirmed ? finalScore : 0, Refills = recharges
                            });
                        expired = true;
                    }
                }
                else if (Math.Abs(price - level) > Math.Max(settings.BreakTicks, settings.RejectTicks) * tick)
                    expired = true;
                if (expired)
                {
                    _mean = .9 * _mean + .1 * Math.Max(episode.Bid, episode.Ask);
                    _pool.Push(episode);
                    _retired.Add(level);
                }
                else _nextExpiry = Math.Min(_nextExpiry, episode.Start + window + 1);
            }
            foreach (long level in _retired) _active.Remove(level);
            _retired.Clear();
        }
        if (trade.Side == TradeSide.Unknown || trade.Size == 0) return;
        if (!_active.TryGetValue(price, out var current))
        {
            current = _pool.TryPop(out var reused) ? reused : new();
            current.Start = time;
            current.Bid = current.Ask = 0;
            current.Buys = current.Sells = current.BidRefills = current.AskRefills = 0;
            current.Candidate = null;
            _active.Add(price, current);
            _nextExpiry = Math.Min(_nextExpiry, time + window + 1);
        }
        bool bid = trade.Side == TradeSide.Sell;
        if (bid) { current.Bid += trade.Size; current.Sells++; }
        else { current.Ask += trade.Size; current.Buys++; }
        long volume = bid ? current.Bid : current.Ask;
        long opposite = bid ? current.Ask : current.Bid;
        if (current.Candidate is { } prior && prior.Bid != bid &&
            opposite * 100d < settings.Dominance * (double)volume)
        {
            if (prior.Score >= settings.Score)
                emit(prior with { Time = time, State = FlowState.Invalidated, Score = 0, Duration = time - current.Start });
            current.Candidate = null;
        }
        double minimum = settings.Adaptive ? Math.Max(settings.Volume, 1.5 * _mean) : settings.Volume;
        if (volume < minimum || volume * 100d < settings.Dominance * (double)opposite) return;
        int attempts = bid ? current.Sells : current.Buys;
        int refills = bid ? current.BidRefills : current.AskRefills;
        int score = 50 + (int)Math.Min(15, 10 * volume / minimum) + Math.Min(10, attempts - 1)
            + Math.Min(10, refills * 5);
        var candidate = new FlowSignal(time, price, bid, FlowState.Forming, score, volume,
            attempts, refills, time - current.Start);
        current.Candidate = candidate;
        if (score >= settings.Score) emit(candidate);
    }
}
