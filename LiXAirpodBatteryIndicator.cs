// LiX Airpod Battery Indicator
// Shows the battery level of AirPods Max in the Windows notification area.
// The level is read from the Bluetooth LE advertisement the headset broadcasts
// on its own, so no pairing data, driver or network access is needed.
// Resolution: 10 % steps (the exact value is in an encrypted part of the packet).
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Windows.Devices.Bluetooth.Advertisement;

class LiXAirpodBatteryIndicator : ApplicationContext {
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

    const int StaleSeconds = 120;     // older readings are shown as "no signal"
    const int WindowSeconds = 10;     // keep the strongest signal within this window

    NotifyIcon tray;
    Control ui;
    BluetoothLEAdvertisementWatcher watcher;
    System.Windows.Forms.Timer timer;
    IntPtr currentIcon = IntPtr.Zero;
    string shownKey = null;
    ToolStripMenuItem reconnectItem;
    volatile bool reconnecting = false;

    // last accepted reading
    int battery = -1;                 // 0..100, -1 = unknown
    bool charging = false;
    short bestRssi = short.MinValue;
    DateTime lastSeen = DateTime.MinValue;
    readonly object gate = new object();

    LiXAirpodBatteryIndicator() {
        ui = new Control();
        ui.CreateControl();

        tray = new NotifyIcon();
        var menu = new ContextMenuStrip();
        reconnectItem = new ToolStripMenuItem("Reconnect to PC", null, delegate { StartReconnect(); });
        menu.Items.Add(reconnectItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, delegate { ExitThread(); });
        // Grey out "Reconnect to PC" while the headset is already connected to this PC.
        // The audio calls must never run on this (STA) UI thread: objects created here
        // can no longer be used from the reconnect thread (E_NOINTERFACE). So the check
        // runs on a short-lived MTA thread, like the reconnect itself.
        menu.Opening += delegate {
            bool connected = false;
            var check = new System.Threading.Thread(delegate() {
                try { connected = BtReconnect.Find("AirPods Max").Exists(e => e.State == BtReconnect.StateActive); }
                catch (Exception ex) { Log("Connection check: " + ex.Message); }
            });
            check.IsBackground = true;
            check.SetApartmentState(System.Threading.ApartmentState.MTA);
            check.Start();
            check.Join(2000);
            reconnectItem.Enabled = !reconnecting && !connected;
        };
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        Refresh();

        EnsureWatcher();

        timer = new System.Windows.Forms.Timer();
        timer.Interval = 5000;
        timer.Tick += delegate { EnsureWatcher(); Refresh(); };
        timer.Start();
    }

    // Bluetooth may not be ready at logon, and sleep stops the watcher.
    // Every 5 s, restart listening if it has stopped.
    void EnsureWatcher() {
        try {
            if (watcher != null && watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started) return;
            if (watcher != null) {
                try { watcher.Received -= OnReceived; watcher.Stop(); } catch { }
            }
            watcher = new BluetoothLEAdvertisementWatcher();
            watcher.ScanningMode = BluetoothLEScanningMode.Active;
            watcher.Received += OnReceived;
            watcher.Start();
        } catch (Exception ex) {
            Log("Bluetooth listening not available yet: " + ex.Message);
        }
    }

    // "Reconnect to PC": takes the headset back, e.g. after it switched to an iPhone.
    // Runs on its own thread because the driver call can block for a few seconds.
    void StartReconnect() {
        reconnectItem.Enabled = false;
        reconnecting = true;
        var t = new System.Threading.Thread(delegate() {
            string title = "AirPods Max", text;
            try {
                var eps = BtReconnect.Find("AirPods Max");
                if (eps.Count == 0) {
                    text = "No paired AirPods Max found in Windows Bluetooth settings.";
                } else if (eps.Exists(e => e.State == BtReconnect.StateActive)) {
                    text = "Already connected to this PC.";
                } else {
                    var errors = new System.Collections.Generic.List<string>();
                    int ok = BtReconnect.Send(eps, true, errors);
                    foreach (var x in errors) Log("Reconnect: " + x);
                    bool connected = false;
                    for (int i = 0; i < 15 && !connected; i++) {    // success = an endpoint becomes active
                        System.Threading.Thread.Sleep(1000);
                        connected = BtReconnect.Find("AirPods Max").Exists(e => e.State == BtReconnect.StateActive);
                    }
                    text = connected ? "Reconnected to this PC."
                         : ok == 0 ? "Windows refused the reconnect request. See the log file."
                         : "Could not reconnect. Is the headset on and nearby?";
                }
            } catch (Exception ex) {
                Log("Reconnect failed: " + ex);
                text = "Reconnect failed. See the log file.";
            }
            try {
                ui.BeginInvoke((MethodInvoker)delegate {
                    reconnecting = false;
                    tray.ShowBalloonTip(4000, title, text, ToolTipIcon.None);
                });
            } catch { }
        });
        t.IsBackground = true;
        t.SetApartmentState(System.Threading.ApartmentState.MTA);
        t.Start();
    }

