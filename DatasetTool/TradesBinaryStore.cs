using System.Text;
using System.Text.Json;

namespace DatasetTool;

/// <summary>One record of the Databento <c>trades</c> schema (every record is an executed trade).</summary>
public readonly record struct TradesEvent(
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
    string Symbol);

/// <summary>
/// Layout of <c>*.trades.bin</c>: a 16-byte header (magic, version, record size, count) then
/// packed 49-byte records whose fields and offsets are those of the first 49 bytes of an
/// MBP-10 record, so the trade extraction reads both stores the same way.
/// </summary>
internal static class TradesBinaryFormat
{
    public const uint Magic = 0x31535254; // TRS1
    public const ushort Version = 1;
    public const ushort RecordSize = 49;
    public const int HeaderSize = 16;

    public static string GetSymbolsPath(string binaryPath)
        => binaryPath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
            ? $"{binaryPath[..^4]}.symbols.json"
            : $"{binaryPath}.symbols.json";
}

internal sealed class TradesBinaryWriter : IDisposable
{
    private const int OutputBufferSize = 4 * 1024 * 1024;

    private readonly string _binaryPath;
    private readonly FileStream _stream;
    private readonly BinaryWriter _writer;
    private readonly Dictionary<string, ushort> _symbolIndexes = new(StringComparer.Ordinal);
    private readonly List<string> _symbols = [];
    private bool _completed;

    public TradesBinaryWriter(string binaryPath)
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
        _writer.Write(TradesBinaryFormat.Magic);
        _writer.Write(TradesBinaryFormat.Version);
        _writer.Write(TradesBinaryFormat.RecordSize);
        _writer.Write(0L);
    }

    public long Count { get; private set; }

    public void Write(TradesEvent value)
    {
        if (_completed)
            throw new InvalidOperationException("The trades writer is already complete.");
        if (value.Action > byte.MaxValue || value.Side > byte.MaxValue)
            throw new InvalidDataException("Trade action and side must be single-byte characters.");

        if (!_symbolIndexes.TryGetValue(value.Symbol, out ushort symbolIndex))
        {
            if (_symbols.Count > ushort.MaxValue)
                throw new InvalidDataException("The trades file contains too many symbols.");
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
            TradesBinaryFormat.GetSymbolsPath(_binaryPath),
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

public sealed class TradesBinaryReader : IDisposable
{
    private readonly FileStream _stream;
    private readonly BinaryReader _reader;
    private readonly string[] _symbols;

    public TradesBinaryReader(string binaryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);
        string fullPath = Path.GetFullPath(binaryPath);
        _stream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        _reader = new BinaryReader(_stream, Encoding.UTF8, leaveOpen: true);
        try
        {
            if (_stream.Length < TradesBinaryFormat.HeaderSize ||
                _reader.ReadUInt32() != TradesBinaryFormat.Magic ||
                _reader.ReadUInt16() != TradesBinaryFormat.Version ||
                _reader.ReadUInt16() != TradesBinaryFormat.RecordSize)
            {
                throw new InvalidDataException("Unsupported or corrupt trades binary header.");
            }

            Count = _reader.ReadInt64();
            long maximumCount =
                (long.MaxValue - TradesBinaryFormat.HeaderSize) / TradesBinaryFormat.RecordSize;
            if (Count < 0 || Count > maximumCount ||
                _stream.Length != TradesBinaryFormat.HeaderSize +
                                  Count * TradesBinaryFormat.RecordSize)
            {
                throw new InvalidDataException("The trades binary record count is inconsistent.");
            }

            string symbolsPath = TradesBinaryFormat.GetSymbolsPath(fullPath);
            if (!File.Exists(symbolsPath))
                throw new InvalidDataException("The trades symbol table is missing.");
            _symbols = JsonSerializer.Deserialize<string[]>(File.ReadAllText(symbolsPath)) ??
                throw new InvalidDataException("The trades symbol table is invalid.");
        }
        catch
        {
            _reader.Dispose();
            _stream.Dispose();
            throw;
        }
    }

    public long Count { get; }

    public TradesEvent Read(long index)
    {
        if ((ulong)index >= (ulong)Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        long recordPosition = TradesBinaryFormat.HeaderSize + index * TradesBinaryFormat.RecordSize;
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
            throw new InvalidDataException("The trades record references an unknown symbol.");

        return new TradesEvent(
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
            _symbols[symbolIndex]);
    }

    public void Dispose()
    {
        _reader.Dispose();
        _stream.Dispose();
    }
}
