using System.Diagnostics;
using Xunit;

namespace HddWipeTool;

public class BoundaryTests
{
    private sealed class Fake : IVolumeIo
    {
        public int Calls;
        public string Current = "first";
        public void Require(string letter, string? path)
        {
            if (path != Current) throw new IOException("changed");
        }
        public Task<CommandResult> Run(ProcessStartInfo info, CancellationToken token) { Calls++; throw new InvalidOperationException(); }
        public void Overwrite(Drive disk, string letter, string path, int random, Action<Transfer>? progress, CancellationToken token) =>
            VolumeGuard.Write(this, Stream.Null, letter, path, [1], 1, token);
        public void Write(Stream stream, byte[] data, int count) => Calls++;
    }

    [Fact]
    public void SwapAtLastCheck()
    {
        var io = new Fake();
        io.Require("Z", "first");
        io.Current = "second";
        Assert.Throws<IOException>(() => { _ = VolumeGuard.Start(io, new(), "Z", "first", default); });
        Assert.Throws<IOException>(() => VolumeGuard.Write(io, Stream.Null, "Z", "first", [1], 1, default));
        Assert.Equal(0, io.Calls);
    }

    [Fact]
    public async Task PhysicalAlwaysRejected()
    {
        var disk = new Drive(99, "test", "demo", "fake", 4096, "SATA", "HDD", "",
            [new(0, 4096, "Z", "demo", "Basic")]);
        var journal = new Journal(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString()));
        foreach (var method in Enum.GetValues<Method>())
        {
            var letter = method == Method.Disk ? "" : "Z";
            var plan = Simulation.Create(disk, letter, method == Method.Legacy ? Method.Quick : method, 1, "DEMO");
            var request = new Request(new(disk, plan, true, false, plan.Confirmation), letter, method, 1, "DEMO", CheckMode.None);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                HddExecution.Run(request, journal, () => false, _ => Assert.Fail(), _ => Assert.Fail(), default));
        }
        Assert.Empty(journal.Load());
        var assembly = typeof(HddExecution).Assembly;
        Assert.DoesNotContain("LocalUsbBinding", assembly.GetManifestResourceNames());
        Assert.Null(assembly.GetType("HddWipeTool.UsbFormat"));
    }
    [Fact]
    public async Task InvalidSettingsAndCancellationStopBeforeSetup()
    {
        var stop = new CancellationToken(true);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => NewVhdTrial.RunStrong(8, _ => Assert.Fail(), stop, null));
        await Assert.ThrowsAsync<ArgumentException>(() => NewVhdTrial.RunChecked(Method.Quick, _ => Assert.Fail(), stop,
            FinalLayout.Ntfs, null, CheckMode.All));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NewVhdTrial.RunAdjacent(_ => Assert.Fail(), stop));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NewVhdTrial.RunAsync(Method.Disk, _ => Assert.Fail(), stop));
        var io = new Fake();
        Assert.Throws<OperationCanceledException>(() => VolumeGuard.Write(io, Stream.Null, "Z", "first", [1], 1, stop));
        Assert.Throws<OperationCanceledException>(() => { _ = VolumeGuard.Start(io, new(), "Z", "first", stop); });
        Assert.Equal(0, io.Calls);
    }
    [Theory]
    [InlineData(Method.Quick)]
    [InlineData(Method.Article)]
    [InlineData(Method.Zero)]
    [InlineData(Method.Strong)]
    public async Task ChangedVolumeStopsAndPersistsUnknown(Method method)
    {
        const string path = @"\\?\Volume{11111111-2222-3333-4444-555555555555}\";
        var io = new Fake { Current = path };
        var snapshot = System.Text.Json.JsonSerializer.Serialize(new
        {
            Number = 99,
            Model = "Test VHD",
            Serial = "synthetic",
            Key = "demo",
            Size = VhdTrial.Capacity,
            Bus = "FileBackedVirtual",
            Media = "HDD",
            Block = "",
            VolumePath = path,
            Parts = new[] { new Region(1048576, 4194304, "Z", "demo", "Basic") }
        });
        var reads = 0;
        var target = new VhdExecution("Z", io, _ =>
        {
            if (++reads == 3) io.Current = "replacement";
            return Task.FromResult(snapshot);
        });
        var disk = await target.InspectAsync(default);
        var plan = Simulation.Create(disk, "Z", method, 1, "ERASED");
        var request = new Request(new(disk, plan, true, false, plan.Confirmation), "Z", method, 1, "ERASED", CheckMode.None);
        var directory = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString());
        await Assert.ThrowsAsync<IOException>(() => Jobs.RunAsync(request, target, new Journal(directory), _ => { }, default));
        Assert.Equal(3, reads);
        Assert.Equal(0, io.Calls);
        var journal = new Journal(directory);
        var saved = Assert.Single(journal.Load());
        Assert.Null(Assert.Single(saved.Stages).Code);
        Assert.True(saved.NeedsRecovery);
        Assert.Throws<InvalidOperationException>(() => journal.RequireReady());
    }
}
