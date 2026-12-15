using Xunit;
namespace HddWipeTool;

public class HealthTests
{
    [Fact]
    public void MissingIsNotZero()
    {
        var report = new Health("Unknown", null, 0, 0, null).Summary;
        Assert.Contains("健康状態 取得不能", report);
        Assert.Contains("読み取り 0件", report);
        Assert.Contains("書き込み 取得不能", report);
        Assert.DoesNotContain("正常", report);
    }

    [Fact]
    public void Warn()
    {
        var report = new Health("Warning", 34, null, null, null).Summary;
        Assert.Contains("34℃", report);
        Assert.Contains("失敗", report);
    }
}
