#requires -Version 7.6
[CmdletBinding()]
param([switch]$TestNotification)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName System.Windows.Forms
$bin = Join-Path $PSScriptRoot '../../src/HddWipeTool.App/bin/Release/net10.0-windows'
foreach ($name in 'Core', 'Windows', 'App') { Add-Type -Path (Join-Path $bin "HddWipeTool.$name.dll") }
$window = [HddWipeTool.MainWindow]::new()
function Get-PanelField([string]$Name) {
    $window.GetType().GetField($Name, 'Instance,NonPublic').GetValue($window)
}
try {
    $diskList = Get-PanelField disks
    $goal = Get-PanelField goalChoice
    $scope = Get-PanelField scope
    $part = [HddWipeTool.Region]::new(1MB, 16MB, 'Z', 'sample', 'Basic', 'NTFS', $null)
    $disk = [HddWipeTool.Drive]::new(99, 'Test', 'Example', 'ExampleKey', 20MB, 'SATA', 'HDD', '', @($part), $null, 'GPT')
    $item = [Windows.Controls.ListBoxItem]::new()
    $item.Tag = $disk
    $null = $diskList.Items.Add($item)
    if ($diskList.SelectedIndex -ne -1 -or $window.GetType().GetField('reviewVolume','Instance,NonPublic')) { throw 'auto-selection' }
    $diskList.SelectedIndex = 0
    $methods = 'Quick', 'Zero', 'Disk', 'Disk', 'Article', 'Strong'
    for ($n = 0; $n -lt 6; $n++) {
        $goal.SelectedIndex = $n
        if ($n -notin 2, 3) { $scope.SelectedIndex = 1 }
        if ($n -eq 5) { (Get-PanelField method).SelectedIndex = 3 }
        $request = Get-PanelField currentPlan
        if (!$request -or $request.Method -ne $methods[$n] -or $request.Approval.Backup) { throw "goal $n" }
        if (($request.Verification -eq 'All') -ne ($n -in 2, 3)) { throw "verification $n" }
        if ((Get-PanelField bar).Children.Count -ne 3) { throw 'layout' }
    }
    $diskList.Items.Clear()
    if ((Get-PanelField currentPlan) -or $window.GetType().GetField('reviewVolume','Instance,NonPublic')) { throw 'stale selection' }
    'PASS: six goals, partition map, verification choice and disconnect'
    $type = $window.GetType().Assembly.GetType('HddWipeTool.ActivityPanel')
    $panel = [Activator]::CreateInstance($type, [object[]]@($window))
    $now = [DateTimeOffset]::Now
    $panel.ShowRate([HddWipeTool.Transfer]::new('ゼロ書込', 1MB, 4MB, 1MB, $now))
    $panel.ShowRate([HddWipeTool.Transfer]::new('ゼロ書込', 2MB, 4MB, $null, $now.AddSeconds(1)))
    $panel.ShowRate([HddWipeTool.Transfer]::new('検証読取', 3MB, 4MB, 2MB, $now.AddSeconds(2)))
    $points = $panel.Children[2].Children
    if ($points.Count -ne 2 -or $points[0].Fill -eq $points[1].Fill -or $window.TaskbarItemInfo.ProgressValue -ne 0.75) { throw 'graph' }
    $panel.Waiting($null)
    if ($window.TaskbarItemInfo.ProgressState -ne 'Indeterminate') { throw 'missing' }
    $row = $panel.Children[0].Children
    $row[0].IsChecked = $false
    $panel.End('test')
    if ($window.TaskbarItemInfo.ProgressState -ne 'None') { throw 'reset' }
    'PASS: write/read, gap, taskbar state and reset'
    if ($TestNotification) {
        $row[0].IsChecked = $true
        $row[1].IsChecked = $true
        $row[2].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
        $end = [DateTime]::Now.AddSeconds(11)
        while ([DateTime]::Now -lt $end) {
            $window.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::Background)
            Start-Sleep -Milliseconds 50
        }
        if ($row[3].Text -notlike '*送信しました*') { throw "notification $($row[3].Text)" }
        'PASS: notification and sound API calls returned'
    }
} finally { $window.Close() }
