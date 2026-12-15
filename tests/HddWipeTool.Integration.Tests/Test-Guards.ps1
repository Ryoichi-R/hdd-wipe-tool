$ErrorActionPreference = 'Stop'
$path = Join-Path $PSScriptRoot 'Invoke-VhdTest.ps1'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$bin = Join-Path $root 'src/HddWipeTool.Windows/bin/Release/net10.0-windows'
foreach ($name in 'Core', 'Windows') { Add-Type -Path (Join-Path $bin "HddWipeTool.$name.dll") }
foreach ($method in [Enum]::GetValues([HddWipeTool.Method])) {
    if ([HddWipeTool.HddPolicy]::Released($method)) { throw 'physical_write_enabled' }
    $rejected = $false
    try { [HddWipeTool.VhdAcceptance]::RunAsync('invalid','Z',$method,[Threading.CancellationToken]::None) }
    catch { $rejected = $_.Exception.GetBaseException().Message -match '新規作成' }
    if (!$rejected) { throw 'existing_image_enabled' }
}
$assembly = [HddWipeTool.HddExecution].Assembly
if ($assembly.GetManifestResourceNames() -contains 'LocalUsbBinding' -or $assembly.GetType('HddWipeTool.UsbFormat')) {
    throw 'unexpected USB resource or operation'
}
$guard = $assembly.GetType('HddWipeTool.VhdExecution').GetField('Guard','NonPublic,Static').GetRawConstantValue()
$formatScript = $assembly.GetType('HddWipeTool.VhdExecution').GetField('FormatScript','NonPublic,Static').GetRawConstantValue()
$formatScript = $formatScript -replace '__(NUMBER|OFFSET|SIZE)__','1'
$tokens = $errors = $null
$tree = [Management.Automation.Language.Parser]::ParseInput($formatScript,[ref]$tokens,[ref]$errors)
if ($errors.Count) { throw 'Format script syntax error' }
$commands = @($tree.FindAll({ param($node) $node -is [Management.Automation.Language.CommandAst] }, $true))
$formatters = @($commands | Where-Object { $_.GetCommandName() -eq 'Format-Volume' })
if ($formatters.Count -ne 1 -or $formatters[0].Parent.Extent.Text -notlike '*| Format-Volume -*' -or
    $formatters[0].Extent.Text -match 'DriveLetter|DiskNumber|PartitionNumber') { throw 'Unexpected format target' }
# A private runspace contains only the two pipeline cmdlets and synthetic storage functions.
$state = [Management.Automation.Runspaces.InitialSessionState]::Create()
$state.LanguageMode = 'FullLanguage'
foreach ($entry in @{'Where-Object'=[Microsoft.PowerShell.Commands.WhereObjectCommand]; 'Out-Null'=[Microsoft.PowerShell.Commands.OutNullCommand]}.GetEnumerator()) {
    $state.Commands.Add([Management.Automation.Runspaces.SessionStateCmdletEntry]::new($entry.Key,$entry.Value,$null))
}
$fixture = @'
$PSModuleAutoLoadingPreference='None'
function Join-Path { 'mock' }
function Get-DiskImage { [pscustomobject]@{Attached=$true;ImagePath='mock';Size=512MB;DevicePath='\\.\PhysicalDrive1'} }
function Get-Disk { [pscustomobject]@{Number=1;UniqueId='key';BusType=15;Size=512MB;IsSystem=$false;IsBoot=$false;IsOffline=$false;IsReadOnly=$false;PartitionStyle='GPT'} }
function Get-Partition { [pscustomobject]@{DiskNumber=1;Offset=1;Size=1;Guid='part';DriveLetter='Z';IsReadOnly=$false;IsBoot=$false;IsSystem=$false} }
function Get-Volume { [pscustomobject]@{DriveLetter='Z';Path=$actual} }
function Format-Volume { process { if ($_.Path -ne 'expected') {throw 'unexpected target'}; $script:calls++ } }
$calls=0
'@
$selection = $formatScript.Replace('__LETTER__','Z').Replace('__KEY__','a2V5').Replace('__PART__','cGFydA==').Replace('__VOLUME__','expected')
foreach ($actual in 'expected','reassigned') {
    $ps = [powershell]::Create($state)
    try {
        $test = $fixture + "`n" + '$actual=' + "'$actual'" + "`ntry {`n" + $selection + "`n" + '} catch { if ($_.Exception.Message -ne "volume") {throw} }; $calls'
        $result = $ps.AddScript($test).Invoke()
        if ($ps.HadErrors -or $result.Count -ne 1 -or $result[0] -ne [int]($actual -eq 'expected')) { throw 'Format selection mismatch' }
    } finally { $ps.Dispose() }
}
foreach ($field in 'Setup','Detach','Initialize') {
    $scriptText = [HddWipeTool.NewVhdTrial].GetField($field,'NonPublic,Static').GetRawConstantValue()
    $scriptText = $scriptText.Replace('__PAIR__','$false').Replace('__FS__','NTFS')
    $tokens = $errors = $null
    [void][Management.Automation.Language.Parser]::ParseInput($scriptText,[ref]$tokens,[ref]$errors)
    if ($errors.Count) { throw "Embedded script syntax error in $field" }
}
$probe = [scriptblock]::Create($guard.Replace('__RAW__','$true').Replace('__IMAGE__','C:\synthetic\test.vhd'))
function Get-DiskImage([string]$ImagePath) {
    [pscustomobject]@{Attached=$true;ImagePath=$ImagePath;Size=512MB;DevicePath='\\.\PhysicalDrive5'}
}
function Get-Disk { [pscustomobject]$sample }
$good = @{Number=5;IsBoot=$false;IsSystem=$false;IsOffline=$false;IsReadOnly=$false;BusType=15;Size=512MB;UniqueId='synthetic';PartitionStyle='RAW';NumberOfPartitions=0}
$sample = $good.Clone()
& $probe | Out-Null
$bad = @{Number=0;IsBoot=$true;IsSystem=$true;IsOffline=$true;IsReadOnly=$true;BusType=7;Size=513MB;UniqueId=''}
foreach ($key in $bad.Keys) {
    $sample = $good.Clone()
    $sample[$key] = $bad[$key]
    $rejected = $false
    try { & $probe | Out-Null } catch { $rejected = $_.Exception.Message -eq 'disk' }
    if (!$rejected) { throw "Accepted $key" }
}
$data = [byte[]]::new(1MB+100)
$needle = [byte[]](1..32)
$needle.CopyTo($data,(1MB-12))
$stream = [IO.MemoryStream]::new($data)
try {
    if ([HddWipeTool.MarkerCheck]::Scan($stream,$data.Length,$needle,[Threading.CancellationToken]::None).MatchOffset -ne (1MB-12)) { throw 'marker' }
} finally { $stream.Dispose() }
& $path -Method disk -RunVhdTest -WhatIf
'Guard checks passed'


