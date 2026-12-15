using System.Diagnostics;

namespace HddWipeTool;

public enum FinalLayout { Raw, Ntfs, ExFat }
public record Transfer(string Stage, long Bytes, long Total, double? Speed, DateTimeOffset At)
{
    public double Fraction => Total > 0 ? Math.Clamp((double)Bytes / Total, 0, 1) : 0;
    public TimeSpan? Remaining => Speed is > 0 && (Total - Bytes) / Speed.Value < 315360000
        ? TimeSpan.FromSeconds(Math.Max(0, Total - Bytes) / Speed.Value) : null;
}

public sealed class Meter(string stage, long total, Action<Transfer>? update)
{
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private long last;
    public void Report(long bytes)
    {
        if (update == null || (last != 0 && bytes != total && watch.ElapsedMilliseconds < 400)) return;
        var seconds = watch.Elapsed.TotalSeconds;
        update(new(stage, bytes, total, seconds > 0 && bytes > last ? (bytes - last) / seconds : null, DateTimeOffset.Now));
        watch.Restart();
        last = bytes;
    }
}

public static class Finalization
{
    public static async Task Countdown(Job job, bool requested, bool saved, Func<int, Task> tick,
        Action shutdown, CancellationToken token)
    {
        if (!CanShutdown(job, requested, saved)) return;
        for (int second = 60; second > 0; second--)
        {
            token.ThrowIfCancellationRequested();
            await tick(second);
        }
        token.ThrowIfCancellationRequested();
        shutdown();
    }

    public static bool CanInitialize(Job job) => job.Method == Method.Disk && job.End != null &&
        job.Stages.Length == 1 && job.Stages[0].Code == 0 && job.Mode == CheckMode.All &&
        job.Verification is { Status: "全領域一致", Bytes: VhdTrial.Capacity } && job.Status == "VHD工程完了";
    public static bool CanShutdown(Job job, bool requested, bool saved) =>
        requested && saved && !job.Practice && job.Mode == CheckMode.None && job.Verification == null && !string.IsNullOrWhiteSpace(job.Serial) && job.End != null && job.Method is Method.Quick or Method.Article &&
        job.Status == "工程完了・残存未検証" && job.Stages.Length == (job.Method == Method.Article ? 3 : 1) &&
        job.Stages.All(s => s.End != null && s.Code == 0);
}
