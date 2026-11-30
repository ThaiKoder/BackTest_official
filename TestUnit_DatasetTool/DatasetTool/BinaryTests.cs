using DatasetToolTest.TestInfrastructure;
using DatasetTool;

namespace DatasetToolTest.DatasetTool;

public sealed class BinaryTests
{
    [Fact]
    public void GetCandle_And_ReadAllFast_Preserve_Record_Order_And_Fields()
    {
        var candles = new[]
        {
            new TemporaryBinaryDataset.Candle(1, 10, 12, 9, 11, 100, 1),
            new TemporaryBinaryDataset.Candle(2, 20, 22, 19, 21, 200, 2)
        };
        using var data = new TemporaryBinaryDataset();
        using var binary = new Binary(data.WriteCandles(candles));

        Assert.Equal(2, binary.CandleCount);
        binary.GetCandle(1, out var ts, out var open, out var high, out var low,
            out var close, out var volume, out var symbol);
        Assert.Equal((2L, 20L, 22L, 19L, 21L, 200U, (byte)2),
            (ts, open, high, low, close, volume, symbol));

        var read = new List<(long Ts, long Open)>();
        binary.ReadAllFast((itemTs, itemOpen, _, _, _, _, _) =>
            read.Add((itemTs, itemOpen)));
        Assert.Equal([(1L, 10L), (2L, 20L)], read);
    }

    [Fact]
    public void Constructor_Rejects_Missing_Empty_And_Truncated_Files()
    {
        using var data = new TemporaryBinaryDataset();

        Assert.Throws<FileNotFoundException>(() => new Binary(data.PathFor("missing.bin")));
        Assert.Throws<InvalidDataException>(() => new Binary(data.WriteRaw()));
        Assert.Throws<InvalidDataException>(() => new Binary(data.WriteRaw(1, 2, 3)));
    }

    [Fact]
    public void GetCandle_Rejects_Indexes_Outside_The_File()
    {
        using var data = new TemporaryBinaryDataset();
        using var binary = new Binary(data.WriteCandles(
            new TemporaryBinaryDataset.Candle(1, 10, 12, 9, 11, 100, 1)));

        Assert.Throws<ArgumentOutOfRangeException>(() => Read(binary, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Read(binary, 1));
    }

    private static void Read(Binary binary, long index)
        => binary.GetCandle(index, out _, out _, out _, out _, out _, out _, out _);
}
