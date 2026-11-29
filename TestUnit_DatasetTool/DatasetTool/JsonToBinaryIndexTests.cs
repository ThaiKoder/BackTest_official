using DatasetTool;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.DatasetTool;

public sealed class JsonToBinaryIndexTests
{
    [Fact]
    public void BuildRanges_Extracts_And_Sorts_Valid_Json_File_Names()
    {
        using var data = new TemporaryBinaryDataset();
        string input = data.PathFor("json");
        string output = data.PathFor("index.bin");
        Directory.CreateDirectory(input);
        File.WriteAllText(Path.Combine(input, "glbx-mdp3-20240115-20240121.json"), "");
        File.WriteAllText(Path.Combine(input, "glbx-mdp3-20240101-20240107.JSON"), "");
        File.WriteAllText(Path.Combine(input, "glbx-mdp3-20240108-20240114.json"), "");
        File.WriteAllText(Path.Combine(input, "ignored.txt"), "");

        JsonToBinaryIndex.BuildRangesFromJsonFilenames_FastestPractical(input, output);
        var (starts, ends) = JsonToBinaryIndex.LoadAll(output);

        Assert.Equal([20240101U, 20240108U, 20240115U], starts);
        Assert.Equal([20240107U, 20240114U, 20240121U], ends);
        Assert.False(File.Exists(output + ".tmp"));
    }

    [Theory]
    [InlineData("bad.json")]
    [InlineData("other-mdp3-20240101-20240107.json")]
    [InlineData("glbx-mdp3-20240230-20240301.json")]
    [InlineData("glbx-mdp3-20240110-20240101.json")]
    public void BuildRanges_Rejects_Invalid_Names_Without_Replacing_Output(string fileName)
    {
        using var data = new TemporaryBinaryDataset();
        string input = data.PathFor("json");
        string output = data.PathFor("index.bin");
        Directory.CreateDirectory(input);
        File.WriteAllText(Path.Combine(input, fileName), "");
        File.WriteAllBytes(output, [42]);

        Assert.Throws<FormatException>(
            () => JsonToBinaryIndex.BuildRangesFromJsonFilenames_FastestPractical(input, output));

        Assert.Equal([42], File.ReadAllBytes(output));
        Assert.False(File.Exists(output + ".tmp"));
    }

    [Fact]
    public void BuildRanges_Honors_Cancellation_And_Missing_Directories()
    {
        using var data = new TemporaryBinaryDataset();
        string input = data.PathFor("json");
        string output = data.PathFor("index.bin");
        Directory.CreateDirectory(input);
        File.WriteAllText(Path.Combine(input, "glbx-mdp3-20240101-20240107.json"), "");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            JsonToBinaryIndex.BuildRangesFromJsonFilenames_FastestPractical(
                input, output, cancellation.Token));
        Assert.Throws<DirectoryNotFoundException>(() =>
            JsonToBinaryIndex.BuildRangesFromJsonFilenames_FastestPractical(
                data.PathFor("missing"), output));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void ReadAll_And_LoadAll_Reject_Truncated_Records()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.WriteRaw(1, 2, 3, 4, 5, 6, 7);

        Assert.Throws<InvalidDataException>(() => JsonToBinaryIndex.LoadAll(path));
        Assert.Throws<InvalidDataException>(() => JsonToBinaryIndex.ReadAll(path, (_, _) => { }));
        Assert.Throws<ArgumentNullException>(() => JsonToBinaryIndex.ReadAll(path, null!));
    }

    [Fact]
    public void ReadAll_Returns_Each_Record_In_File_Order()
    {
        using var data = new TemporaryBinaryDataset();
        string path = data.WriteIndex((20240101, 20240107), (20240108, 20240114));
        var records = new List<(uint Start, uint End)>();

        JsonToBinaryIndex.ReadAll(path, (start, end) => records.Add((start, end)));

        Assert.Equal([(20240101U, 20240107U), (20240108U, 20240114U)], records);
    }

    [Theory]
    [InlineData(20231201U, 0)]
    [InlineData(20240101U, 0)]
    [InlineData(20240107U, 0)]
    [InlineData(20240110U, 0)]
    [InlineData(20240115U, 1)]
    [InlineData(20250101U, 2)]
    public void FindBestIndex_Returns_Containing_Or_Previous_Range(uint target, int expected)
    {
        uint[] starts = [20240101, 20240115, 20240201];
        uint[] ends = [20240107, 20240121, 20240207];

        Assert.Equal(expected, JsonToBinaryIndex.FindBestIndex(starts, ends, target));
    }

    [Fact]
    public void FindBestIndex_Handles_Empty_And_Mismatched_Arrays()
    {
        Assert.Equal(-1, JsonToBinaryIndex.FindBestIndex([], [], 20240101));
        Assert.Throws<ArgumentException>(() =>
            JsonToBinaryIndex.FindBestIndex([20240101], [], 20240101));
        Assert.Throws<ArgumentNullException>(() =>
            JsonToBinaryIndex.FindBestIndex(null!, [], 20240101));
    }
}
