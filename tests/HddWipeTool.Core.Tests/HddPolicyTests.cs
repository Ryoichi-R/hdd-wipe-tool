using Xunit;

namespace HddWipeTool;

public class HddPolicyTests
{
    private const string PathId = @"\\?\Volume{00000000-1111-2222-3333-444444444444}\";
    private static readonly VolumeFacts Facts = new(PathId, "OLD", true, true, true, true);
    private static readonly Region Part = new(512, 4096, "H", "id", "Basic", "NTFS", Facts);
    private static readonly Drive Disk = new(3, "Example", "serial", "key", 8192, "SATA", "HDD", "",
        [Part], new Health("Healthy", null, null, null, null), "GPT");
    private static Request Approved()
    {
        var plan = Simulation.Create(Disk, "H", Method.Article, 1, "ERASED");
        return new(new Approval(Disk, plan, true, false, "ERASE H"), "H", Method.Article, 1, "ERASED", CheckMode.None);
    }

    [Fact]
    public void RejectMismatchedVolumeAndInvalidRanges()
    {
        Assert.NotEmpty(HddPolicy.Reason(Disk with { Parts = [Part with { Offset = 8000 }] }, "H", Method.Quick));
        Assert.NotEmpty(HddPolicy.Reason(Disk with { Parts = [Part with { Id = "" }] }, "H", Method.Quick));
        Assert.False(HddPolicy.Matches(Approved(), [Disk with { Number = 6, Serial = "other", Key = "other" }], false, false));
        Assert.False(HddPolicy.Matches(Approved(), [], false, false));
    }

    [Fact]
    public void BoundCommands()
    {
        foreach (var method in Enum.GetValues<Method>())
            Assert.False(HddPolicy.Released(method));
        Assert.Throws<InvalidOperationException>(() => HddPolicy.Commands(Approved()));
        Assert.Throws<ArgumentException>(() => HddPolicy.Bind("cipher /w:H:\\", "H", "H:\\"));
        Assert.Throws<ArgumentException>(() => HddPolicy.Bind("format H: /q /y", "H", PathId));
    }

    [Fact]
    public void ChangesAndProtection()
    {
        var request = Approved();
        var after = Disk with { Parts = [Part with { Facts = Facts with { Label = "ERASED" } }] };
        Assert.False(HddPolicy.Matches(request, [Disk], false, false));
        Assert.False(HddPolicy.Matches(request, [after], false, true));
        Assert.False(HddPolicy.Matches(request, [after], false, false));
        Assert.False(HddPolicy.Matches(request, [Disk], false, true));
        Assert.False(HddPolicy.Matches(request, [Disk], true, false));
        Assert.False(HddPolicy.Matches(request, [Disk, Disk], false, false));
        Assert.False(HddPolicy.Matches(request, [Disk with { Serial = "other" }], false, false));
        Assert.False(HddPolicy.Matches(request, [Disk with { Number = 5 }], false, false));
        Assert.False(HddPolicy.Matches(request, [Disk with { Parts = [Part with { Size = 1024 }] }], false, false));
    }

    [Fact]
    public void RejectUnsafeVolumes()
    {
        foreach (var facts in new VolumeFacts?[] { null, Facts with { Healthy = false }, Facts with { Writable = false },
            Facts with { Unlocked = false }, Facts with { Basic = false }, Facts with { Path = "H:" } })
            Assert.NotEmpty(HddPolicy.Reason(Disk with { Parts = [Part with { Facts = facts }] }, "H", Method.Quick));
        foreach (var drive in new[] { Disk with { Block = "システム" }, Disk with { Bus = "Spaces" }, Disk with { Media = "SSD" },
            Disk with { Key = "" }, Disk with { Parts = [] }, Disk with { Parts = [Part, Part] } })
            Assert.NotEmpty(HddPolicy.Reason(drive, "H", Method.Quick));
    }

    [Theory]
    [InlineData(Method.Strong)]
    [InlineData(Method.Zero)]
    [InlineData(Method.Disk)]
    [InlineData(Method.Legacy)]
    public void RejectOtherMethods(Method method)
    {
        Assert.False(HddPolicy.Released(method));
        Assert.NotEmpty(HddPolicy.Reason(Disk, "H", method));
    }
}
