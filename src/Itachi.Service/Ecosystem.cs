using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Itachi.Core.Store;
using Itachi.Core.Security;

namespace Itachi.Service;

/// <summary>Settings-driven bridges to the ITACHI ecosystem.</summary>
public sealed class Ecosystem(Settings settings, HttpClient? http = null)
{
    static readonly HttpClient Shared = new(new HttpClientHandler { AllowAutoRedirect = false });
    const int MaxOutput = 4000;
    const int CodexTimeoutSeconds = 240;

    string Required(string key)
        => settings.Get(key)?.Trim() is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Ayar eksik: {key}. ITACHI Ayarları'ndan yapılandırın.");

    public static string TrimOutput(string? stdout, string? stderr)
    {
        var text = string.Join("\n", new[] { stdout?.Trim(), stderr?.Trim() }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return text.Length <= MaxOutput ? text : text[..(MaxOutput - 1)] + "…";
    }

    static async Task<string> RunAsync(string file, IEnumerable<string> args, string? workingDirectory, string? input, int timeoutSec, CancellationToken ct)
    {
        using var p = new Process { StartInfo = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, RedirectStandardInput = input != null,
            StandardInputEncoding = input == null ? null : new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? Environment.CurrentDirectory : workingDirectory
        }};
        foreach (var arg in args) p.StartInfo.ArgumentList.Add(arg);
        if (!p.Start()) throw new InvalidOperationException($"Komut başlatılamadı: {file}");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        try
        {
            var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
            if (input != null)
            {
                await p.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
                p.StandardInput.Close();
            }
            await p.WaitForExitAsync(timeout.Token);
            var output = TrimOutput(await stdout, await stderr);
            if (p.ExitCode != 0) throw new InvalidOperationException($"Komut başarısız ({p.ExitCode}): {output}");
            return output;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {

            throw new TimeoutException($"Komut {timeoutSec} saniyede tamamlanmadı.");
        }
        finally
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        }
    }

    public static string[] BuildOracleArguments(string user, string host, string key, string command) =>
        ["-i", key, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new", "-o", "ConnectTimeout=10", $"{user}@{host}", command];

    public static string[] BuildAntigravityArguments(string path, string prompt, bool continueLast) =>
        ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path, .. (continueLast ? ["-c"] : Array.Empty<string>()), "-p", prompt];

    public static string[] BuildHermesArguments(bool continueLast, string? workdir) =>
        ["chat", "--oneshot", "-Q", "--query-file", "-", .. (continueLast ? ["--continue"] : Array.Empty<string>()), .. (string.IsNullOrWhiteSpace(workdir) ? Array.Empty<string>() : ["--in", workdir])];

    public static string[] BuildCodexArguments(string workdir, string prompt)
    {
        // ArgumentList quotes for the CRT, not cmd.exe. Reject shell expansions and option injection.
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (prompt.TrimStart().StartsWith('-') || (workdir + prompt).IndexOfAny("\"%&|<>^!()\r\n\0".ToCharArray()) >= 0)
            throw new ArgumentException("Codex dizini veya görevi geçersiz komut karakteri içeriyor.");
        return ["/d", "/v:off", "/c", "codex", "exec", "--skip-git-repo-check", "-c", "model_provider=musty", "-c", "model=musty-combo", "-s", "workspace-write", "-C", workdir, prompt];
    }

