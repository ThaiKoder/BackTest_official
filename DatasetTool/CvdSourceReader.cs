namespace DatasetTool;

/// <summary>
/// Streams historical binary stores or line-delimited Databento JSON into a
/// CVD processor without retaining the source records.
/// </summary>
public static class CvdSourceReader
{
    public static void ProcessMboBinary(
        string path,
        CumulativeVolumeDeltaProcessor processor,
        CancellationToken cancellationToken = default,
        Action<long, long>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(processor);
        using var reader = new MboBinaryReader(path);
        for (long index = 0; index < reader.Count; index++)
        {
            if ((index & 0x3FFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(index, reader.Count);
            }
            processor.Process(CvdEventNormalizer.From(reader.Read(index)));
        }
        progress?.Invoke(reader.Count, reader.Count);
    }

    public static void ProcessMbp10Binary(
        string path,
        CumulativeVolumeDeltaProcessor processor,
        CancellationToken cancellationToken = default,
        Action<long, long>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(processor);
        using var reader = new Mbp10BinaryReader(path);
        for (long index = 0; index < reader.Count; index++)
        {
            if ((index & 0x3FFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(index, reader.Count);
            }
            processor.Process(reader.ReadCvdEvent(index));
        }
        progress?.Invoke(reader.Count, reader.Count);
    }

    public static void ProcessTradesBinary(
        string path,
        CumulativeVolumeDeltaProcessor processor,
        CancellationToken cancellationToken = default,
        Action<long, long>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(processor);
        using var reader = new TradesBinaryReader(path);
        for (long index = 0; index < reader.Count; index++)
        {
            if ((index & 0x3FFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke(index, reader.Count);
            }
            processor.Process(CvdEventNormalizer.From(reader.Read(index)));
        }
        progress?.Invoke(reader.Count, reader.Count);
    }

    public static void ProcessJsonLines(
        TextReader reader,
        CvdSourceSchema sourceSchema,
        CumulativeVolumeDeltaProcessor processor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(processor);
        long lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if ((lineNumber & 0x3FFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                processor.Process(CvdEventNormalizer.ParseJson(line, sourceSchema));
            }
            catch (Exception exception) when (
                exception is System.Text.Json.JsonException or FormatException or
                OverflowException or KeyNotFoundException)
            {
                throw new InvalidDataException(
                    $"Invalid Databento JSON CVD event at line {lineNumber}: " +
                    exception.Message,
                    exception);
            }
        }
    }
}
