using System.Runtime.InteropServices;
using System.Text;

namespace HddWipeTool;

internal static class VolumeBinding
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string root, StringBuilder volume, uint size);

    internal static void Require(string letter, string? expected)
    {
        var actual = new StringBuilder(128);
        if (letter.Length != 1 || letter[0] is < 'D' or > 'Z' || string.IsNullOrEmpty(expected) ||
            !GetVolumeNameForVolumeMountPointW(letter + @":\", actual, 128) ||
            !actual.ToString().Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new IOException("ドライブ文字とボリュームGUIDの対応が変化しました。");
    }
}
