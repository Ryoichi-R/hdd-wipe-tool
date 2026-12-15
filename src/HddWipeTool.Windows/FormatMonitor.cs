using System.Diagnostics;
using System.Text.Json;

namespace HddWipeTool;

public static class FormatMonitor
{
    public static Task<FormatSnapshot[]> Read(CancellationToken token) => Read(Commands.Run, token);

    internal static async Task<FormatSnapshot[]> Read(Func<ProcessStartInfo, CancellationToken, Task<CommandResult>> run, CancellationToken token)
    {
        const string query = """
            $ErrorActionPreference='Stop'
            $list=@(Get-StorageJob | Where-Object Name -eq 'Format Volume' | ForEach-Object {
                [pscustomobject]@{
                    Id=[string]$_.ObjectId
                    State=[string]$_.JobState
                    Percent=$_.PercentComplete
                    Seconds=if($null -ne $_.ElapsedTime){$_.ElapsedTime.TotalSeconds}else{$null}
                }
            })
            ConvertTo-Json -InputObject $list -Compress
            """;
        var start = Commands.PowerShell(query, AppContext.BaseDirectory);
        token.ThrowIfCancellationRequested();
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromSeconds(20));
        CommandResult result;
        try { result = await run(start, timer.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException("取得タイムアウト"); }
        if (result.Code != 0) throw new IOException("ストレージ情報を取得できません。");
        return JsonSerializer.Deserialize<FormatSnapshot[]>(result.Output) ?? throw new InvalidDataException();
    }
}
