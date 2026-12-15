namespace HddWipeTool;

using Xunit;

public class JobTests
{
    private readonly Journal journal = new(Path.Combine(AppContext.BaseDirectory, "testlogs", Guid.NewGuid().ToString("N")));

    private sealed class Fake(Drive disk) : IJobTarget
    {
        public bool Practice { get; init; } = true;
        public int Code { get; init; }
        public int Calls { get; private set; }
        public Task<Drive> InspectAsync(CancellationToken token) =>
            Task.FromResult(Calls == 0 ? disk : disk with { Serial = "changed" });
        public Task<int> ExecuteAsync(Request request, int index, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(Code);
        }
        public Task<CheckResult> VerifyAsync(CheckMode mode, long size, CancellationToken token) => throw new InvalidOperationException();
    }

    [Theory]
    [InlineData(0, "構成変更・中止")]
    [InlineData(1, "工程失敗")]
    public async Task Stops(int code, string expected)
    {
        var req = new Practice().Create(Method.Article, CheckMode.None);
        var target = new Fake(req.Approval.Device) { Code = code };
        await Jobs.RunAsync(req, target, journal, _ => { }, default);
        Assert.Equal(1, target.Calls);
        var saved = Assert.Single(journal.Load());
        Assert.Equal(expected, saved.Status);
        Assert.Equal(code, saved.Stages[0].Code);
    }

    [Fact]
    public async Task RefuseReal()
    {
        var req = new Practice().Create(Method.Disk, CheckMode.All);
        var target = new Fake(req.Approval.Device) { Practice = false };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Jobs.RunAsync(req, target, journal, _ => { }, default));
        Assert.Equal(0, target.Calls);
    }

    [Fact]
    public async Task Abort()
    {
        var target = new Practice();
        using var stop = new CancellationTokenSource();
        var result = await Jobs.RunAsync(target.Create(Method.Article, CheckMode.None), target, journal,
            job => { if (job.Stages.Length > 0) stop.Cancel(); }, stop.Token);
        Assert.Equal("中断", result.Status);
        Assert.Null(result.Stages[0].Code);
    }

    [Fact]
    public async Task Full()
    {
        var target = new Practice();
        var result = await Jobs.RunAsync(target.Create(Method.Disk, CheckMode.All), target, journal, _ => { }, default);
        Assert.Equal("練習完了", result.Status);
        Assert.Equal(4194304, result.Verification!.Bytes);
        string html = (result with { Device = "<script>DEMO-99" }).Html();
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("DEMO-99", html);
        Assert.Contains("練習", html);
        journal.Save(result with { End = null });
        Assert.Contains("未終了", Assert.Single(journal.Load()).Display);
    }

    [Fact]
    public void Exclusive()
    {
        using var lease = journal.Lock();
        Assert.Throws<IOException>(() => { journal.Lock(); });
    }
}
