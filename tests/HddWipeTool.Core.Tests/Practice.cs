namespace HddWipeTool;

public sealed class Practice : IJobTarget
{
    public bool PracticeMode => true;
    bool IJobTarget.Practice => PracticeMode;
    private readonly byte[] data = new byte[4 * 1024 * 1024];
    private Drive disk = new(99, "練習用メモリディスク", "DEMO-99", "demo", 4194304,
        "Memory", "HDD", "", [new(0, 4194304, "Z", "demo", "Basic")]);

    public Request Create(Method method, CheckMode mode)
    {
        Array.Fill(data, (byte)1);
        string letter = method == Method.Disk ? "" : "Z";
        var plan = Simulation.Create(disk, letter, method, 1, "DEMO");
        return new(new(disk, plan, true, false, plan.Confirmation), letter, method, 1, "DEMO", mode);
    }

    public Task<Drive> InspectAsync(CancellationToken token) => Task.FromResult(disk);
    public async Task<int> ExecuteAsync(Request request, int index, CancellationToken token)
    {
        await Task.Delay(900, token);
        if (request.Method == Method.Disk)
        {
            Array.Clear(data);
            disk = disk with { Parts = [] };
        }
        return 0;
    }

    public async Task<CheckResult> VerifyAsync(CheckMode mode, long size, CancellationToken token)
    {
        using var input = new MemoryStream(data, false);
        return await ZeroCheck.ReadAsync(input, size, mode, 512, token);
    }
}
