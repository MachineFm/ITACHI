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
        Assert.Equal(["-i", key, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=no", "-o", "ConnectTimeout=10", $"{user}@{host}", "uname -a"], Ecosystem.BuildOracleArguments(user, host, key, "uname -a"));
        Assert.Equal(["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "a b.ps1", "-c", "-p", prompt], Ecosystem.BuildAntigravityArguments("a b.ps1", prompt, true));
        Assert.DoesNotContain("-c", Ecosystem.BuildAntigravityArguments("a.ps1", prompt, false));
        Assert.Equal(["chat", "--oneshot", "-Q", "--query-file", "-", "--continue", "--in", "a b"], Ecosystem.BuildHermesArguments(true, "a b"));
        Assert.Equal(["chat", "--oneshot", "-Q", "--query-file", "-"], Ecosystem.BuildHermesArguments(false, null));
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
