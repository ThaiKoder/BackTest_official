using System;
using System.Buffers;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using MarketData.Core;

namespace DatasetTool
{
    public sealed record JsonConversionOptions(
        bool FilterToMatchingQuarter,
        byte FallbackSymbolCode,
        bool RequireChronologicalOrder)
    {
        public static JsonConversionOptions LegacyMarketData { get; } =
            new(true, 0, true);

        public static JsonConversionOptions GeneralOhlcv { get; } =
            new(false, 1, true);
    }

    public sealed record JsonConversionSummary(
        long CandleCount,
        long? FirstTimestampNs,
        long? LastTimestampNs);

    public readonly struct Candle1m
    {
        public readonly long TsNs;
        public readonly long O, H, L, C;
        public readonly uint V;
        public readonly byte SymbolCode;

        public Candle1m(long tsNs, long o, long h, long l, long c, uint v, byte symbolCode)
            => (TsNs, O, H, L, C, V, SymbolCode) = (tsNs, o, h, l, c, v, symbolCode);
    }

    public static class JsonToBinaryConverter
    {
        public const int CandleRecordSize = MarketDataFormat.CandleRecordSize;

        internal static Candle1m ReadCandle(ref Utf8JsonReader reader)
        {
            long tsNs = 0, o = 0, h = 0, l = 0, c = 0;
            uint v = 0;
            byte s = 0;
            bool hasTimestamp = false;
            bool hasOpen = false;
            bool hasHigh = false;
            bool hasLow = false;
            bool hasClose = false;
            bool hasVolume = false;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    break;

                if (reader.TokenType != JsonTokenType.PropertyName)
                    continue;

                if (reader.ValueTextEquals("hd"))
                {
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.StartObject)
                        throw new FormatException("hd doit être un objet");

                    while (reader.Read())
                    {
                        if (reader.TokenType == JsonTokenType.EndObject)
                            break;

                        if (reader.TokenType != JsonTokenType.PropertyName)
                            continue;

                        if (reader.ValueTextEquals("ts_event"))
                        {
                            reader.Read();
                            tsNs = ParseTimestampToEpochNs(ref reader);
                            hasTimestamp = true;
                        }
                        else
                        {
                            reader.Read();
                            reader.Skip();
                        }
                    }
                }
                else if (reader.ValueTextEquals("open"))
                {
                    reader.Read();
                    o = ParseLongMaybeString(ref reader);
                    hasOpen = true;
                }
                else if (reader.ValueTextEquals("high"))
                {
                    reader.Read();
                    h = ParseLongMaybeString(ref reader);
                    hasHigh = true;
                }
                else if (reader.ValueTextEquals("low"))
                {
                    reader.Read();
                    l = ParseLongMaybeString(ref reader);
                    hasLow = true;
                }
                else if (reader.ValueTextEquals("close"))
                {
                    reader.Read();
                    c = ParseLongMaybeString(ref reader);
                    hasClose = true;
                }
                else if (reader.ValueTextEquals("volume"))
                {
                    reader.Read();
                    v = ParseUInt32MaybeString(ref reader);
                    hasVolume = true;
                }
                else if (reader.ValueTextEquals("symbol"))
                {
                    reader.Read();
                    s = GetSymbolValue(ref reader);
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            var missingFields = new List<string>(6);
            if (!hasTimestamp) missingFields.Add("hd.ts_event");
            if (!hasOpen) missingFields.Add("open");
            if (!hasHigh) missingFields.Add("high");
            if (!hasLow) missingFields.Add("low");
            if (!hasClose) missingFields.Add("close");
            if (!hasVolume) missingFields.Add("volume");

            if (missingFields.Count > 0)
            {
                throw new FormatException(
                    $"Champs obligatoires manquants: {string.Join(", ", missingFields)}");
            }

            return new Candle1m(tsNs, o, h, l, c, v, s);
        }

