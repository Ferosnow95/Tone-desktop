using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Tone.Audio;
using Tone.Controls;
using Tone.Diagnostics;

namespace Tone.Services;

/// <summary>
/// Tiny HTTP/JSON endpoint on 127.0.0.1 for the Xbox Game Bar widget (which runs in an app container
/// and can't call Tone directly). Loopback only; the installer grants the widget package a loopback exemption.
///   GET  /state
///   POST /power?on=1   /output?id=...   /volume?value=0..100   /mode?name=Music   /effect?index=0..4&amp;on=1   /mute?on=1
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
        var p = OutputState.EffectiveProfile(OutputState.ActiveId);
        var state = new
        {
            power = Settings.Current.Power,
            mode = Settings.Current.Mode,
            modes = QuickPanel.Modes,
            volume = active != null ? CoreAudio.GetVolume(active.Id) ?? 0 : 0,
            muted = active != null && CoreAudio.GetMute(active.Id),
            outputs = OutputState.Outputs.Where(o => !o.IsExcluded).Select(o => new { id = o.Id, name = OutputState.ShortName(o), active = o.IsOutput }),
            effects = new[] { "Fidelity", "Ambience", "Surround", "Boost", "Bass" }.Select((n, i) => new { name = n, on = p.EffectOn[i] }),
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
                OutputState.Play(id);
                break;
            case "/volume" when activeId != null && int.TryParse(q["value"], out int v):
                CoreAudio.SetVolume(activeId, v);
                break;
            case "/mute" when activeId != null:
                CoreAudio.SetMute(activeId, q["on"] == "1");
                break;
            case "/mode" when q["name"] is { } mode && QuickPanel.Modes.Contains(mode):
                Settings.Current.Mode = mode;
                QuickPanel.ApplyMode(mode);
                break;
            case "/effect" when int.TryParse(q["index"], out int i) && i is >= 0 and < 5:
                var p = OutputState.EffectiveProfile(activeId);
                p.EffectOn[i] = q["on"] == "1";
                if (p.EffectOn[i] && p.Effects[i] <= 0)
                {
                    p.Effects[i] = 5;
                }
                OutputState.ProfileEdited(activeId);
                break;
            default:
                return null;
        }
        return State();
    }
}
