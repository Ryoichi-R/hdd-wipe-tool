namespace HddWipeTool;

public record Approval(Drive Device, Simulation Plan, bool Backup, bool Ssd, string Text)
{
    public bool Accepts(Drive current) => Backup && (Device.Media != "SSD" || Ssd)
        && Device.SameDevice(current) && Plan.Matches(Text);
}

public static class Inspection
{
    public static string Scan(DirectoryInfo root, CancellationToken token)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);
        long files = 0, dirs = 0, bytes = 0, skipped = 0;
        var top = new Dictionary<string, long>();
        FileInfo? recent = null;
        DateTime latest = DateTime.MinValue;
        bool trash = false;
        while (pending.TryPop(out var dir))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) { skipped++; continue; }
                foreach (var entry in dir.EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) { skipped++; continue; }
                        if (entry is DirectoryInfo child)
                        {
                            dirs++;
                            if (dir == root) top.TryAdd(child.Name, 0);
                            pending.Push(child);
                        }
                        else if (entry is FileInfo file)
                        {
                            long size = file.Length;
                            files++;
                            bytes += size;
                            if (dir != root)
                            {
                                var first = Path.GetRelativePath(root.FullName, file.FullName).Split(Path.DirectorySeparatorChar)[0];
                                top[first] = top.GetValueOrDefault(first) + size;
                                trash |= first.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase);
                            }
                            if (file.LastWriteTime > latest) { latest = file.LastWriteTime; recent = file; }
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
        }
        return $"ファイル {files:N0} 件、フォルダー {dirs:N0} 件、合計 {bytes:N0} B、未確認（リンク・読取不可）{skipped:N0} 件\n" +
            $"ごみ箱 {(trash ? "データあり" : skipped > 0 ? "未確認" : "検出なし")}\n" +
            (recent == null ? "" : $"最新 {latest:g}  {recent.FullName}\n") +
            string.Join("\n", top.OrderByDescending(x => x.Value).Take(8).Select(x => $"{x.Key}    {x.Value:N0} B"));
    }
}

public enum CheckMode { None, Edges, Sample, All }
public record CheckResult(string Status, long Bytes, long[] Positions);

public static class ZeroCheck
{
    public static async Task<CheckResult> ReadAsync(Stream stream, long size, CheckMode mode,
        int sector, CancellationToken token, Action<Transfer>? progress = null)
    {
        if (mode == CheckMode.None) return new("未検証", 0, []);
        if (size <= 0 || sector is not (512 or 4096) || size % sector != 0 || !Enum.IsDefined(mode))
            throw new ArgumentException("領域またはセクタ境界が不正です");
        var buffer = new byte[1024 * 1024];
        long blocks = (size - 1) / buffer.Length + 1;
        var selected = new SortedSet<long>();
        if (mode == CheckMode.Edges) selected.UnionWith([0, blocks / 2, blocks - 1]);
        if (mode == CheckMode.Sample)
            while (selected.Count < Math.Min(64L, blocks)) selected.Add(Random.Shared.NextInt64(blocks));
        var meter = new Meter("検証読取", mode == CheckMode.All ? size : selected.Sum(i => Math.Min(buffer.Length, size - i * buffer.Length)), progress);
        long read = 0;
        List<long> positions = [];
        try
        {
            for (long i = 0; i < (mode == CheckMode.All ? blocks : selected.Count); i++)
            {
                token.ThrowIfCancellationRequested();
                long index = mode == CheckMode.All ? i : selected.ElementAt((int)i);
                long offset = index * buffer.Length;

                if (stream.Seek(offset, SeekOrigin.Begin) != offset) throw new IOException();
                int length = (int)Math.Min(buffer.Length, size - offset);
                await stream.ReadExactlyAsync(buffer.AsMemory(0, length), token);
                read += length;
                if (mode != CheckMode.All) positions.Add(offset);
                meter.Report(read);
                if (buffer.AsSpan(0, length).ContainsAnyExcept((byte)0)) return new("不一致", read, [.. positions]);
            }
            token.ThrowIfCancellationRequested();
            if (mode == CheckMode.All && read != size) throw new IOException();
            return new(mode == CheckMode.All ? "全領域一致" : "検査した範囲で一致", read, [.. positions]);
        }
        catch (OperationCanceledException) { return new("中断", read, [.. positions]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        { return new("読み取りエラー", read, [.. positions]); }
    }
}
