using System.Windows;
using System.Windows.Controls;
using System.IO;

namespace HddWipeTool;

public partial class MainWindow
{
    private readonly Button explore = new() { Content = "選択ボリュームをエクスプローラーで開く" };
    private readonly Button scan = new() { Content = "選択ボリュームのファイルを集計" };
    private readonly TextBlock summary = new() { TextWrapping = TextWrapping.Wrap };
    private CancellationTokenSource? scanning;


    private void AddChecks(StackPanel stack)
    {
        stack.Children.Add(explore);
        explore.Click += (_, _) =>
        {
            if (scope.SelectedIndex <= 0 || scope.SelectedItem is not string name ||
                name.Length != 2 || name[0] is < 'A' or > 'Z' || name[1] != ':') return;
            try
            {
                var root = name + "\\";
                if (!Directory.Exists(root)) throw new IOException();
                using var explorer = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(root) { UseShellExecute = true });
            }
            catch { summary.Text = "この領域は開けません。"; }
        };
        stack.Children.Add(scan);
        stack.Children.Add(summary);
        scan.Click += async (_, _) => await ScanVolume();
        Closed += (_, _) => scanning?.Cancel();
        ResetChecks();
    }

    private void ResetChecks()
    {
        scanning?.Cancel();
        scanning = null;
        summary.Text = "";
        scan.Content = "選択ボリュームのファイルを集計";
        explore.IsEnabled = scan.IsEnabled = scope.SelectedIndex > 0 && Selected != null;
        if (scope.SelectedIndex == 0 && Selected is Drive disk)
            summary.Text = string.Join("\n", disk.Parts.Select(p => p.Letter == "" ? $"{p.Type}　未マウント・内容未確認" : $"{p.Letter}:　{p.FileSystem}　{p.Size / 1e9:N2} GB　内容未確認（個別の範囲を選択して集計）"));
    }

    private async Task ScanVolume()
    {
        if (scanning != null) { scanning.Cancel(); return; }
        if (scope.SelectedIndex <= 0 || scope.SelectedItem is not string name ||
            name.Length != 2 || name[0] is < 'A' or > 'Z' || name[1] != ':') return;
        using var source = new CancellationTokenSource();
        scanning = source;
        scan.Content = "集計を中断";
        summary.Text = "集計中…";
        try
        {
            var text = await Task.Run(() =>
            {
                var volume = new DriveInfo(name);
                if (!volume.IsReady || volume.DriveType == DriveType.Network) throw new IOException();
                return $"使用 {(volume.TotalSize - volume.TotalFreeSpace) / 1e9:N2} / {volume.TotalSize / 1e9:N2} GB\n" +
                    Inspection.Scan(volume.RootDirectory, source.Token);
            });
            source.Token.ThrowIfCancellationRequested();
            if (scanning == source) summary.Text = text;
        }
        catch (OperationCanceledException) { if (scanning == source) summary.Text = "中断・未確認"; }
        catch (Exception) { if (scanning == source) summary.Text = "読み取り不能・未確認"; }
        finally
        {
            if (scanning == source) { scanning = null; scan.Content = "選択ボリュームのファイルを集計"; }
        }
    }
}
