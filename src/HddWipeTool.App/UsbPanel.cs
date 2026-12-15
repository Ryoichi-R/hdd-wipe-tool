using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HddWipeTool;

public partial class MainWindow
{
    private void AddUsbPanel(StackPanel parent)
    {
        var box = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 6) };
        var detail = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var button = new Button { Content = "USBの接続と領域構成を再照合（読み取りのみ）", Padding = new Thickness(8) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.MidnightBlue };
        box.Children.Add(detail);
        box.Children.Add(button);
        box.Children.Add(status);
        parent.Children.Add(box);
        int revision = 0;
        disks.SelectionChanged += (_, _) =>
        {
            revision++;
            box.Visibility = Visibility.Collapsed;
            status.Text = "";
            if (Selected is not Drive { Bus: "USB" } d) return;
            button.IsEnabled = true;
            box.Visibility = Visibility.Visible;
            detail.Text = $"USB   Disk {d.Number}    {d.Size:N0} B    {d.Style}    領域数 {d.Parts.Length}\n" +
                string.Join("\n", d.Parts.Select(p => $"{(p.Letter == "" ? "文字なし" : p.Letter + ":")}    {(p.FileSystem == "" ? "形式未確認" : p.FileSystem)}    {p.Size:N0} B    開始 {p.Offset:N0} B"));
        };
        button.Click += async (_, _) =>
        {
            if (Selected is not Drive { Bus: "USB" } d) return;
            int snapshot = revision;
            button.IsEnabled = false;
            status.Text = "照合中…";
            try
            {
                var current = await Inventory.Read();
                if (snapshot != revision) return;
                bool isProtected = Protected().Contains(d);
                string result = UsbCheck.Compare(d, current, isProtected);
                status.Text = $"{DateTime.Now:HH:mm:ss}　{result}。読み取り専用です。";
            }
            catch (Exception) { if (snapshot == revision) status.Text = "照合できません。一覧を再取得してください。"; }
            finally { if (snapshot == revision) button.IsEnabled = true; }
        };
    }
}
