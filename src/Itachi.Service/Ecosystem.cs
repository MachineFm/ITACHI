using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Itachi.Core.Store;

namespace Itachi.Service;

/// <summary>Settings-driven bridges to the ITACHI ecosystem.</summary>
public sealed class Ecosystem(Settings settings, HttpClient? http = null)
{
    static readonly HttpClient Shared = new();
    const int MaxOutput = 4000;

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
        ["-i", key, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=no", "-o", "ConnectTimeout=10", $"{user}@{host}", command];

    public static string[] BuildAntigravityArguments(string path, string prompt, bool continueLast) =>
        ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path, .. (continueLast ? ["-c"] : Array.Empty<string>()), "-p", prompt];

    public static string[] BuildHermesArguments(bool continueLast, string? workdir) =>
        ["chat", "--oneshot", "-Q", "--query-file", "-", .. (continueLast ? ["--continue"] : Array.Empty<string>()), .. (string.IsNullOrWhiteSpace(workdir) ? Array.Empty<string>() : ["--in", workdir])];

    public Task<string> OracleSshAsync(string command, int timeoutSec = 60, CancellationToken ct = default)
        => RunAsync("ssh", BuildOracleArguments(Required("oracle.user"), Required("oracle.host"), Required("oracle.key"), command), null, null, timeoutSec, ct);

    public Task<string> AntigravityAskAsync(string prompt, string? workdir = null, bool continueLast = false, CancellationToken ct = default)
        => RunAsync("powershell.exe", BuildAntigravityArguments(Required("agy.path"), prompt, continueLast), workdir, null, 180, ct);

    public Task<string> HermesAskAsync(string prompt, string? workdir = null, bool continueLast = false, CancellationToken ct = default)
        => RunAsync(Required("hermes.path"), BuildHermesArguments(continueLast, workdir), workdir, prompt, 180, ct);

    async Task<(string Url, AuthenticationHeaderValue Auth)> NeoAsync(CancellationToken ct)
    {
        var url = Required("neo.url").TrimEnd('/');
        var token = (await File.ReadAllTextAsync(Required("neo.token_file"), ct)).Trim();
        if (token.Length == 0) throw new InvalidOperationException("Neo erişim belirteci boş.");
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
            throw new InvalidOperationException("Neo beklenen işi vermedi; bildirim tamamlanmadı.");
        var completed = await SendAsync(neo, $"/api/jobs/{id}/complete", new { node_id = node, status = "completed", result = message }, ct);
        if (completed.GetProperty("status").GetString() != "completed")
            throw new InvalidOperationException("Neo işin tamamlandığını doğrulamadı.");
        return "Neo bildirimi Telegram kuyruğuna aldı; teslimat doğrulanmadı.";
    }
}
