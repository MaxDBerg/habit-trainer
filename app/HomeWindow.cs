using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.WinForms;

namespace HabitTrainer;

/// <summary>The overview (ui\home.html): what's next, what's done, the decks and some graphs. Only reads; starts things through the buttons.</summary>
public sealed class HomeWindow : Form
{
    readonly Func<Settings> cfg;
    readonly Func<JsonObject> status;
    readonly Func<Task<JsonObject>> cards;
    readonly Action<string, string> onAction;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 15000 };
    WebView2? web;
    bool pageReady, loading, again;

    /// <param name="status">The jar and the habits: quick, asked for all the time.</param>
    /// <param name="cards">Decks and reviews from Anki: slower, asked for when the window opens and after a session.</param>
    /// <param name="onAction">What was clicked: study, habit (with its name) or setup.</param>
    public HomeWindow(Func<Settings> cfg, Func<JsonObject> status, Func<Task<JsonObject>> cards, Action<string, string> onAction)
    {
        (this.cfg, this.status, this.cards, this.onAction) = (cfg, status, cards, onAction);
        Text = "Habit Trainer";
        BackColor = Color.FromArgb(0xec, 0xef, 0xf1);
        Icon = JarIcon.Draw(1, false);
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.PrimaryScreen!.WorkingArea;
        Size = new Size(Math.Min(Dpi(1560), area.Width * 9 / 10), Math.Min(Dpi(1240), area.Height * 94 / 100));
        MinimumSize = new Size(560, 480);
        Load += async (_, _) =>
        {
            try { web = await Web.Open(this, "home.html", OnMessage, why => Log.Info("overview: " + why)); Zoom(); }
            catch (Exception e) { Log.Info("overview: " + e.Message); Close(); }
        };
        timer.Tick += (_, _) => SendStatus();
        timer.Start();
        FormClosed += (_, _) => timer.Dispose();
    }

    int Dpi(int v) => v * DeviceDpi / 96;

    void Zoom()
    {
        if (web == null || web.IsDisposed || ClientSize.Width == 0) return;
        web.ZoomFactor = Math.Clamp(ClientSize.Width / (double)Dpi(1200), 1, 1.8) * cfg().TextSize / 100;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Zoom();
    }

    async Task OnMessage(JsonObject m)
    {
        switch ((string?)m["type"])
        {
            case "ready": pageReady = true; await Reload(); break;
            case { } what: onAction(what, (string?)m["name"] ?? ""); break;
        }
    }

    void SendStatus()
    {
        if (!pageReady || IsDisposed) return;
        var o = status();
        o["kind"] = "status";
        web!.Send(o);
    }

    /// <summary>Everything again: after a session, or when the settings changed.</summary>
    public async Task Reload()
    {
        SendStatus();
        if (!pageReady) return;
        if (loading) { again = true; return; }
        loading = true;
        do
        {
            again = false;
            JsonObject o;
            try { o = await cards(); }
            catch (Exception e)
            {
                Log.Info("overview: " + e.Message);
                o = new JsonObject { ["error"] = e is AnkiException ? e.Message : "Can't get the numbers from Anki right now." };
            }
            if (IsDisposed) return;
            o["kind"] = "cards";
            web!.Send(o);
        } while (again);
        loading = false;
    }
}
