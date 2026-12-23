using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Itachi.Core;
using Itachi.Core.Store;
using Itachi.Service;

using Itachi.Core.Security;

namespace Itachi.Voice;

/// <summary>Lets a new connection continue an earlier conversation. Handles belong to one model and last two hours.</summary>
public sealed class Continuity { public string? Handle, Model; public DateTime At; public string? For(string model) => Model == model && Handle != null && DateTime.UtcNow - At < TimeSpan.FromMinutes(110) ? Handle : null; }

public sealed class LiveClosed(string why, bool quota = false, bool transient = false) : Exception(why) { public bool Quota => quota; public bool Transient => transient; }

/// <summary>
/// One native audio conversation with Gemini Live. It carries sound and words only: every action the model asks for
/// comes back here as a request, and is answered by ITACHI's own tools behind the guardian.
/// </summary>
public sealed class LiveSession(Secrets secrets, Settings settings, Usage usage, string model, Continuity memory, string? endpoint = null, GeminiKeyPool? pool = null) : IDisposable
{
    const string Google = "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";
    readonly GeminiKeyPool _keys = pool ?? new(settings, secrets); ClientWebSocket? _ws; readonly SemaphoreSlim _send = new(1); readonly CancellationTokenSource _stop = new(); readonly Lock _gate = new();
    Task? _connecting, _loopTask;
    const int MaxRetries = 3;
    int _sending, _retries;
    bool _disposed;

    readonly Dictionary<string, CancellationTokenSource> _calls = []; int _bytesIn, _bytesOut; volatile bool _leaving;
    public string Model => model; public bool Open => _ws?.State == WebSocketState.Open; public double? ConnectMs { get; private set; } public DateTime LastSent { get; private set; }
    public event Action<float[]>? Audio; public event Action<string>? Said; public event Action<string>? Heard; public event Action? Interrupted; public event Action? TurnDone; public event Action<LiveClosed>? Closed;
    public Func<string, JsonElement, CancellationToken, Task<string>>? Run { get; set; }

