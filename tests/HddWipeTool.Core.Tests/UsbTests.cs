using Xunit;
namespace HddWipeTool;

public class UsbTests
{
    private readonly Drive usb = new(9, "sample", "one", "key", 10000, "USB", "不明", "",
        [new(512, 8192, "X", "MBR:123:1:512", "Basic", "FAT32")], null, "MBR");

    [Fact]
    public void Match()
    {
        Assert.EndsWith("一致", UsbCheck.Compare(usb, [usb with { Parts = [.. usb.Parts] }], false));
        Assert.Contains("保護", UsbCheck.Compare(usb, [usb], true));
        Assert.Contains("重複", UsbCheck.Compare(usb, [usb, usb with { Number = 8 }], false));
        Assert.Contains("切断", UsbCheck.Compare(usb, [], false));
    }

    [Fact]
    public void Changes()
    {
        foreach (var other in new[] { usb with { Serial = "two" }, usb with { Key = "new" },
            usb with { Number = 5 }, usb with { Style = "GPT" }, usb with { Block = "system" },
            usb with { Parts = [usb.Parts[0] with { Id = "MBR:456:1:512" }] },
            usb with { Parts = [usb.Parts[0] with { Letter = "Y" }] },
            usb with { Parts = [usb.Parts[0] with { FileSystem = "NTFS" }] } })
            Assert.DoesNotContain("一致", UsbCheck.Compare(usb, [other], false));
    }

    [Fact]
    public void Unknown()
    {
        var unknown = usb with { Parts = [usb.Parts[0] with { Id = "" }] };
        Assert.Contains("不足", UsbCheck.Compare(unknown, [unknown], false));
    }
}
