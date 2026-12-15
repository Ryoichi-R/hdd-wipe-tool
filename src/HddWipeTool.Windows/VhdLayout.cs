namespace HddWipeTool;

public static partial class NewVhdTrial
{
    private const string Initialize = """
        $ErrorActionPreference='Stop'
        $path=Join-Path $PWD.Path 'test.vhd'
        function Confirm-Disk {
            $image=Get-DiskImage -ImagePath $path
            $disks=@($image|Get-Disk)
            if(!$image.Attached -or $image.ImagePath -ne $path -or $image.Size -ne 512MB -or $disks.Count -ne 1){throw 'image'}
            $d=$disks[0]
            if($d.IsBoot -ne $false -or $d.IsSystem -ne $false -or $d.IsOffline -ne $false -or $d.IsReadOnly -ne $false -or
               !$d.UniqueId -or $d.Number -lt 1 -or $d.Size -ne 512MB -or [string]$d.BusType -notin '15','File Backed Virtual' -or
               $image.DevicePath -ne ('\\.\PhysicalDrive'+$d.Number)){throw 'disk'}
            return $d
        }
        $target=Confirm-Disk
        if($target.PartitionStyle -ne 'RAW' -or $target.NumberOfPartitions -ne 0){throw 'not raw'}
        $target|Initialize-Disk -PartitionStyle GPT|Out-Null
        $next=Confirm-Disk
        if($next.UniqueId -ne $target.UniqueId -or $next.Number -ne $target.Number){throw 'id'}
        $part=$next|New-Partition -UseMaximumSize -AssignDriveLetter
        $final=Confirm-Disk
        if($final.Number -ne $target.Number -or $final.UniqueId -ne $target.UniqueId -or !$part.Guid -or $part.DiskNumber -ne $final.Number){throw 'partition'}
        $part|Format-Volume -FileSystem __FS__ -NewFileSystemLabel ERASED -Confirm:$false|Out-Null
        $final=Confirm-Disk
        $parts=@($final|Get-Partition|Where-Object Type -ne 'Reserved')
        if($final.UniqueId -ne $target.UniqueId -or $final.Number -ne $target.Number -or $final.PartitionStyle -ne 'GPT' -or $parts.Count -ne 1 -or $parts[0].Guid -ne $part.Guid){throw 'layout'}
        $v=$parts[0]|Get-Volume
        if($v.FileSystem -ne '__FS__' -or $v.FileSystemLabel -ne 'ERASED' -or !$v.DriveLetter){throw 'filesystem'}
        """;
}
