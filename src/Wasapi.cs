using System;
using System.Runtime.InteropServices;

internal sealed class Wasapi : IDisposable
{
    private const uint Loopback = 0x00020000;
    private const uint NoPersist = 0x00080000;
    private const uint AutoConvert = 0x88000000;
    private const uint Silent = 2;
    private readonly IAudioClient client;
    private IAudioCaptureClient capture;
    private IAudioRenderClient render;
    internal readonly int Frames, Channels, Rate;

    internal Wasapi(CoreAudio audio, string id, bool input, IntPtr sourceFormat)
    {
        client = audio.Open<IAudioClient>(id);
        IntPtr format = sourceFormat;
        try
        {
            if (format == IntPtr.Zero) client.GetMixFormat(out format);
            Channels = Marshal.ReadInt16(format, 2);
            Rate = Marshal.ReadInt32(format, 4);
            int tag = (ushort)Marshal.ReadInt16(format);
            bool isFloat = tag == 3 || (tag == 0xfffe && Marshal.ReadInt16(format, 16) >= 22 &&
                (Guid)Marshal.PtrToStructure(IntPtr.Add(format, 24), typeof(Guid)) ==
                new Guid("00000003-0000-0010-8000-00aa00389b71"));
            if (!isFloat || Marshal.ReadInt16(format, 14) != 32 || Channels < 1 || Channels > 8 ||
                Rate < 16000 || Rate > 192000 || Marshal.ReadInt16(format, 12) != Channels * sizeof(float))
                throw new InvalidOperationException("The Yeti output didn't provide a supported Windows mix format.");

            client.Initialize(0, input ? Loopback : NoPersist | AutoConvert, 600000, 0, format, IntPtr.Zero);
            uint frames;
            client.GetBufferSize(out frames);
            Frames = checked((int)frames);
            object service;
            Guid serviceId = input ? typeof(IAudioCaptureClient).GUID : typeof(IAudioRenderClient).GUID;
            client.GetService(ref serviceId, out service);
            if (input) capture = (IAudioCaptureClient)service;
            else render = (IAudioRenderClient)service;
        }
        catch { Dispose(); throw; }
        finally { if (sourceFormat == IntPtr.Zero) Marshal.FreeCoTaskMem(format); }
    }

    internal IntPtr MixFormat()
    {
        IntPtr format;
        client.GetMixFormat(out format);
        return format;
    }

    internal void Start() { client.Start(); }

    internal int Read(float[] samples)
    {
        uint packet;
        capture.GetNextPacketSize(out packet);
        if (packet == 0) return 0;
        IntPtr buffer;
        uint frames, flags;
        ulong position, timestamp;
        capture.GetBuffer(out buffer, out frames, out flags, out position, out timestamp);
        try
        {
            int count = checked((int)frames * Channels);
            if ((flags & Silent) != 0) Array.Clear(samples, 0, count);
            else Marshal.Copy(buffer, samples, 0, count);
            return (int)frames;
        }
        finally { capture.ReleaseBuffer(frames); }
    }

    internal int Padding()
    {
        uint pending;
        client.GetCurrentPadding(out pending);
        return (int)pending;
    }

    internal void Write(float[] samples, int frames)
    {
        IntPtr buffer;
        render.GetBuffer((uint)frames, out buffer);
        if (samples == null) render.ReleaseBuffer((uint)frames, Silent);
        else
        {
            try { Marshal.Copy(samples, 0, buffer, frames * Channels); }
            catch { render.ReleaseBuffer((uint)frames, Silent); throw; }
            render.ReleaseBuffer((uint)frames, 0);
        }
    }

    public void Dispose()
    {
        CoreAudio.Release(capture);
        CoreAudio.Release(render);
        CoreAudio.Release(client);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int mode, uint flags, long duration, long periodicity, IntPtr format, IntPtr sessionId);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint padding);
        void IsFormatSupported();
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong timestamp);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        void GetBuffer(uint frames, out IntPtr data);
        void ReleaseBuffer(uint frames, uint flags);
    }
}