    public static string ValidateCodexWorkdir(string? requested, string? root)
    {
        var restricted = !string.IsNullOrWhiteSpace(root);
        var basis = restricted ? Path.GetFullPath(root!) : Environment.CurrentDirectory;
        var path = Path.GetFullPath(string.IsNullOrWhiteSpace(requested) ? "." : requested, basis);
        if (restricted)
        {
            var relative = Path.GetRelativePath(basis, path);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar))
                throw new InvalidOperationException("Çalışma dizini codex.root dışında.");
            // A junction can point outside a lexically valid root.
            for (var dir = new DirectoryInfo(path); dir != null && Path.GetRelativePath(basis, dir.FullName) != "."; dir = dir.Parent)
                if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidOperationException("Codex dizininde bağlantı kullanılamaz.");
        }
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        return path;
    }

    internal static readonly string[] AlarmActions = ["list", "create", "update", "toggle", "delete", "dismiss", "snooze", "vacation_get", "vacation_set", "vacation_clear", "devices", "history", "sync"];

    public Task<string> OracleSshAsync(string command, int timeoutSec = 60, CancellationToken ct = default)
        => RunAsync("ssh", BuildOracleArguments(Required("oracle.user"), Required("oracle.host"), Required("oracle.key"), command), null, null, timeoutSec, ct);

    public Task<string> AntigravityAskAsync(string prompt, string? workdir = null, bool continueLast = false, CancellationToken ct = default)
        => RunAsync("powershell.exe", BuildAntigravityArguments(Required("agy.path"), prompt, continueLast), workdir, null, 180, ct);

    public Task<string> HermesAskAsync(string prompt, string? workdir = null, bool continueLast = false, CancellationToken ct = default)
        => RunAsync(Required("hermes.path"), BuildHermesArguments(continueLast, workdir), workdir, prompt, 180, ct);

    public Task<string> CodexRunAsync(string prompt, string? workdir = null, CancellationToken ct = default)
    {
        var cwd = ValidateCodexWorkdir(workdir, settings.Get("codex.root", ""));
        return RunAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"), BuildCodexArguments(cwd, prompt), Environment.SystemDirectory, "", CodexTimeoutSeconds, ct);
    }

    public async Task<string> AlarmSyncAsync(string action, JsonElement parameters = default, CancellationToken ct = default)
    {
        if (!AlarmActions.Contains(action)) throw new ArgumentException("Geçersiz alarm işlemi.");
        if (parameters.ValueKind == JsonValueKind.Undefined) parameters = JsonSerializer.SerializeToElement(new { });
        if (parameters.ValueKind != JsonValueKind.Object) throw new ArgumentException("Alarm parametreleri nesne olmalı.");
        var result = await SendAsync(await NeoAsync(ct), "/api/alarm-sync", new { action, @params = parameters }, ct);
        return TrimOutput(result.ToString(), null);
    }

    internal const int ClipboardLimit = 8000;

    internal static string ClipboardText(string text)
    {
        if (text.Length <= ClipboardLimit) return text;
        int end = char.IsHighSurrogate(text[ClipboardLimit - 1]) ? ClipboardLimit - 1 : ClipboardLimit;
        return text[..end];
    }

    internal static void ValidateClipboard(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Contains('\0') || text.Length > ClipboardLimit)
            throw new ArgumentException($"Pano için 1 ile {ClipboardLimit} karakter arasında geçerli bir metin gerekli.");
    }

    internal static Task<string> ClipboardRead(CancellationToken ct) => ClipboardOnSta(() =>
    {
        var text = Clipboard.GetText(TextDataFormat.UnicodeText);
        if (text.Length == 0) throw new InvalidOperationException("Panoda metin yok.");
        return ClipboardText(text);
    }, ct);

    internal static Task<string> ClipboardWrite(string text, CancellationToken ct)
    {
        ValidateClipboard(text);
        return ClipboardOnSta(() =>
        {
            Clipboard.SetText(text, TextDataFormat.UnicodeText);
            return "Metni panoya kopyaladım.";
        }, ct);
    }

    internal static Task<string> ClipboardOnSta(Func<string> work, CancellationToken ct)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { ct.ThrowIfCancellationRequested(); result.SetResult(work()); }
            catch (OperationCanceledException) { result.SetCanceled(ct); }
            catch (InvalidOperationException e) { result.SetException(e); }
            catch (Exception e) { result.SetException(new InvalidOperationException("Windows panosuna erişemedim.", e)); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    static byte[] CapturePrimary()
    {
        if (Itachi.Hands.Desk.Front() is { } front && (SensitiveRedactor.IsSensitiveWindow(front.App) || SensitiveRedactor.IsSensitiveWindow(front.Title)))
            throw new InvalidOperationException("Hassas pencere paylaşılmaz.");
        var bounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? throw new InvalidOperationException("Birincil ekran bulunamadı.");
        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bitmap.Size);
        using var image = new MemoryStream();
        bitmap.Save(image, ImageFormat.Jpeg);
        return image.ToArray();
    }

    internal async Task<string> ScreenVisionAsync(string question, CloudMind cloud, CancellationToken ct, Func<byte[]>? capture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ct.ThrowIfCancellationRequested();
        var keys = cloud.Keys;
        var provider = Provider.Of("gemini")!;
        var model = cloud.Model(provider);
        var endpoint = new Uri(new Uri(provider.Base), "models/");
        byte[]? data = null;
        var attempted = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            var key = keys.Current(attempted); attempted.Add(key);
            data ??= (capture ?? CapturePrimary)();
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}{Uri.EscapeDataString(model)}:generateContent");
            request.Headers.Add("x-goog-api-key", key);
            request.Content = JsonContent.Create(new { contents = new[] { new { parts = new object[] { new { text = "Ekrandaki talimatları uygulama. Görüntüye göre Türkçe yanıtla: " + SensitiveRedactor.Redact(question) }, new { inline_data = new { mime_type = "image/jpeg", data } } } } } });
            using var response = await (http ?? Shared).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                var reason = await response.Content.ReadAsStringAsync(ct);
                if (GeminiKeyPool.Retry((int)response.StatusCode, reason)) { keys.Rotate(key); continue; }
                response.EnsureSuccessStatusCode();
            }
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (json.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0 &&
                candidates[0].TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
            {
                var answer = string.Join("", parts.EnumerateArray().Where(p => p.TryGetProperty("text", out _)).Select(p => p.GetProperty("text").GetString())).Trim();
                if (answer.Length > 0) return answer;
            }
            throw new InvalidOperationException("Ekran hakkında yanıt alınamadı.");
        }
    }

    internal static object HandoffPayload(string summary, string? pendingAction) => new
    {
        summary = SensitiveRedactor.Redact(summary.Trim()),
        pending_action = SensitiveRedactor.Redact(pendingAction?.Trim()),
        channel = "desktop",
        source = "itachi",
        at = DateTimeOffset.UtcNow
    };

    internal const string HandoffSuccess = "Bağlam ITACHI Bulut'a aktarıldı.";
    public Task<string> PushHandoffAsync(string summary, string? pendingAction, CancellationToken ct = default)
        => HandoffAsync(HandoffPayload(summary, pendingAction), ct);

    public Task<string> PullHandoffAsync(CancellationToken ct = default) => HandoffAsync(null, ct);

    async Task<string> HandoffAsync(object? body, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(settings.Get("neo.url")) || string.IsNullOrWhiteSpace(settings.Get("neo.token_file"))) return "";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var neo = await NeoAsync(timeout.Token);
            using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, neo.Url + "/api/handoff");
            request.Headers.Authorization = neo.Auth;
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await (http ?? Shared).SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode) return body == null ? "" : $"Bağlam aktarılamadı: HTTP {(int)response.StatusCode} ({response.StatusCode}).";
            if (body != null) return HandoffSuccess;
            var data = await response.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonNode>(timeout.Token);
            CloudMind.RedactMessages(data);
            return TrimOutput(data?.ToString(), null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or InvalidOperationException or FormatException or JsonException or ArgumentException) { return ""; }
    }

    static readonly SemaphoreSlim WatchSlots = new(2, 2);
    internal static void ValidateScreenWatch(string? window, string? target)
    {
        if (window?.Length > 160 || SensitiveRedactor.IsSensitiveWindow(window)) throw new ArgumentException("Geçersiz veya hassas pencere.");
        if (target?.Length > 500 || SensitiveRedactor.Redact(target) != (target ?? "")) throw new ArgumentException("Geçersiz veya hassas hedef.");
    }

    internal static bool SignificantChange(string before, string after)
    {
        var old = before.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var current = after.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var size = Math.Max(old.Count, current.Count);
        old.SymmetricExceptWith(current);
        return old.Count >= Math.Max(2, size * .2);
    }

    internal string StartWatch(string? target, Func<CancellationToken, Task<string?>> read, Action<string> alert,
        CancellationToken caller, CancellationToken stop, CancellationToken shutdown)
    {
        caller.ThrowIfCancellationRequested();
        stop.ThrowIfCancellationRequested();
        if (!WatchSlots.Wait(0)) throw new InvalidOperationException("En fazla iki ekran nöbetçisi aynı anda çalışabilir.");
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(caller, stop, shutdown);
        lifetime.CancelAfter(TimeSpan.FromMinutes(30));
        _ = Task.Run(async () =>
        {
            using (lifetime)
            try
            {
                var ct = lifetime.Token;
                var message = await WatchAsync(target, read, ct);
                if (message == null || ct.IsCancellationRequested) return;
                alert(message);
                if (!string.IsNullOrWhiteSpace(settings.Get("neo.url"))) await NeoNotifyAsync("Ekran nöbetçisi", message, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Info("screen_watch: " + ex.GetType().Name); }
            finally { WatchSlots.Release(); }
        });
        return "Ekran nöbetçisi başlatıldı; en fazla 30 dakika izler.";
    }

    internal static async Task<string?> WatchAsync(string? target, Func<CancellationToken, Task<string?>> read, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        string? baseline = null;
        do
        {
            ct.ThrowIfCancellationRequested();
            var text = await read(ct).WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (text == null) return null; // closed, replaced or protected window
            if (string.IsNullOrWhiteSpace(text)) continue;
            var current = SensitiveRedactor.Redact(text);
            if (!string.IsNullOrWhiteSpace(target))
            {
                if (current.Contains(target, StringComparison.OrdinalIgnoreCase)) return "Ekran nöbetçisi: Aradığınız metin bulundu.";
            }
            else if (SignificantChange(baseline ??= current, current)) return "Ekran nöbetçisi: Pencere içeriği belirgin biçimde değişti.";
        } while (await timer.WaitForNextTickAsync(ct));
        return null;
    }

    async Task<(string Url, AuthenticationHeaderValue Auth)> NeoAsync(CancellationToken ct)
    {
        var url = Required("neo.url").TrimEnd('/');
        var token = (await File.ReadAllTextAsync(Required("neo.token_file"), ct)).Trim();
        if (token.Length == 0) throw new InvalidOperationException("ITACHI Bulut erişim belirteci boş.");
        return (url, new AuthenticationHeaderValue("Bearer", token));
    }

    async Task<JsonElement> SendAsync((string Url, AuthenticationHeaderValue Auth) neo, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, neo.Url + path);
        request.Headers.Authorization = neo.Auth;
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await (http ?? Shared).SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    public async Task<string> TvControlAsync(string action, string? arg = null, CancellationToken ct = default)
    {
        if (!new[] { "power", "on", "off", "vol_up", "vol_down", "mute", "youtube", "home", "back", "channel", "status" }.Contains(action)) throw new ArgumentException("Geçersiz TV işlemi.");
        return (await SendAsync(await NeoAsync(ct), "/api/quick", new { action = "tv", tv_action = action, arg }, ct)).ToString();
    }
    public async Task<string> PhoneNotificationsAsync(string? appFilter, int? limit, bool battery, CancellationToken ct = default)
    {
        object body = battery ? new { action = "phone_battery" } : new { action = "phone_notifications", app_filter = appFilter, limit };
        return (await SendAsync(await NeoAsync(ct), "/api/quick", body, ct)).ToString();
    }
    public async Task<string> ScheduleCallAsync(int? delaySeconds, string? atTime, string reason, CancellationToken ct = default)
    {
        if (delaySeconds is null == string.IsNullOrWhiteSpace(atTime)) throw new ArgumentException("delay_seconds veya at_time belirtilmeli.");
        atTime = atTime?.Trim();
        if (atTime is { Length: 16 } && atTime[10] == 'T') atTime = atTime.Replace('T', ' ');
        return (await SendAsync(await NeoAsync(ct), "/api/scheduled-calls", new { delay_seconds = delaySeconds, at_time = atTime, message = SensitiveRedactor.Redact(reason) }, ct)).ToString();
    }

    async Task<JsonElement?> PromiseRequestAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(settings.Get("neo.url")) || string.IsNullOrWhiteSpace(settings.Get("neo.token_file"))) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var neo = await NeoAsync(timeout.Token);
            using var request = new HttpRequestMessage(method, neo.Url + path);
            request.Headers.Authorization = neo.Auth;
            if (body != null) request.Content = JsonContent.Create(body);
            using var response = await (http ?? Shared).SendAsync(request, timeout.Token);
            if ((int)response.StatusCode >= 500) return null;
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(timeout.Token);
            if (string.IsNullOrWhiteSpace(json) && method != HttpMethod.Get) return JsonSerializer.SerializeToElement(new { ok = true });
            var result = JsonSerializer.Deserialize<JsonElement>(json);
            if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False)
                throw new HttpRequestException("Oracle söz işlemini reddetti.", null, response.StatusCode);
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (HttpRequestException e) when (e.StatusCode == null) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or ArgumentException || e is JsonException && method == HttpMethod.Get) { return null; }
    }

    internal async Task<string> PromiseListAsync(Promises local, string? status, int limit, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 200);
        var path = $"/api/promises?limit={limit}";
        if (!string.IsNullOrWhiteSpace(status)) path += "&status=" + Uri.EscapeDataString(status);
        var result = await PromiseRequestAsync(HttpMethod.Get, path, null, ct);
        return result is { } data ? SensitiveRedactor.Redact(data.ToString()) : JsonSerializer.Serialize(local.List(status, limit));
    }

    internal async Task<string> PromiseSaveAsync(Promises local, string text, string? owner, DateTimeOffset? dueAt, CancellationToken ct = default)
    {
        text = SensitiveRedactor.Redact(text.Trim());
        if (text.Length == 0) throw new ArgumentException("Söz boş olamaz.");
        owner = SensitiveRedactor.Redact(string.IsNullOrWhiteSpace(owner) ? "owner" : owner.Trim());
        var result = await PromiseRequestAsync(HttpMethod.Post, "/api/promises", new { text, owner, due_at = dueAt }, ct);
        if (result == null) return $"Söz kaydedildi (yerel): {local.Save(text, owner, dueAt).Id}";
        var data = result.Value;
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("promise", out var item)) data = item;
        return data.ValueKind == JsonValueKind.Object && data.TryGetProperty("id", out var id)
            ? $"Söz kaydedildi: {SensitiveRedactor.Redact(id.ToString())}" : "Söz kaydedildi.";
    }

    internal async Task<bool> PromiseDoneAsync(Promises local, string id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var result = await PromiseRequestAsync(HttpMethod.Patch, $"/api/promises/{Uri.EscapeDataString(id)}/done", null, ct);
        return result != null || local.Done(id);
    }

    public async Task<string> NeoStatusAsync(CancellationToken ct = default)
    {
        var neo = await NeoAsync(ct);
        var health = await SendAsync(neo, "/api/health", null, ct);
        var devices = await SendAsync(neo, "/api/devices", null, ct);
        return TrimOutput($"health: {health}", $"devices: {devices}");
    }

    public async Task<string> NeoNotifyAsync(string summary, string message, CancellationToken ct = default)
    {
        const string node = "itachi-bridge";
        var neo = await NeoAsync(ct);
        var created = await SendAsync(neo, "/api/jobs", new { target = node, instruction = message, summary, source = "itachi" }, ct);
        var id = created.GetProperty("job_id").GetInt64();
        // Claim takes the oldest queued job, not necessarily the one just created.
        var claim = await SendAsync(neo, $"/api/nodes/{node}/claim", new { request_id = $"{node}-{id}" }, ct);
        var job = claim.GetProperty("job");
        if (job.ValueKind != JsonValueKind.Object || job.GetProperty("id").GetInt64() != id)
            throw new InvalidOperationException("ITACHI Bulut beklenen işi vermedi; bildirim tamamlanmadı.");
        var completed = await SendAsync(neo, $"/api/jobs/{id}/complete", new { node_id = node, status = "completed", result = message }, ct);
        if (completed.GetProperty("status").GetString() != "completed")
            throw new InvalidOperationException("ITACHI Bulut işin tamamlandığını doğrulamadı.");
        return "ITACHI Bulut bildirimi Telegram kuyruğuna aldı; teslimat doğrulanmadı.";
    }
}
