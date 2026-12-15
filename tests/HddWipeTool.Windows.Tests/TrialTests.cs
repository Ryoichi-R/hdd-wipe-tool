using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace HddWipeTool;

public class TrialTests
{
    private const string Volume = @"\\?\Volume{11111111-2222-3333-4444-555555555555}\";
    private const string Neighbor = @"\\?\Volume{11111111-2222-3333-4444-555555555556}\";
    private static readonly Region Part = new(1048576, 1049088, "Z", "one", "Basic");
    private static readonly Drive Disk = new(99, "Test VHD", "demo", "synthetic", VhdTrial.Capacity,
        "FileBackedVirtual", "HDD", "", [Part]);

    // Supply a logical image without creating or attaching a disk.
    private sealed class Zeros(byte[]? marker = null) : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override bool CanSeek => true;
        public override long Length => VhdTrial.Capacity;
        public override long Position { get; set; }
        public override long Seek(long offset, SeekOrigin origin) =>
            origin == SeekOrigin.Begin ? Position = offset : throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, Length - Position);
            Array.Clear(buffer, offset, n);
            if (Position == 0 && marker != null) marker.CopyTo(buffer, offset);
            Position += n;
            return n;
        }
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Sandbox(string fault = "") : ITrialIo
    {
        public string Root { get; } = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"), "artifacts");
        public Journal History => new(Path.Combine(Path.GetDirectoryName(Root)!, "logs"));
        public List<string> Calls { get; } = [];
        public List<int> Writes { get; } = [];
        public List<uint> Controls { get; } = [];
        public CancellationTokenSource Stop { get; } = new();
        private bool raw, pair;
        private int extents, checks, identities;
        private string directory = "";
        public long ImageLength(string image) => fault == "size" ? 0 : VhdTrial.Capacity + 512;
        public string ImageIdentity(string image)
        {
            Assert.Equal(Path.Combine(directory, "test.vhd"), image);
            return fault == $"swap-{++identities}" ? "other" : "created";
        }
        public Stream OpenRead(string path)
        {
            if (path == Neighbor + "witness.bin")
                return new MemoryStream(File.ReadAllBytes(Path.Combine(directory, "reference.bin")));
            if (path == @"\\.\PhysicalDrive99" && raw) return new Zeros(fault == "verify" ? [1] : null);
            Assert.Equal(Path.Combine(directory, "test.vhd"), path);
            Assert.Equal("detach", Calls.Last());
            return new Zeros(fault == "quick" ? File.ReadAllBytes(Path.Combine(directory, "4194304.bin")) : null);
        }

        public void Require(string letter, string? path)
        {
            Assert.Equal(letter == "Z" ? Volume : Neighbor, path);
            if (++checks == 3 && fault == "last") throw new IOException("changed");
        }

        public void Write(Stream stream, byte[] data, int count)
        {
            Assert.IsType<MemoryStream>(stream);
            Writes.Add(count);
            stream.Write(data, 0, count);
            if (fault == "cancel") Stop.Cancel();
        }

        private void Control(Stream stream, uint code, byte[]? extent)
        {
            Assert.IsType<MemoryStream>(stream);
            Controls.Add(code);
            if (code != 0x00560000) return;
            Assert.NotNull(extent);
            BitConverter.GetBytes(1).CopyTo(extent, 0);
            BitConverter.GetBytes(++extents == 2 && fault == "extent" ? 98 : 99).CopyTo(extent, 8);
            BitConverter.GetBytes(Part.Offset).CopyTo(extent, 16);
            BitConverter.GetBytes(Part.Size).CopyTo(extent, 24);
        }

        public void Overwrite(Drive disk, string letter, string path, int random, Action<Transfer>? progress, CancellationToken token)
        {
            VolumePasses.Run(this, disk, letter, path, random, progress, token, name =>
            {
                Assert.Equal(Volume.TrimEnd('\\'), name);
                return new MemoryStream();
            }, Control);
        }

        public Task<CommandResult> Run(ProcessStartInfo info, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            directory = info.WorkingDirectory;
            Assert.StartsWith(Root + "\\", directory);
            Assert.False(info.UseShellExecute);
            var args = info.ArgumentList;
            string name = Path.GetFileName(info.FileName);
            string output = "";
            if (name == "diskpart.exe")
            {
                Assert.Equal("/s", args[0]);
                var text = File.ReadAllText(args[1]);
                Assert.Contains(Path.Combine(directory, "test.vhd"), text);
                Assert.DoesNotContain("select disk", text);
                raw = text.Contains("clean all");
                name = raw ? "clean" : "create";
            }
            else if (name == "powershell.exe")
            {
                var script = args.Last();
                Assert.StartsWith(Commands.ModuleGuard, script);
                Assert.DoesNotContain("__", script);
                if (script.Contains("Dismount-DiskImage")) name = "detach";
                else if (script.Contains("Mount-DiskImage"))
                {
                    name = "setup";
                    pair = script.Contains("$p=if($true)");
                    if (pair) File.WriteAllText(Path.Combine(directory, "neighbor.txt"), Neighbor);
                    output = fault == "letter" ? "C" : "Z";
                }
                else if (script.Contains("Initialize-Disk")) name = "initialize";
                else if (script.Contains("Format-Volume"))
                {
                    Assert.Contains("$volumes[0] | Format-Volume", script);
                    Assert.Contains("$volumes[0].Path -ne '" + Volume + "'", script);
                    Assert.DoesNotContain("Format-Volume -DriveLetter", script);
                    name = "Format-Volume";
                }
                else
                {
                    name = "inspect";
                    Assert.Contains(Path.Combine(directory, "test.vhd"), script);
                    Region[] parts = raw ? [] : pair ? [Part, new(4194304, 8388608, "Y", "two", "Basic")] : [Part];
                    output = JsonSerializer.Serialize(new
                    {
                        Disk.Number,
                        Disk.Model,
                        Disk.Serial,
                        Disk.Key,
                        Disk.Size,
                        Disk.Bus,
                        Disk.Media,
                        Disk.Block,
                        Parts = parts,
                        VolumePath = fault == "invalid-guid" ? "Z:" : Volume
                    });
                }
            }
            else
            {
                Assert.Equal("cipher.exe", name);
                Assert.Equal("/w:" + Volume, args[0]);
                Assert.DoesNotContain(args, arg => arg.Contains("Z:"));
            }
            Calls.Add(name);
            if (fault == "timeout" && name == "inspect") throw new OperationCanceledException();
            return Task.FromResult(new CommandResult(fault == name ? 1 : 0, output, ""));
        }

        public Task<Job> Test(Method method, FinalLayout layout = FinalLayout.Raw, bool adjacent = false) =>
            NewVhdTrial.RunCore(method, _ => { }, Stop.Token, layout, null,
                method == Method.Disk ? CheckMode.All : CheckMode.None, adjacent, 1, this);
    }

    [Theory]
    [InlineData(Method.Article)]
    [InlineData(Method.Quick)]
    [InlineData(Method.Strong)]
    [InlineData(Method.Zero)]
    [InlineData(Method.Disk)]
    public async Task CompleteTrial(Method method)
    {
        var io = new Sandbox(method == Method.Quick ? "quick" : "");
        var job = await io.Test(method, method == Method.Disk ? FinalLayout.Ntfs : FinalLayout.Raw, method == Method.Zero);
        Assert.StartsWith("VHD試験合格", job.Status);
        Assert.False(job.NeedsRecovery);
        Assert.Equal("detach", io.Calls.Last());
        Assert.Equal(job.Id, Assert.Single(io.History.Load()).Id);
        io.History.RequireReady();
        if (method == Method.Disk)
        {
            Assert.Equal(VhdTrial.Capacity, job.Verification!.Bytes);
            Assert.Contains("initialize", io.Calls);
        }
        if (method == Method.Article) Assert.Equal(2, io.Calls.Count(x => x == "Format-Volume"));
        if (method == Method.Zero) Assert.Contains("隣接区画4 MiB一致", job.Status);
        if (method == Method.Strong)
        {
            Assert.Equal(new[] { 1048576, 512, 1048576, 512 }, io.Writes);
            Assert.Equal(new uint[] { 0x560000, 0x90018, 0x560000, 0x90020, 0x90083 }, io.Controls);
        }
    }

    [Theory]
    [InlineData("create")]
    [InlineData("size")]
    [InlineData("setup")]
    [InlineData("inspect")]
    [InlineData("timeout")]
    [InlineData("invalid-guid")]
    [InlineData("letter")]
    [InlineData("extent")]
    [InlineData("last")]
    [InlineData("detach")]
    public async Task FailureBlocksRetry(string fault)
    {
        var io = new Sandbox(fault);
        var error = await Record.ExceptionAsync(() => io.Test(Method.Zero));
        Assert.True(error is IOException or InvalidDataException, error?.ToString());
        var saved = Assert.Single(io.History.Load());
        Assert.True(saved.NeedsRecovery);
        if (fault == "detach")
        {
            Assert.Null(saved.End);
            Assert.Equal("切断未確認", saved.Status);
        }
        else Assert.Empty(io.Writes);
        if (fault is not ("create" or "size")) Assert.Equal("detach", io.Calls.Last());
        var count = io.Calls.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => io.Test(Method.Quick));
        Assert.Equal(count, io.Calls.Count);
    }

    [Theory]
    [InlineData(2, "create")]
    [InlineData(3, "detach")]
    [InlineData(4, "detach")]
    public async Task ReplacedImageIsNeverReportedAsSuccess(int check, string last)
    {
        var io = new Sandbox($"swap-{check}");
        await Assert.ThrowsAsync<IOException>(() => io.Test(Method.Zero));
        Assert.Equal(last, io.Calls.Last());
        Assert.Equal(check == 2, !io.Calls.Contains("setup"));
        if (check < 4) Assert.Empty(io.Writes);
        var saved = Assert.Single(io.History.Load());
        Assert.Equal("試験失敗", saved.Status);
        Assert.True(saved.NeedsRecovery);
    }

    [Fact]
    public async Task CancellationAndNonzeroExitDoNotReportSuccess()
    {
        var io = new Sandbox("cancel");
        Assert.Equal("中断", (await io.Test(Method.Zero)).Status);
        Assert.Single(io.Writes);
        Assert.Equal("detach", io.Calls.Last());
        var failed = new Sandbox("Format-Volume");
        Assert.Equal("工程失敗", (await failed.Test(Method.Article)).Status);
        Assert.DoesNotContain("cipher.exe", failed.Calls);
        Assert.Single(failed.Calls, x => x == "Format-Volume");
        var mismatch = new Sandbox("verify");
        Assert.Equal("検証失敗", (await mismatch.Test(Method.Disk, FinalLayout.ExFat)).Status);
        Assert.DoesNotContain("initialize", mismatch.Calls);
    }
    [Fact]
    public async Task PreexistingInputIsNotOverwritten()
    {
        var io = new Sandbox();
        string path = "";
        await Assert.ThrowsAsync<IOException>(() => NewVhdTrial.RunCore(Method.Zero, text =>
        {
            if (text != "新規VHDを作成中") return;
            path = Path.Combine(Directory.GetDirectories(io.Root).Single(), "500.bin");
            File.WriteAllText(path, "existing");
        }, default, FinalLayout.Raw, null, CheckMode.None, false, 1, io));
        Assert.Equal("existing", File.ReadAllText(path));
        Assert.Empty(io.Calls);
        Assert.True(Assert.Single(io.History.Load()).NeedsRecovery);
    }
}
