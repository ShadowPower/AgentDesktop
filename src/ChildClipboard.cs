using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

// Access only the child session clipboard via Win32 APIs (works on Worker's MTA thread).
// Uses a temporary message-only owner window for EmptyClipboard/SetClipboardData per MSDN.
// Parent clipboard redirection stays disabled in RdpHost.
internal static class ChildClipboard
{
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;
    private static readonly IntPtr HwndMessage = new IntPtr(-3);
    public const int MaxReadLength = 32768;
    public const int MaxWriteLength = 8192;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();
    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr memory);

    private static void Open(IntPtr owner)
    {
        int err = 0;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            if (OpenClipboard(owner)) return;
            err = Marshal.GetLastWin32Error();
            if (attempt < 5) Thread.Sleep(15);
        }
        throw new Win32Exception(err, Strings.ErrorClipboard);
    }

    private static IntPtr CreateOwnerWindow()
    {
        IntPtr hwnd = CreateWindowEx(0, "STATIC", "", 0, 0, 0, 0, 0, HwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.ErrorClipboard);
        return hwnd;
    }

    public static object Read()
    {
        Open(IntPtr.Zero);
        try
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT))
                return new { ok = true, session = Session.Current, hasText = false, text = "", truncated = false };
            IntPtr handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == IntPtr.Zero)
                return new { ok = true, session = Session.Current, hasText = false, text = "", truncated = false };
            ulong totalBytes = GlobalSize(handle).ToUInt64();
            int maxCharsInBuffer = (int)Math.Min(totalBytes / 2UL, (ulong)(MaxReadLength + 1));
            if (maxCharsInBuffer <= 0)
                return new { ok = true, session = Session.Current, hasText = true, text = "", truncated = false };
            IntPtr pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.ErrorClipboard);
            try
            {
                var chars = new char[maxCharsInBuffer];
                Marshal.Copy(pointer, chars, 0, maxCharsInBuffer);
                int length = 0;
                while (length < maxCharsInBuffer && chars[length] != '\0') length++;
                bool truncated = length > MaxReadLength ||
                    (length == maxCharsInBuffer && (ulong)(maxCharsInBuffer * 2) < totalBytes);
                if (length > MaxReadLength) length = MaxReadLength;
                string value = new string(chars, 0, length);
                return new { ok = true, session = Session.Current, hasText = true, text = value, truncated };
            }
            finally { GlobalUnlock(handle); }
        }
        finally { CloseClipboard(); }
    }

    public static object Write(string text)
    {
        if (text == null || text.Length > MaxWriteLength)
            throw new ArgumentException(Strings.ErrorClipboardLength);
        IntPtr owner = CreateOwnerWindow();
        try
        {
            Open(owner);
            try
            {
                if (!EmptyClipboard())
                    throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.ErrorClipboard);
                int bytes = (text.Length + 1) * 2;
                IntPtr handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
                if (handle == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.ErrorClipboard);
                bool transferred = false;
                try
                {
                    IntPtr pointer = GlobalLock(handle);
                    if (pointer == IntPtr.Zero)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.ErrorClipboard);
                    try
                    {
                        Marshal.Copy(text.ToCharArray(), 0, pointer, text.Length);
                        Marshal.WriteInt16(pointer, text.Length * 2, 0);
                    }
                    finally { GlobalUnlock(handle); }
                    if (SetClipboardData(CF_UNICODETEXT, handle) == IntPtr.Zero)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.ErrorClipboard);
                    transferred = true;
                }
                finally
                {
                    if (!transferred) GlobalFree(handle);
                }
                return new { ok = true, session = Session.Current, length = text.Length };
            }
            finally { CloseClipboard(); }
        }
        finally { DestroyWindow(owner); }
    }

    public static object Clear()
    {
        IntPtr owner = CreateOwnerWindow();
        try
        {
            Open(owner);
            try
            {
                if (!EmptyClipboard())
                    throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.ErrorClipboard);
                return new { ok = true, session = Session.Current, cleared = true };
            }
            finally { CloseClipboard(); }
        }
        finally { DestroyWindow(owner); }
    }
}
