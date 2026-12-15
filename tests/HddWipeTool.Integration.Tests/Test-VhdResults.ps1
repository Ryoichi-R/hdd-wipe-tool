#requires -Version 7.6
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$FullHistory,
    [Parameter(Mandatory)][string]$AdditionalHistory
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$bin = Join-Path $root 'src/HddWipeTool.Windows/bin/Release/net10.0-windows'
Add-Type -Path (Join-Path $bin 'HddWipeTool.Core.dll')
Add-Type -Path (Join-Path $bin 'HddWipeTool.Windows.dll')

foreach ($method in 'Zero', 'Strong') {
    if ([HddWipeTool.HddPolicy]::Released($method)) { throw 'physical_write_enabled' }
    try {
        [HddWipeTool.VhdAcceptance]::RunAsync('invalid', 'H', $method, [Threading.CancellationToken]::None)
        throw 'existing_vhd_write_enabled'
    } catch {
        if ($_.Exception.GetBaseException().Message -notmatch '新規作成') { throw }
    }
}

function Read-TrialHistory([string]$Path, [int]$Count) {
    $folder = (Resolve-Path -LiteralPath $Path).Path
    $jobs = [HddWipeTool.Journal]::new($folder).Load()
    if ($jobs.Count -ne $Count) { throw 'unexpected_count' }
    foreach ($job in $jobs) {
        if (!$job.End -or $job.Practice -or $job.Device -ne '新規試験VHD' -or
            $job.Stages.Length -lt 1 -or $job.Stages.Where({ !$_.End -or $_.Code -ne 0 }).Count -or
            $job.Status -notmatch '小マーカー不検出・大マーカー不検出') { throw 'incomplete_trial' }
        $html = $job.Html()
        if (!$html.Contains($job.Status) -or $html.Contains('<script') -or
            ($job.Serial -and $html.Contains($job.Serial))) { throw 'html_mismatch' }
        $job
    }
}

$full = @(Read-TrialHistory $FullHistory 5)
$extra = @(Read-TrialHistory $AdditionalHistory 4)
$all = $full + $extra
if (@($all.Id | Sort-Object -Unique).Count -ne 9) { throw 'duplicate_trial' }
foreach ($method in 'Zero', 'Strong') {
    if ($full.Where({ $_.Method -eq $method -and $_.Status.StartsWith('VHD試験合格') }).Count -ne 1) { throw $method }
}
foreach ($layout in 'Raw', 'Ntfs', 'ExFat') {
    $items = $full.Where({ $_.Method -eq 'Disk' -and $_.Status.EndsWith("最終状態 $layout") })
    if ($items.Count -ne 1) { throw $layout }
    $job = $items[0]
    if ($job.Mode -ne 'All' -or $job.Verification.Bytes -ne 512MB -or $job.Verification.Status -ne '全領域一致') { throw 'full_read' }
    if ($layout -eq 'Raw') {
        if ($job.Stages.Length -ne 1) { throw 'unexpected_init' }
    } elseif ($job.Stages.Length -ne 2 -or $job.Stages[1].Command -ne "GPT / $layout / ERASED") {
        throw 'initialization'
    }
}
foreach ($mode in 'None', 'Edges', 'Sample') {
    $items = $extra.Where({ $_.Method -eq 'Disk' -and $_.Mode -eq $mode })
    if ($items.Count -ne 1) { throw $mode }
    $job = $items[0]
    if ($job.Stages.Length -ne 1 -or !$job.Status.Contains('全領域未検証')) { throw 'overclaim' }
    if ($mode -eq 'None') {
        if ($null -ne $job.Verification) { throw 'unexpected_read' }
        continue
    }
    $expected = if ($mode -eq 'Edges') { 3 } else { 64 }
    $positions = $job.Verification.Positions
    if ($job.Verification.Status -ne '検査した範囲で一致' -or $job.Verification.Bytes -ne $expected * 1MB -or
        $positions.Length -ne $expected -or @($positions | Sort-Object -Unique).Count -ne $expected -or
        $positions.Where({ $_ -lt 0 -or $_ -ge 512MB -or $_ % 1MB -ne 0 }).Count) { throw 'positions' }
    if ($mode -eq 'Edges' -and ($positions -join ',') -ne '0,268435456,535822336') { throw 'edges' }
    if (!$job.Html().Contains(($positions -join ', '))) { throw 'missing_positions' }
}
if ($extra.Where({ $_.Method -eq 'Zero' -and $_.Status.EndsWith('隣接区画4 MiB一致') }).Count -ne 1) { throw 'neighbor' }
'9 trial records passed. Physical and existing VHD direct write rejected.'