    public Task Connect(string system, IEnumerable<Tool> tools, CancellationToken c)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connecting is { IsCompleted: false }) return _connecting.WaitAsync(c);
            if (_loopTask is { IsCompleted: false }) return Task.CompletedTask;
            return _connecting = Start(system, tools.ToArray(), c, _stop.Token);
        }
    }

    async Task Start(string system, Tool[] tools, CancellationToken c, CancellationToken stop)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(c, stop);
        _retries = 0;
        var (ws, key) = await OpenSocket(system, tools, linked.Token);
        lock (_gate)
        {
            if (_disposed) { ws.Dispose(); throw new OperationCanceledException(stop); }
            _loopTask = Task.Run(() => Loop(ws, key, system, tools, stop));
        }
    }

    async Task<(ClientWebSocket, string)> OpenSocket(string system, Tool[] tools, CancellationToken c)
    {
        HashSet<string> attempted = [];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            c.ThrowIfCancellationRequested();
            string key;
            try { key = _keys.Current(attempted); }
            catch (InvalidOperationException e) { throw new LiveClosed(e.Message, true); }
            var ws = new ClientWebSocket();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(c);
            timeout.CancelAfter(8000);
            bool ready = false;
            string? handle = null;
            LiveClosed failure;
            try
            {
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                ws.Options.CollectHttpResponseDetails = true;
                ws.Options.SetRequestHeader("x-goog-api-key", key);
                await ws.ConnectAsync(new Uri(endpoint ?? Google), timeout.Token);
                handle = memory.For(model);
                var setup = Setup(model, system, tools, settings.Get("voice.gemini", "Charon"), handle);
                await ws.SendAsync(Encoding.UTF8.GetBytes(setup.ToJsonString()), WebSocketMessageType.Text, true, timeout.Token);
                var first = await Receive(ws, timeout.Token);
                if (first is not { } msg || !msg.TryGetProperty("setupComplete", out _))
                    throw Failure(ws, first?.GetRawText());
                handle = null;
                c.ThrowIfCancellationRequested();
                ConnectMs = watch.Elapsed.TotalMilliseconds; LastSent = DateTime.UtcNow; usage.Add("gemini-live"); _retries = 0;
                lock (_gate) { c.ThrowIfCancellationRequested(); ObjectDisposedException.ThrowIf(_disposed, this); _leaving = false; _ws = ws; ready = true; }
                return (ws, key);
            }
            catch (OperationCanceledException) when (!c.IsCancellationRequested) { failure = new("Gemini zamanında yanıt vermedi.", transient: true); }
            catch (Exception e) when (e is WebSocketException or IOException or HttpRequestException) { failure = Failure(ws, e.Message, transport: true); }
            catch (LiveClosed e) { failure = e; }
            finally { if (!ready) ws.Dispose(); }
            c.ThrowIfCancellationRequested();
            if (handle != null && memory.Handle == handle) memory.Handle = null;
            if (failure.Quota)
            {
                memory.Handle = null;
                attempted.Add(key);
                _keys.Rotate(key);
            }
            else if (failure.Transient || handle != null) await WaitForRetry(failure, c);
            else throw failure;
        }
    }

    public static JsonObject Setup(string model, string system, IEnumerable<Tool> tools, string voice, string? handle)
    {
        var f = new JsonArray(); foreach (var t in tools) f.Add(new JsonObject { ["name"] = t.Name, ["description"] = t.What, ["parametersJsonSchema"] = JsonSerializer.SerializeToNode(t.Parameters, Json.Options) });
        return new() { ["setup"] = new JsonObject
        {
            ["model"] = "models/" + model, ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = SensitiveRedactor.Redact(system) }) },
            ["generationConfig"] = new JsonObject { ["responseModalities"] = new JsonArray("AUDIO"), ["speechConfig"] = new JsonObject { ["voiceConfig"] = new JsonObject { ["prebuiltVoiceConfig"] = new JsonObject { ["voiceName"] = voice } } } },
            ["tools"] = f.Count == 0 ? new JsonArray() : new JsonArray(new JsonObject { ["functionDeclarations"] = f }),
            ["realtimeInputConfig"] = new JsonObject { ["automaticActivityDetection"] = new JsonObject { ["prefixPaddingMs"] = 160, ["silenceDurationMs"] = 350 } },
            ["sessionResumption"] = handle == null ? new JsonObject() : new JsonObject { ["handle"] = handle }, ["contextWindowCompression"] = new JsonObject { ["slidingWindow"] = new JsonObject() }, ["inputAudioTranscription"] = new JsonObject(), ["outputAudioTranscription"] = new JsonObject(),
        } };
    }

    async Task Send(JsonNode m)
    {
        ClientWebSocket ws;
        CancellationToken c;
        lock (_gate)
        {
            if (_disposed || _ws is not { State: WebSocketState.Open } open) return;
            ws = open; c = _stop.Token; _sending++;
        }
        try
        {
            await _send.WaitAsync(c);
            try { await ws.SendAsync(Encoding.UTF8.GetBytes(m.ToJsonString()), WebSocketMessageType.Text, true, c); LastSent = DateTime.UtcNow; }
            finally { _send.Release(); }
        }
        finally { lock (_gate) if (--_sending == 0 && _disposed) _send.Dispose(); }
    }
    public Task Hear(float[] frame) { var b = new byte[frame.Length * 2]; for (int i = 0; i < frame.Length; i++) BitConverter.TryWriteBytes(b.AsSpan(i * 2), (short)(Math.Clamp(frame[i], -1, 1) * 32767)); _bytesIn += b.Length; return Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audio"] = new JsonObject { ["data"] = Convert.ToBase64String(b), ["mimeType"] = "audio/pcm;rate=16000" } } }); }
    public Task EndAudio() => Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["audioStreamEnd"] = true } });
    /// <summary>Gives the model something to say or answer, from ITACHI rather than from the microphone.</summary>
    public Task Tell(string text) => Send(new JsonObject { ["realtimeInput"] = new JsonObject { ["text"] = SensitiveRedactor.Redact(text) } });

    static async Task<JsonElement?> Receive(ClientWebSocket ws, CancellationToken c)
    {
        var m = new MemoryStream(); var b = new byte[32768]; while (true) { var r = await ws.ReceiveAsync(b, c); if (r.MessageType == WebSocketMessageType.Close) return null; m.Write(b, 0, r.Count); if (m.Length > 24_000_000) throw new InvalidDataException("Tek seferde çok fazla veri geldi."); if (r.EndOfMessage) return Json.Read<JsonElement>(Encoding.UTF8.GetString(m.GetBuffer(), 0, (int)m.Length)); }
    }
    internal static bool IsTransientStatus(int status) => status is 500 or 502 or 503 or 504;
    internal static TimeSpan ReconnectBackoff(int attempt, double jitterSeconds) =>
        TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Max(0, attempt)) + Math.Max(0, jitterSeconds)));
    async Task WaitForRetry(LiveClosed failure, CancellationToken c)
    {
        // Socket setup failures and stream drops share the same retry budget.
        if (_retries >= MaxRetries) throw failure;
        await Task.Delay(ReconnectBackoff(_retries++, Random.Shared.NextDouble()), c);
    }

    static LiveClosed Failure(ClientWebSocket ws, string? reason = null, bool transport = false)
    {
        var status = (int)ws.HttpStatusCode;
        var text = reason ?? ws.CloseStatusDescription;
        bool quota = GeminiKeyPool.Retry(status, text);
        bool transient = IsTransientStatus(status) || (status is 0 or 101 &&
            (transport || (int?)ws.CloseStatus is 1001 or 1005 or 1006 or 1011 or 1012 or 1013 or 1014 ||
             System.Text.RegularExpressions.Regex.IsMatch(text ?? "", @"\b(500|502|503|504)\b")));
        return new("Gemini bağlantısı kesildi.", quota, !quota && transient);
    }

    async Task Loop(ClientWebSocket ws, string key, string system, Tool[] tools, CancellationToken c)
    {
    retry:
        LiveClosed? why = null;
        try
        {
            while (!c.IsCancellationRequested)
            {
                JsonElement? message;
                try { message = await Receive(ws, c); }
                catch (Exception e) when (e is WebSocketException or IOException) { throw Failure(ws, e.Message, transport: true); }
                if (message is not { } d) throw Failure(ws, transport: true);
                if (d.TryGetProperty("error", out var error)) throw Failure(ws, error.GetRawText());
                if (d.TryGetProperty("serverContent", out var s))
                {
                    // An interruption outranks everything in the same message: what follows would be stale speech.
                    if (s.Bool("interrupted") == true) Interrupted?.Invoke();
                    if (s.TryGetProperty("inputTranscription", out var it) && it.Str("text") is { Length: > 0 } a) Heard?.Invoke(a);
                    if (s.TryGetProperty("outputTranscription", out var ot) && ot.Str("text") is { Length: > 0 } b) Said?.Invoke(b);
                    if (s.TryGetProperty("modelTurn", out var mt) && mt.TryGetProperty("parts", out var ps)) foreach (var p in ps.EnumerateArray()) if (p.TryGetProperty("inlineData", out var id) && id.Str("data") is { } raw) { var bytes = Convert.FromBase64String(raw); _bytesOut += bytes.Length; var f = new float[bytes.Length / 2]; for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f; Audio?.Invoke(f); }
                    if (s.Bool("turnComplete") == true) TurnDone?.Invoke();
                }
                if (d.TryGetProperty("toolCall", out var tc) && tc.TryGetProperty("functionCalls", out var calls)) foreach (var f in calls.EnumerateArray()) _ = Answer(f.Clone());
                if (d.TryGetProperty("toolCallCancellation", out var x) && x.TryGetProperty("ids", out var ids)) foreach (var i in ids.EnumerateArray()) lock (_gate) if (_calls.TryGetValue(i.GetString()!, out var cts)) _ = cts.CancelAsync();
                if (d.TryGetProperty("sessionResumptionUpdate", out var u) && u.Bool("resumable") != false && u.Str("newHandle") is { Length: > 0 } h) { memory.Handle = h; memory.Model = model; memory.At = DateTime.UtcNow; }
                if (d.TryGetProperty("goAway", out _)) _leaving = true;
            }
        }
        catch (OperationCanceledException) when (!c.IsCancellationRequested) { why = Failure(ws, transport: true); }
        catch (OperationCanceledException) { }
        catch (LiveClosed e) { why = e; }
        catch (Exception) { why = new("Gemini bağlantısı kesildi."); }
        finally { usage.Add("gemini-live-audio", _bytesIn / 32000, _bytesOut / 48000); _bytesIn = _bytesOut = 0; ws.Dispose(); if (_ws == ws) _ws = null; }
        if (why is { Quota: true } or { Transient: true } && !c.IsCancellationRequested)
        {
            try
            {
                if (why.Quota)
                {
                    memory.Handle = null;
                    _keys.Rotate(key);
                }
                else await WaitForRetry(why, c);
                (ws, key) = await OpenSocket(system, tools, c);
                goto retry;
            }
            catch (OperationCanceledException) when (c.IsCancellationRequested) { return; }
            catch (LiveClosed e) { why = e; }
            catch (Exception) { why = new("Gemini bağlantısı yeniden kurulamadı."); }
        }
        if (!c.IsCancellationRequested) Closed?.Invoke(why ?? new("Oturum sona erdi."));
    }
    /// <summary>The server has announced it will close; the next quiet moment is the time to reconnect.</summary>
    public bool Leaving => _leaving; public bool CanResume => memory.For(model) != null;

    async Task Answer(JsonElement f)
    {
        var id = f.Str("id") ?? ""; var name = f.Str("name") ?? "";
        CancellationTokenSource cts;
        CancellationToken token;
        lock (_gate)
        {
            if (_disposed || _calls.ContainsKey(id)) return;
            _calls[id] = cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            token = cts.Token;
        }
        string r;
        try { r = Run == null ? "Kullanılamıyor." : await Run(name, f.TryGetProperty("args", out var a) ? a : Json.Element(new { }), token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Info($"ERROR Gemini araç çağrısı başarısız ({e.GetType().Name}).");
            r = "Araç çalışırken bir hata oluştu.";
        }
        finally { lock (_gate) if (_calls.Remove(id)) cts.Dispose(); }
        if (token.IsCancellationRequested) return;
        r = SensitiveRedactor.Redact(r);
        try { await Send(new JsonObject { ["toolResponse"] = new JsonObject { ["functionResponses"] = new JsonArray(new JsonObject { ["id"] = id, ["name"] = name, ["response"] = new JsonObject { ["result"] = r.Length > 7000 ? r[..7000] : r }, ["scheduling"] = "WHEN_IDLE" }) } }); } catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
    }
    public void Close() => Dispose();
    public void Dispose()
    {
        CancellationTokenSource[] calls;
        ClientWebSocket? ws;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            ws = _ws; _ws = null;
            calls = [.. _calls.Values]; _calls.Clear();
            if (_sending == 0) _send.Dispose();
        }
        try { _stop.Cancel(); }
        catch (AggregateException) { Log.Info("WARN Ses oturumu iptalinde hata oluştu."); }
        finally
        {
            ws?.Dispose();
            foreach (var call in calls) call.Dispose();
            _stop.Dispose();
        }
    }
}
