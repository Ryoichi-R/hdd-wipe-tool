namespace HddWipeTool;

public static class UsbCheck
{
    public static string Compare(Drive before, Drive[] current, bool protectedByUser)
    {
        if (before.Bus != "USB" || before.Number < 0 || before.Size <= 0 ||
            string.IsNullOrWhiteSpace(before.Serial) || string.IsNullOrWhiteSpace(before.Key))
            return "USBの識別情報不足";
        if (protectedByUser || before.Block != "") return "保護中または対象外";
        var candidates = current.Where(x => x.Key == before.Key || x.Serial == before.Serial || x.Number == before.Number).ToArray();
        if (candidates.Length != 1) return "切断または識別情報の重複";
        var now = candidates[0];
        if (now.Block != "") return "対象外　" + now.Block;
        if (!before.SameDevice(now)) return "機器・領域構成に変更あり";
        if (now.Parts.Length == 0 || now.Parts.Any(p => string.IsNullOrWhiteSpace(p.Id)) ||
            now.Parts.Select(p => p.Id).Distinct().Count() != now.Parts.Length)
            return "領域の識別情報不足";
        if (now.Parts.Any(p => p.Letter != "" && p.FileSystem == "")) return "ファイルシステム未確認";
        _ = now.Layout().ToArray();
        return "USBの識別情報と領域構成が一致";
    }
}
