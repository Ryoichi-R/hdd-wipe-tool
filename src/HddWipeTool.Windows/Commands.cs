using System.Diagnostics;

namespace HddWipeTool;

internal record CommandResult(int Code, string Output, string Error);

internal static class Commands
{
    // Elevated scripts must never load modules from user-writable folders.
    internal const string ModuleGuard = "$env:PSModulePath=\"$PSHOME\\Modules\"\n";

    internal static ProcessStartInfo PowerShell(string script, string directory)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            WorkingDirectory = directory
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", ModuleGuard + script }) info.ArgumentList.Add(arg);
        return info;
    }

    // Keep the command file immutable while the child reads it.
    internal static FileStream Script(string path, string text)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(text);
        using (var writer = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            writer.Write(bytes);
            writer.Flush(true);
        }
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var actual = new byte[bytes.Length];
            file.ReadExactly(actual);
            if (file.Length != bytes.Length || !bytes.SequenceEqual(actual)) throw new IOException("スクリプトが変更されました。");
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static async Task<CommandResult> Run(ProcessStartInfo info, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
        using var child = Process.Start(info) ?? throw new IOException();
        try
        {
            child.StandardInput.Close();
            var output = child.StandardOutput.ReadToEndAsync(token);
            var error = child.StandardError.ReadToEndAsync(token);
            await child.WaitForExitAsync(token);
            return new CommandResult(child.ExitCode, await output, await error);
        }
        finally
        {
            if (!child.HasExited)
            {
                try { child.Kill(true); }
                catch (InvalidOperationException) when (child.HasExited) { }
                await child.WaitForExitAsync();
            }
        }
    }
}