        public static byte GetQuarter(long dateTicks)
        {
            DateTime date = DateTime.UnixEpoch.AddTicks(dateTicks / 100).Date;
            int year = date.Year;

            DateTime ThirdFriday(int y, int month)
            {
                DateTime firstDay = new DateTime(y, month, 1);
                int daysUntilFriday =
                    ((int)DayOfWeek.Friday - (int)firstDay.DayOfWeek + 7) % 7;
                DateTime firstFriday = firstDay.AddDays(daysUntilFriday);
                DateTime thirdFriday = firstFriday.AddDays(14);
                return thirdFriday.AddDays(-1);
            }

            DateTime q1Date = ThirdFriday(year, 3);
            DateTime q2Date = ThirdFriday(year, 6);
            DateTime q3Date = ThirdFriday(year, 9);
            DateTime q4Date = ThirdFriday(year, 12);

            if (date <= q1Date) return 1;
            if (date <= q2Date) return 2;
            if (date <= q3Date) return 3;
            if (date <= q4Date) return 4;
            return 1;
        }

        public static void ConvertJson(
            string jsonPath,
            string binPath,
            CancellationToken ct = default)
            => ConvertJsonWithSummary(
                jsonPath,
                binPath,
                JsonConversionOptions.LegacyMarketData,
                ct);

        public static JsonConversionSummary ConvertJsonWithSummary(
            string jsonPath,
            string binPath,
            JsonConversionOptions options,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(options);
            string tmpPath = binPath + ".tmp";
            long lineNo = 0;
            var state = new JsonConversionState(options);

            if (File.Exists(tmpPath))
                File.Delete(tmpPath);

            try
            {
                using var fs = new FileStream(
                    jsonPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 1 << 20, useAsync: false);

                using var outFs = new FileStream(
                    tmpPath, FileMode.Create, FileAccess.Write, FileShare.None,
                    bufferSize: 1 << 20, useAsync: false);

                using var bw = new BinaryWriter(outFs, Encoding.UTF8, leaveOpen: true);

                byte[] buffer = new byte[1 << 20];
                byte[] carry = new byte[1 << 20];
                int carryLen = 0;

                int bytesRead;
                while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();

                    int start = 0;
                    for (int i = 0; i < bytesRead; i++)
                    {
                        if (buffer[i] != (byte)'\n')
                            continue;

                        ProcessLine(
                            buffer, start, i - start,
                            ref carry, ref carryLen,
                            ref lineNo, jsonPath, bw, state);

                        start = i + 1;
                    }

                    int remaining = bytesRead - start;
                    if (remaining > 0)
                    {
                        EnsureCapacity(ref carry, carryLen + remaining);
                        Buffer.BlockCopy(buffer, start, carry, carryLen, remaining);
                        carryLen += remaining;
                    }
                }

                if (carryLen > 0)
                {
                    ProcessFinalCarryLine(
                        carry, carryLen,
                        ref lineNo, jsonPath, bw, state);
                }

                bw.Flush();
                outFs.Flush(true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tmpPath))
                        File.Delete(tmpPath);
                }
                catch
                {
                }

