using System.Net;
using System.Text.Json;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HddWipeTool.Windows")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HddWipeTool.Core.Tests")]
namespace HddWipeTool;

internal interface IStageDescription { string DescribeStage(string command); }
internal interface IIsolatedVhd : IStageDescription { }


public record Request(Approval Approval, string Letter, Method Method, int Count, string Label, CheckMode Verification)
{
    public string[] Steps()
    {
        var plan = Simulation.Create(Approval.Device, Letter, Method, Count, Label);
        if (plan != Approval.Plan || !Approval.Accepts(Approval.Device) ||
            !Enum.IsDefined(Verification) || (Method != Method.Disk && Verification != CheckMode.None))
            throw new InvalidOperationException("確認条件または検証設定が不正です");
        return Method == Method.Disk ? [plan.Commands] : plan.Commands.Split('\n');
    }
}

public record Stage(string Command, DateTimeOffset Start, DateTimeOffset? End = null, int? Code = null);
public record Job(Guid Id, DateTimeOffset Start, string Device, string Serial, Method Method, string Scope,
    CheckMode Mode, bool Practice, Stage[] Stages, string Status = "進行中", DateTimeOffset? End = null,
    CheckResult? Verification = null, bool? ResultKnown = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal string? Digest { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public DateTimeOffset? RecoveredAt { get; internal init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeedsRecovery => !Practice && RecoveredAt == null &&
        (End == null || ResultKnown == false || Stages.Any(s => s.End == null || s.Code != 0) ||
         Stages.Length == 0 || !(Status is "工程完了・残存未検証" or "VHD工程完了" ||
         Status.StartsWith("VHD試験合格　", StringComparison.Ordinal) ||
         Status.StartsWith("VHD限定試験完了　", StringComparison.Ordinal)));
    public string Display => $"{Start:yyyy/MM/dd HH:mm:ss}  {(Practice ? "練習" : Device == "新規試験VHD" ? "VHD試験" : "実処理")}  {Method}  {Scope}  {(End == null ? "未終了・結果不明" : Status)}{(RecoveredAt is { } time ? $"　復旧確認済み {time:g}" : NeedsRecovery ? "　要復旧確認" : "")}";
    public string Recovery
    {
        get
        {
            if (End != null && !NeedsRecovery) return "";
            int last = Array.FindLastIndex(Stages, s => s.End != null && s.Code == 0);
            int unknown = Array.FindIndex(Stages, s => s.End == null || s.Code == null);
            return (last < 0 ? "完了記録なし" : $"最後に完了した工程 {last + 1}") +
                (unknown < 0 ? "　最終結果は不明" : $"　結果不明の工程 {unknown + 1}") +
                (Device == "新規試験VHD" ? $"　切断状態を確認してください（vhd-{Id:N}）" : "");
        }
    }
    public string Details => $"{Display}\n{Device}  識別番号 非表示\n" +
        (End == null || NeedsRecovery ? Recovery + "\n" : "") +
        string.Join("\n", Stages.Select((s, i) => $"{i + 1}. {s.Start:HH:mm:ss}  {s.Command}  終了コード {s.Code?.ToString() ?? "結果不明"}")) +
        $"\n経過 {End - Start:g}  検証 {Mode}  {Verification?.Status ?? "未検証"}  {Verification?.Bytes ?? 0:N0} B\n" +
        (Verification is { Positions.Length: > 0 } sample ? $"検査位置 {sample.Positions.Length}件（バイト） {string.Join(", ", sample.Positions)}\n" : "") +
        "検査範囲外や機器内部の代替セクタは保証しません。";
    public string Html() => "<!doctype html><html lang=\"ja\"><meta charset=\"utf-8\"><title>作業記録</title>" +
        "<h1>個人用作業記録・消去証明書ではありません</h1><pre>" +
        WebUtility.HtmlEncode(Details.Replace(Serial.Length > 0 ? Serial : "\0", "***", StringComparison.OrdinalIgnoreCase)) + "</pre></html>";
}

public sealed class Journal(string directory)
{
    public static Journal Desktop => new(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "HddWipeTool", "logs"));

    public IDisposable Lock()
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory, "active.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public void Save(Job job)
    {
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, $"{job.Id:N}.json");
        var temp = destination + ".new";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, job);
            stream.Flush(true);
        }
        File.Move(temp, destination, true);
    }

    public bool IsBusy()
    {
        if (!File.Exists(Path.Combine(directory, "active.lock"))) return false;
        try { using var lease = Lock(); return false; }
        catch (IOException) { return true; }
    }

    private sealed record Receipt(Guid Id, string Digest, DateTimeOffset Time, bool Stopped, bool Inspected);

    private Job Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var document = JsonDocument.Parse(bytes);
        var root = document.RootElement;
        string[] required = ["Id", "Start", "Device", "Serial", "Scope", "Method", "Mode", "Practice", "Stages", "Status"];
        if (root.ValueKind != JsonValueKind.Object || required.Any(key => !root.TryGetProperty(key, out _)) ||
            root.EnumerateObject().GroupBy(x => x.Name).Any(g => g.Count() > 1))
            throw new InvalidDataException("履歴の必須項目が不正です。");
        var job = JsonSerializer.Deserialize<Job>(bytes) ?? throw new InvalidDataException();
        if (job.Id == Guid.Empty || Path.GetFileName(path) != $"{job.Id:N}.json" ||
            job.Start == default || job.End < job.Start || string.IsNullOrWhiteSpace(job.Device) ||
            job.Serial == null || string.IsNullOrWhiteSpace(job.Scope) || string.IsNullOrWhiteSpace(job.Status) ||
            !Enum.IsDefined(job.Method) || !Enum.IsDefined(job.Mode) || job.Stages == null ||
            job.Stages.Any(s => s == null || s.Start == default || s.Command == null || s.End < s.Start))
            throw new InvalidDataException("履歴の形式が不正です。");
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        job = job with { Digest = digest };
        try
        {
            var receipt = JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(path + ".recovery"));
            if (!job.NeedsRecovery || receipt is not { Stopped: true, Inspected: true } ||
                receipt.Id != job.Id || receipt.Digest != digest || receipt.Time == default)
                throw new InvalidDataException("復旧記録が一致しません。");
            return job with { RecoveredAt = receipt.Time };
        }
        catch (FileNotFoundException) { return job; }
    }

    public Job[] Load()
    {
        if (!Directory.Exists(directory))
        {
            try { _ = File.GetAttributes(directory); }
            catch (DirectoryNotFoundException) { return []; }
            catch (FileNotFoundException) { return []; }
        }
        var files = Directory.GetFiles(directory);
        if (files.Any(f => f.EndsWith(".new", StringComparison.OrdinalIgnoreCase) ||
            (f.EndsWith(".recovery", StringComparison.OrdinalIgnoreCase) && !files.Contains(f[..^9]))))
            throw new InvalidDataException("保存が完了していない履歴があります。");
        return files.Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .Select(Read).OrderByDescending(job => job.Start).ToArray();
    }

    public void RequireReady()
    {
        if (Load().Any(j => j.NeedsRecovery)) throw new InvalidOperationException("前回の処理結果が不明です。履歴を確認してください。");
    }

    public void ConfirmRecovery(Job selected, bool stopped, bool inspected)
    {
        using var lease = Lock();
        var job = Load().Single(j => j.Id == selected.Id);
        if (!stopped || !inspected || !job.NeedsRecovery || job.Digest != selected.Digest)
            throw new InvalidOperationException("作業停止と対象の状態を再確認してください。");
        var path = Path.Combine(directory, $"{job.Id:N}.json.recovery");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, new Receipt(job.Id, job.Digest!, DateTimeOffset.Now, stopped, inspected));
        stream.Flush(true);
    }
}

