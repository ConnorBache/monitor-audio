using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class MainWindow : Form
{
    private static readonly Color Background = Color.FromArgb(17, 23, 32);
    private static readonly Color Card = Color.FromArgb(28, 37, 49);
    private static readonly Color TextColor = Color.FromArgb(239, 246, 249);
    private static readonly Color Muted = Color.FromArgb(174, 191, 204);
    private static readonly Color Accent = Color.FromArgb(111, 231, 201);
    private static readonly Color Alert = Color.FromArgb(255, 198, 139);

    private readonly Label route, status, monitorHint, windowsValue, monitorValue, gainValue;
    private readonly TrackBar windowsSlider, monitorSlider, gainSlider;
    private readonly Button mute, useMonitor, toggle, refresh;
    private readonly Meter meter;
    private readonly Timer poll = new Timer { Interval = 400 };
    private readonly Timer ddcDelay = new Timer { Interval = 180 };
    private BoostSession boost;
    private CoreAudio.Endpoint monitor, yeti;
    private bool windowsMuted, ddcBusy, ddcAvailable, starting, closeWhenReady;
    private int? pendingMonitor;

    internal MainWindow()
    {
        Text = "Monitor Audio";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(562, 560);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Background;
        ForeColor = TextColor;
        Font = new Font("Segoe UI", 10f);

        Controls.Add(Caption("Monitor Audio", 24, 17, 510, 44, 26f, TextColor, true));
        Controls.Add(Caption("ASUS BE27ACSBK  ·  Built-in speakers", 26, 67, 510, 24, 11f, Muted));
        route = Caption("Checking Windows playback…", 26, 96, 514, 24, 9f, Accent);
        Controls.Add(route);

        var levels = MakeCard(24, 130, 514, 176);
        levels.Controls.Add(Caption("Windows volume", 16, 10, 200, 26, 12f, TextColor, true));
        windowsValue = Caption("—", 309, 10, 58, 26, 12f, Accent, true);
        windowsValue.TextAlign = ContentAlignment.MiddleRight;
        levels.Controls.Add(windowsValue);
        windowsSlider = Slider(12, 36, 357, 100, "Windows volume");
        windowsSlider.Scroll += (sender, args) => SetWindowsLevel();
        levels.Controls.Add(windowsSlider);
        mute = MakeButton("Mute", 388, 27, 106, 33, ToggleMute);
        levels.Controls.Add(mute);

        levels.Controls.Add(new Panel { BackColor = Color.FromArgb(57, 70, 83), Bounds = new Rectangle(16, 78, 478, 1) });
        levels.Controls.Add(Caption("Monitor volume", 16, 84, 200, 26, 12f, TextColor, true));
        monitorValue = Caption("—", 309, 84, 58, 26, 12f, Accent, true);
        monitorValue.TextAlign = ContentAlignment.MiddleRight;
        levels.Controls.Add(monitorValue);
        monitorSlider = Slider(12, 109, 357, 100, "Monitor hardware volume");
        monitorSlider.Scroll += (sender, args) =>
        {
            pendingMonitor = monitorSlider.Value;
            monitorValue.Text = monitorSlider.Value + "%";
            ddcDelay.Stop();
            ddcDelay.Start();
        };
        levels.Controls.Add(monitorSlider);
        refresh = MakeButton("Refresh", 388, 101, 106, 33, () => ReadDdc(false));
        levels.Controls.Add(refresh);
        monitorHint = Caption("Reading the monitor's own volume…", 16, 142, 478, 24, 9f, Muted);
        levels.Controls.Add(monitorHint);

        var boostCard = MakeCard(24, 320, 514, 173);
        boostCard.Controls.Add(Caption("Digital boost", 16, 10, 240, 29, 13f, TextColor, true));
        gainValue = Caption("+3 dB", 297, 11, 70, 27, 12f, Accent, true);
        gainValue.TextAlign = ContentAlignment.MiddleRight;
        boostCard.Controls.Add(gainValue);
        gainSlider = Slider(12, 40, 357, BoostEngine.MaxGainDb, "Digital gain in decibels");
        gainSlider.Value = 3;
        gainSlider.Scroll += (sender, args) =>
        {
            gainValue.Text = (gainSlider.Value == 0 ? "" : "+") + gainSlider.Value + " dB";
            if (boost != null) boost.GainDb = gainSlider.Value;
        };
        boostCard.Controls.Add(gainSlider);
        toggle = MakeButton("Start boost", 388, 35, 106, 35, ToggleBoost, true);
        boostCard.Controls.Add(toggle);
        meter = new Meter { Bounds = new Rectangle(16, 82, 478, 5), AccessibleName = "Boost signal level" };
        boostCard.Controls.Add(meter);
        boostCard.Controls.Add(Caption("Windows audio, including audio sent to the Yeti, plays on the monitor.\nBoost mutes the Yeti headphone jack. Use the volume and mute above.",
            16, 97, 483, 44, 9f, Muted));
        boostCard.Controls.Add(Caption("A limiter keeps peaks below digital clipping.", 16, 142, 478, 22, 9f, Muted));

        useMonitor = MakeButton("Use monitor", 24, 511, 110, 31, UseMonitor);
        Controls.Add(useMonitor);
        Controls.Add(MakeButton("Sound settings", 142, 511, 110, 31, () => ShellOpen("ms-settings:sound")));
        status = Caption("", 265, 500, 274, 53, 9f, Muted);
        status.AutoEllipsis = true;
        Controls.Add(status);

        ddcDelay.Tick += (sender, args) => { if (!ddcBusy) ReadDdc(true); };
        poll.Tick += (sender, args) => RefreshWindows();
        Shown += (sender, args) =>
        {
            TryAction(() => { using (var audio = new CoreAudio()) BoostSession.Restore(audio); });
            RefreshWindows();
            ReadDdc(false);
            poll.Start();
        };
        FormClosing += (sender, args) =>
        {
            if (starting || ddcBusy || pendingMonitor.HasValue)
            {
                closeWhenReady = true;
                args.Cancel = true;
                return;
            }
            poll.Stop();
            ddcDelay.Stop();
            TryAction(StopBoost);
        };
    }

    private void RefreshWindows()
    {
        TryAction(() =>
        {
            using (var audio = new CoreAudio())
            {
                monitor = audio.Monitor();
                yeti = audio.Yeti();
                string active = audio.Default(1);
                if (boost != null && (boost.Error != null || monitor == null || yeti == null || !boost.IsCurrent(audio)))
                {
                    string reason = boost.Error == null ? "Boost stopped because playback changed." : boost.Error.Message;
                    StopBoost();
                    SetStatus(reason, true);
                    active = audio.Default(1);
                }
                bool monitorDefault = monitor != null && BoostSession.Matches(monitor.Id, active);
                var device = !monitorDefault && boost == null ? audio.Devices().Find(item => BoostSession.Matches(item.Id, active)) : null;
                route.Text = boost != null ? "BOOST ON  ·  Windows audio → ASUS monitor" :
                    "Windows output  ·  " + (monitorDefault ? MonitorVolume.Model : device != null ? device.Name : "No active output");
                windowsSlider.Enabled = mute.Enabled = monitor != null;
                useMonitor.Enabled = monitor != null && boost == null && !starting &&
                    (!monitorDefault || !BoostSession.Matches(audio.Default(0), monitor.Id));
                toggle.Enabled = !starting && (boost != null || (monitor != null && yeti != null));
                if (monitor == null) windowsValue.Text = "—";
                else WithMonitorVolume(volume =>
                {
                    float level;
                    volume.GetMasterVolumeLevelScalar(out level);
                    volume.GetMute(out windowsMuted);
                    if (boost != null && yeti != null)
                    {
                        var inputVolume = audio.Open<CoreAudio.IEndpointVolume>(yeti.Id);
                        try
                        {
                            bool inputMuted;
                            inputVolume.GetMute(out inputMuted);
                            if (!inputMuted) inputVolume.SetMute(true, IntPtr.Zero);
                        }
                        finally { CoreAudio.Release(inputVolume); }
                    }
                    if (Control.MouseButtons == MouseButtons.None)
                        windowsSlider.Value = Math.Max(0, Math.Min(100, (int)Math.Round(level * 100)));
                    windowsValue.Text = windowsSlider.Value + "%";
                    mute.Text = windowsMuted ? "Unmute" : "Mute";
                });
                meter.Level = boost == null || windowsMuted ? 0 : boost.Peak;
            }
        });
    }

    private async void ReadDdc(bool apply)
    {
        if (ddcBusy) return;
        ddcDelay.Stop();
        int? target = apply ? pendingMonitor : null;
        if (apply) pendingMonitor = null;
        ddcBusy = true;
        refresh.Enabled = false;
        try
        {
            MonitorVolume.Level current = await Task.Run(() => target.HasValue ? MonitorVolume.Set(target.Value) : MonitorVolume.Read());
            ddcAvailable = true;
            if (!pendingMonitor.HasValue)
            {
                monitorSlider.Value = current.Percent;
                monitorValue.Text = current.Percent + "%";
            }
            monitorHint.Text = target.HasValue && target.Value != current.Percent ?
                "The monitor reported " + current.Percent + "% after the change." : "Changes the volume in the monitor’s Sound menu.";
        }
        catch (Exception)
        {
            pendingMonitor = null;
            ddcAvailable = false;
            monitorValue.Text = "—";
            monitorHint.Text = "Use the monitor’s Sound → Volume menu, then click Refresh.";
        }
        finally
        {
            ddcBusy = false;
            monitorSlider.Enabled = ddcAvailable;
            refresh.Enabled = true;
            if (pendingMonitor.HasValue) ddcDelay.Start();
            CloseIfReady();
        }
    }

    private void WithMonitorVolume(Action<CoreAudio.IEndpointVolume> action)
    {
        if (monitor == null) return;
        using (var audio = new CoreAudio())
        {
            var volume = audio.Open<CoreAudio.IEndpointVolume>(monitor.Id);
            try { action(volume); }
            finally { CoreAudio.Release(volume); }
        }
    }

    private void SetWindowsLevel()
    {
        windowsValue.Text = windowsSlider.Value + "%";
        TryAction(() => WithMonitorVolume(volume => volume.SetMasterVolumeLevelScalar(windowsSlider.Value / 100f, IntPtr.Zero)));
    }

    private void ToggleMute()
    {
        TryAction(() => WithMonitorVolume(volume => volume.SetMute(!windowsMuted, IntPtr.Zero)));
        RefreshWindows();
    }

    private void UseMonitor()
    {
        if (monitor == null || boost != null || starting) return;
        TryAction(() =>
        {
            CoreAudio.SetDefault(monitor.Id, 0);
            CoreAudio.SetDefault(monitor.Id, 1);
            SetStatus("The monitor is now the Windows playback output.");
        });
        RefreshWindows();
    }

    private async void ToggleBoost()
    {
        if (boost != null)
        {
            TryAction(() => { StopBoost(); SetStatus("Boost off. Previous Windows output restored."); });
            RefreshWindows();
            return;
        }
        if (monitor == null || yeti == null || starting) return;
        starting = true;
        toggle.Enabled = useMonitor.Enabled = false;
        string source = yeti.Id, target = monitor.Id;
        int gain = gainSlider.Value;
        SetStatus("Starting digital boost…");
        try
        {
            boost = await Task.Run(() =>
            {
                using (var audio = new CoreAudio()) return new BoostSession(audio, source, target, gain);
            });
            boost.GainDb = gainSlider.Value;
            toggle.Text = "Stop boost";
            SetStatus("Boost on. Use the sliders above.");
        }
        catch (Exception failure) { SetStatus(failure.Message, true); }
        finally { starting = false; RefreshWindows(); CloseIfReady(); }
    }

    private void CloseIfReady()
    {
        if (closeWhenReady && !starting && !ddcBusy && !pendingMonitor.HasValue) Close();
    }

    private void StopBoost()
    {
        if (boost == null) return;
        var old = boost;
        boost = null;
        toggle.Text = "Start boost";
        old.Dispose();
    }

    private void TryAction(Action action)
    {
        try { action(); }
        catch (Exception failure) { SetStatus(failure.Message, true); }
    }

    private void ShellOpen(string address) { TryAction(() => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })); }

    private void SetStatus(string message, bool warning = false)
    {
        status.Text = message;
        status.ForeColor = warning ? Alert : Muted;
    }

    private Panel MakeCard(int x, int y, int width, int height)
    {
        var panel = new Panel { Bounds = new Rectangle(x, y, width, height), BackColor = Card };
        Controls.Add(panel);
        return panel;
    }

    private static Label Caption(string text, int x, int y, int width, int height, float size, Color color, bool bold = false)
    {
        return new Label
        {
            Text = text, Bounds = new Rectangle(x, y, width, height), ForeColor = color,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
        };
    }

    private static TrackBar Slider(int x, int y, int width, int maximum, string name)
    {
        return new TrackBar
        {
            Bounds = new Rectangle(x, y, width, 31), AutoSize = false, Maximum = maximum,
            LargeChange = maximum == 100 ? 10 : 3, TickStyle = TickStyle.None,
            Enabled = maximum != 100, AccessibleName = name
        };
    }

    private static Button MakeButton(string label, int x, int y, int width, int height, Action click, bool primary = false)
    {
        var button = new Button
        {
            Text = label, Bounds = new Rectangle(x, y, width, height), FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Color.FromArgb(42, 55, 71), ForeColor = primary ? Background : TextColor,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold), UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (sender, args) => click();
        return button;
    }

    private sealed class Meter : Control
    {
        private float level;
        internal float Level { set { if (level != value) { level = value; Invalidate(); } } }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.FromArgb(62, 79, 94));
            if (level <= 0) return;
            float scaled = (float)Math.Max(0, 1 + 20 * Math.Log10(level) / 55);
            using (var brush = new SolidBrush(Accent)) e.Graphics.FillRectangle(brush, 0, 0, Width * scaled, Height);
        }
    }
}
