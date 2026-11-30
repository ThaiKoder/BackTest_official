using System.Globalization;
using System.IO.Enumeration;

namespace DatasetTool;

public static class JsonToBinaryIndex
{
    public const int RecordSize = MarketData.Core.MarketDataFormat.FileIndexRecordSize;

    public static void BuildRangesFromJsonFilenames_FastestPractical(
        string jsonDir,
        string outBinPath,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(jsonDir))
            throw new DirectoryNotFoundException(jsonDir);

        string tmpPath = outBinPath + ".tmp";
        if (File.Exists(tmpPath))
            File.Delete(tmpPath);

        var files = new FileSystemEnumerable<string>(
            jsonDir,
            (ref FileSystemEntry entry) => entry.FileName.ToString(),
            new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false,
                MatchCasing = MatchCasing.CaseInsensitive
            });

        files.ShouldIncludePredicate = (ref FileSystemEntry entry) =>
            !entry.IsDirectory &&
            entry.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

        try
        {
            var ranges = new List<(uint StartYmd, uint EndYmd)>();
            foreach (string fileName in files)
            {
                ct.ThrowIfCancellationRequested();
                ranges.Add(ParseRange(fileName));
            }

            ranges.Sort(static (left, right) =>
            {
                int byStart = left.StartYmd.CompareTo(right.StartYmd);
                return byStart != 0 ? byStart : left.EndYmd.CompareTo(right.EndYmd);
            });

            using (var output = new FileStream(
                tmpPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1 << 20,
                options: FileOptions.SequentialScan))
            using (var writer = new BinaryWriter(output))
            {
                foreach (var range in ranges)
                {
                    ct.ThrowIfCancellationRequested();
                    writer.Write(range.StartYmd);
                    writer.Write(range.EndYmd);
                }
            }

            File.Move(tmpPath, outBinPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
            throw;
        }
    }

    public static void ReadAll(string binPath, Action<uint, uint> onRecord)
    {
        ArgumentNullException.ThrowIfNull(onRecord);

        using var stream = new FileStream(
            binPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1 << 20,
            options: FileOptions.SequentialScan);

        byte[] buffer = new byte[1 << 20];
        int carry = 0;

        while (true)
        {
            int read = stream.Read(buffer, carry, buffer.Length - carry);
            if (read == 0)
                break;

            int total = carry + read;
            int offset = 0;

            while (offset + RecordSize <= total)
            {
                uint startYmd = BitConverter.ToUInt32(buffer, offset);
                uint endYmd = BitConverter.ToUInt32(buffer, offset + 4);
                onRecord(startYmd, endYmd);
                offset += RecordSize;
            }

            carry = total - offset;
            if (carry > 0)
                Buffer.BlockCopy(buffer, offset, buffer, 0, carry);
        }

        if (carry != 0)
        {
            throw new InvalidDataException(
                $"Fichier corrompu: reste {carry} byte(s) (taille record={RecordSize}).");
        }
    }

    public static (uint[] starts, uint[] ends) LoadAll(string binPath)
    {
        byte[] data = File.ReadAllBytes(binPath);
        if (data.Length % RecordSize != 0)
        {
            throw new InvalidDataException(
                $"Fichier index corrompu: {data.Length} bytes (record={RecordSize}).");
        }

        int count = data.Length / RecordSize;
        var starts = new uint[count];
        var ends = new uint[count];

        for (int i = 0, offset = 0; i < count; i++, offset += RecordSize)
        {
            starts[i] = BitConverter.ToUInt32(data, offset);
            ends[i] = BitConverter.ToUInt32(data, offset + 4);
        }

        return (starts, ends);
    }

    public static int FindBestIndex(uint[] starts, uint[] ends, uint targetYmd)
    {
        ArgumentNullException.ThrowIfNull(starts);
        ArgumentNullException.ThrowIfNull(ends);
        if (starts.Length != ends.Length)
            throw new ArgumentException("starts et ends doivent avoir la même longueur.");

        if (starts.Length == 0)
            return -1;

        int low = 0;
        int high = starts.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (starts[middle] <= targetYmd)
                low = middle + 1;
            else
                high = middle;
        }

        int index = low - 1;
        return index < 0 ? 0 : index;
    }

    private static (uint StartYmd, uint EndYmd) ParseRange(string fileName)
    {
        if (fileName.Length < 27 ||
            !fileName.StartsWith("glbx-mdp3-", StringComparison.OrdinalIgnoreCase) ||
            fileName[18] != '-')
            throw new FormatException($"Nom de fichier JSON invalide: {fileName}");

        string startText = fileName.Substring(10, 8);
        string endText = fileName.Substring(19, 8);

        if (!DateOnly.TryParseExact(
                startText,
                "yyyyMMdd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var start) ||
            !DateOnly.TryParseExact(
                endText,
                "yyyyMMdd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var end) ||
            end < start)
        {
            throw new FormatException($"Plage de dates invalide dans: {fileName}");
        }

        return (
            uint.Parse(startText, CultureInfo.InvariantCulture),
            uint.Parse(endText, CultureInfo.InvariantCulture));
    }
}
