namespace HddWipeTool;

public record FormatSnapshot(string Id, string State, int? Percent, double? Seconds);
public record FormatProgress(FormatSnapshot Current, DateTimeOffset ChangedAt, DateTimeOffset? Estimate, bool Stalled)
{
    public static FormatProgress Update(FormatSnapshot snapshot, DateTimeOffset now, FormatProgress? previous)
    {
        if (snapshot.Percent is < 0 or > 100) snapshot = snapshot with { Percent = null };
        bool unchanged = previous != null && snapshot.Id == previous.Current.Id &&
            snapshot.State == previous.Current.State && snapshot.Percent == previous.Current.Percent &&
            snapshot.Seconds >= previous.Current.Seconds;
        var changed = unchanged ? previous!.ChangedAt : now;
        bool running = snapshot.State == "Running";
        bool stalled = running && snapshot.Percent != null && now - changed >= TimeSpan.FromMinutes(5);
        DateTimeOffset? eta = null;
        if (running && !stalled && snapshot.Percent is > 0 and < 100 && snapshot.Seconds is > 0 and < 31536000)
            eta = now.AddSeconds(snapshot.Seconds.Value * (100 - snapshot.Percent.Value) / snapshot.Percent.Value);
        return new(snapshot, changed, eta, stalled);
    }

    private string Elapsed => Current.Seconds is >= 0 and < 31536000
        ? TimeSpan.FromSeconds(Current.Seconds.Value).ToString(Current.Seconds >= 86400 ? @"d\.hh\:mm\:ss" : @"hh\:mm\:ss")
        : "不明";

    public string Summary =>
        $"{(Current.State == "Running" ? "実行中" : Current.State)}   {Current.Percent?.ToString() ?? "不明"} %   " +
        $"経過 {Elapsed}   " +
        $"終了目安 {Estimate?.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss") ?? "算出不可"}" +
        (Stalled ? $"　{ChangedAt:HH:mm:ss}から進捗率に変化なし" : "");
}

