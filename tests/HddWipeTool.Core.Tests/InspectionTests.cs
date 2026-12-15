using Xunit;
namespace HddWipeTool;

public class InspectionTests
{
    [Fact]
    public void Confirmation()
    {
        var disk = new Drive(1, "test", "s", "k", 512, "USB", "SSD", "", []);
        var plan = Simulation.Create(disk, "", Method.Disk, 1, "OK");
        var check = new Approval(disk, plan, true, true, "erase disk 1");
        Assert.True(check.Accepts(disk));
        Assert.False((check with { Backup = false }).Accepts(disk));
        Assert.False((check with { Ssd = false }).Accepts(disk));
        Assert.False((check with { Text = "erase disk 2" }).Accepts(disk));
        Assert.False(check.Accepts(disk with { Serial = "other" }));
    }

    [Theory]
    [InlineData(CheckMode.All)]
    [InlineData(CheckMode.Sample)]
    [InlineData(CheckMode.Edges)]
    public async Task TestTail(CheckMode mode)
    {
        var data = new byte[2097664];
        using var source = new MemoryStream(data);
        var ok = await ZeroCheck.ReadAsync(source, data.Length, mode, 512, default);
        Assert.Equal(data.Length, ok.Bytes);
        Assert.Equal(ok.Positions.Length, ok.Positions.Distinct().Count());
        data[^1] = 1;
        Assert.Equal("不一致", (await ZeroCheck.ReadAsync(source, data.Length, mode, 512, default)).Status);
    }

    [Fact]
    public async Task Failures()
    {
        using var stream = new MemoryStream();
        Assert.Equal("未検証", (await ZeroCheck.ReadAsync(stream, 512, CheckMode.None, 512, default)).Status);
        Assert.Equal("中断", (await ZeroCheck.ReadAsync(stream, 512, CheckMode.All, 512, new(true))).Status);
        Assert.Equal("読み取りエラー", (await ZeroCheck.ReadAsync(stream, 512, CheckMode.All, 512, default)).Status);
        await Assert.ThrowsAsync<ArgumentException>(() => ZeroCheck.ReadAsync(stream, 513, CheckMode.All, 512, default));
    }

    [Fact]
    public void MissingFolderIsUnknown()
    {
        Assert.Contains("読取不可）1 件", Inspection.Scan(new DirectoryInfo(Guid.NewGuid().ToString()), default));
    }
}
