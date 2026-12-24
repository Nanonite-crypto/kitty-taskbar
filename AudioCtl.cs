using System.Runtime.InteropServices;

namespace KittyTaskbar;

/// Windows Core Audio: volume and mute of the default speaker or microphone, list and switch output devices.
public static class AudioCtl
{
    public record Device(string Id, string Name, bool IsDefault);

    const int eRender = 0, eCapture = 1, eMultimedia = 1, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;

    static IMMDeviceEnumerator Enum() => (IMMDeviceEnumerator)new MMDeviceEnumerator();

    static IAudioEndpointVolume? Vol(bool mic)
    {
        try
        {
            if (Enum().GetDefaultAudioEndpoint(mic ? eCapture : eRender, eMultimedia, out var dev) != 0 || dev == null) return null;
            var iid = typeof(IAudioEndpointVolume).GUID;
            dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var o);
            return o as IAudioEndpointVolume;
        }
        catch { return null; }
    }

    /// 0..100, or -1 when there is no such device
    public static int GetVolume(bool mic = false)
    {
        var v = Vol(mic);
        if (v == null || v.GetMasterVolumeLevelScalar(out float f) != 0) return -1;
        return (int)Math.Round(f * 100);
    }

    public static void SetVolume(int pct, bool mic = false)
    {
        var g = Guid.Empty;
        Vol(mic)?.SetMasterVolumeLevelScalar((float)(Compat.Clamp(pct, 0, 100) / 100), ref g);
    }

    public static bool GetMute(bool mic = false)
    {
        var v = Vol(mic);
        return v != null && v.GetMute(out bool m) == 0 && m;
    }

    public static void SetMute(bool mute, bool mic = false)
    {
        var g = Guid.Empty;
        Vol(mic)?.SetMute(mute, ref g);
    }

    static IAudioEndpointVolume? _seen;
    static int _seenAge;
#if KITTY_TEST
    public static void LookAgain() => _seenAge = 99;
#endif
    /// For the sign on the bar, asked every second by one thread at a time: the speaker stays open, and every ten seconds
    /// it is looked whether another one is in use now. -1 = no speaker.
    public static (int volume, bool mute) Peek()
    {
        if (_seen == null || ++_seenAge >= 10)
        {
            var old = _seen;
            _seen = Vol(false); _seenAge = 0;
            if (old != null && !ReferenceEquals(old, _seen)) try { Marshal.ReleaseComObject(old); } catch { }
        }
        if (_seen == null) return (-1, false);
        if (_seen.GetMasterVolumeLevelScalar(out float f) != 0) { _seen = null; return (-1, false); }   // unplugged: the next look finds the new one
        return ((int)Math.Round(f * 100), _seen.GetMute(out bool m) == 0 && m);
    }

    public static bool HasDevice(bool mic) => Vol(mic) != null;

    public static List<Device> Devices(bool mic = false)
    {
        var list = new List<Device>();
        try
        {
            var en = Enum();
            string? def = null;
            if (en.GetDefaultAudioEndpoint(mic ? eCapture : eRender, eMultimedia, out var d) == 0 && d != null) { d.GetId(out def); }
            en.EnumAudioEndpoints(mic ? eCapture : eRender, DEVICE_STATE_ACTIVE, out var col);
            col.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                col.Item(i, out var dev);
                dev.GetId(out var id);
                list.Add(new Device(id, Name(dev) ?? id, id == def));
            }
        }
        catch (Exception ex) { App.Log("audio devices: " + ex.Message); }
        return list;
    }

    public static string DefaultName(bool mic = false) => Devices(mic).FirstOrDefault(d => d.IsDefault)?.Name ?? "No device";

    public static void SetDefault(string id)
    {
        try
        {
            var pc = (IPolicyConfig)new PolicyConfigClient();
            for (int role = 0; role < 3; role++) pc.SetDefaultEndpoint(id, role);
        }
        catch (Exception ex) { App.Log("set default audio device: " + ex.Message); }
    }

    static string? Name(IMMDevice dev)
    {
        try
        {
            dev.OpenPropertyStore(0, out var store);
            return Text(store, new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
        }
        catch { return null; }
    }

    /// one property of a device or a file, when it is a text
    internal static string? Text(IPropertyStore store, Guid set, int id)
    {
        var key = new PROPERTYKEY { fmtid = set, pid = id };
        store.GetValue(ref key, out var pv);
        string? s = pv.vt == 31 ? Marshal.PtrToStringUni(pv.p) : null;
        PropVariantClear(ref pv);
        return s;
    }

    // ---------------------------------------------------------------- COM interop
    [StructLayout(LayoutKind.Sequential)] internal struct PROPERTYKEY { public Guid fmtid; public int pid; }
    [StructLayout(LayoutKind.Sequential)] internal struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClient { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetAt(int i, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out int n);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(int ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(int ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(int ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    // undocumented but stable since Vista; the same call the Windows sound flyout uses
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(); [PreserveSig] int GetDeviceFormat(); [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat(); [PreserveSig] int GetProcessingPeriod(); [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode(); [PreserveSig] int SetShareMode(); [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility();
    }
}
