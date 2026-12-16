using BacktestApp.IndicatorPresets;
using System.Diagnostics;
using static DatasetToolTest.BackTestApp.IndicatorPresets.IndicatorTestMarket;

namespace DatasetToolTest.BackTestApp.IndicatorPresets;

/// <summary>Generic engine: syntax, types, frequencies, composition, state, sessions and the library.</summary>
public sealed class IndicatorEngineTests
{
    private static IndicatorCompileException CompileError(IndicatorPresetLibrary library, IndicatorPresetDefinition preset) =>
        Assert.Throws<IndicatorCompileException>(() => library.Compile(preset));

    private static IndicatorResult RunScript(string script, string output, IndicatorTestMarket? market = null, IndicatorPresetLibrary? library = null) =>
        Run(library ?? new IndicatorPresetLibrary(), Script(script, new IndicatorOutput("Value", output)), market ?? Create());

    [Fact]
    public void Composed_expressions_of_the_specification_compile_and_produce_values()
    {
        var library = new IndicatorPresetLibrary();
        var market = Create(minutes: 400);
        foreach (string expression in new[]
                 {
                     "SMA(RSI(Close, 14), 20)", "RSI(Volume, 14)", "SMA(High - Low, 20)", "SMA(BuyVolume - SellVolume, 10)",
                     "RSI(CVD(Session), 14)", "EMA(Close - VWAP(Session), 50)", "[Stochastic RSI](Close).D", "avg(Body, 3) + ATR"
                 })
        {
            var result = Run(library, Script("", new IndicatorOutput("Value", expression)), market);
            Assert.Contains(result["Value"].Values, v => !double.IsNaN(v));
        }
        // RSI of the CVD counts candles, not trades: the same value as RSI of the candle CVD series.
        var cvd = Run(library, library.Find("CVD")!, market)["CVD"].Values;
        var rsi = Run(library, Script("", new IndicatorOutput("Value", "RSI(CVD(Session), 14)")), market)["Value"].Values;
        AssertSeries(IndicatorPresetReferenceTests.ReferenceRsi(cvd, 14), rsi);
    }

    [Fact]
    public void Trade_and_candle_series_are_never_mixed_implicitly()
    {
        var library = new IndicatorPresetLibrary();
        var error = CompileError(library, Script("x = Close - Price", new IndicatorOutput("Value", "x")));
        Assert.Contains("AGG_LAST", error.Message);
        Assert.Equal("script", error.Location);
        var output = CompileError(library, Script("", new IndicatorOutput("Value", "CUMSUM(Size, Session)")));
        Assert.StartsWith("output:", output.Location);
        Assert.Contains("transactionnelle", output.Message);
        Assert.Contains("série transactionnelle", CompileError(library, Script("", new IndicatorOutput("V", "AGG_LAST(Close)"))).Message);
        // Explicit projection is accepted.
        Assert.NotNull(library.Compile(Script("", new IndicatorOutput("V", "Close - AGG_LAST(Price)"))));
    }

    [Fact]
    public void Invalid_formulas_report_located_errors_without_throwing_other_exceptions()
    {
        var library = new IndicatorPresetLibrary();
        foreach (var (script, output, fragment) in new[]
                 {
                     ("x = (Close + ", "x", "opérande"),
                     ("x = Close +* 2", "x", "Opérande"),
                     ("x = FOO(Close)", "x", "inconnu"),
                     ("x = SUM(Close)", "x", "SUM attend"),
                     ("x = SUM(Close, Close)", "x", "entier constant"),
                     ("x = Close = Open", "x", "=="),
                     ("x = Side + 1", "x", "Side"),
                     ("x = Close\nx = Open", "x", "déjà déclarée"),
                     ("Close = 1", "Close", "déjà un nom"),
                     ("x = AGG_OHLC(Price)", "x", "OHLC"),
                     ("x = 1", "y", "Référence inconnue")
                 })
        {
            var exception = Record.Exception(() => library.Compile(Script(script, new IndicatorOutput("Value", output))));
            var error = Assert.IsType<IndicatorCompileException>(exception);
            Assert.Contains(fragment, error.Message);
        }
        var parse = new IndicatorSyntax(_ => IndicatorNameKind.Unknown, () => []).ParseScript("a = SUM(Close, 3\nb = 2");
        Assert.False(parse.Succeeded);
        Assert.NotNull(parse.Diagnostic);
    }

