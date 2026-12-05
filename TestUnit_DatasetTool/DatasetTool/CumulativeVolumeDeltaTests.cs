using DatasetTool;
using DatasetToolTest.TestInfrastructure;
using MarketData.Core;

namespace DatasetToolTest.DatasetTool;

public sealed class CumulativeVolumeDeltaTests
{
    private const long Second = MarketDataFormat.NanosecondsPerSecond;
    private static readonly CvdInstrumentKey Instrument = new(1, 42, "NQZ6");

    [Fact]
    public void Trades_Only_Produce_Exact_Delta_Volume_And_Ohlc()
    {
        var processor = CreateProcessor(1);
        processor.Process(Event(100, 'A', 'B', 999));
        processor.Process(Event(200, 'F', 'B', 999));
        processor.Process(Event(300, 'T', 'B', 10));
        processor.Process(Event(400, 'R', 'N', 0));
        processor.Process(Event(500, 'T', 'A', 4));
        processor.Process(Event(600, 'T', 'N', 3));

        CvdCandle candle = Assert.Single(processor.Complete());

        Assert.Equal(0, candle.Open);
        Assert.Equal(10, candle.High);
        Assert.Equal(0, candle.Low);
        Assert.Equal(6, candle.Close);
        Assert.Equal((ulong)10, candle.BuyVolume);
        Assert.Equal((ulong)4, candle.SellVolume);
        Assert.Equal((ulong)3, candle.UnknownVolume);
        Assert.Equal(6, candle.Delta);
        Assert.Equal((ulong)17, candle.Volume);
        Assert.Equal((ulong)3, candle.TradeCount);
        candle.Validate();
    }

    [Fact]
    public void Empty_Intervals_Are_Flat_And_Timeframe_Does_Not_Change_Final_Cvd()
    {
        var oneSecond = CreateProcessor(1);
        var fiveSeconds = CreateProcessor(5);
        CvdMarketEvent[] events =
        [
            Event(100, 'T', 'B', 8),
            Event(3 * Second + 100, 'T', 'A', 3),
            Event(6 * Second + 100, 'T', 'B', 2)
        ];
        foreach (CvdMarketEvent value in events)
        {
            oneSecond.Process(value);
            fiveSeconds.Process(value);
        }

        CvdCandle[] seconds = oneSecond.Complete().ToArray();
        CvdCandle[] five = fiveSeconds.Complete().ToArray();

        Assert.Contains(seconds, candle => candle.TradeCount == 0 &&
            candle.Open == 8 && candle.High == 8 && candle.Low == 8 && candle.Close == 8);
        Assert.Equal(seconds[^1].Close, five[^1].Close);
        Assert.Equal(7, seconds[^1].Close);
        Assert.All(seconds, candle => candle.Validate());
        Assert.All(five, candle => candle.Validate());
    }

    [Fact]
    public void Instruments_Are_Independent_And_Mixed_Schemas_Are_Rejected()
    {
        var processor = CreateProcessor(1, CvdSourceSchema.Mbo);
        var secondInstrument = new CvdInstrumentKey(1, 43, "NQH7");
        processor.Process(Event(100, 'T', 'B', 5));
        processor.Process(Event(200, 'T', 'A', 2) with
        {
            Instrument = secondInstrument
        });

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            processor.Process(Event(300, 'T', 'B', 1) with
            {
                SourceSchema = CvdSourceSchema.Mbp10
            }));
        Assert.Contains("source", error.Message, StringComparison.OrdinalIgnoreCase);

