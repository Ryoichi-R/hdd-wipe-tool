using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HddWipeTool;

internal sealed class VhdExecution : IJobTarget, IIsolatedVhd
{
    private readonly IVolumeIo io;
    private readonly ITrialIo? trial;
    private readonly Func<CancellationToken, Task<string>> readSnapshot;
    private readonly string image;
    private readonly string directory;
    private readonly string letter;
    private Drive? initial;
    private bool cleaned;
    internal Action<Transfer>? Progress { get; init; }
    private string? volumePath;
    private string Bind(string step) => volumePath != null && !step.Contains(" /p:") ? HddPolicy.Bind(step, letter, volumePath) : step;
    public bool Practice => false;
    public string DescribeStage(string command) => command.StartsWith("diskpart ", StringComparison.Ordinal)
        ? "diskpart /s <スクリプト>\nselect vdisk file=\"<試験用VHD>\"\nclean all" : command.Contains(" /p:")
            ? $"新規VHD区画の排他上書き（ゼロ1回・乱数{Regex.Match(command, @"/p:([0-7]) ").Groups[1].Value}回） → {Bind(Regex.Replace(command, @"/p:\d+", "/q"))}"
            : Bind(command);

    internal VhdExecution(string path, string volume, ITrialIo operations)
    {
        io = trial = operations;
        readSnapshot = ReadSnapshot;
        image = Path.GetFullPath(path);
        directory = Path.GetDirectoryName(image)!;
        if (!Regex.IsMatch(image, @"\A[A-Za-z]:\\[A-Za-z0-9_\\ .-]+\\artifacts\\vhd-[a-f0-9]{32}\\test\.vhd\z")
            || !Regex.IsMatch(volume, @"\A[D-Z]\z") || trial.ImageLength(image) != VhdTrial.Capacity + 512)
            throw new InvalidDataException("試験用固定VHDの条件を満たしていません");
        for (var d = new DirectoryInfo(directory); d != null; d = d.Parent)
            if (d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("リンクは使用できません");
        letter = volume;
    }

    internal VhdExecution(string volume, IVolumeIo operations, Func<CancellationToken, Task<string>> inspect)
    {
        letter = volume;
        io = operations;
        readSnapshot = inspect;
        image = directory = "";
    }

    private const string Guard = """
        $ErrorActionPreference='Stop'
        [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
        $path='__IMAGE__'
        $image=Get-DiskImage -ImagePath $path
        $items=@($image|Get-Disk)
        if(!$image.Attached -or $image.ImagePath -ne $path -or $image.Size -ne 512MB -or $items.Count -ne 1){throw 'image'}
        $d=$items[0]
        if([string]$d.BusType -notin '15','File Backed Virtual' -or $d.IsSystem -ne $false -or $d.IsBoot -ne $false -or
            $d.IsReadOnly -ne $false -or $d.IsOffline -ne $false -or !$d.UniqueId -or $d.Number -lt 1 -or
            $d.Size -ne 512MB -or $image.DevicePath -ne ('\\.\PhysicalDrive'+$d.Number)){throw 'disk'}
        $regions=@()
        if(__RAW__){
            if($d.PartitionStyle -ne 'RAW' -or $d.NumberOfPartitions -ne 0){throw 'not raw'}
        }else{
            $p=Get-Partition -DriveLetter '__LETTER__'
            if($p.DiskNumber -ne $d.Number -or $p.IsBoot -or $p.IsSystem -or $p.IsReadOnly -or !$p.Guid -or
                $d.PartitionStyle -ne 'GPT' -or $env:SystemDrive -eq '__LETTER__:' -or (Test-Path -LiteralPath '__LETTER__:\Windows') -or
                (Get-CimInstance Win32_PageFileUsage|Where-Object Name -like '__LETTER__:*')){throw 'volume'}
            $v=$p|Get-Volume
            if($v.FileSystem -ne 'NTFS' -or $v.FileSystemLabel -ne 'ERASED'){throw 'filesystem'}
            $regions=@($d|Get-Partition|Sort-Object Offset|ForEach-Object {
                [pscustomobject]@{Offset=$_.Offset;Size=$_.Size;Letter=([string]$_.DriveLetter).Trim([char]0);Id=[string]$_.Guid;Type=[string]$_.Type}
            })
        }
        [pscustomobject]@{Number=$d.Number;Model='Test VHD';Serial=[IO.Path]::GetFileName([IO.Path]::GetDirectoryName($path));Key=[string]$d.UniqueId;Size=$d.Size;Bus='FileBackedVirtual';Media='HDD';Block='';Parts=$regions;VolumePath=if(__RAW__){$null}else{[string]$v.Path}}|ConvertTo-Json -Depth 4 -Compress
        """;

    private async Task<string> ReadSnapshot(CancellationToken token)
    {
        string script = Guard.Replace("__IMAGE__", image).Replace("__LETTER__", letter).Replace("__RAW__", cleaned ? "$true" : "$false");
        var info = Commands.PowerShell(script, directory);
        info.StandardOutputEncoding = Encoding.UTF8;
        var (code, output) = await Launch(info, token, false, false);
        if (code != 0) throw new IOException("VHD再照合失敗");
        return output;
    }

    public async Task<Drive> InspectAsync(CancellationToken token)
    {
        var output = await readSnapshot(token);
        var disk = JsonSerializer.Deserialize<Drive>(output) ?? throw new InvalidDataException();
        if (disk is not { Number: > 0, Bus: "FileBackedVirtual", Model: "Test VHD", Size: VhdTrial.Capacity, Parts: not null } ||
            !disk.SameDevice(disk)) throw new InvalidDataException("試験対象が不正です。");
        if (!cleaned)
        {
            using var parsed = JsonDocument.Parse(output);
            string actual = parsed.RootElement.GetProperty("VolumePath").GetString() ?? throw new InvalidDataException();
            if (disk.Parts.Count(p => p.Letter == letter) != 1) throw new InvalidDataException("対象区画が一意ではありません。");
            if (actual.Length != 49 || !actual.StartsWith(@"\\?\Volume{", StringComparison.Ordinal) ||
                !actual.EndsWith(@"}\", StringComparison.Ordinal) ||
                !Guid.TryParseExact(actual.Substring(11, 36), "D", out var id) || id == Guid.Empty)
                throw new InvalidDataException("ボリューム名が不正です。");
            if (volumePath != null && volumePath != actual) throw new IOException("ボリュームが変更されました");
            volumePath = actual;
        }
        initial ??= disk;
        return disk;
    }

    private const string FormatScript = """
        $ErrorActionPreference='Stop'
        $path=Join-Path $PWD.Path 'test.vhd'
        $image=Get-DiskImage -ImagePath $path
        $disks=@($image|Get-Disk)
        if(!$image.Attached -or $image.ImagePath -ne $path -or $image.Size -ne 512MB -or $disks.Count -ne 1){throw 'image'}
        $d=$disks[0]
        if([string]$d.BusType -notin '15','File Backed Virtual' -or $d.IsSystem -ne $false -or $d.IsBoot -ne $false -or
           $d.IsReadOnly -ne $false -or $d.IsOffline -ne $false -or $d.Number -ne __NUMBER__ -or
           $d.Size -ne 512MB -or $d.PartitionStyle -ne 'GPT' -or $image.DevicePath -ne ('\\.\PhysicalDrive'+$d.Number) -or
           [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string]$d.UniqueId)) -cne '__KEY__'){throw 'disk'}
        $parts=@($d|Get-Partition|Where-Object { $_.DriveLetter -eq '__LETTER__' })
        if($parts.Count -ne 1){throw 'partition'}
        $p=$parts[0]
        if($p.DiskNumber -ne $d.Number -or $p.Offset -ne __OFFSET__ -or $p.Size -ne __SIZE__ -or
           $p.IsReadOnly -ne $false -or $p.IsBoot -ne $false -or $p.IsSystem -ne $false -or !$p.Guid -or
           [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string]$p.Guid)) -cne '__PART__'){throw 'changed'}
        $volumes=@($p|Get-Volume)
        if($volumes.Count -ne 1 -or $volumes[0].Path -ne '__VOLUME__' -or $volumes[0].DriveLetter -ne '__LETTER__'){throw 'volume'}
        $volumes[0] | Format-Volume -FileSystem NTFS -NewFileSystemLabel ERASED -Confirm:$false | Out-Null
        """;

    private static string FormatCommand(Drive disk, string letter, string path)
    {
        var part = disk.Parts.Single(p => p.Letter == letter);
        static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
        return FormatScript.Replace("__NUMBER__", disk.Number.ToString()).Replace("__KEY__", Encode(disk.Key))
            .Replace("__PART__", Encode(part.Id)).Replace("__OFFSET__", part.Offset.ToString())
            .Replace("__SIZE__", part.Size.ToString()).Replace("__VOLUME__", path).Replace("__LETTER__", letter);
    }

    private ProcessStartInfo Tool(string program, params string[] args)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program)) { WorkingDirectory = directory };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    private async Task<(int Code, string Output)> Launch(ProcessStartInfo info, CancellationToken token, bool volumeCommand, bool keepLog = true)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(20));
        CommandResult result;
        try
        {
            result = volumeCommand
                ? await VolumeGuard.Start(io, info, letter, volumePath, deadline.Token)
                : await io.Run(info, deadline.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("VHD工程がタイムアウトしました。");
        }
        if (keepLog || result.Code != 0)
        {
            await using var log = new FileStream(Path.Combine(directory, $"command-{Guid.NewGuid():N}.log"), FileMode.CreateNew, FileAccess.Write);
            await log.WriteAsync(Encoding.UTF8.GetBytes($"{DateTimeOffset.Now:o} {Path.GetFileName(info.FileName)} exit={result.Code}\n{result.Output}\n{result.Error}\n"));
        }
        return (result.Code, result.Output);
    }

    public async Task<int> ExecuteAsync(Request request, int index, CancellationToken token)
    {
        if (initial == null || !request.Approval.Accepts(initial) || cleaned || request.Label != "ERASED")
            throw new InvalidOperationException();
        string step = request.Steps()[index];
        if (!initial.SameDevice(await InspectAsync(token))) throw new IOException("VHDの構成が変わりました。");
        if (request.Method == Method.Disk)
        {
            if (image.Length == 0) throw new InvalidOperationException();
            string file = Path.Combine(directory, $"clean-{Guid.NewGuid():N}.txt");
            using var script = Commands.Script(file, $"select vdisk file=\"{image}\"\r\nclean all\r\n");
            if (!initial.SameDevice(await InspectAsync(token))) throw new IOException("VHD changed");
            int code = (await Launch(Tool("diskpart.exe", "/s", file), token, false)).Code;
            if (code == 0)
            {
                cleaned = true;
                await Task.Delay(1500, token);
            }
            return code;
        }
        if (request.Letter != letter) throw new InvalidOperationException();
        if (request.Method is Method.Zero or Method.Strong)
        {
            await Task.Run(() => io.Overwrite(initial, letter, volumePath!,
                request.Method == Method.Strong ? request.Count : 0, Progress, token), token);
            step = Simulation.Create(initial, letter, Method.Quick, 1, request.Label).Commands;
        }
        if (volumePath == null) throw new InvalidDataException();
        var operation = Bind(step).Split(' ')[0];
        int result = operation switch
        {
            "format" => (await Launch(Commands.PowerShell(FormatCommand(initial, letter, volumePath), directory), token, true)).Code,
            "cipher" => (await Launch(Tool("cipher.exe", "/w:" + volumePath), token, true)).Code,
            _ => throw new InvalidOperationException()
        };
        if (result == 0 && !initial.SameDevice(await InspectAsync(token))) throw new IOException("工程後の構成不一致");
        return result;
    }

    public async Task<CheckResult> VerifyAsync(CheckMode mode, long size, CancellationToken token)
    {
        if (!cleaned || initial == null || trial == null || size != initial.Size) throw new InvalidOperationException();
        await using var stream = trial.OpenRead($@"\\.\PhysicalDrive{initial.Number}");
        var expected = initial with { Parts = [] };
        if (!expected.SameDevice(await InspectAsync(token))) throw new IOException("検証対象が変更されました");
        var result = await ZeroCheck.ReadAsync(stream, size, mode, 512, token, Progress);
        if (!expected.SameDevice(await InspectAsync(token))) throw new IOException("検証中に構成変更");
        return result;
    }
}

public static class VhdAcceptance
{
    public static Task<Job> RunAsync(string image, string letter, Method method, CancellationToken token) =>
        throw new InvalidOperationException("試験対象は新規作成するVHDだけです。");

    internal static async Task<Job> RunTracked(ITrialIo io, string image, string letter, Method method, Action<Job> update, CancellationToken token, Action<Transfer>? progress = null, CheckMode? mode = null, int count = 1)
    {
        if (!VhdTrial.ValidPasses(method, count)) throw new ArgumentOutOfRangeException(nameof(count));
        var target = new VhdExecution(image, letter, io) { Progress = progress };
        var disk = await target.InspectAsync(token);
        var volume = method == Method.Disk ? "" : letter;
        var plan = Simulation.Create(disk, volume, method, count, "ERASED");
        var request = new Request(new Approval(disk, plan, true, false, plan.Confirmation), volume, method, count, "ERASED",
            mode ?? (method == Method.Disk ? CheckMode.All : CheckMode.None));
        var journal = new Journal(Path.Combine(Path.GetDirectoryName(image)!, "journal"));
        return await Jobs.RunAsync(request, target, journal, update, token);
    }
}
