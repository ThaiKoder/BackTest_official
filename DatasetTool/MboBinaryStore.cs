using System.Text;
using System.Text.Json;

namespace DatasetTool;

public readonly record struct MboEvent(
    long TsRecvNs,
    long TsEventNs,
    byte RType,
    ushort PublisherId,
    uint InstrumentId,
    char Action,
    char Side,
    long Price,
    uint Size,
    byte ChannelId,
    ulong OrderId,
    byte Flags,
    int TsInDelta,
    uint Sequence,
    string Symbol);

internal static class MboBinaryFormat
{
    public const uint Magic = 0x314F424D; // MBO1
    public const ushort Version = 1;
    public const ushort RecordSize = 57;
    public const int HeaderSize = 16;

    public static string GetSymbolsPath(string binaryPath)
        => binaryPath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
            ? $"{binaryPath[..^4]}.symbols.json"
            : $"{binaryPath}.symbols.json";
}

internal sealed class MboBinaryWriter : IDisposable
{
    private readonly string _binaryPath;
    private readonly FileStream _stream;
    private readonly BinaryWriter _writer;
    private readonly Dictionary<string, ushort> _symbolIndexes =
        new(StringComparer.Ordinal);
    private readonly List<string> _symbols = [];
    private bool _completed;

    public MboBinaryWriter(string binaryPath)
    {
        _binaryPath = Path.GetFullPath(binaryPath);
        _stream = File.Create(_binaryPath);
        _writer = new BinaryWriter(_stream, Encoding.UTF8, leaveOpen: true);
        _writer.Write(MboBinaryFormat.Magic);
        _writer.Write(MboBinaryFormat.Version);
        _writer.Write(MboBinaryFormat.RecordSize);
        _writer.Write(0L);
    }

    public long Count { get; private set; }

    public void Write(MboEvent value)
    {
        if (_completed)
            throw new InvalidOperationException("The MBO writer is already complete.");

        if (!_symbolIndexes.TryGetValue(value.Symbol, out ushort symbolIndex))
        {
            if (_symbols.Count > ushort.MaxValue)
                throw new InvalidDataException("The MBO file contains too many distinct symbols.");
            symbolIndex = checked((ushort)_symbols.Count);
            _symbols.Add(value.Symbol);
            _symbolIndexes.Add(value.Symbol, symbolIndex);
        }

        _writer.Write(value.TsRecvNs);
        _writer.Write(value.TsEventNs);
        _writer.Write(value.RType);
        _writer.Write(value.PublisherId);
        _writer.Write(value.InstrumentId);
        _writer.Write(checked((byte)value.Action));
        _writer.Write(checked((byte)value.Side));
        _writer.Write(value.Price);
        _writer.Write(value.Size);
        _writer.Write(value.ChannelId);
        _writer.Write(value.OrderId);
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
            MboBinaryFormat.GetSymbolsPath(_binaryPath),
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

public sealed class MboBinaryReader : IDisposable
{
    private readonly FileStream _stream;
    private readonly BinaryReader _reader;
    private readonly string[] _symbols;

    public MboBinaryReader(string binaryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);
        string fullPath = Path.GetFullPath(binaryPath);
        _stream = File.Open(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        _reader = new BinaryReader(_stream, Encoding.UTF8, leaveOpen: true);
        try
        {
            if (_stream.Length < MboBinaryFormat.HeaderSize ||
                _reader.ReadUInt32() != MboBinaryFormat.Magic ||
                _reader.ReadUInt16() != MboBinaryFormat.Version ||
                _reader.ReadUInt16() != MboBinaryFormat.RecordSize)
            {
                throw new InvalidDataException("Unsupported or corrupt MBO binary header.");
            }

            Count = _reader.ReadInt64();
            long maximumCount =
                (long.MaxValue - MboBinaryFormat.HeaderSize) / MboBinaryFormat.RecordSize;
            if (Count < 0 ||
                Count > maximumCount ||
                _stream.Length != MboBinaryFormat.HeaderSize + Count * MboBinaryFormat.RecordSize)
            {
                throw new InvalidDataException("The MBO binary record count is inconsistent.");
            }

            string symbolsPath = MboBinaryFormat.GetSymbolsPath(fullPath);
            if (!File.Exists(symbolsPath))
                throw new InvalidDataException("The MBO symbol table is missing.");
            _symbols = JsonSerializer.Deserialize<string[]>(File.ReadAllText(symbolsPath)) ?? [];
        }
        catch
        {
            _reader.Dispose();
            _stream.Dispose();
            throw;
        }
    }

    public long Count { get; }

    public MboEvent Read(long index)
    {
        if ((ulong)index >= (ulong)Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        long recordPosition = MboBinaryFormat.HeaderSize + index * MboBinaryFormat.RecordSize;
        if (_stream.Position != recordPosition)
            _stream.Position = recordPosition;
        long tsRecv = _reader.ReadInt64();
        long tsEvent = _reader.ReadInt64();
        byte rtype = _reader.ReadByte();
        ushort publisherId = _reader.ReadUInt16();
        uint instrumentId = _reader.ReadUInt32();
        char action = (char)_reader.ReadByte();
        char side = (char)_reader.ReadByte();
        long price = _reader.ReadInt64();
        uint size = _reader.ReadUInt32();
        byte channelId = _reader.ReadByte();
        ulong orderId = _reader.ReadUInt64();
        byte flags = _reader.ReadByte();
        int tsInDelta = _reader.ReadInt32();
        uint sequence = _reader.ReadUInt32();
        ushort symbolIndex = _reader.ReadUInt16();
        if (symbolIndex >= _symbols.Length)
            throw new InvalidDataException("The MBO record references an unknown symbol.");

        return new MboEvent(
            tsRecv,
            tsEvent,
            rtype,
            publisherId,
            instrumentId,
            action,
            side,
            price,
            size,
            channelId,
            orderId,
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
