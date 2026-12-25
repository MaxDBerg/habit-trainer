using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.WinForms;

namespace HabitTrainer;

/// <summary>The setup screen (ui\setup.html). Changes only count after Save.</summary>
public sealed class SetupWindow : Form
{
    readonly Settings cfg;
    readonly Action<Settings, bool> onSave;
    WebView2? web;

    /// <param name="onSave">New settings, and whether to start with Windows.</param>
    public SetupWindow(Settings cfg, Action<Settings, bool> onSave)
    {
        (this.cfg, this.onSave) = (cfg, onSave);
        Text = "Habit Trainer setup";
        BackColor = Color.FromArgb(0xec, 0xef, 0xf1);
        Icon = JarIcon.Draw(1, false);
        StartPosition = FormStartPosition.CenterScreen;
        var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        Size = new Size(Math.Min(1080, area.Width), Math.Min(900, area.Height));
        MinimumSize = new Size(480, 480);
        Load += async (_, _) =>
        {
            try { web = await Web.Open(this, "setup.html", OnMessage, why => Log.Info("setup: " + why)); }
            catch (Exception e)
            {
                Log.Info("setup: " + e.Message);
                MessageBox.Show("Can't open the setup screen:\n" + e.Message + "\n\nThe settings are also in " + Settings.PathOnDisk, "Habit Trainer");
                Close();
            }
        };
    }

    async Task OnMessage(JsonObject m)
    {
        try
        {
            switch ((string?)m["type"])
            {
                case "ready":
                    web!.Send(new JsonObject
                    {
                        ["kind"] = "settings",
                        ["settings"] = JsonSerializer.SerializeToNode(cfg, Settings.Json),
                        ["startup"] = Startup.Enabled,
                    });
                    await SendAnki(cfg);
                    break;
                case "anki": // try again, or another profile
                    await SendAnki(Read(m));
                    break;
                case "voices":
                    using (var v = new Voice(Read(m)))
                        web!.Send(new JsonObject { ["kind"] = "voices", ["voices"] = await v.Speakers() });
                    break;
                case "save":
                    var s = Read(m);
                    s.Save();
                    onSave(s, (bool?)m["startup"] ?? false);
                    Close();
                    break;
                case "cancel":
                    Close();
                    break;
            }
        }
        catch (Exception e)
        {
            Log.Info("setup: " + e);
            web?.Send(new JsonObject { ["kind"] = "problem", ["text"] = e.Message });
        }
    }

    static Settings Read(JsonObject m) => (m["settings"].Deserialize<Settings>(Settings.Json) ?? new Settings()).Clean();

    async Task SendAnki(Settings s)
    {
        var anki = new Anki(s);
        var o = new JsonObject { ["kind"] = "anki" };
        try
        {
            await anki.Ready();
            o["profile"] = (string?)await anki.Call("getActiveProfile");
            o["decks"] = JsonSerializer.SerializeToNode(await anki.Decks(), Settings.Json);
            var types = Anki.Strings(await anki.Call("modelNames"));
            var fields = (await anki.Call("multi", new { actions = types.Select(t => new { action = "modelFieldNames", @params = new { modelName = t } }) }))!.AsArray();
            o["types"] = new JsonArray(types.Select((t, i) => (JsonNode)new JsonObject { ["name"] = t, ["fields"] = fields[i]!.DeepClone() }).ToArray());
        }
        catch (Exception e) { o["error"] = e is HttpRequestException ? "Can't reach Anki." : e.Message; }
        if (!IsDisposed) web!.Send(o);
    }
}
