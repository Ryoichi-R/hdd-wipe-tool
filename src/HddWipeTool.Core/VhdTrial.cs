namespace HddWipeTool;

public static class VhdTrial
{
    public const long Capacity = 512L * 1024 * 1024;
    public static bool Allowed(Method method) => method is Method.Quick or Method.Article or Method.Zero or Method.Strong or Method.Disk;

    public static bool ValidPasses(Method method, int count) =>
        Allowed(method) && (method == Method.Strong ? count is >= 1 and <= 7 : count == 1);

    private static bool ValidPartial(CheckResult? result, CheckMode mode)
    {
        const long block = 1024 * 1024;
        if (result is not { Status: "検査した範囲で一致", Positions: { } offsets } ||
            result.Bytes != offsets.Length * block) return false;
        return mode == CheckMode.Edges
            ? offsets.SequenceEqual(new[] { 0L, Capacity / 2, Capacity - block })
            : offsets.Length == 64 && offsets.Distinct().Count() == 64 &&
                offsets.All(p => p >= 0 && p < Capacity && p % block == 0);
    }

    public static bool ValidCheck(Method method, FinalLayout layout, CheckMode mode) =>
        Allowed(method) && Enum.IsDefined(layout) && Enum.IsDefined(mode) &&
        (method == Method.Disk ? layout == FinalLayout.Raw || mode == CheckMode.All :
            layout == FinalLayout.Raw && mode == CheckMode.None);

    public static string Evaluate(Method method, bool small, bool large, CheckResult? verification, CheckMode mode = CheckMode.All)
    {
        if (!Allowed(method)) throw new ArgumentOutOfRangeException(nameof(method));
        if (method == Method.Disk && mode != CheckMode.All)
        {
            if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            bool ok = mode == CheckMode.None ? verification == null :
                ValidPartial(verification, mode);
            string check = mode == CheckMode.None ? "ゼロ照合なし" : "部分照合";
            return $"VHD限定試験{(ok && !small && !large ? "完了" : "不合格")}　{check}　小マーカー{(small ? "検出" : "不検出")}・大マーカー{(large ? "検出" : "不検出")}（全領域未検証）";
        }
        bool passed = method switch
        {
            Method.Quick => large,
            Method.Zero or Method.Strong => !large && !small,
            Method.Article => !large,
            Method.Disk => !large && !small && verification is { Status: "全領域一致", Bytes: Capacity },
            _ => false
        };
        string note = method == Method.Quick ? "（簡易は大マーカー残存が期待値）" :
            method == Method.Article ? "（記事方式は大マーカーで判定）" : method == Method.Disk ? "（再初期化前に全領域ゼロ照合）" : "（大小両方で判定）";
        return $"VHD試験{(passed ? "合格" : "不合格")}　小マーカー{(small ? "検出" : "不検出")}・大マーカー{(large ? "検出" : "不検出")}{note}";
    }
}
