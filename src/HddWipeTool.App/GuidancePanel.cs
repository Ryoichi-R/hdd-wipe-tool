using System.Windows;
using System.Windows.Controls;

namespace HddWipeTool;

public partial class MainWindow
{
    private readonly ComboBox goalChoice = new()
    {
        ItemsSource = new[] { "自分で再利用", "特定ボリュームだけ消去", "HDDを譲渡", "HDDを廃棄", "記事を再現", "詳細設定" },
        SelectedIndex = 5,
        MinWidth = 200
    };
    private readonly ComboBox checkChoice = new()
    {
        ItemsSource = new[] { "検証なし", "簡易検証", "抜き取り検証", "全領域検証" },
        SelectedIndex = 0,
        MinWidth = 180,
        IsEnabled = false
    };
    private readonly TextBlock advice = new() { TextWrapping = TextWrapping.Wrap };
    private bool clearingGoal;
    private void AddGuidance(StackPanel stack)
    {
        var row = new WrapPanel();
        row.Children.Add(new TextBlock { Text = "目的　" });
        row.Children.Add(goalChoice);
        row.Children.Add(new TextBlock { Text = "　ゼロ照合の見積もり　" });
        row.Children.Add(checkChoice);
        stack.Children.Add(row);
        stack.Children.Add(advice);
        goalChoice.SelectionChanged += (_, _) =>
        {
            if (clearingGoal) return;
            scope.SelectedIndex = -1;
            checkChoice.SelectedIndex = 0;
            if (Selected is not Drive d) return;
            var choice = Guidance.For((Goal)goalChoice.SelectedIndex, d.Media);
            advice.Text = choice.Note;
            if (choice.Suggested == Method.Disk && scope.Items.Count > 0)
            {
                scope.SelectedIndex = 0;
                checkChoice.SelectedIndex = (int)choice.Check;
            }
        };
        checkChoice.SelectionChanged += (_, _) => Render();
        disks.SelectionChanged += (_, _) =>
        {
            goalChoice.SelectedIndex = (int)Goal.Custom;
            advice.Text = "";
            goalChoice.IsEnabled = Selected != null;
        };
        method.SelectionChanged += (_, _) =>
        {
            if (method.SelectedIndex < 0 || Selected is not Drive selected || goalChoice.SelectedIndex < 0) return;
            var recommended = Guidance.For((Goal)goalChoice.SelectedIndex, selected.Media).Suggested;
            if (recommended != null && recommended != (scope.SelectedIndex == 0 ? Method.Disk : (Method)method.SelectedIndex))
                ResetGoal();
        };
        goalChoice.IsEnabled = false;
    }

    private void ApplyScope()
    {
        checkChoice.IsEnabled = scope.SelectedIndex == 0;
        if (!checkChoice.IsEnabled) checkChoice.SelectedIndex = 0;
        if (Selected is not Drive d || scope.SelectedIndex < 0) return;
        var choice = Guidance.For((Goal)goalChoice.SelectedIndex, d.Media);
        if (scope.SelectedIndex == 0) method.SelectedIndex = 0;
        else if (choice.Suggested.HasValue && choice.Suggested != Method.Disk)
            method.SelectedIndex = (int)choice.Suggested.Value;
        if (choice.Suggested != null && (choice.Suggested == Method.Disk) != (scope.SelectedIndex == 0))
        {
            ResetGoal();
        }
    }
    private void ResetGoal()
    {
        {
            clearingGoal = true;
            goalChoice.SelectedIndex = (int)Goal.Custom;
            advice.Text = "";
            clearingGoal = false;
        }
    }

    private string VerificationEstimate(Drive d, bool whole)
    {
        if (!whole) return "ボリューム方式ではファイルシステムを作るため全体のゼロ照合は対象外です。";
        var mode = (CheckMode)checkChoice.SelectedIndex;
        var bytes = ReadEstimate.Bytes(d.Size, mode);
        if (mode == CheckMode.None) return "読み取り検証なし";
        string amount = bytes.Min == bytes.Max ? $"{bytes.Max:N0}" : $"{bytes.Min:N0}～{bytes.Max:N0}";
        return $"{checkChoice.SelectedItem}　{amount} B　読み取り目安 {bytes.Max / 1e8:N2} 秒（100 MB/s換算）";
    }
}

