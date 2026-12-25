using System.Media;
using System.Runtime.InteropServices;

namespace HabitTrainer;

/// <summary>Small box in the corner with up to three buttons. Never takes the keyboard, so it can sit over a game.</summary>
public sealed class Popup : Form
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    int left;

    /// <param name="text">Shown text; gets the seconds left.</param>
    public Popup(Func<int, string> text, (string label, Action act)[] buttons, int seconds, Action? onTimeout = null)
    {
        left = seconds;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.White;
        Font = new Font("Segoe UI", 10.5f);
        int S(int v) => v * DeviceDpi / 96;
        var width = S(380);
        var inner = width - S(36);

        var body = new Label { Text = text(left), ForeColor = Color.FromArgb(0x1b, 0x1f, 0x24), Location = new Point(S(18), S(16)), Width = inner };
        body.Height = TextRenderer.MeasureText(text(99), Font, new Size(inner, 1000), TextFormatFlags.WordBreak).Height + S(4);
        Controls.Add(body);

        var row = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, WrapContents = false, AutoSize = true };
        foreach (var (label, act) in buttons.Reverse())
        {
            var main = label == buttons[0].label;
            var b = new Button
            {
                Text = label, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                BackColor = main ? Color.FromArgb(0x1b, 0x1f, 0x24) : Color.White,
                ForeColor = main ? Color.White : Color.FromArgb(0x1b, 0x1f, 0x24),
                Padding = new Padding(S(8), S(2), S(8), S(2)), Margin = new Padding(S(8), 0, 0, 0),
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(0xb6, 0xbf, 0xc8);
            b.Click += (_, _) => { Close(); act(); };
            row.Controls.Add(b);
        }
        Controls.Add(row);
        row.Size = row.GetPreferredSize(Size.Empty);
        row.Location = new Point(width - S(18) - row.Width, body.Bottom + S(12));
        Size = new Size(width, (buttons.Length > 0 ? row.Bottom : body.Bottom) + S(16));
        var wa = Screen.PrimaryScreen!.WorkingArea;
        Location = new Point(wa.Right - Width - S(16), wa.Bottom - Height - S(16));

        timer.Tick += (_, _) =>
        {
            left--;
            body.Text = text(Math.Max(0, left));
            if (left > 0) return;
            timer.Stop();
            Close();
            onTimeout?.Invoke();
        };
        timer.Start();
        SystemSounds.Asterisk.Play();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var round = 2;
        try { DwmSetWindowAttribute(Handle, 33 /*corner preference, Windows 11*/, ref round, sizeof(int)); } catch (DllNotFoundException) { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(0xb6, 0xbf, 0xc8));
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000008 /*TOPMOST*/ | 0x00000080 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/;
            return cp;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