                throw;
            }

            long tmpLen = new FileInfo(tmpPath).Length;
            if (tmpLen % CandleRecordSize != 0)
            {
                try
                {
                    File.Delete(tmpPath);
                }
                catch
                {
                }

                throw new IOException(
                    $"Fichier binaire invalide: {Path.GetFileName(tmpPath)}, taille={tmpLen}, reste={tmpLen % CandleRecordSize}");
            }

            if (File.Exists(binPath))
                File.Delete(binPath);

            File.Move(tmpPath, binPath);
            return new JsonConversionSummary(
                state.WrittenCount,
                state.FirstTimestampNs,
                state.LastTimestampNs);
        }

        private static void ProcessLine(
            byte[] buffer, int start, int segLen,
            ref byte[] carry, ref int carryLen,
            ref long lineNo, string jsonPath,
            BinaryWriter bw,
            JsonConversionState state)
        {
            int totalLen = carryLen + segLen;
            if (totalLen <= 0)
            {
                carryLen = 0;
                return;
            }

            ReadOnlySpan<byte> lineSpan;
            byte[]? tmp = null;

            if (carryLen == 0)
            {
                lineSpan = buffer.AsSpan(start, segLen);
            }
            else
            {
                tmp = ArrayPool<byte>.Shared.Rent(totalLen);
                carry.AsSpan(0, carryLen).CopyTo(tmp);
                buffer.AsSpan(start, segLen).CopyTo(tmp.AsSpan(carryLen));
                lineSpan = tmp.AsSpan(0, totalLen);
            }

            carryLen = 0;

            if (!lineSpan.IsEmpty && lineSpan[^1] == (byte)'\r')
                lineSpan = lineSpan[..^1];

            if (!lineSpan.IsEmpty)
            {
                lineNo++;
                try
                {
                    var candle = ReadCandleFromJsonLine(lineSpan);
                    WriteCandleIfUnique(bw, candle, state);
                }
                catch (Exception ex)
                {
                    string txt = Encoding.UTF8.GetString(lineSpan);
                    throw new FormatException($"[{Path.GetFileName(jsonPath)}] ligne {lineNo}: {txt}", ex);
                }
            }

            if (tmp is not null)
                ArrayPool<byte>.Shared.Return(tmp);
        }

        private static void ProcessFinalCarryLine(
            byte[] carry, int carryLen,
            ref long lineNo, string jsonPath,
            BinaryWriter bw,
            JsonConversionState state)
        {
            ReadOnlySpan<byte> lineSpan = carry.AsSpan(0, carryLen);

            if (!lineSpan.IsEmpty && lineSpan[^1] == (byte)'\r')
                lineSpan = lineSpan[..^1];

            if (lineSpan.IsEmpty)
                return;

            lineNo++;
            try
            {
                var candle = ReadCandleFromJsonLine(lineSpan);
                WriteCandleIfUnique(bw, candle, state);
            }
            catch (Exception ex)
            {
                string txt = Encoding.UTF8.GetString(lineSpan);
                throw new FormatException($"[{Path.GetFileName(jsonPath)}] ligne {lineNo}: {txt}", ex);
            }
        }

        private static void WriteCandleIfUnique(
            BinaryWriter bw,
            Candle1m candle,
            JsonConversionState state)
        {
            byte symbolCode = candle.SymbolCode == 0
                ? state.Options.FallbackSymbolCode
                : candle.SymbolCode;
            if (symbolCode == 0)
                return;
            if (state.Options.FilterToMatchingQuarter &&
                GetQuarter(candle.TsNs) != symbolCode)
            {
                return;
            }
            if (!state.SeenTimestamps.Add(candle.TsNs))
                return;
            if (state.Options.RequireChronologicalOrder &&
                state.LastTimestampNs.HasValue &&
                candle.TsNs < state.LastTimestampNs.Value)
            {
                throw new InvalidDataException(
                    $"Timestamp {candle.TsNs} is older than the previous timestamp {state.LastTimestampNs.Value}.");
            }

            bw.Write(candle.TsNs);
            bw.Write(candle.O);
            bw.Write(candle.H);
            bw.Write(candle.L);
            bw.Write(candle.C);
            bw.Write(candle.V);
            bw.Write(symbolCode);
            state.FirstTimestampNs ??= candle.TsNs;
            state.LastTimestampNs = candle.TsNs;
            state.WrittenCount++;
        }

        private sealed class JsonConversionState
        {
            public JsonConversionState(JsonConversionOptions options)
            {
                Options = options;
            }

            public JsonConversionOptions Options { get; }
            public HashSet<long> SeenTimestamps { get; } = new();
            public long WrittenCount { get; set; }
            public long? FirstTimestampNs { get; set; }
            public long? LastTimestampNs { get; set; }
        }
        private static void EnsureCapacity(ref byte[] arr, int needed)
        {
            if (arr.Length >= needed)
                return;

            int newSize = arr.Length;
            while (newSize < needed)
                newSize <<= 1;

            Array.Resize(ref arr, newSize);
        }

        private static Candle1m ReadCandleFromJsonLine(ReadOnlySpan<byte> jsonLineUtf8)
        {
            var readerState = new JsonReaderState();
            var reader = new Utf8JsonReader(jsonLineUtf8, isFinalBlock: true, readerState);

            while (reader.Read() && reader.TokenType != JsonTokenType.StartObject) { }

            if (reader.TokenType != JsonTokenType.StartObject)
                throw new FormatException("Ligne JSON invalide : pas d'objet.");

            return ReadCandle(ref reader);
        }

        internal static long ParseLongMaybeString(ref Utf8JsonReader reader)
        {
            return reader.TokenType switch
            {
                JsonTokenType.String => long.Parse(reader.GetString()!, CultureInfo.InvariantCulture),
                JsonTokenType.Number => reader.GetInt64(),
                _ => throw new FormatException($"Nombre invalide: {reader.TokenType}")
            };
        }

        internal static long ParseTimestampToEpochNs(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.Number)
                return reader.GetInt64();
            if (reader.TokenType != JsonTokenType.String)
                throw new FormatException($"Timestamp invalide: {reader.TokenType}");

            if (!reader.HasValueSequence &&
                Utf8Parser.TryParse(
                    reader.ValueSpan,
                    out long parsedUnixNanoseconds,
                    out int consumed) &&
                consumed == reader.ValueSpan.Length)
            {
                return parsedUnixNanoseconds;
            }

            string value = reader.GetString() ?? string.Empty;
            if (long.TryParse(
                    value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out long unixNanoseconds))
            {
                return unixNanoseconds;
            }

            return ParseIsoToEpochNs(value);
        }

        internal static uint ParseUInt32MaybeString(ref Utf8JsonReader reader)
        {
            return reader.TokenType switch
            {
                JsonTokenType.Number when reader.TryGetUInt32(out var n) => n,
                JsonTokenType.String when uint.TryParse(
                    reader.GetString(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var s) => s,
                _ => throw new FormatException($"UInt32 invalide: {reader.TokenType}")
            };
        }

        internal static long ParseIsoToEpochNs(string isoZ)
        {
            if (string.IsNullOrWhiteSpace(isoZ))
                throw new FormatException("Timestamp ISO vide.");

            int dot = isoZ.IndexOf('.');
            if (dot < 0)
            {
                var dto = DateTimeOffset.Parse(
                    isoZ,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

                return checked(dto.ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond);
            }

            int suffixStart = isoZ.IndexOfAny(['Z', '+', '-'], dot + 1);
            if (suffixStart < 0)
                throw new FormatException("Le timestamp ISO doit préciser un fuseau horaire.");

            string basePart = isoZ[..dot] + isoZ[suffixStart..];
            string fracPart = isoZ[(dot + 1)..suffixStart];

            if (fracPart.Length == 0 || !fracPart.All(char.IsAsciiDigit))
                throw new FormatException("Fraction de seconde ISO invalide.");

            var dto2 = DateTimeOffset.Parse(
                basePart,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

            long baseNs = checked(dto2.ToUnixTimeSeconds() * MarketDataFormat.NanosecondsPerSecond);

            if (fracPart.Length > 9)
                fracPart = fracPart[..9];

            fracPart = fracPart.PadRight(9, '0');

            long extraNs = long.Parse(fracPart, CultureInfo.InvariantCulture);
            return baseNs + extraNs;
        }

        internal static byte GetSymbolValue(ref Utf8JsonReader reader)
        {
            if (reader.TokenType != JsonTokenType.String)
                throw new InvalidOperationException($"Token attendu String, reçu {reader.TokenType}");

            var value = reader.GetString();

            if (value is null)
                throw new InvalidOperationException("Valeur null");

            value = value.Trim();

            // ✅ on ne garde que les contrats à 4 caractères
            if (value.Length != 4)
                return 0;

            if (value.StartsWith("NQH", StringComparison.OrdinalIgnoreCase)) return 1;
            if (value.StartsWith("NQM", StringComparison.OrdinalIgnoreCase)) return 2;
            if (value.StartsWith("NQU", StringComparison.OrdinalIgnoreCase)) return 3;
            if (value.StartsWith("NQZ", StringComparison.OrdinalIgnoreCase)) return 4;

            return 0;
        }
    }
}
