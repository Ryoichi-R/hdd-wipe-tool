using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HddWipeTool;

// Reads metadata only, so an attached image can be compared without opening its contents.
internal static class FileIdentity
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, [Out] byte[] data, int size);

    internal static string Read(string path)
    {
        // FILE_READ_ATTRIBUTES, all sharing modes, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT
        using var handle = CreateFileW(path, 0x80, 7, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new IOException("ファイルの識別情報を取得できません。", new Win32Exception(Marshal.GetLastWin32Error()));
        byte[] Query(int kind, int size)
        {
            var data = new byte[size];
            if (!GetFileInformationByHandleEx(handle, kind, data, size))
                throw new IOException("ファイルの識別情報を取得できません。", new Win32Exception(Marshal.GetLastWin32Error()));
            return data;
        }
        var attributes = (FileAttributes)BitConverter.ToUInt32(Query(9, 8)); // FileAttributeTagInfo
        var links = BitConverter.ToUInt32(Query(1, 24), 16); // FileStandardInfo.NumberOfLinks
        if (attributes.HasFlag(FileAttributes.ReparsePoint) || links != 1)
            throw new InvalidDataException("リンクは使用できません");
        return Convert.ToHexString(Query(18, 24)); // FileIdInfo: volume serial and 128-bit file ID
    }
}
