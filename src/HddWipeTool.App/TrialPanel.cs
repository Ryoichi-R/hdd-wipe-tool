using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HddWipeTool;

public partial class MainWindow
{
    private void AddTrial(StackPanel stack)
    {
        var open = new Button { Content = "新規VHDで消去方式を試験…", Padding = new Thickness(10), Margin = new Thickness(0, 4, 0, 4) };
        stack.Children.Add(open);
        open.Click += (_, _) =>
        {
            if (scanning != null) { MessageBox.Show("実行中の処理が終わるまでお待ちください。"); return; }
            var panel = new StackPanel { Margin = new Thickness(22) };
            var dialog = new Window
            {
                Owner = this,
                Title = "新規VHD専用の消去試験",
                Width = 680,
                Height = 540,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            };
            var methods = new[] { Method.Quick, Method.Article, Method.Zero, Method.Strong, Method.Disk };
            var selector = new ComboBox { ItemsSource = new[] { "簡易フォーマット", "記事方式", "標準（ゼロ1回）", "強（ゼロ1回＋乱数）", "ディスク全体消去" }, Margin = new Thickness(0, 12, 0, 8) };
            var passes = new ComboBox { ItemsSource = Enumerable.Range(1, 7).Select(n => $"乱数の上書き {n} 回").ToArray(), SelectedIndex = 0 };
            var activity = new ActivityPanel(this);
            var layout = new ComboBox { ItemsSource = new[] { "消去後は未割り当て", "消去後にGPT・NTFS", "消去後にGPT・exFAT" }, SelectedIndex = 0 };
            var verify = new ComboBox { ItemsSource = new[] { "ゼロ照合なし", "先頭・中央・末尾", "ランダム抜き取り", "全領域ゼロ照合" }, SelectedIndex = 3 };
            var description = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 64 };
            var consent = new CheckBox { Content = "新規VHDの作成、消去試験、切断後の保存を確認しました", Margin = new Thickness(0, 8, 0, 10) };
            var start = new Button { Content = "新規VHDで試験を開始", IsEnabled = false, Height = 38 };
            var abort = new Button { Content = "中断", IsEnabled = false, Height = 32 };
            var progress = new ProgressBar { Height = 6, Margin = new Thickness(0, 6, 0, 6) };
            var status = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 92 };
            panel.Children.Add(new TextBlock
            {
                Text = "対象はこの画面で作成する512 MiBの仮想ディスクです。メイン画面で選んだ機器には書き込みません。毎回約512 MiBをローカルに保存します。",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.MidnightBlue
            });
            foreach (var element in new UIElement[] { selector, layout, verify, passes, description, consent, start, abort, progress, activity, status }) panel.Children.Add(element);
            CancellationTokenSource? active = null;
            passes.SelectionChanged += (_, _) => { consent.IsChecked = start.IsEnabled = false; };
            verify.SelectionChanged += (_, _) => { consent.IsChecked = start.IsEnabled = false; };
            layout.SelectionChanged += (_, _) =>
            {
                consent.IsChecked = start.IsEnabled = false;
                verify.IsEnabled = layout.SelectedIndex == 0;
                if (!verify.IsEnabled) verify.SelectedIndex = 3;
            };
            selector.SelectionChanged += (_, _) =>
            {
                consent.IsChecked = false;
                start.IsEnabled = false;
                verify.SelectedIndex = 3;
                passes.Visibility = selector.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
                passes.SelectedIndex = 0;
                verify.Visibility = layout.Visibility = selector.SelectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
                layout.SelectedIndex = 0;
                description.Text = selector.SelectedIndex switch
                {
                    0 => "NTFSで簡易初期化します。大きいファイルのマーカーが残ることを確認します。",
                    1 => "NTFS簡易初期化 → 空き領域の上書き → NTFS簡易初期化。大きいファイルのマーカーが残らないことを確認します。",
                    2 => "区画全体をゼロで上書きしNTFSを再作成します。大小両方のマーカーを検索します。",
                    3 => "区画全体をゼロ、乱数の順で上書きしNTFSを再作成します。大小両方のマーカーを検索します。",
                    4 => "全領域をゼロで上書きし、選択した範囲を照合します。再初期化には全領域一致が必要です。切断後に大小のマーカーを検索します。",
                    _ => ""
                };
            };
            selector.SelectedIndex = 1;
            consent.Click += (_, _) => start.IsEnabled = consent.IsChecked == true && selector.SelectedIndex >= 0;
            dialog.Closing += (_, e) => e.Cancel = active != null;
            abort.Click += (_, _) =>
            {
                if (active == null || MessageBox.Show(dialog, "試験用VHDは途中まで変更されます。中断して切断しますか？",
                    "試験の中断", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                if (active == null) return;
                abort.IsEnabled = false;
                status.Text = "中断を要求しました。準備・切断処理は終了まで待ちます。";
                active?.Cancel();
            };
            start.Click += async (_, _) =>
            {
                if (active != null || consent.IsChecked != true || selector.SelectedIndex < 0) return;
                if (SystemParameters.PowerLineStatus == PowerLineStatus.Offline) { status.Text = "AC電源を接続してください。"; return; }
                using var source = new CancellationTokenSource();
                active = source;
                activity.Waiting();
                passes.IsEnabled = verify.IsEnabled = layout.IsEnabled = selector.IsEnabled = consent.IsEnabled = start.IsEnabled = false;
                abort.IsEnabled = progress.IsIndeterminate = true;
                try
                {
                    if (SetThreadExecutionState(0x80000001) == 0) throw new InvalidOperationException("スリープ抑止に失敗しました。");
                    var method = methods[selector.SelectedIndex];
                    var final = (FinalLayout)layout.SelectedIndex;
                    var mode = method == Method.Disk ? (CheckMode)verify.SelectedIndex : CheckMode.None;
                    int rounds = passes.SelectedIndex + 1;
                    void Report(string text) => Dispatcher.Invoke(() => { status.Text = text; progress.IsIndeterminate = true; activity.Waiting(); });
                    void Rate(Transfer point) => Dispatcher.Invoke(() => { progress.IsIndeterminate = false; progress.Value = point.Fraction * 100; activity.ShowRate(point); });
                    var job = await Task.Run(() => method == Method.Strong
                        ? NewVhdTrial.RunStrong(rounds, Report, source.Token, Rate)
                        : NewVhdTrial.RunChecked(method, Report, source.Token, final, Rate, mode));
                    activity.End(job.Status);
                    status.Text = job.Details + $"\n保存先　%LOCALAPPDATA%\\HddWipeTool\\artifacts\\vhd-{job.Id:N}";
                }
                catch (Exception ex) { activity.End("VHD試験停止"); status.Text = $"試験停止　{ex.Message}"; }
                finally
                {
                    SetThreadExecutionState(0x80000000);
                    active = null;
                    consent.IsChecked = false;
                    verify.IsEnabled = layout.SelectedIndex == 0;
                    passes.IsEnabled = layout.IsEnabled = selector.IsEnabled = consent.IsEnabled = true;
                    abort.IsEnabled = progress.IsIndeterminate = false;
                    CheckPrevious();
                }
            };
            dialog.ShowDialog();
        };
    }
}
