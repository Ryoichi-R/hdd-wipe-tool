#requires -Version 7.6
[CmdletBinding(SupportsShouldProcess)]
param([switch]$RunNewVhd)
$ErrorActionPreference = 'Stop'
if (!$RunNewVhd -or !$PSCmdlet.ShouldProcess('New fixed 512 MiB VHD only', 'Cancel after first write and detach')) { return }
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$bin = Join-Path $root 'src/HddWipeTool.Windows/bin/Release/net10.0-windows'
$core = Join-Path $bin 'HddWipeTool.Core.dll'
Add-Type -Path $core
Add-Type -Path (Join-Path $bin 'HddWipeTool.Windows.dll')
Add-Type -TypeDefinition @"
using System;
using System.Threading;


public sealed class FirstWrite<T> {
    public CancellationTokenSource Stop = new CancellationTokenSource();
    public T First;
    public int Calls;
    public Action<T> Callback => point => {
        Calls++;
        First ??= point;
        Stop.Cancel();
    };
}
"@
$probe = [FirstWrite[HddWipeTool.Transfer]]::new()
$journal = [HddWipeTool.Journal]::Desktop
$journal.RequireReady()
$audit = Join-Path $root 'artifacts'
[IO.Directory]::CreateDirectory($audit) | Out-Null
$log = Join-Path $audit ('cancel-' + [guid]::NewGuid().ToString('N') + '.txt')
try {
    $j = [HddWipeTool.NewVhdTrial]::RunChecked('Zero', [Action[string]][Console]::WriteLine, $probe.Stop.Token, 'Raw', $probe.Callback, 'None').GetAwaiter().GetResult()
    $saved = $journal.Load().Where({ $_.Id -eq $j.Id }, "First")[0]
    $dir = Join-Path $env:LOCALAPPDATA ('HddWipeTool/artifacts/vhd-' + $j.Id.ToString('N'))
    $image = Get-DiskImage -ImagePath (Join-Path $dir 'test.vhd')
    $j.Details | Set-Content $log
    "callbacks=$($probe.Calls) bytes=$($probe.First.Bytes) total=$($probe.First.Total) attached=$($image.Attached)" | Add-Content $log
    if ($image.Attached -ne $false -or $probe.Calls -ne 1 -or $probe.First.Bytes -ne 1MB -or
        $probe.First.Bytes -ge $probe.First.Total -or $saved.Id -ne $j.Id -or $saved.Status -ne '中断' -or
        !$saved.End -or $saved.Stages.Count -ne 1 -or $null -ne $saved.Stages[0].Code -or
        $saved.Verification -or (Get-ChildItem -LiteralPath $dir -Filter 'command-*.log')) { throw 'unexpected result' }
    'PASS' | Add-Content $log
} catch { $_.Exception.GetBaseException().Message | Add-Content $log; exit 1 }
