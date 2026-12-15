using System.Text.RegularExpressions;

namespace HddWipeTool;

public record VolumeFacts(string Path, string Label, bool Basic, bool Writable, bool Unlocked, bool Healthy);

public static class HddPolicy
{
    public static bool Released(Method method) => false;
    public static string Reason(Drive disk, string letter, Method method) =>
        "実機の消去は無効です。プレビューのみ利用できます。";

    public static bool Matches(Request request, Drive[] current, bool protectedNow, bool formatted) => false;

    public static string[] Commands(Request request) => throw new InvalidOperationException("実機消去は無効です。");

    public static string Bind(string command, string letter, string path)
    {
        if (!Regex.IsMatch(path, @"\A\\\\\?\\Volume\{[0-9A-Fa-f-]{36}\}\\\z") ||
            !Guid.TryParseExact(path.Substring(11, 36), "D", out var id) || id == Guid.Empty ||
            !Regex.IsMatch(letter, @"\A[D-Z]\z")) throw new ArgumentException("対象パスを確認できません。");
        if (command == $"cipher /w:{letter}:\\") return command;
        if (!Regex.IsMatch(command, @"\Aformat " + letter + @": /fs:NTFS /q /v:[A-Za-z0-9]{1,32} /y\z"))
            throw new ArgumentException("許可されていない工程です。");
        return command;
    }
}
