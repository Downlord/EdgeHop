using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace EdgeHop.Core;

/// <summary>
/// Follows one Home Assistant entity over the WebSocket API and reports whether it reads as "occupied".
/// Unreachable or unknown counts as not occupied.
/// </summary>
public sealed class HomeAssistantWatcher : IDisposable
{
    private readonly string _url, _token, _entity;
    private readonly CancellationTokenSource _cts = new();
    private bool _occupied;

    public HomeAssistantWatcher(string url, string token, string entity)
    {
        _url = url.TrimEnd('/');
        _token = token;
        _entity = entity;
    }

    public bool Occupied => _occupied;
    public string Status { get; private set; } = "not connected";
    public event Action? Changed;

    public void Start() => _ = Task.Run(RunAsync);

    public void Dispose() => _cts.Cancel();

    public static bool IsOccupiedState(string? state) =>
        state is "on" or "home" or "occupied" or "detected" or "true";

    private void Set(bool occupied, string status)
    {
        bool changed = occupied != _occupied || status != Status;
        _occupied = occupied;
        Status = status;
        if (changed) Changed?.Invoke();
    }

    private async Task RunAsync()
    {
        var ct = _cts.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SessionAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e)
            {
                Set(false, "error: " + e.Message);
            }
            try { await Task.Delay(10000, ct); } catch (OperationCanceledException) { break; }
        }
        Set(false, "stopped");
    }

    private async Task SessionAsync(CancellationToken ct)
    {
        var baseUri = new Uri(_url);
        var wsUri = new UriBuilder(baseUri) { Scheme = baseUri.Scheme == "https" ? "wss" : "ws", Path = "/api/websocket" }.Uri;

        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(wsUri, ct);
        await ReceiveAsync(ws, ct);  // auth_required
        await SendAsync(ws, new { type = "auth", access_token = _token }, ct);
        using (var auth = await ReceiveAsync(ws, ct))
        {
            if (auth.RootElement.GetProperty("type").GetString() != "auth_ok")
                throw new InvalidOperationException("Home Assistant rejected the access token");
        }
        await SendAsync(ws, new
        {
            id = 1,
            type = "subscribe_trigger",
            trigger = new { platform = "state", entity_id = _entity },
        }, ct);

        // Current state over REST; the subscription only reports changes.
        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            using var resp = await http.GetAsync(new Uri(baseUri, "/api/states/" + _entity), ct);
            if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"entity {_entity}: HTTP {(int)resp.StatusCode}");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            string? state = doc.RootElement.GetProperty("state").GetString();
            Set(IsOccupiedState(state), "connected, state: " + state);
        }

        while (ws.State == WebSocketState.Open)
        {
            using var msg = await ReceiveAsync(ws, ct);
            var root = msg.RootElement;
            if (root.GetProperty("type").GetString() != "event") continue;
            if (root.TryGetProperty("event", out var ev) && ev.TryGetProperty("variables", out var vars) &&
                vars.TryGetProperty("trigger", out var trig) && trig.TryGetProperty("to_state", out var to) &&
                to.ValueKind == JsonValueKind.Object && to.TryGetProperty("state", out var st))
            {
                string? state = st.GetString();
                Set(IsOccupiedState(state), "connected, state: " + state);
            }
        }
        throw new InvalidOperationException("connection closed");
    }

    private static Task SendAsync(ClientWebSocket ws, object message, CancellationToken ct) =>
        ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, ct);

    private static async Task<JsonDocument> ReceiveAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buffer, ct);
            if (r.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("connection closed");
            ms.Write(buffer, 0, r.Count);
            if (r.EndOfMessage) break;
        }
        return JsonDocument.Parse(Encoding.UTF8.GetString(ms.ToArray()));
    }
}
