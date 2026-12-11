using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class CoreAudio : IDisposable
{
    internal sealed class Endpoint
    {
        internal string Id;
        internal string Name;
    }

    private readonly IDeviceEnumerator enumerator = (IDeviceEnumerator)Activator.CreateInstance(
        Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));

    internal Endpoint Monitor() { return Find(MonitorVolume.Model + " ("); }
    internal Endpoint Yeti() { return Find("Speakers (Yeti Stereo Microphone)"); }

    private Endpoint Find(string prefix)
    {
        Endpoint result = null;
        foreach (Endpoint endpoint in Devices())
        {
            if (!endpoint.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (result != null) throw new InvalidOperationException("More than one output matches " + prefix + ".");
            result = endpoint;
        }
        return result;
    }

    internal List<Endpoint> Devices()
    {
        IDeviceCollection collection;
        Check(enumerator.EnumAudioEndpoints(0, 1, out collection));
        try
        {
            var endpoints = new List<Endpoint>();
            uint count;
            Check(collection.GetCount(out count));
            for (uint i = 0; i < count; i++)
            {
                IDevice device;
                Check(collection.Item(i, out device));
                try { endpoints.Add(new Endpoint { Id = Id(device), Name = Name(device) }); }
                finally { Release(device); }
            }
            return endpoints;
        }
        finally { Release(collection); }
    }

    internal string Default(int role)
    {
        IDevice device;
        int result = enumerator.GetDefaultAudioEndpoint(0, role, out device);
        if (result == unchecked((int)0x80070490)) return null;
        Check(result);
        try { return Id(device); }
        finally { Release(device); }
    }

    internal static void SetDefault(string id, int role)
    {
        var policy = (IPolicyConfig)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")));
        try { Check(policy.SetDefaultEndpoint(id, role)); }
        finally { Release(policy); }
    }

    internal T Open<T>(string id) where T : class
    {
        IDevice device;
        Check(enumerator.GetDevice(id, out device));
        try
        {
            object activated;
            Guid key = typeof(T).GUID;
            Check(device.Activate(ref key, 23, IntPtr.Zero, out activated));
            return (T)activated;
        }
        finally { Release(device); }
    }

    private static string Id(IDevice device)
    {
        string id;
        Check(device.GetId(out id));
        return id;
    }

    private static string Name(IDevice device)
    {
        IPropertyStore store;
        Check(device.OpenPropertyStore(0, out store));
        try
        {
            var key = new PropertyKey { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
            PropertyValue value;
            Check(store.GetValue(ref key, out value));
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : ""; }
            finally { PropVariantClear(ref value); }
        }
        finally { Release(store); }
    }

    internal static void Check(int result) { if (result < 0) Marshal.ThrowExceptionForHR(result); }
    internal static void Release(object value) { if (value != null) Marshal.ReleaseComObject(value); }
    public void Dispose() { Release(enumerator); }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint state, out IDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid id, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr value);
        void UnregisterControlChangeNotify(IntPtr value);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float level, IntPtr context);
        void SetMasterVolumeLevelScalar(float level, IntPtr context);
        void GetMasterVolumeLevel(out float level);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint channel, float level, IntPtr context);
        void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
        void GetChannelVolumeLevel(uint channel, out float level);
        void GetChannelVolumeLevelScalar(uint channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        void GetVolumeStepInfo(out uint step, out uint steps);
        void VolumeStepUp(IntPtr context);
        void VolumeStepDown(IntPtr context);
        void QueryHardwareSupport(out uint flags);
        void GetVolumeRange(out float min, out float max, out float step);
    }

    // Windows' Sound settings use this COM interface to change the default for each role.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
