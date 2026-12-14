using System;
using System.Runtime.InteropServices;
using System.Security.Principal;

internal static class Privileges
{
    internal static readonly bool Administrator = IsAdministrator();
    internal static readonly SecurityIdentifier User = CurrentUser();

    private static bool IsAdministrator()
    {
        using (var identity = WindowsIdentity.GetCurrent())
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static SecurityIdentifier CurrentUser()
    {
        using (var identity = WindowsIdentity.GetCurrent()) return identity.User;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int type, out int value, int length, out int returned);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int type, IntPtr buffer, int length, out int returned);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    private static bool SameUser(IntPtr token)
    {
        int size;
        GetTokenInformation(token, 1, IntPtr.Zero, 0, out size); // TokenUser
        if (size <= 0) return false;
        IntPtr data = Marshal.AllocHGlobal(size);
        try
        {
            return GetTokenInformation(token, 1, data, size, out size) &&
                User.Equals(new SecurityIdentifier(Marshal.ReadIntPtr(data)));
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    // Some system windows deny even limited process queries. Never interpret an
    // inaccessible token as proof that the process is running at normal integrity.
    internal static bool? Elevated(int pid, bool requireSameUser = false)
    {
        if (pid <= 0) return null;
        IntPtr process = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero) return null;
        try
        {
            IntPtr token;
            if (!OpenProcessToken(process, 8, out token)) return null; // TOKEN_QUERY
            try
            {
                if (requireSameUser && !SameUser(token)) return null;
                int value, length;
                if (!GetTokenInformation(token, 20, out value, sizeof(int), out length)) return null; // TokenElevation
                return value != 0;
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }
}
