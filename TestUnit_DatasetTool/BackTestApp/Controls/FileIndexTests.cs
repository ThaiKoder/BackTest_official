using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

public sealed class FileIndexTests
{
    private static readonly (uint StartYmd, uint EndYmd)[] Records =
    [
        (20240101, 20240107),
        (20240108, 20240114),
        (20240115, 20240121),
        (20240122, 20240128),
        (20240129, 20240204),
        (20240205, 20240211),
        (20240212, 20240218)
    ];

    [Fact]
    public void Load_And_Read_Preserve_All_Records()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.FileIndex();

        index.Load(data.WriteIndex(Records));

        Assert.Equal(Records.Length, index.Count);
        for (int i = 0; i < Records.Length; i++)
            Assert.Equal(Records[i], index.Read(i));
    }

    [Fact]
    public void Load_Rejects_Empty_And_Truncated_Records()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.FileIndex();

        Assert.Throws<InvalidDataException>(() => index.Load(data.WriteRaw()));
        var exception = Assert.Throws<InvalidDataException>(
            () => index.Load(data.WriteRaw(1, 2, 3, 4, 5, 6, 7)));

        Assert.Contains("8 bytes", exception.Message);
    }

    [Fact]
    public void Read_Rejects_Unloaded_And_Out_Of_Range_Access()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.FileIndex();

        Assert.Throws<InvalidOperationException>(() => index.Read(0));

        index.Load(data.WriteIndex(Records));

        Assert.Throws<ArgumentOutOfRangeException>(() => index.Read(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.Read(Records.Length));
    }

    [Fact]
    public void FilesNext_Updates_Window_And_Deltas_At_Boundaries()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.FileIndex();
        index.Load(data.WriteIndex(Records));

        var first = index.FilesNext(cursorIdx: 0, range: 1);
        Assert.Equal([-1, 0, 1], first.Window.Select(x => x.Idx));
        Assert.Equal([0, 1], first.Added.Select(x => x.Idx));
        Assert.Empty(first.Removed);
        Assert.Equal(2, first.NextCursorIdx);

        var second = index.FilesNext(first.NextCursorIdx, range: 1);
        Assert.Equal([1, 2, 3], second.Window.Select(x => x.Idx));
        Assert.Equal([2, 3], second.Added.Select(x => x.Idx));
        Assert.Equal([0], second.Removed.Select(x => x.Idx));

        var last = index.FilesNext(cursorIdx: 6, range: 1);
        Assert.Equal([5, 6, -1], last.Window.Select(x => x.Idx));
        Assert.Equal(-1, last.NextCursorIdx);

        var noOp = index.FilesNext(cursorIdx: 6, range: 1);
        Assert.Empty(noOp.Added);
        Assert.Empty(noOp.Removed);
    }

    [Fact]
    public void FilesPrevious_Updates_Window_And_Deltas_At_Boundaries()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.FileIndex();
        index.Load(data.WriteIndex(Records));

        var first = index.FilesPrevious(cursorIdx: 6, range: 1);
        Assert.Equal([5, 6, -1], first.Window.Select(x => x.Idx));
        Assert.Equal([5, 6], first.Added.Select(x => x.Idx));
        Assert.Empty(first.Removed);
        Assert.Equal(4, first.PreviousCursorIdx);

        var second = index.FilesPrevious(first.PreviousCursorIdx, range: 1);
        Assert.Equal([3, 4, 5], second.Window.Select(x => x.Idx));
        Assert.Equal([3, 4], second.Added.Select(x => x.Idx));
        Assert.Equal([6], second.Removed.Select(x => x.Idx));

        var last = index.FilesPrevious(cursorIdx: 0, range: 1);
        Assert.Equal([-1, 0, 1], last.Window.Select(x => x.Idx));
        Assert.Equal(-1, last.PreviousCursorIdx);
    }

    [Fact]
    public void Cursor_Methods_Reject_Negative_Ranges_And_Invalid_Cursors()
    {
        using var data = new TemporaryBinaryDataset();
        using var index = new CandleChartControl.FileIndex();
        index.Load(data.WriteIndex(Records));

        Assert.Throws<ArgumentOutOfRangeException>(() => index.FilesNext(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => index.FilesPrevious(0, -1));
        Assert.Empty(index.FilesNext(-1, 1).Window);
        Assert.Empty(index.FilesPrevious(Records.Length, 1).Window);
    }
}
