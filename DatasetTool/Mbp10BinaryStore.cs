using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace DatasetTool;

public readonly record struct Mbp10Level(
    long? BidPrice,
    long? AskPrice,
    uint BidSize,
    uint AskSize,
    uint BidCount,
    uint AskCount);

public readonly record struct Mbp10Event(
    long TsRecvNs,
    long TsEventNs,
    byte RType,
    ushort PublisherId,
    uint InstrumentId,
    char Action,
    char Side,
    byte Depth,
    long Price,
    uint Size,
    byte Flags,
    int TsInDelta,
    uint Sequence,
    string Symbol,
    IReadOnlyList<Mbp10Level> Levels);

internal static class Mbp10BinaryFormat
{
    public const uint Magic = 0x3150424D; // MBP1
    public const ushort Version = 1;
    public const ushort RecordSize = 369;
    public const int HeaderSize = 16;
    public const int LevelCount = 10;
    public const int LevelRecordSize = 32;
    public const int LevelsPayloadSize = LevelCount * LevelRecordSize;
    public const long NullPrice = long.MinValue;

    public static string GetSymbolsPath(string binaryPath)
        => binaryPath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
            ? $"{binaryPath[..^4]}.symbols.json"
            : $"{binaryPath}.symbols.json";
}

internal sealed class Mbp10BinaryWriter : IDisposable
{
    private const int OutputBufferSize = 4 * 1024 * 1024;

    private readonly string _binaryPath;
    private readonly FileStream _stream;
    private readonly BinaryWriter _writer;
    private readonly Dictionary<string, ushort> _symbolIndexes =
        new(StringComparer.Ordinal);
    private readonly List<string> _symbols = [];
    private bool _completed;

    public Mbp10BinaryWriter(string binaryPath)
    {
        _binaryPath = Path.GetFullPath(binaryPath);
        _stream = new FileStream(
            _binaryPath,
            FileMode.Create,
            FileAccess.ReadWrite,
            FileShare.None,
            OutputBufferSize,
            FileOptions.SequentialScan);
        _writer = new BinaryWriter(_stream, Encoding.UTF8, leaveOpen: true);
        _writer.Write(Mbp10BinaryFormat.Magic);
        _writer.Write(Mbp10BinaryFormat.Version);
        _writer.Write(Mbp10BinaryFormat.RecordSize);
        _writer.Write(0L);
    }

    public long Count { get; private set; }

    public void Write(Mbp10Event value)
    {
        if (_completed)
            throw new InvalidOperationException("The MBP-10 writer is already complete.");
        if (value.Levels.Count != Mbp10BinaryFormat.LevelCount)
            throw new InvalidDataException("An MBP-10 event must contain exactly ten levels.");
        if (value.Action > byte.MaxValue || value.Side > byte.MaxValue)
            throw new InvalidDataException("MBP-10 action and side must be single-byte characters.");

        if (!_symbolIndexes.TryGetValue(value.Symbol, out ushort symbolIndex))
        {
            if (_symbols.Count > ushort.MaxValue)
                throw new InvalidDataException("The MBP-10 file contains too many symbols.");
            symbolIndex = checked((ushort)_symbols.Count);
            _symbols.Add(value.Symbol);
            _symbolIndexes.Add(value.Symbol, symbolIndex);
        }

        _writer.Write(value.TsRecvNs);
        _writer.Write(value.TsEventNs);
        _writer.Write(value.RType);
        _writer.Write(value.PublisherId);
        _writer.Write(value.InstrumentId);
        _writer.Write((byte)value.Action);
        _writer.Write((byte)value.Side);
        _writer.Write(value.Depth);
        _writer.Write(value.Price);
        _writer.Write(value.Size);
        _writer.Write(value.Flags);
        _writer.Write(value.TsInDelta);
        _writer.Write(value.Sequence);
        _writer.Write(symbolIndex);
        foreach (Mbp10Level level in value.Levels)
        {
            _writer.Write(level.BidPrice ?? Mbp10BinaryFormat.NullPrice);
            _writer.Write(level.AskPrice ?? Mbp10BinaryFormat.NullPrice);
            _writer.Write(level.BidSize);
            _writer.Write(level.AskSize);
            _writer.Write(level.BidCount);
            _writer.Write(level.AskCount);
        }
        Count++;
    }

    public void Complete()
    {
        if (_completed) return;
        _writer.Flush();
        _stream.Position = 8;
        _writer.Write(Count);
        _writer.Flush();
        File.WriteAllText(
            Mbp10BinaryFormat.GetSymbolsPath(_binaryPath),
            JsonSerializer.Serialize(_symbols),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _completed = true;
    }

    public void Dispose()
    {
        _writer.Dispose();
        _stream.Dispose();
    }
}

public sealed class Mbp10BinaryReader : IDisposable
{
    private readonly FileStream _stream;
    private readonly BinaryReader _reader;
    private readonly string[] _symbols;

