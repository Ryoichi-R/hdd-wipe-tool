using Xunit;

namespace HddWipeTool;

public class AcceptanceTests
{
    private readonly string dir = Path.Combine(AppContext.BaseDirectory, "testlogs", Guid.NewGuid().ToString("N"));

    [Fact]
    public void CommandChunks()
    {
        var parser = new CommandProgress();
        Assert.Null(parser.Feed("0x0"));
        Assert.Contains("1/3", parser.Feed("0 に書き込み中\r\n")!.Value.Message);
        Assert.Contains("2/3", parser.Feed("0xFF に書き込み中")!.Value.Message);
        Assert.Contains("3/3", parser.Feed("乱数 に書き込み中")!.Value.Message);
        Assert.Null(parser.Feed("不明"));
        Assert.Null(parser.Feed("110 %"));
        Assert.Equal(0.65, parser.Feed(" 65 % 完了")!.Value.Fraction);
        Assert.Equal(1, parser.Feed("100%")!.Value.Fraction);
    }

    [Fact]
    public void ScanCountsSubfoldersAndTrash()
    {
        var root = Directory.CreateDirectory(dir);
        var top = root.CreateSubdirectory("large");
        File.WriteAllBytes(Path.Combine(top.CreateSubdirectory("inner").FullName, "a.bin"), new byte[2048]);
        File.WriteAllText(Path.Combine(root.CreateSubdirectory("$Recycle.Bin").FullName, "deleted.txt"), "test");
        File.WriteAllText(Path.Combine(dir, "root.txt"), "file");
        var text = Inspection.Scan(root, default);
        Assert.Contains("ファイル 3 件、フォルダー 3 件", text);
        Assert.Contains("ごみ箱 データあり", text);
        Assert.Contains("large", text);
        Assert.Contains("最新", text);
        Assert.Contains("未確認（リンク・読取不可）1 件", Inspection.Scan(new DirectoryInfo(Path.Combine(dir, "missing")), default));
        Assert.Throws<OperationCanceledException>(() => Inspection.Scan(root, new CancellationToken(true)));
    }

    [Fact]
    public void MissingAndDelayedProgress()
    {
        var now = DateTimeOffset.Now;
        var current = new FormatSnapshot("one", "Running", 50, 86400);
        var first = FormatProgress.Update(current, now, null);
        Assert.Contains("1.00:00:00", first.Summary);
        Assert.Contains(now.AddDays(1).ToString("yyyy/MM/dd"), first.Summary);
        Assert.Contains("変化なし", FormatProgress.Update(current, now.AddMinutes(6), first).Summary);
        Assert.Contains("経過 不明", FormatProgress.Update(current with { Seconds = null }, now, null).Summary);
        Assert.Contains("算出不可", FormatProgress.Update(current with { Percent = 110 }, now, null).Summary);
    }

    [Fact]
    public void InvalidPlansAndInputs()
    {
        var req = new Practice().Create(Method.Quick, CheckMode.None);
        var disk = req.Approval.Device;
        Assert.Contains("Disk 99", disk.ToString());
        Assert.Throws<InvalidOperationException>(() => (req with { Label = "OTHER" }).Steps());
        Assert.Throws<InvalidOperationException>(() => (req with { Verification = CheckMode.Sample }).Steps());
        Assert.Throws<ArgumentOutOfRangeException>(() => Guidance.For((Goal)77, "HDD"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReadEstimate.Bytes(512, (CheckMode)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => Simulation.Create(disk, "Z", (Method)95, 1, "SAFE"));
        Assert.Throws<ArgumentException>(() => MarkerCheck.Scan(Stream.Null, 10, [1], default));
        Assert.Contains("不足", UsbCheck.Compare(disk, [], false));
    }

    [Fact]
    public async Task InterruptedHistoryBlocksNewJobs()
    {
        var journal = new Journal(dir);
        var target = new Practice();
        var req = target.Create(Method.Article, CheckMode.None);
        journal.Save(new Job(Guid.NewGuid(), DateTimeOffset.Now, "example", "test", Method.Quick, "Z:", CheckMode.None, false, []));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Jobs.RunAsync(req, target, journal, _ => Assert.Fail(), default));
        Assert.Null(Assert.Single(journal.Load()).End);
    }

    [Fact]
    public async Task RecordUnknownAfterFailure()
    {
        var journal = new Journal(dir);
        var target = new Practice();
        await Assert.ThrowsAsync<IOException>(() => Jobs.RunAsync(target.Create(Method.Quick, CheckMode.None), target, journal,
            j => { if (j.End == null && j.Stages.Length > 0) throw new IOException(); }, default));
        var job = Assert.Single(journal.Load());
        Assert.Equal("異常終了・結果不明", job.Status);
        Assert.Null(job.Stages[0].Code);
    }
}
