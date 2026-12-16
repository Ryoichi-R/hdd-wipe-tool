using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace HddWipeTool;

public class WindowsIoTests
{
    private static Task<CommandResult> Result(string text, int code = 0) => Task.FromResult(new CommandResult(code, text, ""));

    [Fact]
    public async Task ReadOnlyQueriesRejectAmbiguity()
    {
        var disk = new Drive(1, "example", "A", "key", 512, "USB", "HDD", "", []);
        Drive[] sample = [disk, disk with { Number = 2, Key = " KEY ", Serial = "B" },
            disk with { Number = 3, Key = "other", Serial = " a " }, disk with { Number = 4, Key = "unique", Serial = "C" }];
        var result = await Inventory.Read((info, token) =>
        {
            Assert.True(token.CanBeCanceled);
            Assert.False(info.UseShellExecute);
            Assert.Equal(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), info.FileName);
            Assert.StartsWith(Commands.ModuleGuard, info.ArgumentList.Last());
            Assert.Contains("Get-Disk", info.ArgumentList.Last());
            return Result(JsonSerializer.Serialize(sample));
        }, default);
        Assert.All(result.Take(3), d => Assert.Contains("識別重複", d.Block));
        Assert.Equal("", result.Last().Block);
        var snapshot = new FormatSnapshot("demo", "Running", 50, 20);
        var jobs = await FormatMonitor.Read((info, token) =>
        {
            Assert.StartsWith(Commands.ModuleGuard, info.ArgumentList.Last());
            Assert.Contains("Get-StorageJob", info.ArgumentList.Last());
            Assert.True(token.CanBeCanceled);
            return Result(JsonSerializer.Serialize(new[] { snapshot }));
        }, default);
        Assert.Equal(snapshot, Assert.Single(jobs));
    }

    [Fact]
    public async Task QueryFailuresAreNotEmptyLists()
    {
        await Assert.ThrowsAsync<IOException>(() => Inventory.Read((_, _) => Result("[]", 1), default));
        await Assert.ThrowsAsync<IOException>(() => FormatMonitor.Read((_, _) => Result("[]", 1), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Inventory.Read((_, _) => Result("null"), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => FormatMonitor.Read((_, _) => Result("null"), default));
        await Assert.ThrowsAsync<JsonException>(() => Inventory.Read((_, _) => Result("["), default));
        await Assert.ThrowsAsync<IOException>(() => Inventory.Read((_, _) => throw new OperationCanceledException(), default));
        await Assert.ThrowsAsync<IOException>(() => FormatMonitor.Read((_, _) => throw new OperationCanceledException(), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FormatMonitor.Read(new CancellationToken(true)));
    }

    private static ProcessStartInfo Harmless(string text) => new(Path.Combine(Environment.SystemDirectory,
        @"WindowsPowerShell\v1.0\powershell.exe"))
    {
        ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", text },
        WorkingDirectory = AppContext.BaseDirectory
    };

    [Fact]
    public async Task ChildStreamsAndCancellation()
    {
        var io = new VolumeIo();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var result = await io.Run(Harmless("[Console]::Write('out'); [Console]::Error.Write('err'); exit 7"), timeout.Token);
        Assert.Equal(7, result.Code);
        Assert.Equal("out", result.Output);
        Assert.Equal("err", result.Error);
        using var stop = new CancellationTokenSource();
        var task = io.Run(Harmless("Start-Sleep -Seconds 30"), stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    private static string NewFolder() => Directory.CreateDirectory(
        Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"))).FullName;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UserModulesCannotReplaceStorageCommands(bool guarded)
    {
        var folder = NewFolder();
        Directory.CreateDirectory(Path.Combine(folder, "Storage"));
        File.WriteAllText(Path.Combine(folder, "Storage", "Storage.psm1"), "function Get-DiskImage { }");
        const string script = "[Console]::Write((Get-Command Get-DiskImage).Module.ModuleBase)";
        var info = Commands.PowerShell(script, folder);
        if (!guarded) info.ArgumentList[^1] = script;
        info.Environment["PSModulePath"] = folder;
        // The default Restricted policy would block the fake module and hide the attack.
        info.Environment["PSExecutionPolicyPreference"] = "Bypass";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var result = await Commands.Run(info, timeout.Token);
        Assert.Equal(0, result.Code);
        Assert.Equal(Path.Combine(guarded ? Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\Modules") : folder, "Storage"),
            result.Output, ignoreCase: true);
    }

    [Fact]
    public async Task ImageIdentityDetectsReplacementAndLinks()
    {
        var io = new VolumeIo();
        var folder = NewFolder();
        var path = Path.Combine(folder, "image.bin");
        File.WriteAllText(path, "one");
        var identity = io.ImageIdentity(path);
        File.AppendAllText(path, "two");
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Equal(identity, io.ImageIdentity(path));
        var other = Path.Combine(folder, "other.bin");
        File.WriteAllText(other, "onetwo");
        File.Move(path, Path.Combine(folder, "old.bin"));
        File.Move(other, path);
        Assert.NotEqual(identity, io.ImageIdentity(path));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var link = await Commands.Run(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            WorkingDirectory = folder,
            ArgumentList = { "/d", "/c", "mklink", "/H", "link.bin", "image.bin" }
        }, timeout.Token);
        Assert.Equal(0, link.Code);
        Assert.Throws<InvalidDataException>(() => io.ImageIdentity(path));
        Assert.Throws<IOException>(() => io.ImageIdentity(folder));
        Assert.Throws<IOException>(() => io.ImageIdentity(Path.Combine(folder, "missing.bin")));
    }

    [Fact]
    public void OpenScriptKeepsParentFolderInPlace()
    {
        var parent = NewFolder();
        var folder = Directory.CreateDirectory(Path.Combine(parent, "trial")).FullName;
        using (Commands.Script(Path.Combine(folder, "create.txt"), "synthetic"))
        {
            Assert.ThrowsAny<IOException>(() => Directory.Move(folder, folder + "-moved"));
            Assert.ThrowsAny<IOException>(() => Directory.Move(parent, parent + "-moved"));
        }
        Directory.Move(folder, folder + "-moved");
    }

    [Fact]
    public void ScriptCannotBeOverwrittenWhileInUse()
    {
        var io = new VolumeIo();
        var path = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N") + ".txt");
        using var script = Commands.Script(path, "synthetic");
        Assert.Throws<IOException>(() => Commands.Script(path, "replaced"));
        Assert.Throws<IOException>(() => File.WriteAllText(path, "replaced"));
        Assert.Equal(9L, io.ImageLength(path));
        using var stream = io.OpenRead(path);
        Assert.Equal((int)'s', stream.ReadByte());
        using var output = new MemoryStream();
        io.Write(output, [1, 2], 1);
        Assert.Equal(new byte[] { 1 }, output.ToArray());
    }

    [Fact]
    public void InvalidVolumeRejectedBeforeNativeCalls()
    {
        var io = new VolumeIo();
        Assert.Throws<IOException>(() => io.Require("C", "invalid"));
        var disk = new Drive(3, "physical", "demo", "key", 512, "SATA", "HDD", "", []);
        Assert.Throws<ArgumentException>(() => io.Overwrite(disk, "Z", "invalid", 0, null, default));
        Assert.Throws<InvalidOperationException>(() => { _ = VhdAcceptance.RunAsync("invalid", "Z", Method.Disk, default); });
        Assert.Throws<InvalidDataException>(() => new VhdExecution("invalid", "C", io));
    }
}
