using Xunit;
namespace HddWipeTool;

public class SimulationTests
{
    private readonly Drive drive = new(3, "Test", "Serial", "Key", 100, "USB", "HDD", "",
        [new(10, 70, "H", "id", "Basic")]);

    [Theory]
    [InlineData(Method.Quick, 0, "/q")]
    [InlineData(Method.Article, 210, "cipher /w:H:\\")]
    [InlineData(Method.Zero, 70, "/p:0")]
    [InlineData(Method.Strong, 560, "/p:7")]
    [InlineData(Method.Disk, 100, "select disk 3\nclean all")]
    public void Plans(Method method, int bytes, string token)
    {
        var plan = Simulation.Create(drive, method == Method.Disk ? "" : "H", method, 7, "ERASED");
        Assert.Equal(bytes, plan.Bytes);
        Assert.Contains(token, plan.Commands);
        Assert.True(plan.Matches(method == Method.Disk ? "erase disk 3" : "erase h"));
        Assert.False(plan.Matches(plan.Confirmation + " "));
    }

    [Theory]
    [InlineData("H:", 1, "OK")]
    [InlineData("H", 8, "OK")]
    [InlineData("H", 0, "OK")]
    [InlineData("H", 1, "BAD\n")]
    [InlineData("H", 1, "a&b")]
    public void Reject(string letter, int n, string label) =>
        Assert.Throws<ArgumentException>(() => Simulation.Create(drive, letter, Method.Strong, n, label));

    [Fact]
    public void LayoutAndIdentity()
    {
        Assert.Equal(new long[] { 10, 70, 20 }, drive.Layout().Select(p => p.Size));
        Assert.True(drive.SameDevice(drive with { Parts = [.. drive.Parts] }));
        Assert.False(drive.SameDevice(drive with { Number = 4 }));
        Assert.False(drive.SameDevice(drive with { Block = "保護" }));
        Assert.False(drive.SameDevice(drive with { Parts = [drive.Parts[0] with { Offset = 11 }] }));
        Assert.Throws<InvalidDataException>(() => (drive with { Size = 40 }).Layout().ToArray());
    }
}
