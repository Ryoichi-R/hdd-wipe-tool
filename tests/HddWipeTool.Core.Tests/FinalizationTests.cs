using Xunit;

namespace HddWipeTool;

public class FinalizationTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Now;
    private static readonly Job Done = new(Guid.NewGuid(), Now, "HDD", "example", Method.Quick,
        "G:", CheckMode.None, false, [new Stage("test", Now, Now, 0)], "工程完了・残存未検証", Now);

    [Fact]
    public async Task PowerRequiresAllSuccessAndConsent()
    {
        int calls = 0, ticks = 0;
        Task Run(Job job, bool ask = true, bool saved = true) => Finalization.Countdown(job, ask, saved,
            second => { ticks++; return Task.CompletedTask; }, () => calls++, default);
        await Run(Done, false);
        await Run(Done, true, false);
        await Run(Done with { End = null });
        await Run(Done with { Practice = true });
        await Run(Done with { Status = "中断" });
        await Run(Done with { Stages = [new Stage("test", Now, Now, 1)] });
        await Run(Done with { Method = Method.Article });
        Assert.Equal(0, ticks);
        await Run(Done);
        Assert.Equal(60, ticks);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task LastSecondCancel()
    {
        using var source = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Finalization.Countdown(Done, true, true,
            n => { if (n == 1) source.Cancel(); return Task.CompletedTask; }, () => Assert.Fail(), source.Token));
    }

    [Fact]
    public void RequireWholeDiskMatch()
    {
        var result = new CheckResult("全領域一致", VhdTrial.Capacity, []);
        var job = Done with { Method = Method.Disk, Status = "VHD工程完了", Verification = result, Mode = CheckMode.All };
        Assert.True(Finalization.CanInitialize(job));
        Assert.False(Finalization.CanInitialize(job with { Verification = result with { Bytes = 512 } }));
        Assert.False(Finalization.CanInitialize(job with { Verification = result with { Status = "不一致" } }));
        Assert.False(Finalization.CanInitialize(job with { Mode = CheckMode.Sample }));
        Assert.False(Finalization.CanInitialize(job with { Status = "中断" }));
    }

    [Fact]
    public async Task MeasureRead()
    {
        Transfer? last = null;
        await ZeroCheck.ReadAsync(new MemoryStream(new byte[512]), 512, CheckMode.All, 512, default, p => last = p);
        Assert.Equal(1, last!.Fraction);
        Assert.Equal("検証読取", last.Stage);
        Assert.Null((last with { Speed = null }).Remaining);
    }
}
