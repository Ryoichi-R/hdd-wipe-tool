using System.Text.Json;
using System.Security.Cryptography;
using Xunit;

namespace HddWipeTool;

public sealed class SafetyTests
{
    private readonly string root = Path.Combine(AppContext.BaseDirectory, "testlogs", Guid.NewGuid().ToString("N"));
    private static readonly Drive Disk = new(4, "test", "SerialABC", "KeyABC", 1024, "SATA", "HDD", "", []);

    [Fact]
    public void ProtectionSurvivesRestartAndChangeOfNumber()
    {
        string path = Path.Combine(root, "list.json");
        var list = ProtectionList.Read(path);
        var stale = ProtectionList.Read(path);
        Assert.False(list.Contains(Disk));
        list.Set(Disk, true);
        Assert.Throws<IOException>(() => stale.Set(Disk, false));
        var other = Disk with { Number = 11, Serial = " serialabc ", Key = "KEYabc" };
        var reopened = ProtectionList.Read(path);
        Assert.True(reopened.Contains(other));
        Assert.False(reopened.Contains(Disk with { Serial = "OTHER" }));
        Assert.Throws<InvalidDataException>(() => reopened.Set(Disk with { Key = "" }, false));
        reopened.Set(other, false);
        Assert.False(ProtectionList.Read(path).Contains(Disk));
    }

    [Fact]
    public void OldListAndCorruptList()
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "list.json");
        var old = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { Disk.Key, Disk.Serial })));
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { old }));
        Assert.True(ProtectionList.Read(path).Contains(Disk));
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { old, old }));
        Assert.Throws<InvalidDataException>(() => ProtectionList.Read(path));
        File.WriteAllText(path, "[null]");
        Assert.Throws<InvalidDataException>(() => ProtectionList.Read(path));
        File.WriteAllText(path, "[");
        Assert.Throws<JsonException>(() => ProtectionList.Read(path));
    }

    [Fact]
    public void RejectFalsePartialChecksAndInvalidRounds()
    {
        Assert.True(VhdTrial.ValidPasses(Method.Strong, 7));
        Assert.False(VhdTrial.ValidPasses(Method.Strong, 8));
        Assert.False(VhdTrial.ValidPasses(Method.Zero, 2));
        const long block = 1048576;
        var good = new CheckResult("検査した範囲で一致", 3 * block, [0, 256 * block, 511 * block]);
        string Check(CheckResult result, CheckMode mode = CheckMode.Edges) =>
            VhdTrial.Evaluate(Method.Disk, false, false, result, mode);
        Assert.Contains("完了", Check(good));
        Assert.Contains("不合格", Check(good with { Bytes = block }));
        Assert.Contains("不合格", Check(good with { Positions = [0, 0, 0] }));
        var sample = good with { Bytes = 64 * block, Positions = Enumerable.Range(0, 64).Select(i => block * i).ToArray() };
        Assert.Contains("完了", Check(sample, CheckMode.Sample));
        sample.Positions[1] = 0;
        Assert.Contains("不合格", Check(sample, CheckMode.Sample));
        sample.Positions[1] = VhdTrial.Capacity;
        Assert.Contains("不合格", Check(sample, CheckMode.Sample));
    }

    [Fact]
    public void RecoveryAndBusyState()
    {
        var journal = new Journal(root);
        Assert.False(journal.IsBusy());
        var time = DateTimeOffset.Now;
        var job = new Job(Guid.NewGuid(), time, "新規試験VHD", "", Method.Article, "X", CheckMode.None, false,
            [new Stage("a", time, time, 0), new Stage("b", time)]);
        using (journal.Lock())
        {
            Assert.True(new Journal(root).IsBusy());
            journal.Save(job);
        }
        Assert.False(journal.IsBusy());
        var previous = Assert.Single(journal.Load());
        Assert.Contains("最後に完了した工程 1", previous.Recovery);
        Assert.Contains("結果不明の工程 2", previous.Details);
        Assert.Contains(job.Id.ToString("N"), previous.Recovery);
        Assert.Contains("結果不明の工程 2", (previous with { End = time }).Recovery);
        Assert.Contains("完了記録なし", (previous with { Stages = [] }).Recovery);
    }

    [Fact]
    public async Task FailedReadIsNotRecordedAsVerified()
    {
        var result = await ZeroCheck.ReadAsync(new MemoryStream(new byte[1048576 + 10]), 2097152, CheckMode.Edges, 512, default);
        Assert.Equal("読み取りエラー", result.Status);
        Assert.Equal(1048576, result.Bytes);
        Assert.Equal(0L, Assert.Single(result.Positions));
    }

    [Fact]
    public async Task CancelOnFirstBlock()
    {
        using var cts = new CancellationTokenSource();
        var result = await ZeroCheck.ReadAsync(new MemoryStream(new byte[3145728]), 3145728, CheckMode.Edges, 512,
            cts.Token, point => { Assert.Equal(1048576, point.Bytes); cts.Cancel(); });
        Assert.Equal("中断", result.Status);
        Assert.Equal(1048576, result.Bytes);
        Assert.Single(result.Positions);
    }
}
