using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace HddWipeTool;

public partial class MainWindow
{
    private void AddFormatMonitor(StackPanel parent)
    {
        TaskbarItemInfo = new TaskbarItemInfo();
        var toggle = new CheckBox { Content = "このPCのフォーマット進捗を監視する（全ドライブ）", Margin = new Thickness(0, 6, 0, 6) };
        var rows = new StackPanel();
        parent.Children.Add(toggle);
        parent.Children.Add(rows);
        CancellationTokenSource? polling = null;
        toggle.Unchecked += (_, _) => { polling?.Cancel(); rows.Children.Clear(); TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None; };
        Closed += (_, _) => polling?.Cancel();
        toggle.Checked += async (_, _) =>
        {
            using var stop = new CancellationTokenSource();
            polling = stop;
            var previous = new Dictionary<string, FormatProgress>();
            rows.Children.Clear(); rows.Children.Add(new TextBlock { Text = "Windowsの処理状況を取得中…" });
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var jobs = await FormatMonitor.Read(stop.Token);
                    stop.Token.ThrowIfCancellationRequested();
                    rows.Children.Clear();
                    if (jobs.Length == 0)
                        rows.Children.Add(new TextBlock { Text = "表示できるフォーマット処理はありません。処理の成否は実行元で確認してください。" });
                    var next = new Dictionary<string, FormatProgress>();
                    foreach (var job in jobs)
                    {
                        previous.TryGetValue(job.Id, out var prior);
                        var progress = FormatProgress.Update(job, DateTimeOffset.Now, prior);
                        if (job.Id.Length > 0) next[job.Id] = progress;
                        rows.Children.Add(new TextBlock
                        {
                            Text = progress.Summary,
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = progress.Stalled ? Brushes.Firebrick : Brushes.MidnightBlue
                        });
                        rows.Children.Add(new ProgressBar { Height = 8, Value = job.Percent ?? 0, IsIndeterminate = job.Percent == null });
                    }
                    if (OwnedWindows.Count > 0) { previous = next; await Task.Delay(10000, stop.Token); continue; }
                    if (jobs.Length == 1 && jobs[0].Percent is >= 0 and <= 100)
                    {
                        TaskbarItemInfo.ProgressValue = jobs[0].Percent.GetValueOrDefault() / 100d;
                        TaskbarItemInfo.ProgressState = next.Values.Any(p => p.Stalled)
                            ? TaskbarItemProgressState.Paused : TaskbarItemProgressState.Normal;
                    }
                    else
                    {
                        TaskbarItemInfo.ProgressState = jobs.Length == 0
                            ? TaskbarItemProgressState.None : TaskbarItemProgressState.Indeterminate;
                    }
                    previous = next;
                    await Task.Delay(10000, stop.Token);
                }
            }
            catch (Exception)
            {
                if (!stop.IsCancellationRequested)
                {
                    toggle.IsChecked = false;
                    rows.Children.Add(new TextBlock { Text = "監視情報を取得できませんでした。処理の状態は実行元で確認してください。" });
                }
            }
            finally { if (polling == stop) polling = null; }
        };
    }
}
