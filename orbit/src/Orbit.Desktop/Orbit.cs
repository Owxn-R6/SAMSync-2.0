// ORBIT desktop app (11 Dec 2026)
// A small Windows program that opens ORBIT in its own window, using WebView2 (the page engine built into Windows 11).
// No browser bars, its own icon in the taskbar, and only one copy running at a time.
// The pages are served from the "web" folder next to this program, at https://orbit.example/ (never leaves this PC).
// Accounts, saving and the engine are in Orbit.Core, which has nothing to do with Windows, so it can move to Azure.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// Windows functions are only ever loaded from Windows' own System32 folder
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

static class Program
{
    [STAThread]
    static void Main()
    {
        bool firstCopy;
        using (var mutex = new Mutex(true, "ORBIT-Next-SingleInstance", out firstCopy))
        {
            if (!firstCopy) { BringExistingToFront(); return; }   // already open: just show it
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);   // sharp on high-resolution screens
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    static void BringExistingToFront()
    {
        var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(me.ProcessName))
        {
            if (p.Id == me.Id || p.MainWindowHandle == IntPtr.Zero) continue;
            ShowWindow(p.MainWindowHandle, 9 /* SW_RESTORE */);
            SetForegroundWindow(p.MainWindowHandle);
        }
    }

    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
}

class MainForm : Form
{
    // A made-up address: WebView2 answers it from the web folder, so nothing goes out to the internet. The pages' saved settings belong to it, so changing it loses them
    const string Host = "orbit.example";
    const string StartPage = "https://orbit.example/northstar/index.html";
    readonly WebView2 web = new WebView2();
    readonly bool dark = WindowsUsesDarkMode();
    OrbitStore store;   // accounts and saved work (OrbitStore.cs)
    System.Threading.Timer morning;   // looks every 5 minutes for customers whose daily reading is due

