using System;
using System.IO;

internal sealed class BoostSession : IDisposable
{
    private readonly BoostEngine engine;
    private readonly string source;
    private static readonly string Journal = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Monitor Audio", "boost-route.txt");

    internal BoostSession(CoreAudio audio, string source, string monitor, int gain)
    {
        Restore(audio);
        var volume = audio.Open<CoreAudio.IEndpointVolume>(source);
        try
        {
            uint hardware;
            volume.QueryHardwareSupport(out hardware);
            if ((hardware & 2) == 0)
                throw new InvalidOperationException("Windows did not expose the Yeti's hardware mute.");
            bool muted;
            volume.GetMute(out muted);
            string console = audio.Default(0);
            string multimedia = audio.Default(1);
            if (console == null || multimedia == null)
                throw new InvalidOperationException("Select a Windows playback output before starting boost.");

            this.source = source;
            engine = new BoostEngine(source, monitor, gain);
            try
            {
                engine.WaitUntilReady();
                SaveRoute(source, muted, console, multimedia);
                volume.SetMute(true, IntPtr.Zero);
                if (!Matches(console, source)) CoreAudio.SetDefault(source, 0);
                if (!Matches(multimedia, source)) CoreAudio.SetDefault(source, 1);
                if (!IsCurrent(audio)) throw new InvalidOperationException("Windows did not switch playback to the boost route.");
            }
            catch
            {
                engine.Dispose();
                Restore(audio);
                throw;
            }
        }
        finally { CoreAudio.Release(volume); }
    }

    internal int GainDb { set { engine.GainDb = value; } }
    internal float Peak { get { return engine.Peak; } }
    internal Exception Error { get { return engine.Error; } }

    internal bool IsCurrent(CoreAudio audio)
    {
        return Matches(audio.Default(0), source) && Matches(audio.Default(1), source);
    }

    public void Dispose()
    {
        engine.Dispose();
        using (var audio = new CoreAudio()) Restore(audio);
    }

    internal static bool Matches(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    private static void SaveRoute(string source, bool muted, string console, string multimedia)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Journal));
        string temp = Journal + ".new";
        using (var file = File.Create(temp))
        {
            using (var writer = new StreamWriter(file, new System.Text.UTF8Encoding(false), 1024, true))
            {
                writer.WriteLine(source);
                writer.WriteLine(muted);
                writer.WriteLine(console);
                writer.WriteLine(multimedia);
            }
            file.Flush(true);
        }
        File.Move(temp, Journal);
    }

    internal static void Restore(CoreAudio audio)
    {
        if (!File.Exists(Journal)) return;
        string[] route = File.ReadAllLines(Journal);
        bool muted;
        if (route.Length != 4 || !Boolean.TryParse(route[1], out muted) ||
            String.IsNullOrWhiteSpace(route[0]) || String.IsNullOrWhiteSpace(route[2]) || String.IsNullOrWhiteSpace(route[3]))
            throw new InvalidOperationException("The saved boost route could not be read.");

        string source = route[0];
        var devices = audio.Devices();
        var monitor = audio.Monitor();
        for (int role = 0; role < 2; role++)
        {
            if (!Matches(audio.Default(role), source) || Matches(route[role + 2], source)) continue;
            if (devices.Exists(device => Matches(device.Id, route[role + 2])))
                CoreAudio.SetDefault(route[role + 2], role);
            else if (monitor != null)
                CoreAudio.SetDefault(monitor.Id, role);
        }

        // MMDevice can still open the stored endpoint if it was disconnected after routing.
        try
        {
            var volume = audio.Open<CoreAudio.IEndpointVolume>(source);
            try { volume.SetMute(muted, IntPtr.Zero); }
            finally { CoreAudio.Release(volume); }
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            if (!devices.Exists(device => Matches(device.Id, source)))
                throw new InvalidOperationException("Reconnect the Yeti to restore its original mute setting.");
            throw;
        }
        File.Delete(Journal);
    }
}
