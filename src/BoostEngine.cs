using System;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class BoostEngine : IDisposable
{
    private readonly ManualResetEvent stop = new ManualResetEvent(false);
    private readonly ManualResetEvent ready = new ManualResetEvent(false);
    private readonly Thread worker;
    private volatile int gainDb;
    private volatile Exception error;
    private volatile float peak;

    internal const int MaxGainDb = 12;
    internal int GainDb { set { gainDb = Math.Max(0, Math.Min(MaxGainDb, value)); } }
    internal Exception Error { get { return error; } }
    internal float Peak { get { return peak; } }

    internal BoostEngine(string source, string monitor, int gain)
    {
        if (String.Equals(source, monitor, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Boost needs two separate Windows playback endpoints.");
        GainDb = gain;
        worker = new Thread(() => Run(source, monitor)) { IsBackground = true, Name = "Monitor audio boost" };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
    }

    internal void WaitUntilReady()
    {
        if (!ready.WaitOne(4000)) throw new TimeoutException("Windows didn't start the boost audio streams.");
        if (error != null) throw error;
    }

    private void Run(string source, string monitor)
    {
        uint taskIndex = 0;
        IntPtr task = AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);
        try
        {
            using (var audio = new CoreAudio())
            using (var capture = new Wasapi(audio, source, true, IntPtr.Zero))
            {
                IntPtr format = capture.MixFormat();
                try
                {
                    using (var render = new Wasapi(audio, monitor, false, format))
                        Pump(capture, render);
                }
                finally { Marshal.FreeCoTaskMem(format); }
            }
        }
        catch (Exception failure) { error = failure; }
        finally
        {
            ready.Set();
            if (task != IntPtr.Zero) AvRevertMmThreadCharacteristics(task);
        }
    }

    private void Pump(Wasapi capture, Wasapi render)
    {
        int channels = capture.Channels;
        int rate = capture.Rate;
        int lead = Math.Min(render.Frames, rate / 35);
        int startAmount = rate / 40;
        var input = new float[capture.Frames * channels];
        var output = new float[lead * channels];
        var pending = new AudioQueue(rate / 8, channels);
        var limiter = new PeakLimiter(channels, rate, gainDb);

        capture.Start();
        render.Write(null, lead);
        render.Start();
        ready.Set();

        bool playing = false;
        while (!stop.WaitOne(4))
        {
            int frames;
            while ((frames = capture.Read(input)) != 0)
                pending.Add(input, frames);

            int framesNeeded = lead - render.Padding();
            if (framesNeeded <= 0) continue;

            if (pending.Count >= startAmount) playing = true;
            int delivered = playing ? pending.Take(output, framesNeeded, startAmount) : 0;
            if (delivered < framesNeeded) playing = false;

            if (delivered == 0)
            {
                peak = 0;
                render.Write(null, framesNeeded);
            }
            else
            {
                Array.Clear(output, delivered * channels, (framesNeeded - delivered) * channels);
                peak = limiter.Process(output, framesNeeded, gainDb);
                render.Write(output, framesNeeded);
            }
        }
    }

    public void Dispose()
    {
        stop.Set();
        worker.Join();
        ready.Dispose();
        stop.Dispose();
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr AvSetMmThreadCharacteristics(string task, ref uint index);

    [DllImport("avrt.dll")]
    private static extern bool AvRevertMmThreadCharacteristics(IntPtr task);

    private sealed class AudioQueue
    {
        private readonly float[] samples;
        private readonly int capacity, channels;
        private double offset;
        private int read, write;
        internal int Count { get; private set; }

        internal AudioQueue(int frames, int channels)
        {
            this.channels = channels;
            capacity = frames;
            samples = new float[frames * channels];
        }

        internal void Add(float[] input, int frames)
        {
            int keep = Math.Min(frames, capacity);
            int drop = Math.Max(0, Count + keep - capacity);
            read = (read + drop) % capacity;
            Count -= drop;
            int first = Math.Min(keep, capacity - write);
            Array.Copy(input, (frames - keep) * channels, samples, write * channels, first * channels);
            Array.Copy(input, (frames - keep + first) * channels, samples, 0, (keep - first) * channels);
            write = (write + keep) % capacity;
            Count += keep;
        }

        internal int Take(float[] output, int frames, int target)
        {
            // Two physical devices have independent clocks. Adjust the read rate slightly
            // to keep the buffer from growing or draining during long playback.
            double rate = 1 + Math.Max(-0.005, Math.Min(0.005, 0.005 * (Count - target) / target));
            int produced = 0;
            for (; produced < frames && Count > 1; produced++)
            {
                int next = (read + 1) % capacity;
                for (int ch = 0; ch < channels; ch++)
                {
                    float sample = samples[read * channels + ch];
                    output[produced * channels + ch] = sample + (float)offset * (samples[next * channels + ch] - sample);
                }
                offset += rate;
                int consumed = (int)offset;
                read = (read + consumed) % capacity;
                Count -= consumed;
                offset -= consumed;
            }
            return produced;
        }
    }
}

internal sealed class PeakLimiter
{
    private const float Ceiling = 0.89125094f;  // -1 dBFS
    private readonly int channels;
    private readonly float gainSmoothing, release;
    private float gain, reduction = 1;

    internal PeakLimiter(int channels, int rate, int gainDb)
    {
        this.channels = channels;
        gainSmoothing = 1 - (float)Math.Exp(-1.0 / (0.035 * rate));
        release = 1 - (float)Math.Exp(-1.0 / (0.085 * rate));
        gain = ToGain(gainDb);
    }

    internal float Process(float[] data, int frames, int gainDb)
    {
        float target = ToGain(gainDb);
        float peak = 0;
        for (int i = 0; i < frames * channels; i += channels)
        {
            gain += (target - gain) * gainSmoothing;
            float framePeak = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                float sample = data[i + ch];
                if (Single.IsNaN(sample) || Single.IsInfinity(sample)) sample = 0;
                data[i + ch] = sample * gain;
                framePeak = Math.Max(framePeak, Math.Abs(data[i + ch]));
            }
            float needed = framePeak > Ceiling ? Ceiling / framePeak : 1;
            reduction = Math.Min(needed, reduction + (1 - reduction) * release);
            for (int ch = 0; ch < channels; ch++) data[i + ch] *= reduction;
            peak = Math.Max(peak, framePeak * reduction);
        }
        return peak;
    }

    private static float ToGain(int db) { return (float)Math.Pow(10, db / 20.0); }
}