        CvdCandle[] candles = processor.Complete().ToArray();
        Assert.Equal(5, Assert.Single(candles.Where(c => c.Instrument == Instrument)).Close);
        Assert.Equal(-2, Assert.Single(candles.Where(c => c.Instrument == secondInstrument)).Close);
    }

    [Fact]
    public void Daily_Reset_Uses_Configured_Timezone_And_Clear_Does_Not_Reset()
    {
        var processor = new CumulativeVolumeDeltaProcessor(new CvdOptions(
            Second,
            CvdSourceSchema.Mbo,
            CvdResetMode.Daily,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Candles));
        long midnight = DateTimeOffset.Parse("2026-01-02T00:00:00Z").ToUnixTimeSeconds() * Second;
        processor.Process(Event(midnight - Second, 'T', 'B', 10));
        processor.Process(Event(midnight - 500_000_000, 'R', 'N', 0));
        processor.Process(Event(midnight + 100, 'T', 'A', 3));

        CvdCandle[] candles = processor.Complete().ToArray();

        Assert.Equal(10, candles[0].Close);
        Assert.Equal(0, candles[^1].Open);
        Assert.Equal(-3, candles[^1].Close);
    }

    [Fact]
    public void Composite_Deduplication_Drops_Overlap_But_Not_Same_Sequence_With_Different_Trade()
    {
        var processor = CreateProcessor(1);
        CvdMarketEvent original = Event(100, 'T', 'B', 5) with { Sequence = 7 };
        processor.Process(original);
        processor.Process(original);
        processor.Process(original with { Size = 2 });

        CvdCandle candle = Assert.Single(processor.Complete());

        Assert.Equal(7, candle.Close);
        Assert.Equal((ulong)2, candle.TradeCount);
        Assert.Equal(1, processor.DuplicateCount);
    }

    [Fact]
    public void Sequence_Gaps_And_Quality_Flags_Are_Reported_Without_Changing_Delta()
    {
        var processor = CreateProcessor(1);
        processor.Process(Event(100, 'T', 'B', 2) with { Sequence = 10 });
        processor.Process(Event(200, 'T', 'B', 3) with
        {
            Sequence = 12,
            Flags = DatabentoFlags.MaybeBadBook | DatabentoFlags.BadTsRecv
        });

        CvdCandle candle = Assert.Single(processor.Complete());

        Assert.Equal(5, candle.Close);
        Assert.Contains(processor.DataQualityIssues, issue =>
            issue.Kind == CvdDataQualityIssueKind.SequenceGap);
        Assert.Contains(processor.DataQualityIssues, issue =>
            issue.Kind == CvdDataQualityIssueKind.MaybeBadBook);
        Assert.Contains(processor.DataQualityIssues, issue =>
            issue.Kind == CvdDataQualityIssueKind.BadReceiveTimestamp);
        Assert.True(candle.IsPotentiallyIncomplete);
    }

    [Fact]
    public void Mbo_And_Mbp10_Normalization_Produce_The_Same_Cvd()
    {
        var mbo = CreateProcessor(1, CvdSourceSchema.Mbo);
        var mbp = CreateProcessor(1, CvdSourceSchema.Mbp10);
        foreach ((char side, uint size, long timestamp) in new[]
        {
            ('B', 7U, 100L), ('A', 2U, 200L), ('N', 4U, 300L)
        })
        {
            mbo.Process(CvdEventNormalizer.From(new MboEvent(
                timestamp, timestamp, 160, 1, 42, 'T', side, 0, size,
                0, 0, 0, 0, 1, "NQZ6")));
            mbp.Process(CvdEventNormalizer.From(new Mbp10Event(
                timestamp, timestamp, 10, 1, 42, 'T', side, 0, 0, size,
                0, 0, 1, "NQZ6", Array.Empty<Mbp10Level>())));
        }

        CvdCandle mboCandle = Assert.Single(mbo.Complete());
        CvdCandle mbpCandle = Assert.Single(mbp.Complete());
        Assert.Equal(mboCandle with { SourceSchema = CvdSourceSchema.Mbp10 }, mbpCandle);
    }

    [Theory]
    [InlineData("1795956002100000123", 1795956002100000123L)]
    [InlineData("2026-11-29T00:00:02.100000123Z", 1795910402100000123L)]
    public void Json_Normalizer_Preserves_Nanosecond_Timestamps(
        string timestamp,
        long expected)
    {
        string json = "{" +
            $"\"hd\":{{\"ts_event\":\"{timestamp}\",\"publisher_id\":1,\"instrument_id\":42}}," +
            "\"action\":\"T\",\"side\":\"B\",\"size\":3,\"sequence\":9," +
            "\"symbol\":\"NQZ6\",\"flags\":0}";

        CvdMarketEvent value = CvdEventNormalizer.ParseJson(
            json,
            CvdSourceSchema.Mbo);

        Assert.Equal(expected, value.TsEventNs);
        Assert.Equal(Instrument, value.Instrument);
    }

    [Fact]
    public void Json_Source_Is_Streamed_And_Deduplication_Memory_Is_Bounded()
    {
        var options = new CvdOptions(
            Second,
            CvdSourceSchema.Mbo,
            CvdResetMode.None,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Line,
            MaxDeduplicationEntries: 32);
        var processor = new CumulativeVolumeDeltaProcessor(options);
        var lines = new StringWriter();
        for (int index = 0; index < 100; index++)
        {
            lines.WriteLine("{" +
                $"\"hd\":{{\"ts_event\":\"{index + 1}\",\"publisher_id\":1,\"instrument_id\":42}}," +
                $"\"action\":\"T\",\"side\":\"B\",\"size\":1,\"sequence\":{index + 1}," +
                "\"symbol\":\"NQZ6\",\"flags\":0}");
        }

        using var reader = new StringReader(lines.ToString());
        CvdSourceReader.ProcessJsonLines(reader, CvdSourceSchema.Mbo, processor);

        Assert.True(processor.RecentFingerprintCount <= 32);
        Assert.Equal(100, Assert.Single(processor.Complete()).Close);
    }

    [Theory]
    [InlineData("America/Chicago")]
    [InlineData("America/New_York")]
    [InlineData("Europe/Paris")]
    [InlineData("UTC")]
    public void Required_Timezones_Are_Resolvable(string id)
    {
        Assert.NotNull(CvdTimeZones.Resolve(id));
    }

    [Theory]
    [InlineData((int)CvdResetMode.Rth, 8, 30)]
    [InlineData((int)CvdResetMode.Eth, 17, 0)]
    [InlineData((int)CvdResetMode.Custom, 12, 15)]
    public void Session_Reset_Modes_Start_A_New_Independent_Cumulative_Period(
        int resetValue,
        int hour,
        int minute)
    {
        var reset = (CvdResetMode)resetValue;
        var processor = new CumulativeVolumeDeltaProcessor(new CvdOptions(
            Second,
            CvdSourceSchema.Mbo,
            reset,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Candles,
            CustomResetTime: reset == CvdResetMode.Custom
                ? new TimeOnly(hour, minute)
                : null));
        DateTimeOffset boundary = new(2026, 1, 2, hour, minute, 0, TimeSpan.Zero);
        processor.Process(Event(
            boundary.AddSeconds(-1).ToUnixTimeSeconds() * Second,
            'T', 'B', 9));
        processor.Process(Event(
            boundary.ToUnixTimeSeconds() * Second + 1,
            'T', 'A', 2));

        CvdCandle[] candles = processor.Complete().ToArray();
        Assert.Equal(9, candles[0].Close);
        Assert.Equal(0, candles[^1].Open);
        Assert.Equal(-2, candles[^1].Close);
    }

    [Theory]
    [InlineData((int)CvdRolloverPolicy.CarryAcrossContractChange, 3)]
    [InlineData((int)CvdRolloverPolicy.ResetOnContractChange, -2)]
    public void Continuous_Rollover_Policy_Is_Explicit(
        int policyValue,
        long expectedFinalClose)
    {
        var policy = (CvdRolloverPolicy)policyValue;
        var processor = new CumulativeVolumeDeltaProcessor(new CvdOptions(
            Second,
            CvdSourceSchema.Mbo,
            CvdResetMode.None,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Candles,
            RolloverPolicy: policy,
            ContinuousSeriesSymbol: "NQ.CONT"));
        processor.Process(Event(100, 'T', 'B', 5));
        processor.Process(Event(200, 'T', 'A', 2) with
        {
            Instrument = new CvdInstrumentKey(1, 43, "NQH7")
        });

        CvdCandle[] candles = processor.Complete().ToArray();
        Assert.Equal(expectedFinalClose, candles[^1].Close);
        Assert.All(candles, candle => Assert.Equal("NQ.CONT", candle.Instrument.Symbol));
    }

    [Fact]
    public void Mbo_Binary_Source_Is_Read_Sequentially()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.PathFor("trades.mbo.bin");
        using (var writer = new MboBinaryWriter(path))
        {
            writer.Write(new MboEvent(
                100, 100, 160, 1, 42, 'T', 'B', 0, 6, 0, 0, 0, 0, 1, "NQZ6"));
            writer.Write(new MboEvent(
                200, 200, 160, 1, 42, 'F', 'A', 0, 6, 0, 1, 0, 0, 1, "NQZ6"));
            writer.Write(new MboEvent(
                300, 300, 160, 1, 42, 'T', 'A', 0, 2, 0, 2, 0, 0, 2, "NQZ6"));
            writer.Complete();
        }
        var processor = CreateProcessor(1);

        CvdSourceReader.ProcessMboBinary(path, processor);

        CvdCandle candle = Assert.Single(processor.Complete());
        Assert.Equal(4, candle.Close);
        Assert.Equal((ulong)2, candle.TradeCount);
    }

    [Fact]
    public void Mbo_Importer_Accepts_Iso_Timestamps_With_Nanosecond_Precision()
    {
        using var data = new TemporaryBinaryDataset();
        string source = data.PathFor("mbo-iso");
        Directory.CreateDirectory(source);
        string json = "{" +
            "\"ts_recv\":\"2026-11-29T00:00:02.100000123Z\"," +
            "\"hd\":{\"ts_event\":\"2026-11-29T00:00:02.100000123Z\",\"rtype\":160," +
            "\"publisher_id\":1,\"instrument_id\":42}," +
            "\"action\":\"T\",\"side\":\"B\",\"price\":30000000000000," +
            "\"size\":2,\"channel_id\":0,\"order_id\":1,\"flags\":0," +
            "\"ts_in_delta\":0,\"sequence\":1,\"symbol\":\"NQZ6\"}";
        File.WriteAllText(
            Path.Combine(source, "glbx-mdp3-20261129.mbo.json"),
            json);

        JsonDatasetImportResult result = MboDatasetImporter.ImportDirectory(
            source,
            data.PathFor("datasets"),
            "ISO MBO");

        using var reader = new MboBinaryReader(Assert.Single(result.MboBinaryFilePaths));
        Assert.Equal(1_795_910_402_100_000_123L, reader.Read(0).TsEventNs);
    }

    [Fact]
    public void Weekly_Reset_Starts_On_The_Configured_Local_Day()
    {
        var processor = new CumulativeVolumeDeltaProcessor(new CvdOptions(
            Second,
            CvdSourceSchema.Mbo,
            CvdResetMode.Weekly,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Candles,
            WeeklyStart: DayOfWeek.Monday));
        long monday = DateTimeOffset.Parse("2026-01-05T00:00:00Z")
            .ToUnixTimeSeconds() * Second;
        processor.Process(Event(monday - Second, 'T', 'B', 4));
        processor.Process(Event(monday + 1, 'T', 'B', 3));

        CvdCandle[] candles = processor.Complete().ToArray();
        Assert.Equal(4, candles[0].Close);
        Assert.Equal(0, candles[^1].Open);
        Assert.Equal(3, candles[^1].Close);
    }

    [Fact]
    public void Late_Event_Is_Reported_And_Never_Reopens_An_Emitted_Candle()
    {
        var processor = CreateProcessor(1);
        processor.Process(Event(2 * Second, 'T', 'B', 5));
        processor.Process(Event(3 * Second, 'T', 'B', 2));
        processor.Process(Event(Second, 'T', 'A', 99));

        CvdCandle[] candles = processor.Complete().ToArray();
        Assert.Equal(7, candles[^1].Close);
        Assert.Contains(processor.DataQualityIssues, issue =>
            issue.Kind == CvdDataQualityIssueKind.LateEvent);
    }

    [Fact]
    public void One_Million_Trades_Are_Processed_Incrementally_With_Bounded_State()
    {
        const int tradeCount = 1_000_000;
        var processor = new CumulativeVolumeDeltaProcessor(new CvdOptions(
            3_600 * Second,
            CvdSourceSchema.Mbo,
            CvdResetMode.None,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Line,
            MaxDeduplicationEntries: 2_048));

        for (int index = 0; index < tradeCount; index++)
        {
            processor.Process(Event(index + 1L, 'T', 'B', 1) with
            {
                Sequence = (uint)(index + 1)
            });
        }

        CvdCandle candle = Assert.Single(processor.Complete());
        Assert.Equal(tradeCount, candle.Close);
        Assert.Equal((ulong)tradeCount, candle.TradeCount);
        Assert.True(processor.RecentFingerprintCount <= 2_048);
        Assert.Equal(1, processor.ActiveInstrumentCount);
    }

    [Fact]
    public void Data_Quality_Diagnostics_Stay_Bounded_On_A_Large_Gapped_Stream()
    {
        const int eventCount = 20_000;
        var processor = CreateProcessor(3_600);

        for (int index = 0; index < eventCount; index++)
        {
            processor.Process(Event(index + 1L, 'A', 'B', 1) with
            {
                Sequence = checked((uint)(index * 2 + 1))
            });
        }

        Assert.Equal(eventCount - 1, processor.DataQualityIssueCount);
        Assert.Equal(
            CumulativeVolumeDeltaProcessor.MaxRetainedDataQualityIssues,
            processor.DataQualityIssues.Count);
    }

    [Fact]
    public void Empty_Days_After_A_Daily_Reset_Stay_At_Zero()
    {
        var processor = new CumulativeVolumeDeltaProcessor(new CvdOptions(
            3_600 * Second,
            CvdSourceSchema.Mbo,
            CvdResetMode.Daily,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Candles));
        long firstMidnight = DateTimeOffset.Parse("2026-01-02T00:00:00Z")
            .ToUnixTimeSeconds() * Second;
        long thirdMidnight = DateTimeOffset.Parse("2026-01-04T00:00:00Z")
            .ToUnixTimeSeconds() * Second;
        processor.Process(Event(firstMidnight - Second, 'T', 'B', 10));
        processor.Process(Event(thirdMidnight + Second, 'T', 'B', 2));

        CvdCandle[] candles = processor.Complete().ToArray();
        CvdCandle emptyDayStart = Assert.Single(candles.Where(candle =>
            candle.TimestampNs == firstMidnight));
        Assert.Equal(0, emptyDayStart.Open);
        Assert.Equal(0, emptyDayStart.Close);
        Assert.Equal(2, candles[^1].Close);
    }

    private static CumulativeVolumeDeltaProcessor CreateProcessor(
        int seconds,
        CvdSourceSchema schema = CvdSourceSchema.Mbo) =>
        new(new CvdOptions(
            seconds * Second,
            schema,
            CvdResetMode.None,
            TimeZoneInfo.Utc,
            CvdDisplayMode.Candles));

    private static CvdMarketEvent Event(
        long timestamp,
        char action,
        char side,
        uint size) =>
        new(timestamp, Instrument, action, side, size, Sequence: 1, Flags: 0,
            CvdSourceSchema.Mbo);
}