    public Mbp10BinaryReader(string binaryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);
        string fullPath = Path.GetFullPath(binaryPath);
        _stream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        _reader = new BinaryReader(_stream, Encoding.UTF8, leaveOpen: true);
        try
        {
            if (_stream.Length < Mbp10BinaryFormat.HeaderSize ||
                _reader.ReadUInt32() != Mbp10BinaryFormat.Magic ||
                _reader.ReadUInt16() != Mbp10BinaryFormat.Version ||
                _reader.ReadUInt16() != Mbp10BinaryFormat.RecordSize)
            {
                throw new InvalidDataException("Unsupported or corrupt MBP-10 binary header.");
            }

            Count = _reader.ReadInt64();
            long maximumCount =
                (long.MaxValue - Mbp10BinaryFormat.HeaderSize) / Mbp10BinaryFormat.RecordSize;
            if (Count < 0 || Count > maximumCount ||
                _stream.Length != Mbp10BinaryFormat.HeaderSize +
                                  Count * Mbp10BinaryFormat.RecordSize)
            {
                throw new InvalidDataException("The MBP-10 binary record count is inconsistent.");
            }

            string symbolsPath = Mbp10BinaryFormat.GetSymbolsPath(fullPath);
            if (!File.Exists(symbolsPath))
                throw new InvalidDataException("The MBP-10 symbol table is missing.");
            _symbols = JsonSerializer.Deserialize<string[]>(File.ReadAllText(symbolsPath)) ??
                throw new InvalidDataException("The MBP-10 symbol table is invalid.");
        }
        catch
        {
            _reader.Dispose();
            _stream.Dispose();
            throw;
        }
    }

    public long Count { get; }

    public Mbp10Event Read(long index) => ReadInto(index, new Mbp10Level[Mbp10BinaryFormat.LevelCount]);

    /// <summary>The returned event borrows the caller's ten levels until the next read.</summary>
    public Mbp10Event ReadInto(long index, Mbp10Level[] levels)
    {
        if (levels.Length != Mbp10BinaryFormat.LevelCount) throw new ArgumentException("Expected ten levels.", nameof(levels));
        if ((ulong)index >= (ulong)Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        long recordPosition = Mbp10BinaryFormat.HeaderSize +
                              index * Mbp10BinaryFormat.RecordSize;
        if (_stream.Position != recordPosition)
            _stream.Position = recordPosition;
        long tsRecv = _reader.ReadInt64();
        long tsEvent = _reader.ReadInt64();
        byte rtype = _reader.ReadByte();
        ushort publisherId = _reader.ReadUInt16();
        uint instrumentId = _reader.ReadUInt32();
        char action = (char)_reader.ReadByte();
        char side = (char)_reader.ReadByte();
        byte depth = _reader.ReadByte();
        long price = _reader.ReadInt64();
        uint size = _reader.ReadUInt32();
        byte flags = _reader.ReadByte();
        int tsInDelta = _reader.ReadInt32();
        uint sequence = _reader.ReadUInt32();
        ushort symbolIndex = _reader.ReadUInt16();
        if (symbolIndex >= _symbols.Length)
            throw new InvalidDataException("The MBP-10 record references an unknown symbol.");

        Span<byte> payload = stackalloc byte[Mbp10BinaryFormat.LevelsPayloadSize];
        _stream.ReadExactly(payload);
        for (int levelIndex = 0; levelIndex < levels.Length; levelIndex++)
        {
            var level = payload.Slice(levelIndex * Mbp10BinaryFormat.LevelRecordSize, Mbp10BinaryFormat.LevelRecordSize);
            long bidPrice = BinaryPrimitives.ReadInt64LittleEndian(level);
            long askPrice = BinaryPrimitives.ReadInt64LittleEndian(level[8..]);
            levels[levelIndex] = new Mbp10Level(
                bidPrice == Mbp10BinaryFormat.NullPrice ? null : bidPrice,
                askPrice == Mbp10BinaryFormat.NullPrice ? null : askPrice,
                BinaryPrimitives.ReadUInt32LittleEndian(level[16..]),
                BinaryPrimitives.ReadUInt32LittleEndian(level[20..]),
                BinaryPrimitives.ReadUInt32LittleEndian(level[24..]),
                BinaryPrimitives.ReadUInt32LittleEndian(level[28..]));
        }

        return new Mbp10Event(
            tsRecv,
            tsEvent,
            rtype,
            publisherId,
            instrumentId,
            action,
            side,
            depth,
            price,
            size,
            flags,
            tsInDelta,
            sequence,
            _symbols[symbolIndex],
            levels);
    }

    internal CvdMarketEvent ReadCvdEvent(long index)
    {
        if ((ulong)index >= (ulong)Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        long recordPosition = Mbp10BinaryFormat.HeaderSize +
                              index * Mbp10BinaryFormat.RecordSize;
        if (_stream.Position != recordPosition)
            _stream.Position = recordPosition;
        _reader.ReadInt64();
        long tsEvent = _reader.ReadInt64();
        _reader.ReadByte();
        ushort publisherId = _reader.ReadUInt16();
        uint instrumentId = _reader.ReadUInt32();
        char action = (char)_reader.ReadByte();
        char side = (char)_reader.ReadByte();
        _reader.ReadByte();
        _reader.ReadInt64();
        uint size = _reader.ReadUInt32();
        byte flags = _reader.ReadByte();
        _reader.ReadInt32();
        uint sequence = _reader.ReadUInt32();
        ushort symbolIndex = _reader.ReadUInt16();
        if (symbolIndex >= _symbols.Length)
            throw new InvalidDataException("The MBP-10 record references an unknown symbol.");
        Span<byte> ignoredLevels = stackalloc byte[Mbp10BinaryFormat.LevelsPayloadSize];
        _stream.ReadExactly(ignoredLevels);

        return new CvdMarketEvent(
            tsEvent,
            new CvdInstrumentKey(publisherId, instrumentId, _symbols[symbolIndex]),
            action,
            side,
            size,
            sequence,
            (DatabentoFlags)flags,
            CvdSourceSchema.Mbp10);
    }

    public void Dispose()
    {
        _reader.Dispose();
        _stream.Dispose();
    }
}
