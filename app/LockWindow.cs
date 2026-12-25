using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.WinForms;

namespace HabitTrainer;

/// <summary>
/// A window with one of our pages. Locked: covers every screen until it is finished or the emergency exit is used.
/// Every failure unlocks (page broken, anything unexpected), and no lock lasts longer than MaxLock.
/// </summary>
public abstract class LockWindow : Form
{
    static readonly TimeSpan MaxLock = TimeSpan.FromMinutes(30);

    protected readonly Settings cfg;
    protected readonly bool locked;
    protected readonly DateTime opened = DateTime.Now;
    protected WebView2? web;
    protected bool pageReady;
    readonly List<Form> covers = [];
    readonly System.Windows.Forms.Timer guard = new() { Interval = 1500 };
    bool allowClose, small, released; // released: the lock is over, the window stays
    protected string result = "closed";

    protected LockWindow(Settings cfg, bool locked, string title, string page)
    {
        (this.cfg, this.locked) = (cfg, locked);
        Text = title;
        BackColor = Color.FromArgb(0xec, 0xef, 0xf1);
        Icon = JarIcon.Draw(1, false);
        if (locked)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen!.Bounds;
            TopMost = true;
            ShowInTaskbar = false;
        }
        else
        {
            StartPosition = FormStartPosition.CenterScreen;
            var area = Screen.PrimaryScreen!.WorkingArea;
            Size = new Size(Math.Min(Dpi(1500), area.Width * 9 / 10), Math.Min(Dpi(1100), area.Height * 9 / 10));
            MinimumSize = new Size(520, 480);
        }
        Load += async (_, _) =>
        {
            try { web = await Web.Open(this, page, OnMessage, why => { pageReady = false; Fail(why); }); Zoom(); }
            catch (Exception e) { Fail("webview: " + e.Message); }
        };
        Shown += (_, _) => { if (locked) Cover(); };
        guard.Tick += (_, _) => Guard();
        guard.Start();
    }

    protected abstract Task OnMessage(JsonObject m);

    /// <summary>The window is gone; result says how it ended.</summary>
    protected abstract void Ended(string result);

    int Dpi(int v) => v * DeviceDpi / 96;

    /// <summary>Everything grows with the window: normal size at 1000 x 760, about twice that on a big screen.</summary>
    void Zoom()
    {
        if (web == null || web.IsDisposed || ClientSize.Width == 0) return;
        var fit = Math.Min(ClientSize.Width / (double)Dpi(1000), ClientSize.Height / (double)Dpi(760));
        web.ZoomFactor = Math.Clamp(fit, 0.8, 2.4) * cfg.TextSize / 100;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Zoom();
    }

    /// <summary>Say what happened, then get out of the way.</summary>
    protected void Fail(string why)
    {
        if (allowClose || result == "error") return;
        Log.Info("break failed, unlocking: " + why);
        result = "error";
        if (pageReady) web!.Send(new JsonObject { ["kind"] = "error", ["text"] = why, ["locked"] = locked });
        if (!locked && pageReady) return; // an ordinary window can be closed by hand
        var t = new System.Windows.Forms.Timer { Interval = pageReady ? 6000 : 1 };
        t.Tick += (_, _) => { t.Dispose(); Finish("error"); };
        t.Start();
    }

    protected void Finish(string how)
    {
        result = how;
        allowClose = true;
        Close();
    }

    /// <summary>Give the screen back and carry on as a small box in the top right corner (subtitles are at the bottom).</summary>
    protected void Shrink()
    {
        if (small) return;
        small = released = true;
        foreach (var c in covers) c.Dispose();
        covers.Clear();
        MinimumSize = Size.Empty;
        WindowState = FormWindowState.Normal;
        FormBorderStyle = FormBorderStyle.FixedToolWindow; // can be dragged somewhere else
        TopMost = true;
        var area = Screen.FromControl(this).WorkingArea;
        ClientSize = new Size(Dpi(400), Dpi(300));
        Location = new Point(area.Right - Width - Dpi(16), area.Top + Dpi(16));
    }

    /// <summary>The timer is over but there is still something to fill in: bigger, in the same corner, without taking the keyboard.</summary>
    protected void Grow()
    {
        if (!small) return;
        small = false;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        var area = Screen.FromControl(this).WorkingArea;
        var (right, top) = (Right, Top);
        Size = new Size(Math.Min(Dpi(900), area.Width - Dpi(32)), Math.Min(Dpi(740), area.Height - Dpi(32)));
        Location = new Point(Math.Clamp(right - Width, area.Left, area.Right - Width), Math.Clamp(top, area.Top, area.Bottom - Height));
    }

    void Cover()
    {
        foreach (var s in Screen.AllScreens.Where(s => !s.Primary))
        {
            var f = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = s.Bounds,
                BackColor = Color.FromArgb(0x1b, 0x1f, 0x24), TopMost = true, ShowInTaskbar = false,
            };
            f.FormClosing += (_, e) => { if (!allowClose) e.Cancel = true; };
            f.Click += (_, _) => Activate();
            f.Show();
            covers.Add(f);
        }
        Activate();
    }

    void Guard()
    {
        if (!pageReady && DateTime.Now - opened > TimeSpan.FromSeconds(20)) { Fail("the window took too long to load"); return; }
        if (!locked || released) return;
        if (DateTime.Now - opened > MaxLock) { Log.Info("lock time limit reached"); Finish("exit"); return; }
        var fg = GetForegroundWindow();
        if (fg == Handle || covers.Any(c => c.Handle == fg)) return;
        GetWindowThreadProcessId(fg, out var pid);
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); if (p.ProcessName.Equals("Taskmgr", StringComparison.OrdinalIgnoreCase)) return; } // Task Manager always gets through
        catch (ArgumentException) { }
        TopMost = true;
        foreach (var c in covers) c.TopMost = true;
        SetForegroundWindow(Handle);
        Activate();
        web?.Focus();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (locked && !released && !allowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; } // Alt+F4
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        guard.Dispose();
        allowClose = true;
        foreach (var c in covers) c.Close();
        base.OnFormClosed(e);
        Ended(result);
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
