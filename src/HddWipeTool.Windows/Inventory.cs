using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace HddWipeTool;

public static class Inventory
{
    private const string Query = """
        $ErrorActionPreference='Stop'
        [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
        $physical=@(Get-PhysicalDisk)
        $pages=@(Get-CimInstance Win32_PageFileUsage | ForEach-Object {$_.Name.Substring(0,1)})
        $reserved=$pages+@($env:SystemRoot.Substring(0,1),$env:LOCALAPPDATA.Substring(0,1),$PWD.Path.Substring(0,1))
        $items=@(foreach($d in Get-Disk){
            $why=@()
            if($d.IsBoot -ne $false -or $d.IsSystem -ne $false){$why+='システム'}
            if($d.IsOffline -ne $false){$why+='オフライン'}
            if($d.IsReadOnly -ne $false){$why+='読み取り専用'}
            if($d.BusType -eq 'Spaces'){$why+='記憶域スペース'}
            if(!$d.UniqueId -or !$d.SerialNumber){$why+='識別情報不足'}
            $m=@($physical | Where-Object {$_.UniqueId -and $_.UniqueId -eq $d.UniqueId})
            $media=if($m.Count -eq 1 -and $m[0].MediaType -in 'HDD','SSD'){[string]$m[0].MediaType}else{'不明'}
            $health=$null
            if ($m.Count -eq 1 -and $d.UniqueId -and $d.SerialNumber -and ([string]$m[0].SerialNumber).Trim() -eq ([string]$d.SerialNumber).Trim() -and $m[0].Size -eq $d.Size) {
                $counter=$null
                try { $counter=$m[0] | Get-StorageReliabilityCounter -ErrorAction Stop } catch { $counter=$null }
                $health=[pscustomobject]@{State=[string]$m[0].HealthStatus;Temperature=$counter.Temperature;Hours=$counter.PowerOnHours;ReadErrors=$counter.ReadErrorsUncorrected;WriteErrors=$counter.WriteErrorsUncorrected}
            }
            $parts=@(if(!$d.IsOffline -and $d.PartitionStyle -ne 'RAW'){
                foreach($p in (Get-Partition -DiskNumber $d.Number | Sort-Object Offset)){
                    $l=([string]$p.DriveLetter).Trim([char]0)
                    if($l -and $l -in $reserved){$why+='使用中'}
                    if($l -and (Test-Path -LiteralPath ($l+':\Windows'))){$why+='Windows'}
                    if($p.IsReadOnly){$why+='読み取り専用区画'}
                    $id=[string]$p.Guid
                    if ($d.PartitionStyle -eq 'MBR' -and $d.Signature) {
                        $id='MBR:{0}:{1}:{2}:{3}' -f $d.Signature,$p.PartitionNumber,$p.Offset,$p.Size
                    }
                    $fs=''
                    $facts=$null
                    if ($l) {
                        try {
                            $v=$p|Get-Volume -ErrorAction Stop
                            $fs=[string]$v.FileSystem
                            if($media -eq 'HDD' -and $fs -eq 'NTFS' -and $why.Count -eq 0){
                                $basic=($d.PartitionStyle -eq 'GPT' -and ([string]$p.GptType).Trim('{}') -eq 'ebd0a0a2-b9e5-4433-87c0-68b6b72699c7') -or
                                    ($d.PartitionStyle -eq 'MBR' -and $p.CimInstanceProperties['MbrType'].Value -eq 7)
                                $vol=@(Get-CimInstance Win32_Volume -Filter ("DriveLetter='"+$l+":'"))
                                $safe=$vol.Count -eq 1 -and $vol[0].DeviceID -eq $v.Path -and $vol[0].BootVolume -eq $false -and
                                    $vol[0].SystemVolume -eq $false -and $vol[0].PageFilePresent -eq $false
                                $encryption=@(Get-CimInstance -Namespace 'root\CIMV2\Security\MicrosoftVolumeEncryption' -ClassName Win32_EncryptableVolume -Filter ("DriveLetter='"+$l+":'") -ErrorAction Stop)
                                $plain=$encryption.Count -eq 1 -and $encryption[0].DeviceID -eq $v.Path -and $encryption[0].ConversionStatus -eq 0
                                $facts=[pscustomobject]@{Path=[string]$v.Path;Label=[string]$v.FileSystemLabel;Basic=[bool]$basic;
                                    Writable=($p.IsReadOnly -ne $true -and $p.IsOffline -ne $true -and $p.IsHidden -ne $true);
                                    Unlocked=($plain -and $safe -and [IO.Directory]::Exists($l+':\') -and $v.DriveLetter -eq $l);
                                    Healthy=($v.HealthStatus -eq 'Healthy')}
                            }
                        } catch { $facts=$null }
                    }
                    [pscustomobject]@{Offset=$p.Offset;Size=$p.Size;Letter=$l;Id=$id;Type=[string]$p.Type;FileSystem=$fs;Facts=$facts}
                }
            })
            if(!$d.IsOffline -and $d.PartitionStyle -ne 'RAW' -and $parts.Count -ne $d.NumberOfPartitions){$why+='区画情報不足'}
            [pscustomobject]@{Number=$d.Number;Model=[string]$d.FriendlyName;Serial=([string]$d.SerialNumber).Trim();Key=[string]$d.UniqueId;Size=$d.Size;Bus=[string]$d.BusType;Media=$media;Block=($why -join ' / ');Parts=$parts;Health=$health;Style=[string]$d.PartitionStyle}
        })
        ConvertTo-Json -InputObject $items -Depth 5 -Compress
        """;

    public static Task<Drive[]> Read() => Read(Commands.Run, default);

    internal static async Task<Drive[]> Read(Func<ProcessStartInfo, CancellationToken, Task<CommandResult>> run, CancellationToken token)
    {
        var info = Commands.PowerShell(Query, AppContext.BaseDirectory);
        info.StandardOutputEncoding = Encoding.UTF8;
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromSeconds(45));
        CommandResult result;
        try { result = await run(info, timer.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new IOException("取得タイムアウト"); }
        if (result.Code != 0) throw new IOException("ストレージ情報を取得できません。");
        var drives = JsonSerializer.Deserialize<Drive[]>(result.Output) ?? throw new InvalidDataException();
        return drives.Select(d => drives.Count(x => string.Equals(x.Key?.Trim(), d.Key?.Trim(), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(x.Serial?.Trim(), d.Serial?.Trim(), StringComparison.OrdinalIgnoreCase)) > 1
            ? d with { Block = d.Block + " 識別重複" } : d).ToArray();
    }
}
