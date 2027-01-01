using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Tone.Audio;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>
/// Tiny HTTP/JSON endpoint on 127.0.0.1 for the Xbox Game Bar widget (which runs in an app container
/// and can't call Tone directly). Loopback only; the installer grants the widget package a loopback exemption.
///   GET  /state
///   POST /power?on=1   /output?id=...   /volume?value=0..100   /mode?name=Music   /effect?index=0..2&amp;on=1   /style?id=club   /mute?on=1
/// </summary>
public static class LocalApi
{
    public const int Port = 47820;
    private static TcpListener? s_listener;
    private static DispatcherQueue? s_queue;

    public static void Start(DispatcherQueue queue)
    {
        if (s_listener != null)
        {
            return;
        }
        s_queue = queue;
        try
        {
            s_listener = new TcpListener(IPAddress.Loopback, Port);
            s_listener.Start();
            _ = AcceptLoop(s_listener);
            Log.Info($"Local API listening on 127.0.0.1:{Port}");
        }
        catch (Exception ex)
        {
            Log.Error("Local API", ex);
            s_listener = null;
        }
    }

    private static async Task AcceptLoop(TcpListener listener)
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync();
            }
            catch (Exception)
            {
                return;
            }
            _ = Task.Run(() => Handle(client));
        }
    }

    private static async Task Handle(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                var stream = client.GetStream();
                var buffer = new byte[4096];
                int n = await stream.ReadAsync(buffer);
                string request = Encoding.ASCII.GetString(buffer, 0, n);
                string line = request.Split("\r\n")[0];
                var parts = line.Split(' ');
                if (parts.Length < 2)
                {
                    return;
                }
                string method = parts[0];
                var uri = new Uri("http://localhost" + parts[1]);
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);

                string body = await OnUi(() => method == "GET" && uri.AbsolutePath == "/state"
                    ? State()
                    : method == "POST" ? Command(uri.AbsolutePath, query) : null);
                int status = body == null ? 404 : 200;
                body ??= "{\"error\":\"not found\"}";
                byte[] payload = Encoding.UTF8.GetBytes(body);
                string head = $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Not Found")}\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(payload);
            }
            catch (Exception ex)
            {
                Log.Error("Local API request", ex);
            }
        }
    }

    private static Task<string?> OnUi(Func<string?> work)
    {
        var tcs = new TaskCompletionSource<string?>();
        if (s_queue == null || !s_queue.TryEnqueue(() =>
        {
            try
            {
                tcs.SetResult(work());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }))
        {
            tcs.SetResult(null);
        }
        return tcs.Task;
    }

    private static string State()
    {
        var active = OutputState.Active;
        var p = Live.Profile;
        var state = new
        {
            power = Settings.Current.Power,
            mode = Presets.InUse(Live.Route.Key) ?? "",
            modes = Presets.List().Select(x => x.Name),
            volume = active != null ? CoreAudio.GetVolume(active.Id) ?? 0 : 0,
            muted = active != null && CoreAudio.GetMute(active.Id),
            outputs = OutputState.Outputs.Where(o => !o.IsExcluded).Select(o => new { id = o.Id, name = OutputState.ShortName(o), active = o.IsOutput, off = !OutputState.IsOn(o) }),
            // widgets of 0.2 read the names and switches from this list, whatever its length
            effects = Presets.Masters.Select((name, i) => new { name, on = Presets.MasterOn(p, i) }),
            style = p.Style ?? "",
            styles = Core.EffectStyle.All.Select(x => new { id = x.Id, name = x.Label }),
        };
        return JsonSerializer.Serialize(state);
    }

    private static string? Command(string path, System.Collections.Specialized.NameValueCollection q)
    {
        string? activeId = OutputState.ActiveId;
        switch (path)
        {
            case "/power":
                App.Main?.SetPower(q["on"] == "1");
                break;
            case "/output" when q["id"] is { } id:
                OutputState.Use(id);
                break;
            case "/volume" when activeId != null && int.TryParse(q["value"], out int v):
                CoreAudio.SetVolume(activeId, v);
                break;
            case "/mute" when activeId != null:
                CoreAudio.SetMute(activeId, q["on"] == "1");
                break;
            case "/mode" when Presets.List().FirstOrDefault(x => x.Name == q["name"]) is { } preset:
                Presets.Apply(preset);
                break;
            case "/style" when Core.EffectStyle.All.FirstOrDefault(x => x.Id == q["id"]) is { } style:
                Presets.ApplyStyle(style);
                break;
            case "/effect" when int.TryParse(q["index"], out int i) && i >= 0:
                // an index this version has no switch for does nothing
                if (i < Presets.Masters.Length)
                {
                    bool on = q["on"] == "1";
                    Live.Edit(p => Presets.MasterSet(p, i, on));
                }
                break;
            default:
                return null;
        }
        return State();
    }
}