public interface IJobTarget
{
    bool Practice { get; }
    Task<Drive> InspectAsync(CancellationToken token);
    Task<int> ExecuteAsync(Request request, int index, CancellationToken token);
    Task<CheckResult> VerifyAsync(CheckMode mode, long size, CancellationToken token);
}

public static class Jobs
{
    public static async Task<Job> RunAsync(Request request, IJobTarget target, Journal journal,
        Action<Job> update, CancellationToken token)
    {
        if (!target.Practice && target is not IIsolatedVhd) throw new InvalidOperationException("VHD受入未完了");
        var steps = request.Steps();
        using var lease = journal.Lock();
        journal.RequireReady();
        var device = request.Approval.Device;
        var job = new Job(Guid.NewGuid(), DateTimeOffset.Now, device.Model, device.Serial, request.Method,
            request.Letter == "" ? $"Disk {device.Number}" : request.Letter + ":", request.Verification, target.Practice, []);
        void Record() { journal.Save(job); update(job); }
        Job Finish(string status)
        {
            job = job with { End = DateTimeOffset.Now, Status = status, ResultKnown = status is "練習完了" or "VHD工程完了" };
            Record();
            return job;
        }
        Record();
        try
        {
            for (int i = 0; i < steps.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var command = target is IStageDescription description ? description.DescribeStage(steps[i]) : steps[i];
                var stage = new Stage(command, DateTimeOffset.Now);
                job = job with { Stages = [.. job.Stages, stage] };
                Record();
                if (!request.Approval.Accepts(await target.InspectAsync(token))) return Finish("構成変更・中止");
                token.ThrowIfCancellationRequested();
                int code = await target.ExecuteAsync(request, i, token);
                job = job with { Stages = [.. job.Stages[..^1], stage with { End = DateTimeOffset.Now, Code = code }] };
                Record();
                token.ThrowIfCancellationRequested();
                if (code != 0) return Finish("工程失敗");
            }
            if (request.Verification != CheckMode.None)
            {
                var after = await target.InspectAsync(token);
                if (after.Parts.Length != 0 || !(device with { Parts = [] }).SameDevice(after))
                    return Finish("検証前の構成不一致");
                token.ThrowIfCancellationRequested();
                var result = await target.VerifyAsync(request.Verification, device.Size, token);
                job = job with { Verification = result };
                if (result.Status == "中断") return Finish("中断");
                if (request.Verification == CheckMode.All ? result.Status != "全領域一致" || result.Bytes != device.Size
                    : result.Status != "検査した範囲で一致" || result.Bytes <= 0 || result.Bytes > device.Size)
                    return Finish("検証失敗");
            }
            token.ThrowIfCancellationRequested();
            return Finish(target.Practice ? "練習完了" : "VHD工程完了");
        }
        catch (OperationCanceledException) { return Finish("中断"); }
        catch (Exception) { Finish("異常終了・結果不明"); throw; }
    }
}
