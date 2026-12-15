using System.Security.Cryptography;
using System.Text.Json;

namespace HddWipeTool;

public sealed class ProtectionList
{
    private readonly string path;
    private readonly HashSet<string> entries;

    private ProtectionList(string path, string[] items)
    {
        this.path = path;
        entries = new(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
            if (item is not { Length: 64 } || !item.All(char.IsAsciiHexDigit) || !entries.Add(item))
                throw new InvalidDataException("保護登録簿に不正な識別子または重複があります。");
    }

    public static ProtectionList Read(string path)
    {
        try
        {
            var items = JsonSerializer.Deserialize<string[]>(File.ReadAllText(path)) ?? throw new InvalidDataException();
            return new(path, items);
        }
        catch (FileNotFoundException) { return new(path, []); }
        catch (DirectoryNotFoundException) { return new(path, []); }
    }

    private static string Digest(string key, string serial) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { key, serial })));

    private static string Normalized(Drive d) =>
        Digest(d.Key.Trim().ToUpperInvariant(), d.Serial.Trim().ToUpperInvariant());

    public bool Contains(Drive d) => entries.Contains(Digest(d.Key, d.Serial)) || entries.Contains(Normalized(d));

    public void Set(Drive d, bool protect)
    {
        if (string.IsNullOrWhiteSpace(d.Key) || string.IsNullOrWhiteSpace(d.Serial) || d.Block.Contains("重複"))
            throw new InvalidDataException("保護対象を一意に識別できません。");
        if (!Read(path).entries.SetEquals(entries)) throw new IOException("保護登録が変更されました。一覧を再取得してください。");
        var updated = new HashSet<string>(entries, StringComparer.OrdinalIgnoreCase);
        if (protect) updated.Add(Normalized(d));
        else
        {
            updated.Remove(Normalized(d));
            updated.Remove(Digest(d.Key, d.Serial));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + Guid.NewGuid().ToString("N");
        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, updated);
            file.Flush(true);
        }
        File.Move(temp, path, true);
        entries.Clear();
        entries.UnionWith(updated);
    }
}
