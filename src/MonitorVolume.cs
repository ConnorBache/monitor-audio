using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

internal static class MonitorVolume
{
    internal const string Model = "BE27ACSBK";
    private const string HardwareId = "AUS2769";
    private const byte AudioVolume = 0x62;

    internal struct Level
    {
        internal uint Current;
        internal uint Maximum;
        internal int Percent { get { return (int)Math.Round(100.0 * Current / Maximum); } }
    }

    internal static Level Read()
    {
        return WithMonitor(ReadLevel);
    }

    internal static Level Set(int percent)
    {
        return WithMonitor(handle =>
        {
            Level previous = ReadLevel(handle);
            uint desired = (uint)Math.Round(previous.Maximum * (percent / 100.0));
            if (previous.Current != desired && !SetVCPFeature(handle, AudioVolume, desired))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "The monitor rejected the volume change.");
            return ReadLevel(handle);
        });
    }

    internal static string Capabilities()
    {
        return WithMonitor(handle =>
        {
            uint length;
            if (!GetCapabilitiesStringLength(handle, out length) || length == 0 || length > 65536)
                throw new InvalidOperationException("The monitor did not return its DDC/CI capabilities.");
            var reply = new StringBuilder((int)length);
            if (!CapabilitiesRequestAndCapabilitiesReply(handle, reply, length))
                throw new InvalidOperationException("The monitor did not return its DDC/CI capabilities.");
            return reply.ToString();
        });
    }

    private static Level ReadLevel(IntPtr handle)
    {
        uint type, current, maximum;
        if (!GetVCPFeatureAndVCPFeatureReply(handle, AudioVolume, out type, out current, out maximum) ||
            type != 1 || maximum == 0 || current > maximum)
            throw new InvalidOperationException("The monitor did not report a usable DDC/CI volume control.");
        return new Level { Current = current, Maximum = maximum };
    }

    private static T WithMonitor<T>(Func<IntPtr, T> action)
    {
        var displays = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, dc, rect, data) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(handle, ref info)) return true;
            for (uint i = 0; ; i++)
            {
                var device = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
                if (!EnumDisplayDevices(info.DeviceName, i, ref device, 1)) break;
                if ((device.Flags & 1) != 0 && device.DeviceId != null &&
                    device.DeviceId.IndexOf("#" + HardwareId + "#", StringComparison.OrdinalIgnoreCase) >= 0)
                    displays.Add(handle);
            }
            return true;
        }, IntPtr.Zero);

        if (displays.Count != 1)
            throw new InvalidOperationException("Windows could not identify exactly one ASUS " + Model + " display.");
        uint count;
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(displays[0], out count) || count != 1)
            throw new InvalidOperationException("Windows could not open the monitor's DDC/CI connection.");
        var physical = new PhysicalMonitor[1];
        if (!GetPhysicalMonitorsFromHMONITOR(displays[0], count, physical))
            throw new InvalidOperationException("Windows could not open the monitor's DDC/CI connection.");
        try { return action(physical[0].Handle); }
        finally { DestroyPhysicalMonitors(count, physical); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr rect, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string device, uint index, ref DisplayDevice result, uint flags);
    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
    [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PhysicalMonitor[] monitors);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, PhysicalMonitor[] monitors);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, out uint type, out uint current, out uint maximum);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool SetVCPFeature(IntPtr monitor, byte code, uint value);
    [DllImport("dxva2.dll")] private static extern bool GetCapabilitiesStringLength(IntPtr monitor, out uint length);
    [DllImport("dxva2.dll", CharSet = CharSet.Ansi)] private static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr monitor, StringBuilder reply, uint length);
}
