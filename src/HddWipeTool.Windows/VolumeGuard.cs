using System.Diagnostics;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HddWipeTool.Windows.Tests")]
namespace HddWipeTool;

internal interface IVolumeIo
{
    void Require(string letter, string? path);
    Task<CommandResult> Run(ProcessStartInfo info, CancellationToken token);

    void Write(Stream stream, byte[] data, int count);
    void Overwrite(Drive disk, string letter, string path, int random, Action<Transfer>? progress, CancellationToken token);
}

internal interface ITrialIo : IVolumeIo
{
    string Root { get; }
    Journal History { get; }
    long ImageLength(string image);
    string ImageIdentity(string image);
    Stream OpenRead(string path);
}

internal sealed class VolumeIo : ITrialIo
{
    public string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HddWipeTool", "artifacts");
    public Journal History => Journal.Desktop;
    public long ImageLength(string image)
    {
        var file = new FileInfo(image);
        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("リンクは使用できません");
        return file.Length;
    }
    public string ImageIdentity(string image) => FileIdentity.Read(image);
    public Stream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read,
        path.StartsWith(@"\\.\PhysicalDrive", StringComparison.Ordinal) ? FileShare.ReadWrite : FileShare.Read, 1);
    public void Require(string letter, string? path) => VolumeBinding.Require(letter, path);
    public Task<CommandResult> Run(ProcessStartInfo info, CancellationToken token) =>
        Commands.Run(info, token);
    public void Overwrite(Drive disk, string letter, string path, int random, Action<Transfer>? progress, CancellationToken token) =>
        VolumePasses.Overwrite(this, disk, letter, path, random, progress, token);
    public void Write(Stream stream, byte[] data, int count) => stream.Write(data, 0, count);
}

internal static class VolumeGuard
{
    internal static Task<CommandResult> Start(IVolumeIo io, ProcessStartInfo info, string letter, string? path, CancellationToken token)
    {
        io.Require(letter, path);
        token.ThrowIfCancellationRequested();
        return io.Run(info, token);
    }

    internal static void Write(IVolumeIo io, Stream stream, string letter, string path, byte[] data, int count, CancellationToken token)
    {
        io.Require(letter, path);
        token.ThrowIfCancellationRequested();
        io.Write(stream, data, count);
    }
}
