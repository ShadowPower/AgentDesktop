using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class Session
{
    public static readonly string[] Sizes = { "1024x768", "1280x720", "1366x768", "1600x900", "1920x1080", "2560x1440" };
    public static readonly int Current = Process.GetCurrentProcess().SessionId;
    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSIsChildSessionsEnabled(out bool enabled);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSEnableChildSessions(bool enabled);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSGetChildSessionId(out int id);
    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    public static bool Enabled
    {
        get
        {
            bool value;
            if (!WTSIsChildSessionsEnabled(out value)) throw new Win32Exception();
            return value;
        }
        set
        {
            if (!WTSEnableChildSessions(value)) throw new Win32Exception();
        }
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int info, out IntPtr data, out int bytes);
    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr data);
    [DllImport("kernel32.dll")]
    public static extern int WTSGetActiveConsoleSessionId();
    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSLogoffSession(IntPtr server, int id, bool wait);

    public static void LogOffDisconnectedChild(int expected)
    {
        if (expected <= 0 || expected == Current || expected == WTSGetActiveConsoleSessionId() ||
            Child != expected || State(expected) != 4)
            throw new InvalidOperationException(Strings.ErrorLogoff);
        if (!WTSLogoffSession(IntPtr.Zero, expected, true)) throw new Win32Exception();
    }

    public static int State(int id)
    {
        IntPtr data;
        int size;
        if (!WTSQuerySessionInformation(IntPtr.Zero, id, 8, out data, out size)) throw new Win32Exception();
        try { return Marshal.ReadInt32(data); }
        finally { WTSFreeMemory(data); }
    }

    public static int Child
    {
        get
        {
            int id;
            // Some Windows 10 builds also return FALSE for the no-child sentinel.
            if (!WTSGetChildSessionId(out id) && id != -1) throw new Win32Exception();
            return id;
        }
    }

    // A child can finish logging off between WTSGetChildSessionId and
    // WTSQuerySessionInformation. Never report the replacement with the old state.
    public static int ReadChild(out int? state)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int id = Child;
            state = null;
            if (id <= 0) return id;
            try { state = State(id); }
            catch (Win32Exception) { if (Child == id) throw; continue; }
            if (Child == id) return id;
        }
        throw new IOException(Strings.ErrorChanged);
    }
}

internal static class Link
{
    public static readonly System.Text.Encoding Utf8 = new System.Text.UTF8Encoding(false, true);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientSessionId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int id);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerSessionId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int id);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int pid);

    public static void VerifyPeer(PipeStream pipe, int expected, bool server, bool sameSession = false,
                                  bool standardPeer = false)
    {
        int id;
        bool ok = server ? GetNamedPipeClientSessionId(pipe.SafePipeHandle, out id)
                         : GetNamedPipeServerSessionId(pipe.SafePipeHandle, out id);
        if (!ok) throw new Win32Exception();
        if (id != expected || id <= 0 || (id == Session.Current) != sameSession)
            throw new InvalidOperationException(Strings.ErrorPeer);
        // The public CLI and manager share a session. Both endpoints verify
        // the peer's account and elevation, including the standard CLI.
        if (Privileges.Administrator || sameSession)
        {
            int pid;
            ok = server ? GetNamedPipeClientProcessId(pipe.SafePipeHandle, out pid)
                        : GetNamedPipeServerProcessId(pipe.SafePipeHandle, out pid);
            if (!ok || Privileges.Elevated(pid, true) != !standardPeer)
                throw new UnauthorizedAccessException(Strings.AdminClientRequired);
        }
    }

    public static string ManagerPipe
    {
        get { return ManagerPipeFor(!Privileges.Administrator); }
    }

    public static string ManagerPipeFor(bool standard)
    {
        return "AgentDesktop-Manager-" + Privileges.User.Value + "-" + Session.Current +
            (standard ? "-User" : "-Admin");
    }

    public static void ConnectManager(NamedPipeClientStream pipe)
    {
        try { pipe.Connect(2500); }
        catch (UnauthorizedAccessException) { throw new UnauthorizedAccessException(Strings.AdminClientRequired); }
        catch (TimeoutException) { throw new IOException(Strings.ErrorConnect); }
        VerifyPeer(pipe, Session.Current, false, true);
    }

    public static NamedPipeServerStream CreatePipe(string name, bool standardPeer = false)
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        // A normal process of the same account must not be able to drive an
        // elevated worker. The elevated peer's SID is checked again after connect.
        var allowed = Privileges.Administrator && !standardPeer
            ? new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) : Privileges.User;
        acl.AddAccessRule(new PipeAccessRule(allowed,
            PipeAccessRights.FullControl, AccessControlType.Allow));
        return new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 65536, 65536, acl);
    }

    public static string Encode(object data)
    {
        return new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 16000000 }.Serialize(data);
    }
}
