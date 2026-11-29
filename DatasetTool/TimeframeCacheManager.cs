namespace DatasetTool;

public sealed record TimeframeCacheInfo(
    TimeframeSpec Timeframe,
    string DirectoryPath,
    int CandleFileCount,
    long SizeBytes);

public static class TimeframeCacheManager
{
    public static IReadOnlyList<TimeframeCacheInfo> List(string sourceDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        string cacheRoot = GetCacheRoot(sourceDirectory);
        if (!Directory.Exists(cacheRoot))
            return Array.Empty<TimeframeCacheInfo>();

        var caches = new List<TimeframeCacheInfo>();
        foreach (string directory in Directory.EnumerateDirectories(cacheRoot))
        {
            string slug = Path.GetFileName(directory);
            if (!TimeframeSpec.TryParseSlug(slug, out TimeframeSpec timeframe))
                continue;
            if (!File.Exists(Path.Combine(directory, "_index.bin")))
                continue;

            string[] candleFiles = Directory
                .EnumerateFiles(
                    directory,
                    $"*.ohlcv-{timeframe.Slug}.bin",
                    SearchOption.TopDirectoryOnly)
                .ToArray();
            if (candleFiles.Length == 0)
                continue;

            long sizeBytes = Directory
                .EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                .Sum(path => new FileInfo(path).Length);
            caches.Add(new TimeframeCacheInfo(
                timeframe,
                directory,
                candleFiles.Length,
                sizeBytes));
        }

        return caches
            .OrderBy(cache => cache.Timeframe.Minutes)
            .ToArray();
    }

    public static bool Delete(string sourceDirectory, int timeframeMinutes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        TimeframeSpec timeframe = TimeframeSpec.Create(timeframeMinutes);
        string cacheRoot = GetCacheRoot(sourceDirectory);
        string target = Path.GetFullPath(Path.Combine(cacheRoot, timeframe.Slug));
        string expectedParent = Path.GetFullPath(cacheRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string actualParent = Path.GetFullPath(
                Path.GetDirectoryName(target) ?? string.Empty)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(expectedParent, actualParent, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The cache path is outside the timeframe cache root.");
        if (!Directory.Exists(target))
            return false;

        Directory.Delete(target, recursive: true);
        return true;
    }

    private static string GetCacheRoot(string sourceDirectory)
        => Path.Combine(Path.GetFullPath(sourceDirectory), "timeframes");
}