    [Fact]
    public void Recursion_through_prev_is_allowed_and_other_cycles_are_reported()
    {
        var library = new IndicatorPresetLibrary();
        Assert.Contains("PREV", CompileError(library, Script("a = a + 1", new IndicatorOutput("V", "a"))).Message);
        Assert.Contains("Dépendance circulaire", CompileError(library, Script("a = b + 1\nb = a * 2", new IndicatorOutput("V", "a"))).Message);

        // Running count through an indirect recursion: a(t) = b(t - 1) + 1, b = a.
        var counter = RunScript("a = NZ(PREV(b, 1), 0) + 1\nb = a", "a");
        Assert.Equal(Enumerable.Range(1, counter.Timestamps.Count).Select(i => (double)i), counter["Value"].Values);

        // Memorised value: the close of the last bullish candle.
        var market = Create();
        var held = RunScript("held = IF(Close > Open, Close, PREV(held, 1))", "held", market)["Value"].Values;
        double last = double.NaN;
        for (int i = 0; i < market.Candles.Length; i++)
        {
            if (market.Candles[i].Close > market.Candles[i].Open) last = market.Candles[i].Close;
            Assert.Equal(last, held[i]);
        }

        // A preset that calls itself through another preset.
        var a = new IndicatorPresetDefinition(Guid.NewGuid(), "LoopA", "", "T", [], "x = LoopB + 1", [new IndicatorOutput("V", "x")]);
        var b = new IndicatorPresetDefinition(Guid.NewGuid(), "LoopB", "", "T", [], "y = LoopA * 2", [new IndicatorOutput("V", "y")]);
        var loops = new IndicatorPresetLibrary([a, b]);
        Assert.Contains("circulaire", Assert.Throws<IndicatorCompileException>(() => loops.Compile(a)).Message);
    }

    [Fact]
    public void Division_by_zero_and_unavailable_values_are_invalid_or_defaulted()
    {
        var market = Create();
        Assert.All(RunScript("x = Close / 0", "x", market)["Value"].Values, v => Assert.True(double.IsNaN(v)));
        Assert.All(RunScript("x = SAFE_DIVIDE(Close, 0, 7)", "x", market)["Value"].Values, v => Assert.Equal(7, v));
        Assert.All(RunScript("x = NZ(PREV(Close, 100000), -1)", "x", market)["Value"].Values, v => Assert.Equal(-1, v));
        var valid = RunScript("x = IS_VALID(PREV(Close, 2))", "x", market)["Value"].Values;
        Assert.Equal([0, 0, 1], valid.Take(3));
        Assert.All(RunScript("x = SQRT(-1)", "x", market)["Value"].Values, v => Assert.True(double.IsNaN(v)));
        // Three-valued logic: a false operand decides even if the other one is invalid.
        Assert.All(RunScript("x = (Close < 0) and (NA > 1)", "x", market)["Value"].Values, v => Assert.Equal(0, v));
    }

    [Fact]
    public void Rolling_windows_match_brute_force_with_gaps_and_initial_periods()
    {
        var market = Create(minutes: 300);
        var closes = market.Candles.Select(c => c.Close).ToArray();
        // Invalid values every seventh candle.
        double[] source = closes.Select((c, i) => i % 7 == 3 ? double.NaN : c).ToArray();
        string definition = "x = IF(BarIndex % 7 == 3, NA, Close)";
        foreach (int n in new[] { 1, 2, 5 })
        {
            IEnumerable<double>? Window(int i) => i < n - 1 ? null : source.Skip(i - n + 1).Take(n);
            double Strict(int i, Func<double[], double> f) => Window(i) is { } w && !w.Any(double.IsNaN) ? f(w.ToArray()) : double.NaN;
            var cases = new Dictionary<string, Func<int, double>>
            {
                [$"SUM(x, {n})"] = i => Strict(i, w => w.Sum()),
                [$"HIGHEST(x, {n})"] = i => Strict(i, w => w.Max()),
                [$"LOWEST(x, {n})"] = i => Strict(i, w => w.Min()),
                [$"COUNT(x, {n})"] = i => source.Skip(Math.Max(0, i - n + 1)).Take(Math.Min(n, i + 1)).Count(v => !double.IsNaN(v)),
                [$"VAR(x, {n})"] = i => Strict(i, w => w.Select(v => (v - w.Average()) * (v - w.Average())).Average()),
                [$"MEDIAN(x, {n})"] = i => Strict(i, w => { var s = w.OrderBy(v => v).ToArray(); return n % 2 == 1 ? s[n / 2] : (s[n / 2 - 1] + s[n / 2]) / 2; }),
                [$"WMA(x, {n})"] = i => Strict(i, w => w.Select((v, k) => v * (k + 1)).Sum() / (n * (n + 1) / 2.0)),
                [$"PREV(x, {n})"] = i => i - n >= 0 ? source[i - n] : double.NaN
            };
            foreach (var (expression, expected) in cases)
            {
                var result = RunScript(definition, expression, market)["Value"].Values;
                AssertSeries(Enumerable.Range(0, closes.Length).Select(expected).ToArray(), result, 1e-7);
            }
        }
    }

