using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace HddWipeTool;

public partial class MainWindow
{
    private readonly Journal journal;
    private readonly TextBlock recovery = new() { TextWrapping = TextWrapping.Wrap };
    private void AddHistory(StackPanel stack)
    {
        var open = new Button { Content = "作業履歴", Padding = new Thickness(10) };
        stack.Children.Add(open);
        stack.Children.Add(recovery);
        open.Click += (_, _) => ShowHistory();
        CheckPrevious();
    }

    private void CheckPrevious()
    {
        try
        {
            var previous = journal.Load().FirstOrDefault(x => x.NeedsRecovery);
            if (journal.IsBusy()) { recovery.Text = "別の処理が履歴を使用中です。終了後に状態を確認してください。"; return; }
            recovery.Text = previous == null ? "" : $"結果が確定していない記録があります。自動再開しません。実行中の処理と対象の状態を確認してください。\n{previous.Details}";
        }
        catch { recovery.Text = "履歴を確認できません。ログフォルダーを確認してください。"; }
    }

    private void ShowHistory()
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var window = new Window
        {
            Owner = this,
            Width = 810,
            Height = 510,
            Title = "作業履歴",
            Content = new ScrollViewer { Content = panel },
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var history = new ListBox { Height = 165, DisplayMemberPath = nameof(Job.Display) };
        var details = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 170 };
        var export = new Button { Content = "選択した履歴をHTMLに保存", Height = 34 };
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap };
        foreach (var control in new Control[] { history, details, export }) panel.Children.Add(control);
        var stopped = new CheckBox { Content = "選択した作業と関連プロセスの停止を確認しました" };
        var inspected = new CheckBox { Content = "対象の状態と試験VHDの切断を確認しました" };
        var confirm = new Button { Content = "復旧確認を記録（作業は再開しません）", IsEnabled = false };
        panel.Children.Add(stopped);
        panel.Children.Add(inspected);
        panel.Children.Add(confirm);
        panel.Children.Add(state);
        void Refresh() => confirm.IsEnabled = history.SelectedItem is Job { NeedsRecovery: true } &&
            stopped.IsChecked == true && inspected.IsChecked == true;
        stopped.Click += (_, _) => Refresh();
        inspected.Click += (_, _) => Refresh();
        confirm.Click += (_, _) =>
        {
            if (history.SelectedItem is not Job job) return;
            try
            {
                journal.ConfirmRecovery(job, stopped.IsChecked == true, inspected.IsChecked == true);
                history.ItemsSource = journal.Load();
                state.Text = "復旧確認を記録しました。新しい試験には再度同意が必要です。";
            }
            catch { state.Text = "履歴または作業状態を確認できません。履歴を開き直してください。"; }
            finally { stopped.IsChecked = inspected.IsChecked = false; Refresh(); }
        };
        history.SelectionChanged += (_, _) =>
        {
            stopped.IsChecked = inspected.IsChecked = false;
            Refresh();
            details.Text = history.SelectedItem is Job selected ? $"{selected.Id:N}\n{selected.Details}" : "";
            export.IsEnabled = history.SelectedItem is Job;
        };
        export.IsEnabled = false;
        try
        {
            history.ItemsSource = journal.Load();
            if (history.Items.Count > 0) history.SelectedIndex = 0;
            else state.Text = "作業履歴はありません。";
        }
        catch { state.Text = "履歴の読み取りに失敗しました。"; }
        export.Click += (_, _) =>
        {
            if (history.SelectedItem is not Job job) return;
            try
            {
                var path = Path.Combine(Path.GetDirectoryName(RegistryPath)!, "logs", $"{job.Id:N}-{Guid.NewGuid():N}.html");
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                using var writer = new StreamWriter(file);
                writer.Write(job.Html());
                state.Text = $"保存先　{path}";
            }
            catch (Exception ex) { state.Text = ex.Message; }
        };
        window.ShowDialog();
        CheckPrevious();
    }
}
