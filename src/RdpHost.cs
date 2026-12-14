using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[ComImport, Guid("302D8188-0052-4807-806A-362B628F9AC5")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMsRdpExtendedSettings
{
    void put_Property([MarshalAs(UnmanagedType.BStr)] string name,
                      [In, MarshalAs(UnmanagedType.Struct)] ref object value);
}

[ComImport, Guid("C1E6743A-41C1-4A74-832A-0DD06C1C7A0E")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMsTscNonScriptable
{
    // First slot after IUnknown. Supply a BSTR without creating a managed password string.
    void put_ClearTextPassword(IntPtr password);
}

internal sealed class RdpHost : Form
{
    private sealed class RdpControl : AxHost
    {
        // MsRdpClient9NotSafeForScripting from the system mstscax.dll.
        public RdpControl() : base("8B918B82-7985-4C24-89DF-C33AD2BBFBCD") {}
        public object ComObject { get { return GetOcx(); } }
    }

    private readonly RdpControl control = new RdpControl();
    private dynamic client;
    public bool LoggedIn { get; private set; }
    public int? DisconnectReason { get; private set; }

    public RdpHost()
    {
        Text = "Agent desktop connection";
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        string mode = Environment.GetEnvironmentVariable("WAD_SIZE");
        if (Array.IndexOf(Session.Sizes, mode) < 0) mode = "1280x720";
        string[] parts = mode.Split('x');
        Bounds = new Rectangle(-20000, -20000, int.Parse(parts[0]), int.Parse(parts[1]));
        control.Dock = DockStyle.Fill;
        Controls.Add(control);
    }

    // Keep a message loop and a non-minimized ActiveX surface without taking focus.
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return cp;
        }
    }

    public void ConnectChild(System.Security.SecureString password)
    {
        object ocx = control.ComObject;
        var events = new Guid("336D5562-EFA8-482E-8CB3-C5C0FC7A7DB6");
        ComEventsHelper.Combine(ocx, events, 3, new Action(delegate { LoggedIn = true; }));
        ComEventsHelper.Combine(ocx, events, 4, new Action<int>(delegate(int reason) { DisconnectReason = reason; }));
        client = ocx;
        client.Server = "localhost";
        client.DesktopWidth = Width;
        client.DesktopHeight = Height;
        client.ColorDepth = 32;
        dynamic advanced = client.AdvancedSettings9;
        advanced.EnableCredSspSupport = true;
        advanced.NetworkConnectionType = 6; // LAN
        advanced.PerformanceFlags = 0x180; // font smoothing + composition, no wallpaper/theme suppression
        advanced.GrabFocusOnConnect = false;
        advanced.RedirectClipboard = false;
        advanced.RedirectDrives = false;
        advanced.RedirectPrinters = false;
        advanced.RedirectSmartCards = false;
        advanced.AudioCaptureRedirectionMode = false;
        advanced.EnableAutoReconnect = false;
        client.SecuredSettings2.AudioRedirectionMode = 0; // play redirected audio on the parent
        object yes = true;
        ((IMsRdpExtendedSettings)ocx).put_Property("ConnectToChildSession", ref yes);
        if (password != null)
        {
            client.UserName = Environment.UserName;
            client.Domain = Environment.UserDomainName;
            IntPtr bstr = Marshal.SecureStringToBSTR(password);
            try { ((IMsTscNonScriptable)ocx).put_ClearTextPassword(bstr); }
            finally { Marshal.ZeroFreeBSTR(bstr); }
        }
        client.Connect();
    }

    public void Disconnect()
    {
        if (client != null && client.Connected == 1) client.Disconnect();
    }
}