    [Fact]
    public void Cumulative_functions_reset_on_periods_and_on_custom_conditions()
    {
        var market = Create(minutes: 240);
        var calendar = IndicatorSessionCalendar.CmeEquityFutures;
        var count = RunScript("x = CUMCOUNT(Close, Session)", "x", market)["Value"].Values;
        var custom = RunScript("x = CUMSUM(1, NEW_PERIOD(Session))", "x", market)["Value"].Values;
        double expected = 0;
        for (int i = 0; i < market.Candles.Length; i++)
        {
            bool reset = i == 0 || calendar.Key(IndicatorResetPeriod.Session, market.Candles[i].TimestampNs) !=
                calendar.Key(IndicatorResetPeriod.Session, market.Candles[i - 1].TimestampNs);
            expected = reset ? 1 : expected + 1;
            Assert.Equal(expected, count[i]);
        }
        Assert.Equal(count, custom);
        var clock = RunScript("x = Time", "x", market)["Value"].Values;
        Assert.Equal(1630, clock[0]);
        var newDay = RunScript("x = NEW_PERIOD(Session)", "x", market)["Value"].Values;
        Assert.Equal(2, newDay.Count(v => v == 1));
    }

    [Fact]
    public void Session_calendar_follows_the_exchange_clock_across_daylight_saving_changes()
    {
        var calendar = IndicatorSessionCalendar.CmeEquityFutures;
        long At(int year, int month, int day, int hour, int minute) =>
            new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000;
        // EDT (UTC-4) in October, EST (UTC-5) in November: the session still opens at 18:00 New York.
        Assert.NotEqual(calendar.Key(IndicatorResetPeriod.Session, At(2026, 10, 30, 21, 59)), calendar.Key(IndicatorResetPeriod.Session, At(2026, 10, 30, 22, 0)));
        Assert.Equal(calendar.Key(IndicatorResetPeriod.Session, At(2026, 11, 3, 22, 30)), calendar.Key(IndicatorResetPeriod.Session, At(2026, 11, 3, 22, 59)));
        Assert.NotEqual(calendar.Key(IndicatorResetPeriod.Session, At(2026, 11, 3, 22, 59)), calendar.Key(IndicatorResetPeriod.Session, At(2026, 11, 3, 23, 0)));
        // A session is not a civil day: 19:00 and 01:00 New York share the session but not the day.
        long evening = At(2026, 11, 4, 0, 0), night = At(2026, 11, 4, 6, 0);
        Assert.Equal(calendar.Key(IndicatorResetPeriod.Session, evening), calendar.Key(IndicatorResetPeriod.Session, night));
        Assert.NotEqual(calendar.Key(IndicatorResetPeriod.Day, evening), calendar.Key(IndicatorResetPeriod.Day, night));
        // Sunday evening opens Monday's session and week.
        long sunday = At(2026, 11, 8, 23, 30), monday = At(2026, 11, 9, 15, 0), friday = At(2026, 11, 6, 15, 0);
        Assert.Equal(calendar.Key(IndicatorResetPeriod.Week, sunday), calendar.Key(IndicatorResetPeriod.Week, monday));
        Assert.NotEqual(calendar.Key(IndicatorResetPeriod.Week, friday), calendar.Key(IndicatorResetPeriod.Week, sunday));
        Assert.Equal(DateOnly.FromDateTime(new DateTime(2026, 11, 9)), calendar.TradingDate(sunday));
        // RTH resets at 09:30 New York.
        Assert.NotEqual(calendar.Key(IndicatorResetPeriod.Rth, At(2026, 11, 4, 14, 29)), calendar.Key(IndicatorResetPeriod.Rth, At(2026, 11, 4, 14, 30)));
        Assert.Equal(930, calendar.ClockTime(At(2026, 11, 4, 14, 30)));
    }

    [Fact]
    public void Identical_calculations_are_shared()
    {
        var library = new IndicatorPresetLibrary();
        var single = library.Compile(Script("", new IndicatorOutput("A", "RSI(Close, 14)")));
        var twice = library.Compile(Script("x = RSI(Close, 14)\ny = SMA(RSI(Close, 14), 3)", new IndicatorOutput("A", "x"), new IndicatorOutput("B", "y")));
        Assert.True(twice.NodeCount <= single.NodeCount + 3, $"{twice.NodeCount} nœuds pour {single.NodeCount}.");
    }

