#requires -Version 7.6
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName System.Windows.Forms
$bin = Join-Path $PSScriptRoot '../../src/HddWipeTool.App/bin/Release/net10.0-windows'
foreach ($name in 'Core','Windows','App') { Add-Type -Path (Join-Path $bin "HddWipeTool.$name.dll") }
$journal = [HddWipeTool.Journal]::new((Join-Path $bin ([guid]::NewGuid().ToString('N'))))
foreach ($n in 1,2) {
    $journal.Save([HddWipeTool.Job]::new([guid]::NewGuid(),[DateTimeOffset]::Now,"sample$n",'demo','Quick','Z:','None',$false,@(),'中断',[DateTimeOffset]::Now,$null,$false))
}
$window = [HddWipeTool.MainWindow].GetConstructors('Instance,NonPublic')[0].Invoke([object[]]@($journal.PSObject.BaseObject))
$window.Opacity = 0
$window.ShowInTaskbar = $false
$window.Show()
function Invoke-TestClick($item) {
    $item.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
}
try {
    $timer = [Windows.Threading.DispatcherTimer]::new()
    $timer.Interval = [TimeSpan]::FromMilliseconds(100)
    $timer.Add_Tick({
        $timer.Stop()
        $dialog = $window.OwnedWindows[0]
        try {
            $controls = $dialog.Content.Content.Children
            $list = $controls[0]
            $checks = @($controls | Where-Object { $_ -is [Windows.Controls.CheckBox] })
            $record = @($controls | Where-Object { $_.Content -like '復旧確認を記録*' })[0]
            if (!$record -or $record.IsEnabled) { throw 'initial' }
            $checks[0].IsChecked = $true
            Invoke-TestClick $checks[0]
            if ($record.IsEnabled) { throw 'one check' }
            $list.SelectedIndex = 1
            if ($checks[0].IsChecked) { throw 'stale consent' }
            foreach ($item in $checks) { $item.IsChecked = $true; Invoke-TestClick $item }
            if (!$record.IsEnabled) { throw 'consent' }
            Invoke-TestClick $record
            if ($journal.Load().Where({ $_.NeedsRecovery }).Count -ne 1) { throw 'wrong job count' }
            $script:passed = $true
        } catch { $script:failure = $_.Exception.Message } finally { if ($dialog) { $dialog.Close() } }
    })
    $timer.Start()
    Invoke-TestClick ($window.Content.Content.Children | Where-Object { $_.Content -eq '作業履歴' })
    if (!$script:passed) { throw "recovery: $script:failure" }
    'Recovery UI passed'
} finally { $window.Close() }
