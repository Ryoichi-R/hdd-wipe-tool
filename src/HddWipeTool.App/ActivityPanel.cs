using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace HddWipeTool;

internal sealed class ActivityPanel : StackPanel
{
    private readonly CheckBox notify = new() { Content = "Windows通知", IsChecked = true };
    private readonly CheckBox sound = new() { Content = "効果音" };
    private readonly TextBlock label = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Canvas graph = new() { Height = 54, Background = Brushes.AliceBlue, Visibility = Visibility.Collapsed };
    private readonly Queue<Transfer> samples = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly TaskbarItemInfo task;
    private DateTimeOffset last;
    private string summary = "";

    public ActivityPanel(Window owner)
    {
        task = owner.TaskbarItemInfo ??= new();
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
        row.Children.Add(notify);
        row.Children.Add(sound);
        var test = new Button { Content = "通知を試す", Padding = new Thickness(8, 1, 8, 1) };
        var feedback = new TextBlock { Margin = new Thickness(8, 0, 0, 0) };
        test.Click += (_, _) =>
        {
            if (notify.IsChecked != true && sound.IsChecked != true)
            {
                feedback.Text = "通知または効果音を選択してください。";
                return;
            }
            test.IsEnabled = false;
            feedback.Text = "テスト中…";
            try
            {
                Send("通知テスト（ディスク操作なし）");
                feedback.Text = "通知設定に従って送信しました。";
            }
            catch { feedback.Text = "通知できませんでした。"; }
            finally { test.IsEnabled = true; }
        };
        row.Children.Add(test);
        row.Children.Add(feedback);
        Children.Add(row);
        Children.Add(label);
        Children.Add(graph);
        var legend = new TextBlock
        {
            Text = "青　書き込み　／　橙　検証読み取り　　点にマウスを合わせると速度と時刻を表示",
            TextWrapping = TextWrapping.Wrap
        };
        legend.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = graph });
        Children.Add(legend);
        timer.Tick += (_, _) =>
        {
            var stale = DateTimeOffset.Now - last > TimeSpan.FromSeconds(60);
            label.Text = summary + (stale ? $"　更新停止中（最終 {last:HH:mm:ss}）" : "") +
                (SystemParameters.PowerLineStatus == PowerLineStatus.Online ? "" : "　AC電源を確認してください");
            if (stale) task.ProgressState = TaskbarItemProgressState.Indeterminate;
        };
        Unloaded += (_, _) => { timer.Stop(); task.ProgressState = TaskbarItemProgressState.None; };
    }

    public void Waiting(double? fraction = null)
    {
        if (!timer.IsEnabled)
        {
            samples.Clear();
            graph.Visibility = Visibility.Collapsed;
            timer.Start();
        }
        last = DateTimeOffset.Now;
        label.Text = summary = "速度計測対象外";
        task.ProgressState = fraction == null ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Normal;
        task.ProgressValue = Math.Clamp(fraction ?? 0, 0, 1);
    }

    public void ShowRate(Transfer point)
    {
        Waiting(point.Fraction);
        var eta = point.Remaining;
        label.Text = summary = $"{point.Stage}　{point.Fraction:P1}　" +
            (point.Speed is double b ? $"{b / 1e6:F1} MB/s" : "速度不明") +
            (eta != null ? $"　工程残り推定 {eta:g}　終了予定 {point.At + eta:yyyy/MM/dd HH:mm:ss}" : "");
        samples.Enqueue(point);
        while (samples.Count > 100) samples.Dequeue();
        graph.Visibility = Visibility.Visible;
        graph.Children.Clear();
        double max = Math.Max(1, samples.Max(x => x.Speed) ?? 0);
        var first = samples.Peek().At;
        var span = Math.Max(1, (point.At - first).TotalSeconds);
        foreach (var item in samples)
        {
            if (item.Speed == null) continue;
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 5,
                Height = 5,
                Fill = item.Stage == "検証読取" ? Brushes.DarkOrange : Brushes.SteelBlue,
                ToolTip = $"{item.At:HH:mm:ss} {item.Stage} {item.Speed / 1e6:F1} MB/s"
            };
            Canvas.SetLeft(dot, Math.Max(0, graph.ActualWidth - 6) * (item.At - first).TotalSeconds / span);
            Canvas.SetTop(dot, 48 * (1 - item.Speed.Value / max));
            graph.Children.Add(dot);
        }
    }

    public void End(string result)
    {
        timer.Stop();
        task.ProgressState = TaskbarItemProgressState.None;
        label.Text = "";
        try { Send(result); }
        catch (Exception) { label.Text = "通知を表示できませんでした。画面の結果をご確認ください。"; }
    }

    private void Send(string result)
    {
        if (sound.IsChecked == true) System.Media.SystemSounds.Asterisk.Play();
        if (notify.IsChecked != true) return;
        var icon = new Forms.NotifyIcon();
        try
        {
            icon.Icon = System.Drawing.SystemIcons.Information;
            icon.Visible = true;
            icon.ShowBalloonTip(8000, "HDD消去ツール", result, Forms.ToolTipIcon.None);
            var cleanup = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            cleanup.Tick += (_, _) => { cleanup.Stop(); icon.Dispose(); };
            cleanup.Start();
        }
        catch { icon.Dispose(); throw; }
    }
}
