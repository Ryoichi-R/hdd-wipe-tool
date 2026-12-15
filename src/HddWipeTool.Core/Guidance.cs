namespace HddWipeTool;

public enum Goal { Reuse, Volume, Transfer, Dispose, Article, Custom }

public record Guidance(Method? Suggested, CheckMode Check, string Note)
{
    public static Guidance For(Goal goal, string media)
    {
        if (goal == Goal.Custom) return new(null, CheckMode.None, "範囲と方式を指定してください。");
        if (media != "HDD") return new(null, CheckMode.None,
            "SSD・媒体不明の場合は自動提案を停止します。メーカーの消去機能と対応媒体を確認してください。");
        return goal switch
        {
            Goal.Reuse => new(Method.Quick, CheckMode.None, "簡易初期化。復元可能なデータが残るため譲渡には使えません。"),
            Goal.Volume => new(Method.Zero, CheckMode.None, "対象ボリュームを選択してください。ほかの区画は保持します。"),
            Goal.Transfer => new(Method.Disk, CheckMode.All, "全領域を照合します。再初期化は別途必要です。"),
            Goal.Dispose => new(Method.Disk, CheckMode.All, "未割り当てのまま終了。故障時や高い機密性が必要な場合は専門業者に相談してください。"),
            Goal.Article => new(Method.Article, CheckMode.None, "空き領域を処理します。メタデータの消去は保証できません。"),
            _ => throw new ArgumentOutOfRangeException(nameof(goal))
        };
    }
}

public static class ReadEstimate
{
    public static (long Min, long Max) Bytes(long size, CheckMode mode)
    {
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        const int block = 1024 * 1024;
        long total = (size - 1) / block + 1;
        long tail = (size - 1) % block + 1;
        return mode switch
        {
            CheckMode.None => (0, 0),
            CheckMode.All => (size, size),
            CheckMode.Edges when total <= 3 => (size, size),
            CheckMode.Edges => (2 * block + tail, 2 * block + tail),
            CheckMode.Sample when total <= 64 => (size, size),
            CheckMode.Sample => (63 * block + tail, 64 * block),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }
}
