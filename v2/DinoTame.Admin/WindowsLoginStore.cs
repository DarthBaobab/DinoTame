using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DinoTame.Admin;

internal sealed class WindowsLoginStore(string target = "DinoTame.v2/Admin")
{
    private const uint Generic = 1, LocalMachine = 2;
    private const int NotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string? TargetName, Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint Size;
        public IntPtr Blob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes, Alias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredReadW(string name, uint type, uint flags, out IntPtr result);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CredDeleteW(string name, uint type, uint flags);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr result);

    public ServerLogin? Read()
    {
        if (!CredReadW(target, Generic, 0, out var result))
        {
            int error = Marshal.GetLastWin32Error();
            if (error == NotFound) return null;
            throw new Win32Exception(error);
        }
        try
        {
            var value = Marshal.PtrToStructure<Credential>(result);
            if (value.Size is 0 or > 512 || value.Blob == IntPtr.Zero) throw new FormatException();
            var fields = Marshal.PtrToStringUni(value.Blob, (int)value.Size / 2)!.Split('|');
            if (fields.Length != 3) throw new FormatException();
            var login = new ServerLogin(fields[0], fields[1], fields[2]);
            using var check = login.Open(5);
            return login;
        }
        finally { CredFree(result); }
    }

    public void Save(ServerLogin login)
    {
        using var check = login.Open(5);
        byte[] bytes = Encoding.Unicode.GetBytes($"{login.Server}|{login.Fingerprint}|{login.Key}");
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var credential = new Credential { Type = Generic, TargetName = target, UserName = "DinoTame",
                Persist = LocalMachine, Size = (uint)bytes.Length, Blob = handle.AddrOfPinnedObject() };
            if (!CredWriteW(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally { CryptographicOperations.ZeroMemory(bytes); handle.Free(); }
    }

    public void Delete()
    {
        if (CredDeleteW(target, Generic, 0)) return;
        int error = Marshal.GetLastWin32Error();
        if (error != NotFound) throw new Win32Exception(error);
    }
}
