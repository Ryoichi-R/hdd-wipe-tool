using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HddWipeTool;

public static partial class NewVhdTrial
{
    private const string Setup = """
        $ErrorActionPreference='Stop'
        $path=Join-Path $PWD.Path 'test.vhd'
        function Get-CheckedDisk {
            $i=Get-DiskImage -ImagePath $path
            $disks=@($i|Get-Disk)
            if(!$i.Attached -or $i.ImagePath -ne $path -or $i.Size -ne 512MB -or $disks.Count -ne 1){throw 'image'}
            $d=$disks[0]
            if([string]$d.BusType -notin '15','File Backed Virtual' -or $d.Number -lt 1 -or !$d.UniqueId -or
                $d.Size -ne 512MB -or $d.IsSystem -ne $false -or $d.IsBoot -ne $false -or $d.IsReadOnly -ne $false -or
                $d.IsOffline -ne $false -or $i.DevicePath -ne ('\\.\PhysicalDrive'+$d.Number)){throw 'disk'}
            return $d
        }
        Mount-DiskImage -ImagePath $path -NoDriveLetter | Out-Null
        $d=Get-CheckedDisk
        if($d.PartitionStyle -ne 'RAW' -or $d.NumberOfPartitions -ne 0){throw 'expected raw'}
        $d | Initialize-Disk -PartitionStyle GPT | Out-Null
        $d=Get-CheckedDisk
        $p=if(__PAIR__){ $d | New-Partition -Size 256MB -AssignDriveLetter }
           else{ $d | New-Partition -UseMaximumSize -AssignDriveLetter }
        $letter=[string]$p.DriveLetter
        if(!$p.Guid -or $letter -notmatch '^[D-Z]$'){throw 'partition'}
        function Confirm-Target {
            $now=Get-CheckedDisk
            $a=@(Get-Partition -DriveLetter $letter)
            if($now.UniqueId -ne $d.UniqueId -or $now.Number -ne $d.Number -or $a.Count -ne 1 -or
                $a[0].DiskNumber -ne $d.Number -or $a[0].Guid -ne $p.Guid -or $a[0].Size -ne $p.Size -or
                $a[0].Offset -ne $p.Offset -or $a[0].IsSystem -or $a[0].IsBoot){throw 'changed'}
        }
        Confirm-Target
        $p | Format-Volume -FileSystem NTFS -NewFileSystemLabel 'ERASED' -Confirm:$false | Out-Null
        foreach($size in @(500,4194304)){
            Confirm-Target
            $v=$p|Get-Volume
            if($v.FileSystemLabel -ne 'ERASED' -or $v.FileSystem -ne 'NTFS' -or $v.Path -notmatch '^\\\\\?\\Volume\{[0-9a-f-]+\}\\$'){throw 'volume'}
            $bytes=New-Object byte[] $size
            $needle=[IO.File]::ReadAllBytes((Join-Path $PWD.Path "$size.bin"))
            $needle.CopyTo($bytes,0)
            $name=$v.Path+[guid]::NewGuid().ToString('N')+'.bin'
            $file=[IO.FileStream]::new($name,[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None,4096,[IO.FileOptions]::DeleteOnClose)
            try {
                $file.Write($bytes,0,$bytes.Length)
                $file.Flush($true)
                $file.Position=0
                $copy=New-Object byte[] 32
                if($file.Read($copy,0,32) -ne 32 -or [BitConverter]::ToString($copy) -ne [BitConverter]::ToString($needle)){throw 'marker'}
            }finally{$file.Dispose()}
        }
        Confirm-Target
        if(__PAIR__){
            $pair=Get-CheckedDisk
            if($pair.UniqueId -ne $d.UniqueId -or $pair.Number -ne $d.Number){throw 'identity'}
            $other=$pair | New-Partition -UseMaximumSize -AssignDriveLetter
            Confirm-Target
            if(!$other.Guid -or $other.DiskNumber -ne $d.Number -or $other.Offset -lt ($p.Offset+$p.Size)){throw 'neighbor'}
            $other | Format-Volume -FileSystem NTFS -NewFileSystemLabel PRESERVE -Confirm:$false | Out-Null
            Confirm-Target
            $v2=$other | Get-Volume
            if($v2.FileSystemLabel -ne 'PRESERVE' -or $v2.Path -notmatch '^\\\\\?\\Volume\{[0-9a-f-]+\}\\$'){throw 'witness'}
            $stream=[IO.File]::Open($v2.Path+'witness.bin',[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
            try{
                $bytes=[IO.File]::ReadAllBytes((Join-Path $PWD.Path 'reference.bin'))
                $stream.Write($bytes,0,$bytes.Length)
                $stream.Flush($true)
            }finally{$stream.Dispose()}
            $record=[IO.File]::Open((Join-Path $PWD.Path 'neighbor.txt'),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
            try {
                $encoded=[Text.Encoding]::ASCII.GetBytes($v2.Path)
                $record.Write($encoded,0,$encoded.Length)
            }finally{$record.Dispose()}
        }
        Write-Output $letter
        """;
    private const string Detach = """
        $ErrorActionPreference='Stop'
        $path=Join-Path $PWD.Path 'test.vhd'
        $i=Get-DiskImage -ImagePath $path
        if($i.ImagePath -ne $path){throw 'image'}
        if($i.Attached){Dismount-DiskImage -ImagePath $path|Out-Null}
        if((Get-DiskImage -ImagePath $path).Attached){throw 'detach'}
        """;

