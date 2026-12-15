using Xunit;
namespace HddWipeTool;

public class VhdTrialTests
{
    [Theory]
    [InlineData(Method.Strong)]
    [InlineData(Method.Zero)]
    public void BothMarkersRequired(Method method)
    {
        Assert.Contains("試験合格", VhdTrial.Evaluate(method, false, false, null));
        Assert.Contains("不合格", VhdTrial.Evaluate(method, true, false, null));
        Assert.Contains("不合格", VhdTrial.Evaluate(method, false, true, null));
    }

    [Theory]
    [InlineData(Method.Legacy)]
    [InlineData((Method)999)]
    public void FailClosed(Method method)
    {
        Assert.False(VhdTrial.Allowed(method));
        Assert.Throws<ArgumentOutOfRangeException>(() => VhdTrial.Evaluate(method, false, false, null));
    }

    [Fact]
    public void MarkerCriteria()
    {
        Assert.Contains("不合格", VhdTrial.Evaluate(Method.Quick, false, false, null));
        Assert.Contains("試験合格", VhdTrial.Evaluate(Method.Quick, false, true, null));
        Assert.Contains("試験合格", VhdTrial.Evaluate(Method.Article, true, false, null));
        Assert.Contains("不合格", VhdTrial.Evaluate(Method.Article, false, true, null));
    }

    [Fact]
    public void RequireFullReadBeforeReinitialization()
    {
        foreach (var mode in Enum.GetValues<CheckMode>())
        {
            Assert.True(VhdTrial.ValidCheck(Method.Disk, FinalLayout.Raw, mode));
            Assert.Equal(mode == CheckMode.All, VhdTrial.ValidCheck(Method.Disk, FinalLayout.Ntfs, mode));
            Assert.Equal(mode == CheckMode.All, VhdTrial.ValidCheck(Method.Disk, FinalLayout.ExFat, mode));
            Assert.False(VhdTrial.ValidCheck(Method.Zero, FinalLayout.Ntfs, mode));
        }
        Assert.Contains("全領域未検証", VhdTrial.Evaluate(Method.Disk, false, false, null, CheckMode.None));
        Assert.Contains("不合格", VhdTrial.Evaluate(Method.Disk, false, false, null, CheckMode.Sample));
    }

    [Fact]
    public void WholeDiskRequiresCompleteRead()
    {
        var good = new CheckResult("全領域一致", VhdTrial.Capacity, []);
        Assert.Contains("試験合格", VhdTrial.Evaluate(Method.Disk, false, false, good));
        Assert.Contains("不合格", VhdTrial.Evaluate(Method.Disk, true, false, good));
        Assert.Contains("不合格", VhdTrial.Evaluate(Method.Disk, false, false, good with { Bytes = 512 }));
        Assert.Contains("不合格", VhdTrial.Evaluate(Method.Disk, false, false, null));
    }
}
