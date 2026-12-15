using Xunit;

namespace HddWipeTool;

public class RecoveryTests
{
    private readonly string directory = Path.Combine(AppContext.BaseDirectory, "testlogs", Guid.NewGuid().ToString("N"));
    private Journal Open() => new(directory);
    private static Job Create(string status) => new(Guid.NewGuid(), DateTimeOffset.Now, "sample", "demo",
        Method.Quick, "Z:", CheckMode.None, false, [new("test", DateTimeOffset.Now, DateTimeOffset.Now, 0)],
        status, DateTimeOffset.Now);

    [Theory]
    [InlineData("異常終了・結果不明")]
    [InlineData("中断")]
    [InlineData("切断未確認")]
    [InlineData("試験失敗")]
    [InlineData("進行中")]
    public async Task RestartRequiresBothChecks(string status)
    {
        var job = Create(status);
        Open().Save(job);
        var file = Path.Combine(directory, $"{job.Id:N}.json");
        var original = File.ReadAllBytes(file);
        var selected = Assert.Single(Open().Load());
        Assert.Throws<InvalidOperationException>(() => Open().ConfirmRecovery(selected, true, false));
        Assert.Throws<InvalidOperationException>(() => Open().ConfirmRecovery(selected, false, true));
        var fake = new Practice();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Jobs.RunAsync(fake.Create(Method.Quick, CheckMode.None),
            fake, Open(), _ => Assert.Fail(), default));
        using (Open().Lock()) Assert.Throws<IOException>(() => Open().ConfirmRecovery(selected, true, true));
        Open().ConfirmRecovery(selected, true, true);
        Open().RequireReady();
        Assert.NotNull(Assert.Single(Open().Load()).RecoveredAt);
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Throws<InvalidOperationException>(() => Open().ConfirmRecovery(selected, true, true));
        File.AppendAllText(file, " ");
        Assert.Throws<InvalidDataException>(() => Open().RequireReady());
    }

    [Fact]
    public void DamageBlocksRecovery()
    {
        Open().Save(Create("中断") with { End = null });
        var job = Assert.Single(Open().Load());
        File.WriteAllText(Path.Combine(directory, "broken.json"), "{}");
        Assert.Throws<InvalidDataException>(() => Open().RequireReady());
        Assert.Throws<InvalidDataException>(() => Open().ConfirmRecovery(job, true, true));
    }

    [Fact]
    public void CompletedAndUncertain()
    {
        var job = Create("VHD工程完了");
        Open().Save(job);
        Open().RequireReady();
        Open().Save(job with { ResultKnown = false });
        Assert.Throws<InvalidOperationException>(() => Open().RequireReady());
        Open().Save(job with { End = null });
        var selected = Assert.Single(Open().Load());
        Assert.True(selected.NeedsRecovery);
        Open().ConfirmRecovery(selected, true, true);
        Open().RequireReady();
    }
    private sealed class FaultTarget(Drive disk, bool cancel) : IJobTarget, IIsolatedVhd
    {
        public bool Practice => false;
        public string DescribeStage(string command) => "synthetic";
        public Task<Drive> InspectAsync(CancellationToken token) => Task.FromResult(disk);
        public Task<int> ExecuteAsync(Request request, int index, CancellationToken token)
        {
            if (cancel) throw new OperationCanceledException();
            throw new IOException();
        }
        public Task<CheckResult> VerifyAsync(CheckMode mode, long size, CancellationToken token) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StageInterruptionSurvivesRestart(bool cancel)
    {
        var request = new Practice().Create(Method.Quick, CheckMode.None);
        var target = new FaultTarget(request.Approval.Device, cancel);
        var task = Jobs.RunAsync(request, target, Open(), _ => { }, default);
        if (cancel) Assert.Equal("中断", (await task).Status);
        else await Assert.ThrowsAsync<IOException>(() => task);
        var saved = Assert.Single(Open().Load());
        Assert.NotNull(saved.End);
        Assert.False(saved.ResultKnown);
        Assert.Null(saved.Stages.Single().End);
        Assert.Throws<InvalidOperationException>(() => Open().RequireReady());
    }

    [Fact]
    public void StaleOrDamagedReceiptCannotUnlock()
    {
        var job = Create("中断");
        Open().Save(job);
        var stale = Assert.Single(Open().Load());
        Open().Save(job with { Status = "異常終了・結果不明" });
        Assert.Throws<InvalidOperationException>(() => Open().ConfirmRecovery(stale, true, true));
        File.WriteAllText(Path.Combine(directory, "missing.json.recovery"), "{}");
        Assert.Throws<InvalidDataException>(() => Open().RequireReady());
    }

    [Fact]
    public void LockedFileCannotUnlock()
    {
        var job = Create("中断");
        Open().Save(job);
        var selected = Assert.Single(Open().Load());
        using var locked = File.Open(Path.Combine(directory, $"{job.Id:N}.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Throws<IOException>(() => Open().ConfirmRecovery(selected, true, true));
        Assert.Throws<IOException>(() => Open().RequireReady());
    }
    [Fact]
    public void MissingAndMalformedHistory()
    {
        Assert.Empty(Open().Load());
        Assert.Empty(new Journal(Path.Combine(directory, "nested")).Load());
        Assert.NotNull(Journal.Desktop);
        Open().Save(Create("中断") with { Scope = "" });
        Assert.Throws<InvalidDataException>(() => Open().RequireReady());
    }

    [Fact]
    public void InterruptedSaveBlocksEvenWithCompletedHistory()
    {
        Open().Save(Create("VHD工程完了"));
        File.WriteAllText(Path.Combine(directory, "next.json.new"), "{");
        Assert.Throws<InvalidDataException>(() => Open().RequireReady());
    }
}
