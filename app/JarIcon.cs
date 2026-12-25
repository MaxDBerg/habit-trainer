using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace HabitTrainer;

/// <summary>Draws the tray icon: a jar that fills up (green → yellow → red).</summary>
public static class JarIcon
{
    public static Icon Draw(double fraction, bool offline)
    {
        const int S = 32;
        using var bmp = new Bitmap(S, S);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var body = new RectangleF(5, 6, 22, 24);
            using var path = Rounded(body, 6);

            // fill
            var f = Math.Clamp(fraction, 0, 1);
            var color = offline ? Color.FromArgb(130, 130, 130)
                : f >= 1 ? Color.FromArgb(220, 80, 70)
                : f >= 0.75 ? Color.FromArgb(232, 163, 61)
                : Color.FromArgb(76, 175, 122);
            if (f > 0)
            {
                var h = body.Height * (float)f;
                var state = g.Save();
                g.SetClip(path);
                using var brush = new SolidBrush(color);
                g.FillRectangle(brush, body.X, body.Bottom - h, body.Width, h);
                g.Restore(state);
            }

            // outline + lid
            using var pen = new Pen(Color.FromArgb(235, 235, 235), 2.2f);
            g.DrawPath(pen, path);
            using var lid = new SolidBrush(Color.FromArgb(235, 235, 235));
            g.FillRectangle(lid, 8, 2, 16, 4);
        }
        var h2 = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h2).Clone();
        DestroyIcon(h2);
        return icon;
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        var d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
}
