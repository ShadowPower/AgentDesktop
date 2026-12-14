using System;
using System.Runtime.InteropServices;

// Limit muting to the redirected child render endpoint. A local sound card must never be muted.
internal static class Audio
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints(int flow, int flags, out IntPtr collection);
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(ref Guid iid, int clsctx, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore(int access, out IProperties properties);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProperties
    {
        void GetCount(out int count);
        void GetAt(int i, out PropertyKey key);
        void GetValue(ref PropertyKey key, out Variant value);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid category; public int number; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant
    {
        [FieldOffset(0)] public ushort type;
        [FieldOffset(8)] public int number;
        [FieldOffset(8)] public IntPtr pointer;
    }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolume
    {
        void RegisterControlChangeNotify(IntPtr callback);
        void UnregisterControlChangeNotify(IntPtr callback);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float value, IntPtr context);
        void SetMasterVolumeLevelScalar(float value, IntPtr context);
        void GetMasterVolumeLevel(out float value);
        void GetMasterVolumeLevelScalar(out float value);
        void SetChannelVolumeLevel(uint channel, float value, IntPtr context);
        void SetChannelVolumeLevelScalar(uint channel, float value, IntPtr context);
        void GetChannelVolumeLevel(uint channel, out float value);
        void GetChannelVolumeLevelScalar(uint channel, out float value);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool enabled, IntPtr context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool enabled);
    }

    public static object Query(bool? mute)
    {
        object enumerator = null, volume = null;
        IDevice device = null;
        IProperties properties = null;
        try
        {
            enumerator = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            ((IDevices)enumerator).GetDefaultAudioEndpoint(0, 1, out device);
            device.OpenPropertyStore(0, out properties);
            var key = new PropertyKey { category = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), number = 14 };
            Variant value;
            properties.GetValue(ref key, out value);
            string name = value.type == 31 ? Marshal.PtrToStringUni(value.pointer) : "";
            PropVariantClear(ref value);
            key = new PropertyKey { category = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), number = 0 };
            properties.GetValue(ref key, out value);
            int form = value.type == 19 ? value.number : -1;
            PropVariantClear(ref value);
            string id;
            device.GetId(out id);
            Guid iid = typeof(IVolume).GUID;
            device.Activate(ref iid, 23, IntPtr.Zero, out volume);
            var control = (IVolume)volume;
            // Windows 10 Remote Audio identifies its session in the endpoint ID. Fail closed elsewhere.
            string prefix = "{3.0.0." + Session.Current.ToString("x8") + "}.";
            bool remote = id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                Session.Current != Session.WTSGetActiveConsoleSessionId();
            if (mute.HasValue && !remote)
                return new { ok = false, code = "audio_unavailable", error = Strings.AudioUnavailable };
            if (mute.HasValue) control.SetMute(mute.Value, IntPtr.Zero);
            bool muted;
            control.GetMute(out muted);
            return new { ok = true, name, id, form, remote, muted };
        }
        catch (COMException e) { return new { ok = false, code = "audio_unavailable", error = e.Message }; }
        finally
        {
            if (volume != null) Marshal.ReleaseComObject(volume);
            if (properties != null) Marshal.ReleaseComObject(properties);
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }
}
