using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HabitTrainer;

/// <summary>One habit in the widget. Urgency: 0 = later, 1 = waiting, 2 = about to lock.</summary>
public sealed record HabitView(string Name, string When, int Urgency, int Planned, int[] Days, bool Today = true);

/// <summary>
/// Next break, cards done today and the last ten days, drawn inside the main taskbar in the style of the Windows
/// clock. A child window of Shell_TrayWnd where every pixel has its own transparency, so the taskbar itself is the
/// background. Sits just left of the tray and clock.
/// Moves aside for another program's widget in the same place. Hides with the taskbar (autohide, fullscreen).
/// Then one column per habit: when it's next, sessions done today and the last ten days.
/// Left click: the overview. Right click: the menu.
/// </summary>
public sealed class TaskbarWidget : NativeWindow, IDisposable
{
    const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205, WM_MOUSEACTIVATE = 0x0021,
        WM_MOUSEMOVE = 0x0200, WM_MOUSELEAVE = 0x02A3;
    const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPSIBLINGS = 0x04000000;
    const int WS_EX_LAYERED = 0x00080000;

    readonly System.Windows.Forms.Timer timer = new() { Interval = 1500 };
    readonly Action onClick;
    readonly ContextMenuStrip menu;
    IntPtr taskbar;
    Bitmap? buffer;
    string signature = "";

    double fraction;
    string label = "";
    int[] days = []; // cards per day, oldest first, today last
    IReadOnlyList<HabitView> habits = [];
    bool hover;

    public TaskbarWidget(Action onClick, ContextMenuStrip menu)
    {
        this.onClick = onClick;
        this.menu = menu;
        timer.Tick += (_, _) => Sync();
        Sync();
        timer.Start();
    }

    public void Set(double fraction, string label, int[] days, IReadOnlyList<HabitView>? habits = null)
    {
        (this.fraction, this.label, this.days, this.habits) = (fraction, label, days, habits ?? []);
        Refresh(false);
    }

    void Sync()
    {
        try
        {
            var tb = FindWindow("Shell_TrayWnd", null);
            if (tb != taskbar || Handle == IntPtr.Zero || !IsWindow(Handle))
            {
                // Explorer restarted, or first run: (re)attach.
                if (Handle != IntPtr.Zero) DestroyHandle();
                taskbar = tb;
                signature = "";
                if (tb == IntPtr.Zero) return;
                CreateHandle(new CreateParams
                {
                    Parent = tb,
                    Style = WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS,
                    ExStyle = WS_EX_LAYERED,
                    X = 0, Y = 0, Width = 1, Height = 1,
                });
                Log.Info("taskbar widget attached");
            }
            Refresh(true);
        }
        catch (Exception e)
        {
            Log.Info("taskbar widget error: " + e.Message);
        }
    }

    void Refresh(bool reposition)
    {
        if (Handle == IntPtr.Zero || taskbar == IntPtr.Zero) return;
        GetClientRect(taskbar, out var tb);
        var scale = Math.Max(1.0, GetDpiForWindow(taskbar) / 96.0);
        var h = Math.Min(tb.Height, 200);
        var light = SystemLight();
        var w = Measure(scale);
        var x = PickX(w, scale, tb.Width);

        var sig = $"{Math.Round(fraction * 20)}|{label}|{string.Join(',', days)}|{string.Join(';', habits.Select(v => $"{HabitText(v)}{v.Urgency}{v.Planned}{v.Today}{string.Join(',', v.Days)}"))}|{hover}|{light}|{tb.Width}x{tb.Height}|{x}";
        if (sig != signature || buffer == null)
        {
            Render(w, h, scale, light);
            SetWindowPos(Handle, HWND_TOP, x, 0, w, h, SWP_NOACTIVATE);
            signature = Present() ? sig : ""; // not shown: try again at the next tick
        }
        else if (reposition)
        {
            SetWindowPos(Handle, HWND_TOP, x, 0, w, h, SWP_NOACTIVATE); // stay above the taskbar's XAML content
        }
    }

