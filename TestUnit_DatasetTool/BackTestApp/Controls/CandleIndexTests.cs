using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

public sealed class CandleIndexTests
{
    private static TemporaryBinaryDataset.Candle[] CreateCandles(int count)
        => Enumerable.Range(0, count)
            .Select(i => new TemporaryBinaryDataset.Candle(
                Ts: 1_700_000_000_000_000_000L + i * 60_000_000_000L,
                Open: 10_000 + i,
                High: 10_010 + i,
                Low: 9_990 + i,
                Close: 10_005 + i,
                Volume: (uint)(100 + i),
                Symbol: (byte)(i % 4 + 1)))
            .ToArray();

    [Fact]
    public void Load_And_Read_Preserve_Every_Field()
    {
        var expected = CreateCandles(3);
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.CandleIndex();

        index.Load(data.WriteCandles(expected));

        Assert.Equal(expected.Length, index.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            var actual = index.Read(i);
            Assert.Equal(i, actual.Idx);
            Assert.Equal(expected[i].Ts, actual.Ts);
            Assert.Equal(expected[i].Open, actual.O);
            Assert.Equal(expected[i].High, actual.H);
            Assert.Equal(expected[i].Low, actual.L);
            Assert.Equal(expected[i].Close, actual.C);
            Assert.Equal(expected[i].Volume, actual.V);
            Assert.Equal(expected[i].Symbol, actual.Sym);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(44)]
    [InlineData(46)]
    public void Load_Rejects_Empty_Or_Truncated_Records(int byteCount)
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.CandleIndex();

        var exception = Assert.Throws<InvalidDataException>(
            () => index.Load(data.WriteRaw(new byte[byteCount])));

        Assert.Contains("45 bytes", exception.Message);
    }

    [Fact]
    public void Read_Rejects_Unloaded_And_Out_Of_Range_Access()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.CandleIndex();

        Assert.Throws<InvalidOperationException>(() => index.Read(0));

        index.Load(data.WriteCandles(CreateCandles(2)));

        Assert.Throws<ArgumentOutOfRangeException>(() => index.Read(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.Read(2));
    }

    [Fact]
    public void CandlesNext_Updates_Window_And_Deltas_At_Boundaries()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.CandleIndex();
        index.Load(data.WriteCandles(CreateCandles(7)));

        var first = index.CandlesNext(cursorIdx: 0, range: 1);
        Assert.Equal([-1, 0, 1], first.Window.Select(x => x.Idx));
        Assert.Equal([0, 1], first.Added.Select(x => x.Idx));
        Assert.Empty(first.Removed);
        Assert.Equal(2, first.NextCursorIdx);

        var second = index.CandlesNext(first.NextCursorIdx, range: 1);
        Assert.Equal([1, 2, 3], second.Window.Select(x => x.Idx));
        Assert.Equal([2, 3], second.Added.Select(x => x.Idx));
        Assert.Equal([0], second.Removed.Select(x => x.Idx));

        var last = index.CandlesNext(cursorIdx: 6, range: 1);
        Assert.Equal([5, 6, -1], last.Window.Select(x => x.Idx));
        Assert.Equal(-1, last.NextCursorIdx);
    }

    [Fact]
    public void CandlesPrevious_Updates_Window_And_Deltas_At_Boundaries()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.CandleIndex();
        index.Load(data.WriteCandles(CreateCandles(7)));

        var first = index.CandlesPrevious(cursorIdx: 6, range: 1);
        Assert.Equal([5, 6, -1], first.Window.Select(x => x.Idx));
        Assert.Equal([5, 6], first.Added.Select(x => x.Idx));
        Assert.Empty(first.Removed);
        Assert.Equal(4, first.PreviousCursorIdx);

        var second = index.CandlesPrevious(first.PreviousCursorIdx, range: 1);
        Assert.Equal([3, 4, 5], second.Window.Select(x => x.Idx));
        Assert.Equal([3, 4], second.Added.Select(x => x.Idx));
        Assert.Equal([6], second.Removed.Select(x => x.Idx));

        var last = index.CandlesPrevious(cursorIdx: 0, range: 1);
        Assert.Equal([-1, 0, 1], last.Window.Select(x => x.Idx));
        Assert.Equal(-1, last.PreviousCursorIdx);
    }

    [Fact]
    public void Cursor_Methods_Reject_Negative_Ranges_And_Invalid_Cursors()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.CandleIndex();
        index.Load(data.WriteCandles(CreateCandles(3)));

        Assert.Throws<ArgumentOutOfRangeException>(() => index.CandlesNext(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.CandlesPrevious(0, -1));
        Assert.Empty(index.CandlesNext(-1, 1).Window);
        Assert.Empty(index.CandlesPrevious(3, 1).Window);
    }
}
