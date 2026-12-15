namespace HddWipeTool;

public static class HddExecution
{
    public static Task<Job> Run(Request approved, Journal journal, Func<bool> blocked,
        Action<Job> update, Action<string> output, CancellationToken token) =>
        throw new InvalidOperationException("実機消去は無効です。");
}
