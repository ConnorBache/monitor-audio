using System;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using (var instance = new Mutex(false, @"Local\MonitorAudio-BE27ACSBK"))
        {
            bool ownsInstance;
            try { ownsInstance = instance.WaitOne(0); }
            catch (AbandonedMutexException) { ownsInstance = true; }
            if (!ownsInstance)
            {
                MessageBox.Show("Monitor Audio is already open.", "Monitor Audio");
                return;
            }
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var window = new MainWindow()) Application.Run(window);
            }
            finally { instance.ReleaseMutex(); }
        }
    }
}
