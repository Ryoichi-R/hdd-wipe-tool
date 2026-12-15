using Xunit;
namespace HddWipeTool;

public class GuidanceTests
{
    [Theory]
    [InlineData(Goal.Reuse, Method.Quick)]
    [InlineData(Goal.Volume, Method.Zero)]
    [InlineData(Goal.Transfer, Method.Disk)]
    [InlineData(Goal.Dispose, Method.Disk)]
    [InlineData(Goal.Article, Method.Article)]
    [InlineData(Goal.Custom, null)]
    public void Goals(Goal goal, Method? expected)
    {
        var choice = Guidance.For(goal, "HDD");
        Assert.Equal(expected, choice.Suggested);
        Assert.Equal(expected == Method.Disk ? CheckMode.All : CheckMode.None, choice.Check);
        Assert.Null(Guidance.For(goal, "SSD").Suggested);
        Assert.Null(Guidance.For(goal, "不明").Suggested);
    }

    [Theory]
    [InlineData(512, CheckMode.Edges)]
    [InlineData(2097664, CheckMode.Edges)]
    [InlineData(4194816, CheckMode.Edges)]
    [InlineData(67109376, CheckMode.Sample)]
    [InlineData(1049088, CheckMode.All)]
    [InlineData(512, CheckMode.None)]
    public async Task Bytes(long size, CheckMode mode)
    {
        var estimate = ReadEstimate.Bytes(size, mode);
        using var stream = new MemoryStream(new byte[size]);
        var result = await ZeroCheck.ReadAsync(stream, size, mode, 512, default);
        Assert.InRange(result.Bytes, estimate.Min, estimate.Max);
    }
}