    static void Log(string msg) {
        try {
            string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LiXAirpodBatteryIndicator.log");
            System.IO.File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
        } catch { }
    }

    void OnReceived(BluetoothLEAdvertisementWatcher s, BluetoothLEAdvertisementReceivedEventArgs a) {
        try { Decode(a); } catch (Exception ex) { Log("Unreadable packet: " + ex.Message); }
    }

    void Decode(BluetoothLEAdvertisementReceivedEventArgs a) {
        foreach (var m in a.Advertisement.ManufacturerData) {
            if (m.CompanyId != 0x004C) continue;            // Apple
            if (m.Data.Length < 9) continue;
            var rd = Windows.Storage.Streams.DataReader.FromBuffer(m.Data);
            byte[] b = new byte[m.Data.Length];
            rd.ReadBytes(b);
            // "Proximity pairing" message of AirPods Max: 07 19 01 0A 20 (1F 20 for the USB-C model)
            if (b[0] != 0x07 || b[1] != 0x19 || b[2] != 0x01) continue;
            if (b[4] != 0x20 || (b[3] != 0x0A && b[3] != 0x1F)) continue;
            int level = b[6] & 0x0F;                         // tens of percent
            if (level > 10) continue;                        // 15 = unknown
            bool isCharging = (b[7] & 0x10) != 0;            // observed: 0x90 plugged in, 0x80 unplugged
            short rssi = a.RawSignalStrengthInDBm;
            lock (gate) {
                bool fresh = (DateTime.Now - lastSeen).TotalSeconds > WindowSeconds;
                if (fresh || rssi >= bestRssi) {             // ignore a weaker neighbour's headset
                    battery = level * 10;
                    charging = isCharging;
                    bestRssi = rssi;
                    lastSeen = DateTime.Now;
                }
            }
        }
        try { ui.BeginInvoke((MethodInvoker)Refresh); } catch { }
    }

    void Refresh() {
        int b; DateTime seen; bool chg;
        lock (gate) { b = battery; seen = lastSeen; chg = charging; }
        bool stale = b < 0 || (DateTime.Now - seen).TotalSeconds > StaleSeconds;
        string text = stale ? "-" : b.ToString();
        string key = text + (chg && !stale ? "+" : "") + seen.ToString("HH:mm");
        if (key == shownKey) return;
        shownKey = key;

        string tip = stale ? "AirPods Max: no signal" : "AirPods Max: " + b + " %";
        if (!stale && chg) tip += " charging";
        if (!stale) tip += " (seen " + seen.ToString("HH:mm") + ")";
        tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;   // NotifyIcon limit

        Color bg = stale ? Color.Gray : chg ? Color.FromArgb(30, 110, 210) : b <= 20 ? Color.FromArgb(200, 40, 40) : b <= 40 ? Color.FromArgb(220, 140, 0) : Color.FromArgb(30, 140, 60);
        using (var bmp = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using (var brush = new SolidBrush(bg)) g.FillEllipse(brush, 0, 0, 31, 31);
            float size = text.Length >= 3 ? 11f : 16f;
            using (var f = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, f, Brushes.White, new RectangleF(0, 0, 32, 32), sf);
            IntPtr h = bmp.GetHicon();
            tray.Icon = Icon.FromHandle(h);
            if (currentIcon != IntPtr.Zero) DestroyIcon(currentIcon);
            currentIcon = h;
        }
    }

    protected override void ExitThreadCore() {
        try { watcher.Stop(); } catch { }
        timer.Stop();
        tray.Visible = false;
        tray.Dispose();
        if (currentIcon != IntPtr.Zero) DestroyIcon(currentIcon);
        base.ExitThreadCore();
    }

    [STAThread]
    static void Main() {
        bool first;
        using (var mutex = new System.Threading.Mutex(true, "LiXAirpodBatteryIndicator_single", out first)) {
            if (!first) return;                              // already running
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log("Unexpected exit: " + e.ExceptionObject); };
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) { Log("Error: " + e.Exception); };
            Log("Started");
            Application.EnableVisualStyles();
            Application.Run(new LiXAirpodBatteryIndicator());
        }
    }
}
