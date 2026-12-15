namespace HddWipeTool;

public record Health(string State, int? Temperature, long? Hours, long? ReadErrors, long? WriteErrors)
{
    private static string Metric(long? value, string unit) => value is >= 0 ? $"{value:N0}{unit}" : "取得不能";
    public string Summary =>
        $"健康状態 {State switch { "Healthy" => "正常", "Warning" => "警告", "Unhealthy" => "異常", _ => "取得不能" }}" +
        $"　温度 {Metric(Temperature is > 0 ? Temperature : null, "℃")}　通電 {Metric(Hours, "時間")}\n" +
        $"訂正不能エラー　読み取り {Metric(ReadErrors, "件")}　書き込み {Metric(WriteErrors, "件")}" +
        "\n電源投入回数・代替済み／保留／回復不能セクタ数　取得不能（単位と機器対応を未確認）" +
        (State is "Unhealthy" or "Warning" ? "\n機器異常により処理が失敗する可能性があります。" : "");
}