    [Fact]
    public void Parameters_are_typed_validated_and_passed_by_position()
    {
        var library = new IndicatorPresetLibrary();
        Assert.Contains("supérieur ou égal", Assert.Throws<IndicatorCompileException>(() =>
            library.Compile(library.Find("RSI")!, parameterValues: new Dictionary<string, string> { ["Length"] = "0" })).Message);
        Assert.Contains("entier", Assert.Throws<IndicatorCompileException>(() =>
            library.Compile(library.Find("RSI")!, parameterValues: new Dictionary<string, string> { ["Length"] = "2.5" })).Message);
        var preset = new IndicatorPresetDefinition(Guid.NewGuid(), "Choices", "", "T",
            [
                new IndicatorParameter("Mode", IndicatorParameterType.Enum, "Slow", Choices: ["Fast", "Slow"]),
                new IndicatorParameter("Enabled", IndicatorParameterType.Boolean, "true"),
                new IndicatorParameter("Anchor", IndicatorParameterType.Timestamp, "2026-11-02T22:00:00Z"),
                new IndicatorParameter("Frame", IndicatorParameterType.Timeframe, "300"),
                new IndicatorParameter("Period", IndicatorParameterType.Session, "Rth")
            ],
            "x = IF(Mode == Slow and Enabled, Anchor + Frame, 0)\ny = CUMCOUNT(Close, Period)",
            [new IndicatorOutput("X", "x"), new IndicatorOutput("Y", "y")]);
        var result = Run(library, preset, Create());
        Assert.All(result["X"].Values, v => Assert.Equal(new DateTimeOffset(2026, 11, 2, 22, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() + 300, v));
        Assert.Throws<IndicatorCompileException>(() => library.Compile(preset with
        {
            Parameters = [.. preset.Parameters.Take(4), new IndicatorParameter("Period", IndicatorParameterType.Session, "Week")]
        }));
        Assert.Contains("au plus", CompileError(library, Script("", new IndicatorOutput("V", "SMA(Close, 3, 4)"))).Message);
    }

    [Fact]
    public void Built_in_presets_can_all_be_removed_then_rebuilt_from_their_text()
    {
        var library = new IndicatorPresetLibrary();
        var market = Create(minutes: 300);
        var originals = library.Items.ToArray();
        var expected = originals.Where(p => p.Category == "Indicateurs").ToDictionary(p => p.Name, p => Run(library, p, market));

        Assert.Throws<InvalidOperationException>(() => library.Remove(library.Find("RSI")!.Id));
        // Consumers first.
        while (library.Items.Any())
        {
            var removable = library.Items.First(p => !library.Consumers(p.Id).Any());
            library.Remove(removable.Id);
        }
        Assert.Empty(library.Items);
        Assert.Equal(originals.Length, library.MissingDefaults.Count());

        // Rebuilt as new user presets, in dependency order, from the same text a user would type.
        var pending = originals.ToList();
        while (pending.Count > 0)
        {
            var next = pending.First(p => IndicatorPresetLibrary.ReferencedNames(p).All(d => library.Find(d) != null || MathPresetBridge.Find(d) != null));
            library.Save(next with { Id = Guid.NewGuid() });
            pending.Remove(next);
        }
        foreach (var (name, result) in expected)
        {
            var rebuilt = Run(library, library.Find(name)!, market);
            Assert.False(library.IsDefault(library.Find(name)!.Id));
            foreach (var series in result.Series) AssertSeries(series.Values, rebuilt[series.Definition.Name].Values, 0);
        }
    }

    [Fact]
    public void Library_renames_restores_and_persists_presets()
    {
        string root = Path.Combine(Path.GetTempPath(), "indicator-presets-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new IndicatorPresetStore(root);
            var library = store.Load();
            var rma = library.Find("RMA")!;
            library.Save(rma with { Name = "Wilder Average" });
            Assert.Contains("[Wilder Average](Source, Length)", library.Find("MMA")!.Script);
            Assert.Contains("Wilder Average", library.Find("RSI")!.Dependencies!);
            Assert.Throws<InvalidOperationException>(() => library.Save(rma with { Name = "SMA" }));
            Assert.Throws<InvalidOperationException>(() => library.Save(rma with { Name = "SUM" }));
            Assert.Throws<InvalidOperationException>(() => library.Save(library.Find("SMA")! with { Script = "sma = SUM(Source, Length" }));
            Assert.Equal("sma = SUM(Source, Length) / Length", library.Find("SMA")!.Script);

            var custom = IndicatorPresetDefinition.CreateEmpty("Spread") with { Script = "value = Source - Open", Outputs = [new IndicatorOutput("Spread", "value", Pane: "Spread")] };
            library.Save(custom);
            store.Save(library);

            var reloaded = new IndicatorPresetStore(root).Load();
            Assert.Equal(library.Items.Select(p => p.Name), reloaded.Items.Select(p => p.Name));
            Assert.Equal("Spread", reloaded.Find("Spread")!.Outputs[0].Pane);
            Assert.Equal(IndicatorParameterType.Series, reloaded.Find("Spread")!.Parameters[0].Type);
            Assert.Equal(library.Find("VWAP")!.Outputs.Count, reloaded.Find("VWAP")!.Outputs.Count);

            reloaded.Restore(rma.Id);
            Assert.Equal(rma.Script, reloaded.Get(rma.Id)!.Script);
            Assert.Equal("Wilder Average", reloaded.Get(rma.Id)!.Name);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Math_preset_characteristics_are_available_with_the_same_meaning()
    {
        var market = Create();
        var library = new IndicatorPresetLibrary();
        AssertSeries(market.Candles.Select(c => c.High - c.Low).ToArray(), RunScript("", "Range", market)["Value"].Values);
        AssertSeries(market.Candles.Select(c => Math.Abs(c.Close - c.Open)).ToArray(), RunScript("", "Body", market)["Value"].Values);
        var trueRange = market.Candles.Select((c, i) => i == 0 ? double.NaN
            : Math.Max(c.High - c.Low, Math.Max(Math.Abs(c.High - market.Candles[i - 1].Close), Math.Abs(c.Low - market.Candles[i - 1].Close)))).ToArray();
        AssertSeries(trueRange, RunScript("", "TrueRange", market)["Value"].Values);
        var atr = RunScript("", "ATR", market)["Value"].Values;
        Assert.Equal(trueRange.Skip(1).Take(14).Average(), atr[14], 9);
        Assert.Contains(MathPresetBridge.Definitions, d => d.Name == "UpperWick");
    }

    [Fact]
    public void Syntax_highlighting_completion_and_renaming_use_the_shared_token_kinds()
    {
        var library = new IndicatorPresetLibrary();
        var syntax = new IndicatorSyntax(name => library.Find(name) != null ? IndicatorNameKind.Preset
            : IndicatorCatalog.Find(name) is { } e ? e.Kind switch
            {
                IndicatorCatalogKind.Function => IndicatorNameKind.Function,
                IndicatorCatalogKind.Data => IndicatorNameKind.Data,
                _ => IndicatorNameKind.Constant
            } : IndicatorNameKind.Unknown, () => IndicatorCatalog.Primitives.Select(p => (p.Name, IndicatorNameKind.Function, p.Description)));
        var tokens = syntax.Tokenize("// moyenne\nx = SMA(Close, 14) * 30% + [Stochastic RSI](Close).K");
        Assert.Equal(BacktestApp.Controls.PatternExpressionTokenKind.Comment, tokens[0].Kind);
        Assert.Contains(tokens, t => t.Text == "SMA" && t.Kind == BacktestApp.Controls.PatternExpressionTokenKind.Preset);
        Assert.Contains(tokens, t => t.Text == "Close" && t.Kind == BacktestApp.Controls.PatternExpressionTokenKind.Price);
        Assert.Contains(tokens, t => t.Text == "x" && t.Kind == BacktestApp.Controls.PatternExpressionTokenKind.Variable);
        Assert.Contains(syntax.Complete("x = CUM", 7), c => c.Insert == "CUMSUM(");
        Assert.Equal("x = [New name](Close) + RMA2 + y.RMA", IndicatorSyntax.RenameReferences("x = RMA(Close) + RMA2 + y.RMA", "RMA", "New name"));
        var parsed = syntax.ParseScript("a = SAFE_DIVIDE(\n  1,\n  2\n)\nb = a * 30%");
        Assert.True(parsed.Succeeded);
        Assert.Equal(["a", "b"], parsed.Statements.Select(s => s.Name));
    }

    [Fact]
    public void Large_trade_volumes_are_processed_incrementally()
    {
        var market = Create(minutes: 20_000, maximumTrades: 100, start: Start - 10_000 * Minute);
        Assert.True(market.Trades.Count > 900_000, market.Trades.Count.ToString());
        var library = new IndicatorPresetLibrary();
        var timer = Stopwatch.StartNew();
        foreach (var name in new[] { "CVD", "VWAP", "RSI" })
            Run(library, library.Find(name)!, market);
        timer.Stop();
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"{timer.Elapsed.TotalSeconds:F1} s pour {market.Trades.Count} transactions.");
    }
}
