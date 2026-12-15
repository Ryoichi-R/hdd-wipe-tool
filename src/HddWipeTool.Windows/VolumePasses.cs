using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace HddWipeTool;

internal static class VolumePasses
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, IntPtr input, int length,
        [Out] byte[]? buffer, int size, out int used, IntPtr overlapped);

    private static void Control(Stream stream, uint code, byte[]? data)
    {
        var handle = ((FileStream)stream).SafeFileHandle;
        if (!DeviceIoControl(handle, code, IntPtr.Zero, 0, data, data?.Length ?? 0, out var used, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (data != null && used < 32) throw new IOException("ディスク範囲を確認できません。");
    }

    internal static void Overwrite(IVolumeIo io, Drive disk, string letter, string path, int random,
        Action<Transfer>? progress, CancellationToken token) =>
        Run(io, disk, letter, path, random, progress, token,
            name => new FileStream(name, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, 1, FileOptions.WriteThrough), Control);

    internal static void Run(IVolumeIo io, Drive disk, string letter, string path, int random,
        Action<Transfer>? progress, CancellationToken token, Func<string, Stream> open, Action<Stream, uint, byte[]?> control)
    {
        if (disk.Bus != "FileBackedVirtual" || disk.Size != VhdTrial.Capacity || disk.Model != "Test VHD" ||
            disk.Number < 1 || disk.Block != "" || random is < 0 or > 7 || path.Length != 49 || !Guid.TryParseExact(path.Substring(11, 36), "D", out var id) || id == Guid.Empty ||
            !path.StartsWith(@"\\?\Volume{") || !path.EndsWith(@"}\")) throw new ArgumentException();
        token.ThrowIfCancellationRequested();
        if (!Regex.IsMatch(letter, @"\A[D-Z]\z") || !disk.SameDevice(disk)) throw new ArgumentException();
        _ = disk.Layout().ToArray();
        var part = disk.Parts.Single(p => p.Letter == letter);
        if (part.Offset <= 0 || part.Offset % 512 != 0 || part.Size % 512 != 0 || string.IsNullOrWhiteSpace(part.Id))
            throw new IOException("区画の境界が不正です。");
        io.Require(letter, path);
        using var volume = open(path.TrimEnd('\\'));
        void CheckExtent()
        {
            var extent = new byte[64];
            control(volume, 0x00560000, extent);
            if (BitConverter.ToInt32(extent) != 1 || BitConverter.ToInt32(extent, 8) != disk.Number ||
                BitConverter.ToInt64(extent, 16) != part.Offset || BitConverter.ToInt64(extent, 24) != part.Size)
                throw new IOException("物理区画が一致しません。");
        }
        CheckExtent();
        token.ThrowIfCancellationRequested();
        control(volume, 0x00090018, null); // FSCTL_LOCK_VOLUME
        CheckExtent();
        io.Require(letter, path);
        token.ThrowIfCancellationRequested();
        control(volume, 0x00090020, null); // FSCTL_DISMOUNT_VOLUME
        control(volume, 0x00090083, null); // FSCTL_ALLOW_EXTENDED_DASD_IO
        var data = new byte[1024 * 1024];
        for (int pass = 0; pass <= random; pass++)
        {
            long written = 0;
            string stage = pass == 0 ? "ゼロ書込" : $"乱数書込 {pass}";
            var meter = new Meter(stage, part.Size, progress);
            if (volume.Seek(0, SeekOrigin.Begin) != 0) throw new IOException();
            while (written < part.Size)
            {
                token.ThrowIfCancellationRequested();
                int n = (int)Math.Min(data.Length, part.Size - written);
                if (pass > 0) RandomNumberGenerator.Fill(data.AsSpan(0, n));
                VolumeGuard.Write(io, volume, letter, path, data, n, token);
                written += n;
                meter.Report(written);
            }
            if (volume is FileStream file) file.Flush(true);
            else volume.Flush();
        }
    }
}