    private static async Task<string> Invoke(ITrialIo io, string dir, string? script)
    {
        var info = script != null ? Commands.PowerShell(script, dir) :
            new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "diskpart.exe"))
            {
                WorkingDirectory = dir,
                ArgumentList = { "/s", Path.Combine(dir, "create.txt") }
            };
        using var timer = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        CommandResult result;
        try { result = await io.Run(info, timer.Token); }
        catch (OperationCanceledException) when (timer.IsCancellationRequested)
        {
            throw new IOException("試験準備または切断処理がタイムアウトしました。");
        }
        var (code, output, error) = result;
        if (code != 0)
        {
            await using var log = new FileStream(Path.Combine(dir, $"error-{Guid.NewGuid():N}.log"), FileMode.CreateNew, FileAccess.Write);
            await log.WriteAsync(Encoding.UTF8.GetBytes(output + error));
            throw new IOException(script == Detach ? "切断を確認できません。VHDの接続状態を確認してください。" :
                "VHDの作成または準備に失敗しました。error-*.log を確認してください。");
        }
        return output.Trim();
    }

    private static void RequirePlainFolders(string path)
    {
        for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
            if (d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("リンクは使用できません。");
    }

    public static Task<Job> RunAsync(Method method, Action<string> report, CancellationToken token) =>
        RunConfigured(method, report, token, FinalLayout.Raw, null);

    public static async Task<Job> RunConfigured(Method method, Action<string> report, CancellationToken token,
        FinalLayout layout, Action<Transfer>? progress) =>
        await RunChecked(method, report, token, layout, progress, method == Method.Disk ? CheckMode.All : CheckMode.None);

    public static Task<Job> RunChecked(Method method, Action<string> report, CancellationToken token,
        FinalLayout layout, Action<Transfer>? progress, CheckMode mode) =>
        RunCore(method, report, token, layout, progress, mode, false);

    public static Task<Job> RunStrong(int count, Action<string> report, CancellationToken token,
        Action<Transfer>? progress) =>
        RunCore(Method.Strong, report, token, FinalLayout.Raw, progress, CheckMode.None, false, count);

    public static Task<Job> RunAdjacent(Action<string> report, CancellationToken token) =>
        RunCore(Method.Zero, report, token, FinalLayout.Raw, null, CheckMode.None, true);

    internal static async Task<Job> RunCore(Method method, Action<string> report, CancellationToken token,
        FinalLayout layout, Action<Transfer>? progress, CheckMode mode, bool adjacent, int count = 1, ITrialIo? operations = null)
    {
        if (!VhdTrial.ValidPasses(method, count)) throw new ArgumentOutOfRangeException(nameof(count));
        if (!VhdTrial.ValidCheck(method, layout, mode)) throw new ArgumentException("検証設定が不正です。");
        if (adjacent && method != Method.Zero) throw new ArgumentException("隣接試験は標準方式のみです。");
        ArgumentNullException.ThrowIfNull(report);
        token.ThrowIfCancellationRequested();
        var io = operations ?? new VolumeIo();
        var history = io.History;
        using var lease = history.Lock();
        history.RequireReady();
        string root = io.Root;
        if (!Regex.IsMatch(root, @"\A[A-Za-z]:\\[A-Za-z0-9_\\ .-]+\z") || new DriveInfo(Path.GetPathRoot(root)!).AvailableFreeSpace < 1073741824)
            throw new IOException("保存先のパスまたは空き容量を確認してください（1 GiB以上必要）。");
        RequirePlainFolders(root);
        var id = Guid.NewGuid();
        string dir = Path.Combine(root, $"vhd-{id:N}");
        if (Directory.Exists(dir)) throw new IOException();
        Directory.CreateDirectory(dir);
        RequirePlainFolders(dir);
        string image = Path.Combine(dir, "test.vhd");
        var job = new Job(id, DateTimeOffset.Now, "新規試験VHD", "", method, "512 MiB 仮想ディスク",
            mode, false, []);
        void Record(string text)
        {
            job = job with { Status = text };
            history.Save(job);
            report(text);
        }
        bool detached = true;
        try
        {
            Record("新規VHDを作成中");
            var small = RandomNumberGenerator.GetBytes(32);
            var large = RandomNumberGenerator.GetBytes(32);
            void CreateInput(string name, byte[] bytes)
            {
                using var stream = new FileStream(Path.Combine(dir, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(bytes);
            }
            CreateInput("500.bin", small);
            CreateInput("4194304.bin", large);
            using var creation = Commands.Script(Path.Combine(dir, "create.txt"), $"create vdisk file=\"{image}\" maximum=512 type=fixed\r\n");
            // The open script prevents every parent folder from being renamed until detach.
            RequirePlainFolders(dir);
            token.ThrowIfCancellationRequested();
            await Invoke(io, dir, null);
            if (io.ImageLength(image) != VhdTrial.Capacity + 512) throw new IOException("固定VHDサイズ不一致");
            string identity = io.ImageIdentity(image);
            void RequireSameImage()
            {
                if (io.ImageIdentity(image) != identity) throw new IOException("作成したVHDファイルが差し替えられました。");
            }
            token.ThrowIfCancellationRequested();
            Job result;
            try
            {
                Record("VHDを接続して試験データを準備中");
                token.ThrowIfCancellationRequested();
                byte[] witness = adjacent ? RandomNumberGenerator.GetBytes(4194304) : [];
                if (adjacent) CreateInput("reference.bin", witness);
                RequireSameImage();
                detached = false;
                string letter = await Invoke(io, dir, Setup.Replace("__PAIR__", adjacent ? "$true" : "$false"));
                RequireSameImage();
                async Task CheckNeighbor()
                {
                    var current = await new VhdExecution(image, letter, io).InspectAsync(token);
                    var other = current.Parts.Single(p => p.Letter != "" && p.Letter != letter);
                    var path = File.ReadAllText(Path.Combine(dir, "neighbor.txt"));
                    if (!Regex.IsMatch(path, @"\A\\\\\?\\Volume\{[a-fA-F0-9-]{36}\}\\\z")) throw new InvalidDataException();
                    io.Require(other.Letter, path);
                    using var file = io.OpenRead(path + "witness.bin");
                    if (file.Length != witness.Length) throw new IOException("隣接ファイル長不一致");
                    var copy = new byte[witness.Length];
                    await file.ReadExactlyAsync(copy, token);
                    if (!copy.SequenceEqual(witness)) throw new IOException("隣接区画の照合不一致");
                }
                if (adjacent)
                {
                    await CheckNeighbor();
                    var current = await new VhdExecution(image, letter, io).InspectAsync(token);
                    _ = Simulation.Create(current, letter, method, 1, "ERASED");
                    await CheckNeighbor();
                    Record("プレビュー前後で隣接区画4 MiB一致");
                }
                token.ThrowIfCancellationRequested();
                result = await VhdAcceptance.RunTracked(io, image, letter, method, j =>
                {
                    job = job with { Stages = j.Stages, Verification = j.Verification };
                    Record($"VHD　{method}　工程 {j.Stages.Length}　{j.Status}");
                }, token, progress, mode, count);
                if (adjacent && result.Status == "VHD工程完了") await CheckNeighbor();
                if (layout != FinalLayout.Raw && result.Status == "VHD工程完了")
                {
                    token.ThrowIfCancellationRequested();
                    if (!Finalization.CanInitialize(result)) throw new IOException("全領域一致を確認できません。");
                    var fs = layout == FinalLayout.Ntfs ? "NTFS" : "exFAT";
                    var stage = new Stage($"GPT / {fs} / ERASED", DateTimeOffset.Now);
                    job = job with { Stages = [.. job.Stages, stage] };
                    Record($"GPT・{fs} 再初期化中");
                    token.ThrowIfCancellationRequested();
                    await Invoke(io, dir, Initialize.Replace("__FS__", fs));
                    job = job with { Stages = [.. job.Stages[..^1], stage with { End = DateTimeOffset.Now, Code = 0 }] };
                    Record($"GPT・{fs} 照合済み");
                }
            }
            finally
            {
                if (!detached) await Invoke(io, dir, Detach);
                detached = true;
            }
            if (result.Status != "VHD工程完了") return Finish(result.Status);
            Record("切断済みVHDでマーカーを検索中");
            var message = await Task.Run(() =>
            {
                using var stream = io.OpenRead(image);
                RequireSameImage();
                bool Found(byte[] marker) => MarkerCheck.Scan(stream, VhdTrial.Capacity, marker, token).MatchOffset != null;
                return VhdTrial.Evaluate(method, Found(small), Found(large), job.Verification, mode);
            }, token);
            token.ThrowIfCancellationRequested();
            return Finish(method == Method.Disk ? $"{message}　最終状態 {layout}" : adjacent ? message + "　隣接区画4 MiB一致" : message, true);
        }
        catch (OperationCanceledException) when (detached) { return Finish("中断"); }
        catch
        {
            if (detached) Finish("試験失敗");
            else { job = job with { End = null }; Record("切断未確認"); }
            throw;
        }
        Job Finish(string status, bool known = false)
        {
            job = job with { End = DateTimeOffset.Now, ResultKnown = known };
            Record(status);
            return job;
        }
    }
}