    public MainForm()
    {
        Text = "ORBIT";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.PrimaryScreen.WorkingArea;
        double zoom = DeviceDpi / 96.0;   // 1.5 when Windows is set to 150%
        Size = new Size(Math.Min((int)(1480 * zoom), (int)(area.Width * 0.92)), Math.Min((int)(940 * zoom), (int)(area.Height * 0.92)));
        MinimumSize = new Size(Math.Min((int)(1100 * zoom), area.Width), Math.Min((int)(700 * zoom), area.Height));
        // Match the page's background while it loads, so there's no white flash
        BackColor = dark ? Color.FromArgb(11, 10, 16) : Color.FromArgb(246, 245, 249);
        web.DefaultBackgroundColor = BackColor;
        web.Dock = DockStyle.Fill;
        Controls.Add(web);
        Load += async (s, e) => await StartAsync();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = dark ? 1 : 0;   // dark window frame when Windows is in dark mode
        DwmSetWindowAttribute(Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, sizeof(int));
        int round = 2;           // Windows 11 rounded corners
        DwmSetWindowAttribute(Handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, sizeof(int));
        // Recalculate the frame now, so the title bar disappears straight away
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0020 | 0x0002 | 0x0001 | 0x0004 /* FRAMECHANGED|NOMOVE|NOSIZE|NOZORDER */);
    }

    // FRAMELESS WINDOW: no title bar and no minimise/maximise/close buttons at the top.
    // The window keeps its normal Windows "style" underneath, so it still has a shadow, snaps to screen edges,
    // resizes from its sides and bottom, minimises from the taskbar and closes with Alt+F4.
    // We just tell Windows the page fills the whole window, including where the title bar would be.
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0083 /* WM_NCCALCSIZE */ && m.WParam != IntPtr.Zero)
        {
            var before = (NCCALCSIZE_PARAMS)Marshal.PtrToStructure(m.LParam, typeof(NCCALCSIZE_PARAMS));
            int top = before.r0.Top, left = before.r0.Left;
            base.WndProc(ref m);   // let Windows work out the normal borders...
            var after = (NCCALCSIZE_PARAMS)Marshal.PtrToStructure(m.LParam, typeof(NCCALCSIZE_PARAMS));
            // ...then take the title bar away. When maximised, keep a border's width so nothing hangs off the screen.
            after.r0.Top = IsZoomed(Handle) ? top + (after.r0.Left - left) : top;
            Marshal.StructureToPtr(after, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    // The page asks for window actions (its own quiet buttons) through WebView2's message channel
    // TO ADD A WINDOW ACTION: add its word here, then call win('word') in the page
    void OnPageMessage(string msg)
    {
        if (msg.StartsWith("api:")) { Answer(msg); return; }
        if (msg == "min") WindowState = FormWindowState.Minimized;
        else if (msg == "max") { if (fullScreen) SetFullScreen(false); WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; }
        else if (msg == "close") Close();
        else if (msg == "fs") SetFullScreen(!fullScreen);
        else if (msg == "fs-on") SetFullScreen(true);
        else if (msg == "fs-off") SetFullScreen(false);
    }

    // "api:<number>:<request>" goes to the accounts and saving service, and the answer goes back with the same number.
    // It runs off the window's own thread, because checking a password is slow on purpose.
    async void Answer(string msg)
    {
        int cut = msg.IndexOf(':', 4);
        if (cut < 0) return;
        string reply = await Task.Run(() => store.Handle(msg.Substring(cut + 1)));
        if (!IsDisposed && web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsString(msg.Substring(0, cut + 1) + reply);
    }

    // F11 is caught here, in the app, because browser shortcut keys are switched off inside the page
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11) { SetFullScreen(!fullScreen); return true; }
        if (keyData == Keys.Escape && fullScreen) SetFullScreen(false);   // also lets the page see Esc (e.g. to close Ask ORBIT)
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // FULL SCREEN: the window covers the whole monitor, taskbar included (F11 or the button; Esc leaves it).
    bool fullScreen;
    Rectangle normalBounds;
    FormWindowState stateBefore;
    void SetFullScreen(bool on)
    {
        if (on == fullScreen) return;
        fullScreen = on;
        if (on)
        {
            stateBefore = WindowState;
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            normalBounds = Bounds;
            FormBorderStyle = FormBorderStyle.None;          // no resize border at all
            Bounds = Screen.FromControl(this).Bounds;         // the whole monitor, so Windows hides the taskbar
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = normalBounds;
            if (stateBefore == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
        }
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0020 | 0x0002 | 0x0001 | 0x0004);
        // Tell the page, so it can swap the button icon and remember the choice
        if (web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsString(on ? "fs:1" : "fs:0");
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct NCCALCSIZE_PARAMS { public RECT r0, r1, r2; public IntPtr lppos; }
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    async Task StartAsync()
    {
        // Where things are: web and engine are next to the program, and replaced by every update. The saved work, the page's settings and WebView2's own files
        // are in %LOCALAPPDATA%\ORBIT-Next, and stay. CAREFUL: never save anything in the program's own folder
        try
        {
            string webFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "web");
            string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ORBIT-Next");
            string dataFolder = Path.Combine(home, "WebView2");
            string engineFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine");
            var engine = new OrbitEngine(engineFolder, Path.Combine(webFolder, "data", "tech-health.json"));
            store = new OrbitStore(Path.Combine(home, "data"), engine.Run, Path.Combine(engineFolder, "customers.demo.json"), new WindowsKeyLocker()) { Cases = MadeUpServiceNow.Practice(engineFolder) };
            // First look 20 seconds after opening, then every 5 minutes. MorningRead itself decides whether anybody is due
            morning = new System.Threading.Timer(_ => { try { store.MorningRead(DateTime.UtcNow); } catch (Exception) { } try { store.FollowCases(DateTime.UtcNow); } catch (Exception) { } }, null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(5));
            var env = await CoreWebView2Environment.CreateAsync(null, dataFolder);
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(Host, webFolder, CoreWebView2HostResourceAccessKind.Deny);

            // Make it feel like an app, not a browser
            var st = core.Settings;
            st.AreDefaultContextMenusEnabled = false;   // no "Back / Reload / Inspect" right-click menu
            st.AreBrowserAcceleratorKeysEnabled = false; // no Ctrl+R, F5, Ctrl+P, F12 (the page's own keys, e.g. Ctrl+K, still work)
            st.IsStatusBarEnabled = false;
            st.IsZoomControlEnabled = false;
            st.AreDevToolsEnabled = false;
            st.IsPasswordAutosaveEnabled = false;
            st.IsGeneralAutofillEnabled = false;
            st.IsNonClientRegionSupportEnabled = true;   // lets the page mark areas (CSS app-region: drag) that move the window
            // Only listens to ORBIT's own pages
            core.WebMessageReceived += (s, a) => { try { if (a.Source.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) OnPageMessage(a.TryGetWebMessageAsString()); } catch { } };
            core.NewWindowRequested += (s, a) => { a.Handled = true; };   // no pop-up browser windows
            core.NavigationStarting += (s, a) =>
            {
                // Stay inside ORBIT's own pages
                if (!a.Uri.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) a.Cancel = true;
            };
            // The pages are many small files. Forget old copies, so an update never mixes old and new ones. Saved settings aren't touched
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);
            web.Source = new Uri(StartPage);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("ORBIT needs the Microsoft Edge WebView2 Runtime, which is part of Windows 11.\n\nAsk IT to install \"Microsoft Edge WebView2 Runtime\", then open ORBIT again.",
                "ORBIT", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show("ORBIT couldn't start its window.\n\n" + ex.Message, "ORBIT", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
        }
    }

    static bool WindowsUsesDarkMode()
    {
        try
        {
            object v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            return v is int && (int)v == 0;
        }
        catch { return false; }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