    int PickX(int width, double scale, int taskbarWidth)
    {
        var gap = (int)(8 * scale);
        var tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray != IntPtr.Zero && GetWindowRect(tray, out var tr) && GetWindowRect(taskbar, out var br) && tr.Right - tr.Left > 0)
            return Math.Max(0, Beside(tr.Left, br) - br.Left - gap - width);
        return Math.Max(0, taskbarWidth - (int)(260 * scale) - width); // fallback: left of a typical clock area
    }

    /// <summary>Left edge of the free space: another program's widget may already sit next to the tray.</summary>
    int Beside(int edge, RECT bar)
    {
        for (var w = FindWindowEx(taskbar, IntPtr.Zero, null, null); w != IntPtr.Zero; w = FindWindowEx(taskbar, w, null, null))
        {
            var cls = new System.Text.StringBuilder(64);
            GetClassName(w, cls, cls.Capacity);
            if (w == Handle || !IsWindowVisible(w) || !cls.ToString().StartsWith("WindowsForms") || !GetWindowRect(w, out var r)) continue;
            if (r.Right > edge - bar.Height && r.Left < edge && r.Width < bar.Width / 3) edge = r.Left;
        }
        return edge;
    }

    /// <summary>Taskbar in light mode? (Settings > Personalisation > Colours > Windows mode)</summary>
    static bool SystemLight() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;

    static readonly HashSet<string> Families = FontFamily.Families.Select(f => f.Name).ToHashSet();
    static readonly string TextFamily = Families.Contains("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    static readonly string IconFamily = Families.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    const string ClockIcon = "\uE823", DoneIcon = "\uE73E";

    // Layout at 96 dpi. Next break on the left; cards today over the day strip on the right.
    const float Pad = 8, IconW = 18, Gap = 14, RowH = 16, Square = 8, SquareGap = 2;

    string TodayText => $"{(days.Length > 0 ? days[^1] : 0)} today";

    static string HabitText(HabitView v) => $"{(v.Name.Length > 18 ? v.Name[..17].TrimEnd() + "…" : v.Name)}  {v.When}".TrimEnd();
    static string HabitCount(HabitView v) => v.Today || v.Days[^1] > 0 ? $"{v.Days[^1]}/{v.Planned}" : "–"; // not one of its days

    float HabitWidth(HabitView v, Font f, double scale) => Math.Max((float)(IconW * scale) + TextWidth(HabitText(v), f),
        (float)((v.Days.Length * (Square + SquareGap) + 6) * scale) + TextWidth(HabitCount(v), f));

    static Font TextFont(double scale) => new(TextFamily, (float)(12 * scale), FontStyle.Regular, GraphicsUnit.Pixel);

    static float TextWidth(string s, Font f)
    {
        using var bmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bmp);
        return g.MeasureString(s, f, 1000, StringFormat.GenericTypographic).Width;
    }

    float LeftColumn(Font f, double scale) => (float)(IconW * scale) + TextWidth(label, f);

    float StripWidth(double scale) => days.Length == 0 ? 0 : (float)((days.Length * (Square + SquareGap) - SquareGap) * scale);

    /// <summary>The Anki part, with the gap after its first column. Nothing when only habits are used.</summary>
    double CardsWidth(Font f, double scale) => label == "" ? 0 : days.Length == 0 ? LeftColumn(f, scale)
        : LeftColumn(f, scale) + Gap * scale + Math.Max((float)(IconW * scale) + TextWidth(TodayText, f), StripWidth(scale));

    int Measure(double scale)
    {
        using var f = TextFont(scale);
        return (int)Math.Ceiling(CardsWidth(f, scale) + habits.Sum(v => HabitWidth(v, f, scale) + Gap * scale) + Pad * 2 * scale) + 2;
    }

    void Render(int width, int height, double scale, bool light)
    {
        buffer?.Dispose();
        buffer = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var s = (float)scale;
        using (var g = Graphics.FromImage(buffer))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            var ink = light ? Color.FromArgb(0x1b, 0x1b, 0x1b) : Color.White;
            var dim = light ? Color.FromArgb(0x5f, 0x5f, 0x5f) : Color.FromArgb(0xc5, 0xc5, 0xc5);
            var boxH = Math.Min(height - 2, (int)(40 * s));

            // Nearly invisible (1 of 255), but unlike fully see-through pixels it takes clicks. Lighter on hover.
            var box = hover ? Color.FromArgb(light ? 178 : 20, Color.White) : Color.FromArgb(1, Color.Black);
            using (var path = Rounded(new Rectangle(0, (height - boxH) / 2, width - 1, boxH - 1), (int)(4 * s)))
            using (var b = new SolidBrush(box)) g.FillPath(b, path);

            using var font = TextFont(scale);
            using var icons = new Font(IconFamily, 12 * s, FontStyle.Regular, GraphicsUnit.Pixel);
            var top = height / 2f - RowH * s;
            var bottom = height / 2f;
            var x1 = Pad * s;
            var x2 = x1 + LeftColumn(font, scale) + Gap * s;
            var x = x1 + (float)CardsWidth(font, scale) + (label == "" ? 0 : Gap * s);

            var icon = fraction >= 1 ? Red(light) : fraction >= 0.75 ? Amber(light) : dim;
            if (label != "") Row(g, x1, height / 2f - RowH * s / 2, ClockIcon, label, icon, ink, icons, font, s);
            if (label != "" && days.Length > 0)
            {
                Row(g, x2, top, DoneIcon, TodayText, dim, ink, icons, font, s);
                Strip(g, x2, bottom, days.Select(d => Shade(d, light)), s);
            }

            foreach (var v in habits)
            {
                Row(g, x, top, ClockIcon, HabitText(v), v.Urgency == 2 ? Red(light) : v.Urgency == 1 ? Amber(light) : dim, ink, icons, font, s);
                Strip(g, x, bottom, v.Days.Select(d => Shade(d == 0 ? 0 : d < v.Planned ? 20 : 100, light)), s);
                Row(g, x + (v.Days.Length * (Square + SquareGap) + 6 - IconW) * s, bottom, "", HabitCount(v), dim, dim, icons, font, s);
                x += HabitWidth(v, font, scale) + Gap * s;
            }
        }
    }

    static void Strip(Graphics g, float x, float y, IEnumerable<Color> colors, float s)
    {
        var i = 0;
        foreach (var c in colors)
        {
            var r = new RectangleF(x + i++ * (Square + SquareGap) * s, y + (RowH - Square) / 2 * s, Square * s, Square * s);
            using var b = new SolidBrush(c);
            using var p = Rounded(Rectangle.Round(r), (int)(2 * s));
            g.FillPath(b, p);
        }
    }

    /// <summary>Hand the drawing, transparency included, to Windows.</summary>
    bool Present()
    {
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var bmp = buffer!.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(dc, bmp);
        try
        {
            var size = new Size(buffer.Width, buffer.Height);
            var from = Point.Empty;
            var blend = new BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 /*AC_SRC_ALPHA*/ };
            if (UpdateLayeredWindow(Handle, screen, IntPtr.Zero, ref size, dc, ref from, 0, ref blend, 2 /*ULW_ALPHA*/)) return true;
            Log.Info("taskbar widget not drawn: error " + Marshal.GetLastWin32Error());
            return false;
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bmp);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    static void Row(Graphics g, float x, float y, string icon, string text, Color iconColor, Color ink, Font icons, Font font, float s)
    {
        using var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        using (var b = new SolidBrush(iconColor)) g.DrawString(icon, icons, b, new RectangleF(x, y, IconW * s, RowH * s), sf);
        using (var b = new SolidBrush(ink)) g.DrawString(text, font, b, new RectangleF(x + IconW * s, y, 400, RowH * s), sf);
    }

    static Color Green(bool light) => light ? Color.FromArgb(0x0f, 0x7b, 0x0f) : Color.FromArgb(0x6c, 0xcb, 0x5f); // Windows "success"
    static Color Amber(bool light) => light ? Color.FromArgb(0x9d, 0x5d, 0x00) : Color.FromArgb(0xfc, 0xe1, 0x00); // "caution"
    static Color Red(bool light) => light ? Color.FromArgb(0xc4, 0x2b, 0x1c) : Color.FromArgb(0xff, 0x99, 0xa4); // "critical"

    /// <summary>Day square: empty, then four steps of green (a break is about 10 cards).</summary>
    static Color Shade(int done, bool light)
    {
        if (done <= 0) return Color.FromArgb(36, light ? Color.Black : Color.White);
        return Color.FromArgb(done < 20 ? 89 : done < 40 ? 140 : done < 70 ? 199 : 255, Green(light));
    }

    void SetHover(bool on)
    {
        if (hover == on) return;
        hover = on;
        Refresh(false);
        if (!on) return;
        var t = new TRACKMOUSEEVENT { cbSize = Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = 2 /*TME_LEAVE*/, hwndTrack = Handle };
        TrackMouseEvent(ref t);
    }

    static GraphicsPath Rounded(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        rad = Math.Max(1, Math.Min(rad, Math.Min(r.Width, r.Height) / 2));
        var d = rad * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_MOUSEACTIVATE:
                m.Result = 3; // MA_NOACTIVATE
                return;
            case WM_MOUSEMOVE:
                SetHover(true);
                break;
            case WM_MOUSELEAVE:
                SetHover(false);
                break;
            case WM_LBUTTONUP:
                onClick();
                return;
            case WM_RBUTTONUP:
                menu.Show(Cursor.Position);
                return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Dispose();
        if (Handle != IntPtr.Zero) DestroyHandle();
        buffer?.Dispose();
        buffer = null;
    }

    // ---------- Win32 ----------

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; public int Width => Right - Left; public int Height => Bottom - Top; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    struct TRACKMOUSEEVENT { public int cbSize; public uint dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }

    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT t);

    static readonly IntPtr HWND_TOP = IntPtr.Zero;
    const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int max);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, IntPtr position, ref Size size, IntPtr source, ref Point from, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
}
