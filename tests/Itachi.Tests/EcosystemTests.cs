using System.Net.Http.Json;
using System.Text.Json;
using Itachi.Core;
using Itachi.Service;

namespace Itachi.Tests;

public sealed class EcosystemTests
{
    [Fact]
    public async Task Missing_settings_are_reported_in_Turkish()
    {
        using var r = new Rig();
        var eco = new Ecosystem(r.Settings);
        async Task Missing(string key, Func<Task> call)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(call);
            Assert.Contains($"Ayar eksik: {key}", error.Message);
            Assert.Contains("ITACHI Ayarları", error.Message);
        }
        foreach (var key in new[] { "oracle.user", "oracle.host", "oracle.key" })
        {
            await Missing(key, () => eco.OracleSshAsync("hostname"));
            r.Settings.Set(key, Guid.NewGuid().ToString(), Origin.Owner);
        }
        r.Settings.Set("agy.path", "  ", Origin.Owner);
        await Missing("agy.path", () => eco.AntigravityAskAsync("?"));
        await Missing("hermes.path", () => eco.HermesAskAsync("?"));
        await Missing("neo.url", () => eco.NeoStatusAsync());
        r.Settings.Set("neo.url", "https://neo.invalid", Origin.Owner);
        await Missing("neo.token_file", () => eco.NeoNotifyAsync("a", "b"));
    }

    [Fact]
    public void Arguments_preserve_spaces_quotes_and_optional_flags()
    {
        var user = Guid.NewGuid().ToString(); var host = Path.GetRandomFileName();
        var key = Path.GetRandomFileName(); const string prompt = "Türkçe \"soru\" & test";
        Assert.Equal(["-i", key, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new", "-o", "ConnectTimeout=10", $"{user}@{host}", "uname -a"], Ecosystem.BuildOracleArguments(user, host, key, "uname -a"));
        Assert.Equal(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "a b.ps1", "-c", "-p", prompt], Ecosystem.BuildAntigravityArguments("a b.ps1", prompt, true));
        Assert.DoesNotContain("-c", Ecosystem.BuildAntigravityArguments("a.ps1", prompt, false));
        Assert.Equal(["chat", "--oneshot", "-Q", "--query-file", "-", "--continue", "--in", "a b"], Ecosystem.BuildHermesArguments(true, "a b"));
        Assert.Equal(["chat", "--oneshot", "-Q", "--query-file", "-"], Ecosystem.BuildHermesArguments(false, null));
    }

    [Fact]
    public void Codex_arguments_and_root_validation_are_settings_safe()
    {
        using var r = new Rig(); var root = Path.GetDirectoryName(r.File)!; var child = Path.Combine(root, "work"); Directory.CreateDirectory(child);
        Assert.Equal(child, Ecosystem.ValidateCodexWorkdir(child, root));
        Assert.Throws<InvalidOperationException>(() => Ecosystem.ValidateCodexWorkdir(Path.GetDirectoryName(root)!, root));
        Assert.Throws<ArgumentException>(() => Ecosystem.BuildCodexArguments(child, "-c bad"));
        Assert.Throws<ArgumentException>(() => Ecosystem.BuildCodexArguments(child, "test&exit"));
        Assert.Throws<InvalidOperationException>(() => Ecosystem.ValidateCodexWorkdir("../work2", child));
        Assert.Equal(child, Ecosystem.ValidateCodexWorkdir("work", root));
        Assert.Equal(child, Ecosystem.ValidateCodexWorkdir(child, ""));
        Assert.Equal(["/d", "/v:off", "/c", "codex", "exec", "--skip-git-repo-check", "-c", "model_provider=musty", "-c", "model=musty-combo", "-s", "workspace-write", "-C", child, "işi yap"], Ecosystem.BuildCodexArguments(child, "işi yap"));
    }

    sealed class Handler(Func<HttpRequestMessage, JsonElement, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            return respond(request, await request.Content!.ReadFromJsonAsync<JsonElement>(ct));
        }
    }

    [Fact]
    public async Task Alarm_sync_posts_action_and_params()
    {
        using var r = new Rig(); var token = Guid.NewGuid().ToString();
        await File.WriteAllTextAsync(r.File + ".token", token + "\n");
        r.Settings.Set("neo.url", "https://neo.invalid/", Origin.Owner);
        r.Settings.Set("neo.token_file", r.File + ".token", Origin.Owner);
        using var http = new HttpClient(new Handler((request, body) =>
        {
            Assert.Equal("Bearer " + token, request.Headers.Authorization?.ToString());
            Assert.Equal("https://neo.invalid/api/alarm-sync", request.RequestUri!.AbsoluteUri);
            var args = body.GetProperty("params");
            if (body.Str("action") == "toggle") Assert.Equal(7, args.GetProperty("alarm_id").GetInt32());
            else Assert.Empty(args.EnumerateObject());
            return new() { Content = JsonContent.Create(new { action = body.Str("action") }) };
        }));
        var eco = new Ecosystem(r.Settings, http);
        foreach (var action in "list create update toggle delete dismiss snooze vacation_get vacation_set vacation_clear devices history sync".Split(' '))
            Assert.Contains(action, await eco.AlarmSyncAsync(action, action == "toggle" ? JsonSerializer.SerializeToElement(new { alarm_id = 7 }) : default));
        await Assert.ThrowsAsync<ArgumentException>(() => eco.AlarmSyncAsync("invalid"));
    }

    [Fact]
    public async Task Screen_vision_reuses_one_image_on_quota_rotation()
    {
        using var r = new Rig(); var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        await File.WriteAllLinesAsync(r.File + ".keys", keys);
        r.Settings.Set("gemini.keys_file", r.File + ".keys", Origin.Owner);
        r.Settings.Set("gemini.model", "test-model", Origin.Owner);
        var cloud = new CloudMind(r.Settings, new Secrets(r.File + ".secrets"), new Usage(r.Db, r.Settings, r.Clock));
        int calls = 0, captures = 0; byte[] jpeg = [255, 216, 255, 217];
        using var http = new HttpClient(new Handler((request, body) =>
        {
            Assert.Equal("/v1beta/models/test-model:generateContent", request.RequestUri!.AbsolutePath);
            Assert.Equal(keys[calls++], request.Headers.GetValues("x-goog-api-key").Single());
            var parts = body.GetProperty("contents")[0].GetProperty("parts");
            Assert.Contains("Ne görüyorum?", parts[0].Str("text"));
            var image = parts[1].GetProperty("inline_data");
            Assert.Equal("image/jpeg", image.Str("mime_type"));
            Assert.Equal(jpeg, image.GetProperty("data").GetBytesFromBase64());
            if (calls == 1) return new(System.Net.HttpStatusCode.TooManyRequests);
            return new() { Content = JsonContent.Create(new { candidates = new[] { new { content = new { parts = new[] { new { text = "Saat" } } } } } }) };
        }));
        var eco = new Ecosystem(r.Settings, http);
        Assert.Equal("Saat", await eco.ScreenVisionAsync("Ne görüyorum?", cloud, default, () => { captures++; return jpeg; }));
        Assert.Equal(1, captures); Assert.Equal(2, calls);
    }

    [Fact]
    public void Combined_output_is_at_most_4000_characters()
    {
        Assert.Equal("ok\nuyarı", Ecosystem.TrimOutput(" ok ", " uyarı\n"));
        var exact = new string('x', 4000);
        Assert.Equal(exact, Ecosystem.TrimOutput(exact, null));
        Assert.Equal(exact[..3999] + "…", Ecosystem.TrimOutput(exact, "uyarı"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Neo_only_completes_the_created_job(bool matches)
    {
        using var r = new Rig();
        var token = Guid.NewGuid().ToString(); var file = r.File + ".token";
        await File.WriteAllTextAsync(file, token + "\n");
        r.Settings.Set("neo.url", "https://neo.invalid/", Origin.Owner);
        r.Settings.Set("neo.token_file", file, Origin.Owner);
        var handler = new NeoHandler(token, matches);
        using var http = new HttpClient(handler);
        var eco = new Ecosystem(r.Settings, http);
        Assert.Contains("devices", await eco.NeoStatusAsync());
        if (matches) Assert.Contains("kuyruğuna", await eco.NeoNotifyAsync("test", "mesaj"));
        else await Assert.ThrowsAsync<InvalidOperationException>(() => eco.NeoNotifyAsync("test", "mesaj"));
        Assert.Equal(matches, handler.Completed);
    }

    sealed class NeoHandler(string token, bool matches) : HttpMessageHandler
    {
        public bool Completed;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("Bearer " + token, request.Headers.Authorization?.ToString());
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get) return new() { Content = JsonContent.Create(new { path }) };
            Assert.Equal(HttpMethod.Post, request.Method);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            if (path == "/api/jobs")
            {
                Assert.Equal("itachi-bridge", body.Str("target"));
                Assert.Equal("mesaj", body.Str("instruction"));
                return new() { Content = JsonContent.Create(new { job_id = 42 }) };
            }
            if (path == "/api/nodes/itachi-bridge/claim")
                return new() { Content = JsonContent.Create(new { job = new { id = matches ? 42 : 41 } }) };
            Assert.Equal("/api/jobs/42/complete", path);
            Assert.Equal("mesaj", body.Str("result"));
            Completed = true;
            return new() { Content = JsonContent.Create(new { status = "completed" }) };
        }
    }
}
