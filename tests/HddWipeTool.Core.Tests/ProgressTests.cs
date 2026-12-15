using Xunit;
namespace HddWipeTool;

public class ProgressTests
{
    private readonly DateTimeOffset now = new(2026, 12, 12, 23, 59, 0, TimeSpan.FromHours(9));
    private readonly FormatSnapshot job = new("test", "Running", 25, 100);

    [Fact]
    public void Midnight()
    {
        var progress = FormatProgress.Update(job, now, null);
        Assert.Equal(now.AddMinutes(5), progress.Estimate);
        var stalled = FormatProgress.Update(job with { Seconds = 400 }, now.AddMinutes(5), progress);
        Assert.True(stalled.Stalled);
        Assert.Null(stalled.Estimate);
        Assert.False(FormatProgress.Update(job with { Percent = 26 }, now.AddMinutes(6), stalled).Stalled);
        Assert.False(FormatProgress.Update(job with { Id = "other" }, now.AddMinutes(6), stalled).Stalled);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(101)]
    public void Unknown(int? percent) => Assert.Null(FormatProgress.Update(job with { Percent = percent }, now, null).Estimate);
}
