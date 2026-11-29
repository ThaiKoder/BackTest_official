using System.Text;

namespace DatasetToolTest.TestInfrastructure;

internal sealed class TemporaryBinaryDataset : IDisposable
{
    internal readonly record struct Candle(
        long Ts,
        long Open,
        long High,
        long Low,
        long Close,
        uint Volume,
        byte Symbol);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"BackTest_official_tests_{Guid.NewGuid():N}");

    public TemporaryBinaryDataset()
    {
        Directory.CreateDirectory(_directory);
    }

    public string PathFor(string fileName) => Path.Combine(_directory, fileName);

    public string WriteIndex(params (uint StartYmd, uint EndYmd)[] records)
    {
        string path = Path.Combine(_directory, "index.bin");

        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach (var record in records)
        {
            writer.Write(record.StartYmd);
            writer.Write(record.EndYmd);
        }

        return path;
    }

    public string WriteCandles(params Candle[] candles)
    {
        string path = Path.Combine(_directory, "candles.bin");

        using var writer = new BinaryWriter(File.Create(path), Encoding.UTF8, leaveOpen: false);
        foreach (var candle in candles)
        {
            writer.Write(candle.Ts);
            writer.Write(candle.Open);
            writer.Write(candle.High);
            writer.Write(candle.Low);
            writer.Write(candle.Close);
            writer.Write(candle.Volume);
            writer.Write(candle.Symbol);
        }

        return path;
    }

    public string WriteRaw(params byte[] bytes)
    {
        string path = Path.Combine(_directory, "invalid.bin");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}
