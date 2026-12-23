using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Itachi.Core;
using Itachi.Core.Security;
using Itachi.Core.Store;
using Itachi.Service;
namespace Itachi.Tests;
public sealed class PromiseAndBridgeTests
{
    [Fact]
    public void Promises_crud_redacts_and_tracks_status()
    {
        using var r = new Rig(); var p = new Promises(r.Db, r.Clock);
        var saved = p.Save("Bearer sk-secret söz", "owner");
        Assert.DoesNotContain("sk-secret", saved.Text); Assert.Equal("open", saved.Status);
        Assert.True(p.Done(saved.Id)); Assert.Equal("done", p.Get(saved.Id)!.Status); Assert.False(p.Done("missing"));
    }

    [Fact]
    public async Task Bridge_tools_build_expected_payloads()
    {
        using var r = new Rig(); var handler = new Handler(); using var client = new HttpClient(handler);
        var eco = Configured(r, client); var requests = handler.Requests;
        await eco.TvControlAsync("channel", "12"); await eco.PhoneNotificationsAsync("Signal", 3, false); await eco.ScheduleCallAsync(30, null, "hatırlat");
        await eco.ScheduleCallAsync(null, "2026-12-25T09:05", "toplantı");
        Assert.Equal("hatırlat", requests[2].Body.GetProperty("message").GetString());
        Assert.Equal("toplantı", requests[3].Body.GetProperty("message").GetString());
        Assert.Equal("2026-12-25 09:05", requests[3].Body.GetProperty("at_time").GetString());
        Assert.Equal(("/api/quick", "tv"), (requests[0].Path, requests[0].Body.GetProperty("action").GetString())); Assert.Equal("channel", requests[0].Body.GetProperty("tv_action").GetString());
        Assert.Equal("phone_notifications", requests[1].Body.GetProperty("action").GetString()); Assert.Equal("/api/scheduled-calls", requests[2].Path);
    }

    [Fact]
    public async Task Bridge_missing_settings_are_Turkish()
    {
        using var r = new Rig(); var eco = new Ecosystem(r.Settings);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => eco.TvControlAsync("status"));
        Assert.Contains("Ayar eksik: neo.url", ex.Message); Assert.Contains("ITACHI Ayarları", ex.Message);
    }

    static Ecosystem Configured(Rig r, HttpClient client)
    {
        var token = Path.ChangeExtension(r.File, "token"); File.WriteAllText(token, Guid.NewGuid().ToString("N"));
        r.Settings.Set("neo.url", "https://itachi.test", Origin.Owner); r.Settings.Set("neo.token_file", token, Origin.Owner);
        return new Ecosystem(r.Settings, client);
    }

    [Fact]
    public async Task Handoff_reports_bad_request()
    {
        using var r = new Rig(); var handler = new Handler(HttpStatusCode.BadRequest); using var client = new HttpClient(handler);
        Assert.Contains("HTTP 400", await Configured(r, client).PushHandoffAsync("test", null));
        Assert.Equal("desktop", Assert.Single(handler.Requests).Body.GetProperty("channel").GetString());
    }

    [Fact]
    public async Task Oracle_promises_use_authenticated_get_post_patch()
    {
        using var r = new Rig(); var local = new Promises(r.Db, r.Clock);
        var handler = new Handler(); using var client = new HttpClient(handler); var eco = Configured(r, client);
        Assert.Contains("remote", await eco.PromiseListAsync(local, "open", 7));
        Assert.Contains("remote", await eco.PromiseSaveAsync(local, "Rapor Bearer " + Guid.NewGuid(), "Ada", r.Clock.Now));
        Assert.True(await eco.PromiseDoneAsync(local, "remote"));
        var calls = handler.Requests;
        Assert.Equal((HttpMethod.Get, "/api/promises"), (calls[0].Method, calls[0].Path));
        Assert.Contains("status=open", calls[0].Query); Assert.Contains("limit=7", calls[0].Query);
        Assert.Equal((HttpMethod.Post, "/api/promises"), (calls[1].Method, calls[1].Path));
        Assert.Equal("Rapor Bearer [REDACTED]", calls[1].Body.GetProperty("text").GetString());
        Assert.Equal("Ada", calls[1].Body.GetProperty("owner").GetString());
        Assert.Equal(r.Clock.Now, calls[1].Body.GetProperty("due_at").GetDateTimeOffset());
        Assert.Equal((HttpMethod.Patch, "/api/promises/remote/done"), (calls[2].Method, calls[2].Path));
        Assert.Empty(local.List());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Offline_promises_use_sqlite(bool configured)
    {
        using var r = new Rig(); var local = new Promises(r.Db, r.Clock);
        using var client = new HttpClient(new Handler(HttpStatusCode.ServiceUnavailable));
        var eco = configured ? Configured(r, client) : new Ecosystem(r.Settings, client);
        await eco.PromiseSaveAsync(local, "Rapor", null, null);
        var id = Assert.Single(local.List()).Id;
        Assert.Contains(id, await eco.PromiseListAsync(local, "open", 5));
        Assert.True(await eco.PromiseDoneAsync(local, id)); Assert.Equal("done", local.Get(id)!.Status);
    }

    sealed class Handler(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public readonly List<(HttpMethod Method, string Path, string Query, JsonElement Body)> Requests = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            var uri = request.RequestUri!;
            Requests.Add((request.Method, uri.AbsolutePath, uri.Query, request.Content == null ? default : await request.Content.ReadFromJsonAsync<JsonElement>(ct)));
            if (request.Method == HttpMethod.Patch && status == HttpStatusCode.OK) return new HttpResponseMessage(HttpStatusCode.NoContent);
            return new HttpResponseMessage(status) { Content = JsonContent.Create(new { ok = true, id = "remote" }) };
        }
    }
}
