using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HabitTrainer;

/// <summary>A browser control showing one of our own pages from ui\, with JSON messages both ways.</summary>
static class Web
{
    const string Home = "https://app.habittrainer/"; // not a real address: answered from the files inside the exe
    static CoreWebView2Environment? env;
    static WebView2? idle;

    static async Task MakeEnvironment()
    {
        if (env == null)
        {
            var port = Environment.GetEnvironmentVariable("HABITTRAINER_DEBUG_PORT"); // automated tests only
            try
            {
                env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Dir, "WebView2"),
                    new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required" + (port is null ? "" : $" --remote-debugging-port={port}")));
            }
            catch (WebView2RuntimeNotFoundException)
            {
                throw new InvalidOperationException("Microsoft's WebView2 Runtime is missing. Windows 11 has it already; for Windows 10, get it from https://go.microsoft.com/fwlink/p/?LinkId=2124703");
            }
        }
    }

    /// <summary>Keep an empty, invisible browser running, so opening a window doesn't have to start one.</summary>
    public static async Task KeepWarm()
    {
        if (idle != null) return;
        await MakeEnvironment();
        var w = idle = new WebView2();
        w.CreateControl();
        _ = w.Handle; // never shown
        await w.EnsureCoreWebView2Async(env);
        w.CoreWebView2.ProcessFailed += (_, _) => { if (idle == w) idle = null; w.Dispose(); };
    }

    public static async Task<WebView2> Open(Form owner, string page, Func<JsonObject, Task> onMessage, Action<string> onBroken)
    {
        await MakeEnvironment();
        WebView2 web;
        for (var attempt = 1; ; attempt++)
        {
            web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = owner.BackColor };
            owner.Controls.Add(web);
            try { await web.EnsureCoreWebView2Async(env); break; }
            catch (Exception e) when (attempt < 8 && !owner.IsDisposed)
            {
                // Right after a restart the previous browser process can still be closing.
                Log.Info($"browser not ready ({e.Message}), trying again");
                web.Dispose();
                await Task.Delay(1000);
            }
        }
        var core = web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.AddWebResourceRequestedFilter(Home + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            if (!e.Request.Uri.StartsWith(Home)) return;
            var name = new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
            var file = typeof(Web).Assembly.GetManifestResourceStream("ui/" + name);
            var type = Path.GetExtension(name) switch { ".html" => "text/html", ".js" => "text/javascript", ".css" => "text/css", _ => "application/octet-stream" };
            e.Response = env!.CreateWebResourceResponse(file, file == null ? 404 : 200, file == null ? "Not found" : "OK", $"Content-Type: {type}; charset=utf-8\nCache-Control: no-store");
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(Home)) e.Cancel = true; };
        core.NavigationCompleted += (_, e) => { if (e.IsSuccess) web.Focus(); else onBroken("page: " + e.WebErrorStatus); };
        core.ProcessFailed += (_, e) => onBroken("browser: " + e.ProcessFailedKind);
        core.WebMessageReceived += async (_, e) =>
        {
            if (JsonNode.Parse(e.WebMessageAsJson) is JsonObject m) await onMessage(m);
        };
        core.Navigate(Home + page);
        web.Focus();
        return web;
    }

    public static void Send(this WebView2 web, JsonObject o)
    {
        if (!web.IsDisposed) web.CoreWebView2.PostWebMessageAsJson(o.ToJsonString());
    }
}
