// SoundComfort - real registry access. Writes use backup/restore privileges, because the
// audio device keys are owned by the audio service and are read-only even for administrators.
// Copyright (c) icscodesings. All rights reserved.
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace SoundComfort.Core.Registration;

[SupportedOSPlatform("windows")]
public sealed class WindowsRegistry : IRegistryAccess
{
    private static bool _privilegesEnabled;

    public bool KeyExists(string path)
    {
        using var k = Registry.LocalMachine.OpenSubKey(path);
        return k is not null;
    }

    public IReadOnlyList<string> SubKeys(string path)
    {
        using var k = Registry.LocalMachine.OpenSubKey(path);
        return k?.GetSubKeyNames() ?? Array.Empty<string>();
    }

    public IReadOnlyList<string> ValueNames(string path)
    {
        using var k = Registry.LocalMachine.OpenSubKey(path);
        return k?.GetValueNames() ?? Array.Empty<string>();
    }

    public RegValue? Get(string path, string name)
    {
        using var k = Registry.LocalMachine.OpenSubKey(path);
        if (k is null) return null;
        var data = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (data is null) return null;
        return k.GetValueKind(name) switch
        {
            RegistryValueKind.DWord => new RegValue(RegValueKind.DWord, (int)data),
            RegistryValueKind.MultiString => new RegValue(RegValueKind.MultiString, (string[])data),
            RegistryValueKind.Binary => new RegValue(RegValueKind.Binary, (byte[])data),
            _ => new RegValue(RegValueKind.String, data.ToString() ?? ""),
        };
    }

    public void Set(string path, string name, RegValue value)
    {
        using var key = OpenForWrite(path);
        byte[] bytes;
        int type;
        switch (value.Kind)
        {
            case RegValueKind.DWord:
                bytes = BitConverter.GetBytes((int)value.Data); type = 4; break;
            case RegValueKind.MultiString:
                bytes = Encoding.Unicode.GetBytes(string.Join('\0', (string[])value.Data) + "\0\0"); type = 7; break;
            case RegValueKind.Binary:
                bytes = (byte[])value.Data; type = 3; break;
            default:
                bytes = Encoding.Unicode.GetBytes((string)value.Data + "\0"); type = 1; break;
        }
        Check(RegSetValueExW(key, name, 0, type, bytes, bytes.Length), $"escribir {path}\\{name}");
    }

    public void Delete(string path, string name)
    {
        if (!KeyExists(path)) return;
        using var key = OpenForWrite(path);
        int r = RegDeleteValueW(key, name);
        if (r != 0 && r != 2) Check(r, $"borrar {path}\\{name}");
    }

    public void DeleteKey(string path)
    {
        if (!KeyExists(path)) return;
        EnablePrivileges();
        int r = RegDeleteTreeW(new IntPtr(unchecked((int)0x80000002)), path);
        if (r != 0 && r != 2) Check(r, $"borrar {path}");
    }

    private static SafeRegHandle OpenForWrite(string path)
    {
        EnablePrivileges();
        const int REG_OPTION_BACKUP_RESTORE = 0x4;
        const int KEY_ALL_ACCESS = 0xF003F;
        int r = RegCreateKeyExW(new IntPtr(unchecked((int)0x80000002)), path, 0, null, REG_OPTION_BACKUP_RESTORE,
                                KEY_ALL_ACCESS, IntPtr.Zero, out var handle, out _);
        if (r == 0) return handle;
        handle.Dispose();
        // Keys we own (SOFTWARE\SoundComfort, the audio policy) open normally as administrator.
        int r2 = RegCreateKeyExW(new IntPtr(unchecked((int)0x80000002)), path, 0, null, 0,
                                 KEY_ALL_ACCESS, IntPtr.Zero, out var normal, out _);
        if (r2 == 0) return normal;
        normal.Dispose();
        Check(r, $"abrir {path}");
        return handle;
    }

    private static void Check(int result, string what)
    {
        if (result == 0) return;
        var extra = PrivilegeWarnings.Count > 0 ? $" (privilegios: {string.Join("; ", PrivilegeWarnings)})" : "";
        throw new Win32Exception(result, $"No se pudo {what}: {new Win32Exception(result).Message}{extra}");
    }

    /// <summary>Privileges that could not be enabled (shown in the error message to help diagnose).</summary>
    public static List<string> PrivilegeWarnings { get; } = new();

    /// <summary>Native size of TOKEN_PRIVILEGES with one entry (must be 16 bytes).</summary>
    public static int TokenPrivilegesSize => Marshal.SizeOf<TOKEN_PRIVILEGES>();

    private static void EnablePrivileges()
    {
        if (_privilegesEnabled) return;
        foreach (var p in new[] { "SeBackupPrivilege", "SeRestorePrivilege", "SeTakeOwnershipPrivilege" })
            EnablePrivilege(p);
        _privilegesEnabled = true;
    }

    private static void EnablePrivilege(string name)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x28 /* ADJUST_PRIVILEGES | QUERY */, out var token)) return;
        try
        {
            if (!LookupPrivilegeValueW(null, name, out var luid)) return;
            var tp = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = 0x2 /* SE_PRIVILEGE_ENABLED */ };
            if (!AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) || Marshal.GetLastWin32Error() != 0)
                PrivilegeWarnings.Add($"{name}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        }
        finally { CloseHandle(token); }
    }

    // LUID_AND_ATTRIBUTES is 4-byte aligned: the LUID starts at offset 4, not 8.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TOKEN_PRIVILEGES { public int PrivilegeCount; public long Luid; public int Attributes; }

    private sealed class SafeRegHandle : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeRegHandle() : base(true) { }
        protected override bool ReleaseHandle() => RegCloseKey(handle) == 0;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegCreateKeyExW(IntPtr hKey, string subKey, int reserved, string? cls, int options, int sam,
                                              IntPtr security, out SafeRegHandle result, out int disposition);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegSetValueExW(SafeRegHandle hKey, string name, int reserved, int type, byte[] data, int size);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteValueW(SafeRegHandle hKey, string name);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteTreeW(IntPtr hKey, string subKey);
    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(IntPtr hKey);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state, int len,
                                                     IntPtr prev, IntPtr retLen);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);
}
