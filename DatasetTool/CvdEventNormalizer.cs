using System.Globalization;
using System.Text.Json;

namespace DatasetTool;

public static class CvdEventNormalizer
{
    public static CvdMarketEvent From(MboEvent value) => new(
        value.TsEventNs,
        new CvdInstrumentKey(value.PublisherId, value.InstrumentId, value.Symbol),
        value.Action,
        value.Side,
        value.Size,
        value.Sequence,
        (DatabentoFlags)value.Flags,
        CvdSourceSchema.Mbo);

    public static CvdMarketEvent From(Mbp10Event value) => new(
        value.TsEventNs,
        new CvdInstrumentKey(value.PublisherId, value.InstrumentId, value.Symbol),
        value.Action,
        value.Side,
        value.Size,
        value.Sequence,
        (DatabentoFlags)value.Flags,
        CvdSourceSchema.Mbp10);

    public static CvdMarketEvent From(TradesEvent value) => new(
        value.TsEventNs,
        new CvdInstrumentKey(value.PublisherId, value.InstrumentId, value.Symbol),
        value.Action,
        value.Side,
        value.Size,
        value.Sequence,
        (DatabentoFlags)value.Flags,
        CvdSourceSchema.Trades);

    public static CvdMarketEvent ParseJson(
        string json,
        CvdSourceSchema sourceSchema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        JsonElement header = root.GetProperty("hd");
        return new CvdMarketEvent(
            ParseTimestamp(header.GetProperty("ts_event")),
            new CvdInstrumentKey(
                header.GetProperty("publisher_id").GetUInt16(),
                header.GetProperty("instrument_id").GetUInt32(),
                root.GetProperty("symbol").GetString() ??
                    throw new FormatException("symbol cannot be null.")),
            ParseCharacter(root.GetProperty("action"), "action"),
            ParseCharacter(root.GetProperty("side"), "side"),
            ParseUInt32(root.GetProperty("size")),
            ParseUInt32(root.GetProperty("sequence")),
            (DatabentoFlags)root.GetProperty("flags").GetByte(),
            sourceSchema);
    }

    public static long ParseTimestamp(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Number => element.GetInt64(),
            JsonValueKind.String when long.TryParse(
                element.GetString(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out long value) => value,
            JsonValueKind.String => JsonToBinaryConverter.ParseIsoToEpochNs(
                element.GetString()!),
            _ => throw new FormatException(
                "Timestamp must be Unix nanoseconds or ISO-8601.")
        };

    private static uint ParseUInt32(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Number => element.GetUInt32(),
            JsonValueKind.String => uint.Parse(
                element.GetString()!,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture),
            _ => throw new FormatException("Expected UInt32.")
        };

    private static char ParseCharacter(JsonElement element, string property)
    {
        string? value = element.GetString();
        return value?.Length == 1
            ? value[0]
            : throw new FormatException($"{property} must contain one character.");
    }
}
