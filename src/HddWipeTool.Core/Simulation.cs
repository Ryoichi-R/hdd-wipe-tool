using System.Text.RegularExpressions;

namespace HddWipeTool;

public record Region(long Offset, long Size, string Letter, string Id, string Type, string FileSystem = "", VolumeFacts? Facts = null);
public record Drive(int Number, string Model, string Serial, string Key, long Size,
    string Bus, string Media, string Block, Region[] Parts, Health? Health = null, string Style = "")
{
    public override string ToString() => $"Disk {Number}   {Model}   {Size / 1e9:N1} GB   {Bus}   {Media}   S/N {Serial}   {Block}";

    public IEnumerable<Region> Layout()
    {
        long end = 0;
        foreach (var part in Parts.OrderBy(x => x.Offset))
        {
            if (part.Offset < end || part.Size <= 0 || part.Offset > Size - part.Size)
                throw new InvalidDataException("領域構成が不正です");
            if (part.Offset > end) yield return new(end, part.Offset - end, "", "", "未割り当て等");
            yield return part;
            end = part.Offset + part.Size;
        }
        if (end < Size) yield return new(end, Size - end, "", "", "未割り当て等");
    }

    public bool SameDevice(Drive other) =>
        !string.IsNullOrWhiteSpace(Key) && !string.IsNullOrWhiteSpace(Serial)
        && Block == "" && other.Block == "" && this == (other with { Parts = Parts, Health = Health })
        && Parts.SequenceEqual(other.Parts);
}

public enum Method { Quick, Article, Zero, Strong, Disk, Legacy = 5 }
public record Simulation(string Commands, string Note, decimal Bytes, string Confirmation)
{
    public bool Matches(string input) => Confirmation.Equals(input, StringComparison.OrdinalIgnoreCase);

    public static Simulation Create(Drive drive, string letter, Method method, int count, string label)
    {
        if (drive.Number < 0 || drive.Size <= 0 || count is < 1 or > 7 ||
            !Regex.IsMatch(label, @"\A[A-Za-z0-9]{1,32}\z")) throw new ArgumentException("ラベルは英数字1～32文字、回数は1～7です");
        var layout = drive.Layout().ToArray();
        if (method == Method.Disk)
        {
            if (letter != "") throw new ArgumentException("ディスク全体を指定してください");
            return new($"diskpart /s <スクリプト>\nselect disk {drive.Number}\nclean all",
                "全領域をゼロで1回上書き。全区画が消え、未割り当てになります。代替セクタは対象外です。",
                drive.Size, $"ERASE DISK {drive.Number}");
        }
        if (!Regex.IsMatch(letter, @"\A[A-Z]\z")) throw new ArgumentException("ボリュームを選択してください");
        decimal size = layout.Single(x => x.Letter == letter).Size;
        string Format(string arg) => $"format {letter}: /fs:NTFS /{arg} /v:{label} /y";
        var quick = Format("q");
        string confirm = $"ERASE {letter}";
        return method switch
        {
            Method.Quick => new(quick, "上書きなし。データ本体が残ります。", 0, confirm),
            Method.Article => new($"{quick}\ncipher /w:{letter}:\\\n{quick}", "初期化後の空き領域に3回と仮定。容量上限で概算。メタデータは未検証。", size * 3, confirm),
            Method.Zero => new(Format("p:0"), "ゼロで1回上書き。ほかの領域は保持。", size, confirm),
            Method.Strong => new(Format($"p:{count}"), $"ゼロ1回と乱数{count}回。範囲は変わりません。", size * (count + 1), confirm),
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };
    }
}
