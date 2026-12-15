using System.Text.RegularExpressions;

namespace HddWipeTool;

public sealed class CommandProgress
{
    private string pending = "";
    public (string Message, double? Fraction)? Feed(string chunk)
    {
        string input = pending + chunk;
        var matches = Regex.Matches(input, @"(?<!\d)(?<pct>100|[0-9]{1,2})\s*[%％]|(?<phase>0x00|0xFF|乱数)\s*に書き込み中");
        if (matches.Count == 0)
        {
            pending = input.Length > 48 ? input[^48..] : input;
            return null;
        }
        var match = matches[^1];
        pending = input[(match.Index + match.Length)..];
        if (pending.Length > 48) pending = pending[^48..];
        if (int.TryParse(match.Groups["pct"].Value, out int pct))
            return ($"フォーマット {pct} %", pct / 100.0);
        string phase = match.Groups["phase"].Value;
        int number = phase switch { "0x00" => 1, "0xFF" => 2, _ => 3 };
        return ($"空き領域の上書き {number}/3　{phase}", null);
    }
}
