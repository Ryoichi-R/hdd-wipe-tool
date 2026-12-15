using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace HddWipeTool;

public partial class MainWindow : Window
{
    [STAThread]
    public static void Main()
    {
        using var singleton = new Mutex(true, @"Local\HddWipeTool.Desktop", out bool first);
        if (!first) { MessageBox.Show("HDD消去ツールはすでに起動しています。"); return; }
        try { new Application().Run(new MainWindow()); }
        finally { singleton.ReleaseMutex(); }
    }

    private readonly ListBox disks = new() { Height = 125 };
    private readonly ComboBox scope = new(), method = new(), count = new();
    private readonly TextBox label = new() { Text = "ERASED", MaxLength = 32 };
    private readonly TextBlock message = new(), warning = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox result = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MinHeight = 220 };
    private readonly Grid bar = new() { Height = 26 };
    private readonly Button refresh = new() { Content = "一覧を再取得", Padding = new Thickness(12, 5, 12, 5) };
    private Drive[]? previous;
    private static readonly string RegistryPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HddWipeTool", "protected.json");

    private static ProtectionList Protected() => ProtectionList.Read(RegistryPath);

    private async Task ToggleProtection()
    {
        if (Selected is not Drive d || string.IsNullOrWhiteSpace(d.Key) || string.IsNullOrWhiteSpace(d.Serial)
            || d.Block.Contains("重複"))
        {
            MessageBox.Show("識別情報が一意のディスクを選択してください。");
            return;
        }
        try
        {
            using var protectionLease = journal.Lock();
            var set = Protected();
            bool remove = set.Contains(d);
            if (MessageBox.Show($"{d}\n利用者保護を{(remove ? "解除" : "登録")}しますか？ システム保護は変更されません。",
                "保護設定", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes
                || Selected != d) return;
            set.Set(d, !remove);
            await Reload();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message); }
    }
    private bool busy, pending;

    public MainWindow() : this(Journal.Desktop) { }

    internal MainWindow(Journal history)
    {
        journal = history;
        Title = $"HDD消去ツール  {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}   |   実機は読み取り専用";
        Width = 980; Height = 810; MinWidth = 720;
        FontFamily = new FontFamily("Yu Gothic UI"); FontSize = 15;
        Background = Brushes.AliceBlue;
        var stack = new StackPanel { Margin = new Thickness(26) };
        Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        void Heading(string text) => stack.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 12, 0, 6),
            Foreground = Brushes.MidnightBlue
        });
        Heading("01    接続ディスク     /     実物のシリアル番号と照合してください");
        var protect = new Button { Content = "設定   /   選択したディスクの保護登録・解除", Padding = new Thickness(12, 5, 12, 5) };
        protect.Click += async (_, _) => await ToggleProtection();
        stack.Children.Add(new WrapPanel { Children = { refresh, protect } });
        AddFormatMonitor(stack); AddTrial(stack); AddHistory(stack); stack.Children.Add(message);
        stack.Children.Add(disks); AddUsbPanel(stack);
        var health = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var power = new TextBlock { TextWrapping = TextWrapping.Wrap };
        stack.Children.Add(health);
        stack.Children.Add(power);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        var previousSupply = SystemParameters.PowerLineStatus;
        bool disconnected = false;
        void UpdatePower()
        {
            var supply = SystemParameters.PowerLineStatus;
            if (previousSupply == PowerLineStatus.Online && supply == PowerLineStatus.Offline) disconnected = true;
            if (supply == PowerLineStatus.Online) disconnected = false;
            previousSupply = supply;
            power.Foreground = supply == PowerLineStatus.Online ? Brushes.SeaGreen : Brushes.Firebrick;
            power.Text = supply switch
            {
                PowerLineStatus.Online => "電源　AC接続",
                PowerLineStatus.Offline => disconnected ? "AC電源が切断されました。電源を接続してください。" : "バッテリー駆動中です。電源を接続してください。",
                _ => "電源状態を確認できません。"
            };
        }
        timer.Tick += (_, _) => UpdatePower();
        Closed += (_, _) => timer.Stop();
        UpdatePower();
        timer.Start();
        disks.SelectionChanged += (_, _) =>
        {
            health.Text = Selected is Drive d ? d.Health?.Summary ?? "健康状態・温度・通電時間・エラー数は取得不能です。" : "";
            health.Foreground = Selected?.Health?.State is "Warning" or "Unhealthy" ? Brushes.Firebrick : Brushes.MidnightBlue;
        };
        Heading("02    対象範囲と方式");
        AddGuidance(stack);
        var row = new WrapPanel();
        stack.Children.Add(row);
        void Field(string title, Control control, double width)
        {
            var cell = new StackPanel { Width = width, Margin = new Thickness(0, 0, 12, 12) };
            cell.Children.Add(new TextBlock { Text = title });
            control.Height = 32;
            cell.Children.Add(control);
            row.Children.Add(cell);
        }
        Field("範囲", scope, 200); Field("方式", method, 220);
        Field("乱数回数", count, 90); Field("NTFS ラベル", label, 170);
        count.ItemsSource = Enumerable.Range(1, 7); count.SelectedIndex = 0;
        stack.Children.Add(warning);
        Heading("03    シミュレーション     /     赤は対象、緑は保持、灰色は対象外、斜線は未割り当て等");
        stack.Children.Add(bar);
        stack.Children.Add(result); AddChecks(stack);
        disks.SelectionChanged += (_, _) =>
        {
            scope.Items.Clear();
            warning.Text = "";
            if (Selected is not Drive d) return;
            warning.Foreground = d.Media == "SSD" ? Brushes.Firebrick : Brushes.DarkGoldenrod;
            warning.Text = d.Media switch
            {
                "SSD" => "SSD は上書きしてもデータが残る可能性があり、寿命を縮めます。メーカーの Secure Erase を確認してください。",
                "不明" => "媒体不明。USBメモリやSSDでは上書き後も内部にデータが残る可能性があります。",
                _ => ""
            };
            scope.Items.Add("物理ディスク全体");
            foreach (var p in d.Parts.Where(p => p.Letter.Length == 1)) scope.Items.Add(p.Letter + ":");
            Render();
        };
        scope.SelectionChanged += (_, _) =>
        {
            method.ItemsSource = scope.SelectedIndex switch
            {
                0 => new[] { "ディスク全体" },
                > 0 => new[] { "簡易（消去ではない）", "記事方式", "標準", "強" },
                _ => Array.Empty<string>()
            };
            ApplyScope(); Render();
        };
        method.SelectionChanged += (_, _) => Render();
        count.SelectionChanged += (_, _) => Render();
        label.TextChanged += (_, _) => Render();
        refresh.Click += async (_, _) => await Reload();
        Loaded += async (_, _) =>
        {
            ((HwndSource)PresentationSource.FromVisual(this)).AddHook(DeviceChange);
            await Reload();
        };
    }

    private Drive? Selected => (disks.SelectedItem as ListBoxItem)?.Tag as Drive;

    private IntPtr DeviceChange(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x219 && w.ToInt64() is 7 or 0x8000 or 0x8004)
        {
            disks.Items.Clear();
            Render();
            Dispatcher.InvokeAsync(Reload, DispatcherPriority.Background);
        }
        return IntPtr.Zero;
    }

    private async Task Reload()
    {
        if (busy) { pending = true; return; }
        busy = true; refresh.IsEnabled = false;
        try
        {
            do
            {
                pending = false;
                disks.Items.Clear(); Render();
                message.Text = "ディスク情報を取得中…";
                var registry = Protected();
                var drives = (await Inventory.Read()).Select(d => registry.Contains(d)
                    ? d with { Block = d.Block + " 利用者保護" } : d).ToArray();
                if (pending) continue;
                foreach (var d in drives)
                {
                    bool added = previous != null && !previous.Any(x => x.Key == d.Key && x.Serial == d.Serial);
                    disks.Items.Add(new ListBoxItem
                    {
                        Content = (added ? "新規接続   " : "") + d,
                        Tag = d,
                        Foreground = d.Block != "" ? Brushes.DimGray : added ? Brushes.Teal : Brushes.Black,
                        FontWeight = added ? FontWeights.Bold : FontWeights.Normal
                    });
                }
                previous = drives;
                message.Text = $"{drives.Length} 台   |   対象外の機器も影響範囲の確認のみ可能です";
            } while (pending);
        }
        catch (Exception ex) { message.Text = ex.Message; }
        finally { busy = false; refresh.IsEnabled = true; }
    }

    private static Brush RegionBrush(Brush fill, bool hatch)
    {
        if (!hatch) return fill;
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(fill, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        drawing.Children.Add(new GeometryDrawing(null, new Pen(Brushes.White, 1),
            new LineGeometry(new Point(0, 8), new Point(8, 0))));
        return new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 8, 8)
        };
    }

    private void Render()
    {
        currentPlan = null; ResetChecks(); bar.Children.Clear(); bar.ColumnDefinitions.Clear();
        result.Text = "ディスク、範囲、方式を選択してください。ディスクへの変更なし。";
        count.IsEnabled = method.SelectedIndex == 3;
        label.IsEnabled = scope.SelectedIndex > 0;
        if (Selected is not Drive d) return;
        try
        {
            bool whole = scope.SelectedIndex == 0;
            string letter = scope.SelectedIndex > 0 ? scope.SelectedItem!.ToString()![..1] : "";
            var rows = new List<string>();
            foreach (var part in d.Layout())
            {
                bool target = whole || (letter != "" && part.Letter == letter);
                string state = scope.SelectedIndex < 0 ? "未選択" : target ? "対象" : "保持";
                string line = $"{state}    {part.Letter}   {part.Type}    {part.Size / 1e6:N1} MB    開始 {part.Offset:N0} B";
                rows.Add(line);
                var cell = new Border
                {
                    ToolTip = line,
                    BorderBrush = Brushes.White,
                    BorderThickness = new Thickness(0.5),
                    Background = RegionBrush(d.Block != "" || scope.SelectedIndex < 0 ? Brushes.Gray : target ? Brushes.Firebrick : Brushes.SeaGreen, part.Type == "未割り当て等")
                };
                Grid.SetColumn(cell, bar.ColumnDefinitions.Count);
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)part.Size / d.Size, GridUnitType.Star) });
                bar.Children.Add(cell);
            }
            result.Text = $"{d}\n" + string.Join("\n", rows);
            if (method.SelectedIndex < 0) return;
            var plan = Simulation.Create(d, letter, whole ? Method.Disk : (Method)method.SelectedIndex,
                count.SelectedIndex + 1, whole ? "ERASED" : label.Text);
            currentPlan = new Request(new Approval(d, plan, false, false, ""), letter,
                whole ? Method.Disk : (Method)method.SelectedIndex, count.SelectedIndex + 1,
                whole ? "ERASED" : label.Text, whole ? (CheckMode)checkChoice.SelectedIndex : CheckMode.None);
            var time = TimeSpan.FromSeconds((double)plan.Bytes / 1e8);
            string eta = plan.Bytes == 0 ? "未算入" : $"{time.TotalHours:N2} 時間   終了目安 {DateTime.Now.Add(time):yyyy/MM/dd HH:mm:ss}";
            result.Text += $"\n\n{plan.Note}\n{plan.Commands}\n\n予定 {plan.Bytes / 1000000000m:N2} GB   100 MB/s換算   {eta}\nクイック処理は未算入。{VerificationEstimate(d, whole)}\n電源 {SystemParameters.PowerLineStatus}\nディスクへの変更なし";
        }
        catch (Exception ex) { result.Text = ex.Message; }
    }
}
