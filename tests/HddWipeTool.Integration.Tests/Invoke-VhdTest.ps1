#requires -Version 7.6
[CmdletBinding(SupportsShouldProcess, ConfirmImpact='High')]
param(
    [Parameter(Mandatory)]
    [ValidateSet('quick','article','zero','strong','disk')]
    [string]$Method,
    [switch]$RunVhdTest
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$RunVhdTest) { throw 'Explicit -RunVhdTest required.' }
if (!$PSCmdlet.ShouldProcess("New private 512 MiB VHD only ($Method)", 'Create, attach, test and detach')) { return }
if (!$IsWindows -or !([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'An elevated Windows PowerShell 7 session is required.'
}
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$bin = Join-Path $root 'src/HddWipeTool.Windows/bin/Release/net10.0-windows'
foreach ($name in 'Core', 'Windows') { Add-Type -Path (Join-Path $bin "HddWipeTool.$name.dll") }
$job = [HddWipeTool.NewVhdTrial]::RunAsync([HddWipeTool.Method]$Method,
    [Action[string]][Console]::WriteLine, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
if ($job.NeedsRecovery -or !$job.Status.StartsWith('VHD試験合格')) { throw 'Trial incomplete' }
$job.Details
