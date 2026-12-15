#requires -Version 7.6
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName System.Windows.Forms
$bin=Join-Path ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))) 'src/HddWipeTool.App/bin/Release/net10.0-windows'
foreach($name in 'Core','Windows','App'){Add-Type -Path (Join-Path $bin "HddWipeTool.$name.dll")}
$w=[HddWipeTool.MainWindow]::new()
$w.ShowInTaskbar=$false
$w.Opacity=0
$w.Show()
try {
  $version=([xml](Get-Content -Raw (Join-Path $PSScriptRoot '../../Directory.Build.props'))).Project.PropertyGroup.Version
  if(!$w.Title.Contains($version)){throw 'version'}
  $open=@($w.Content.Content.Children|Where-Object {$_ -is [Windows.Controls.Button] -and $_.Content -like '新規VHD*'})
  if($open.Count -ne 1){throw 'missing'}
  $timer=[Windows.Threading.DispatcherTimer]::new()
  $timer.Interval=[TimeSpan]::FromMilliseconds(120)
  $timer.Add_Tick({
    $timer.Stop()
    $dialog=$w.OwnedWindows[0]
    $dialog.Opacity=0
    try{
      $children=$dialog.Content.Content.Children
      $choices=@($children|Where-Object {$_ -is [Windows.Controls.ComboBox]})
      $consent=@($children|Where-Object {$_ -is [Windows.Controls.CheckBox]})[0]
      $start=@($children|Where-Object {$_ -is [Windows.Controls.Button]})[0]
      if($choices.Count -ne 4 -or $choices[0].Items.Count -ne 5 -or $start.IsEnabled){throw 'controls'}
      $choices[0].SelectedIndex=3
      if($choices[3].Items.Count -ne 7 -or $choices[3].Visibility -ne 'Visible'){throw 'passes'}
      $consent.IsChecked=$true
      $consent.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
      $choices[3].SelectedIndex=6
      if($start.IsEnabled -or $consent.IsChecked){throw 'stale count'}
      $choices[0].SelectedIndex=4
      $choices[2].SelectedIndex=1
      $consent.IsChecked=$true
      $consent.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
      if(!$start.IsEnabled){throw 'consent'}
      $choices[1].SelectedIndex=2
      if($start.IsEnabled -or $choices[2].IsEnabled -or $choices[2].SelectedIndex -ne 3){throw 'verify'}
      $script:ok=$true
    }catch{$script:failure=$_.Exception.Message}finally{if($dialog){$dialog.Close()}}
  })
  $timer.Start()
  $open[0].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
  if(!$script:ok){throw "UI failure $script:failure"}
  'GUI check passed: 5 methods, consent reset, full verification forced. No start click.'
}finally{$w.Close()}
