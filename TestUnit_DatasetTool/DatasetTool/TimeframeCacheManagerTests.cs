using DatasetTool;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.DatasetTool;

public sealed class TimeframeCacheManagerTests
{
    [Fact]
    public void List_And_Delete_Operate_Only_On_The_Selected_Local_Cache()
    {
        using var data = new TemporaryBinaryDataset();
        data.WriteNavigationDataset(fileCount: 1, candlesPerFile: 20);
        BinaryTimeframeConverter.Convert(
            data.DirectoryPath,
            data.PathFor("timeframes"),
            [7, 13]);

        IReadOnlyList<TimeframeCacheInfo> caches =
            TimeframeCacheManager.List(data.DirectoryPath);

        Assert.Equal([7, 13], caches.Select(cache => cache.Timeframe.Minutes));
        Assert.All(caches, cache => Assert.True(cache.CandleFileCount > 0));
        Assert.All(caches, cache => Assert.True(cache.SizeBytes > 0));

        Assert.True(TimeframeCacheManager.Delete(data.DirectoryPath, 7));
        Assert.False(Directory.Exists(data.PathFor("timeframes/7m")));
        Assert.True(Directory.Exists(data.PathFor("timeframes/13m")));
        Assert.False(TimeframeCacheManager.Delete(data.DirectoryPath, 7));
    }

    [Fact]
    public void List_Ignores_Unknown_Or_Incomplete_Directories()
    {
        using var data = new TemporaryBinaryDataset();
        Directory.CreateDirectory(data.PathFor("timeframes/unknown"));
        Directory.CreateDirectory(data.PathFor("timeframes/7m"));

        Assert.Empty(TimeframeCacheManager.List(data.DirectoryPath));
    }
}
