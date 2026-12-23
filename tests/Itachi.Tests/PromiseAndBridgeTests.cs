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
        var requests = new List<(string Path, JsonElement Body)>(); using var r = new Rig();
        var token = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".token"); await File.WriteAllTextAsync(token, "token");
        r.Settings.Set("neo.url", "https://itachi.test", Origin.Owner); r.Settings.Set("neo.token_file", token, Origin.Owner);
        using var client = new HttpClient(new Handler(requests)); var eco = new Ecosystem(r.Settings, client);
        await eco.TvControlAsync("channel", "12"); await eco.PhoneNotificationsAsync("Signal", 3, false); await eco.ScheduleCallAsync(30, null, "hatırlat");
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

    sealed class Handler(List<(string Path, JsonElement Body)> requests) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        { requests.Add((request.RequestUri!.AbsolutePath, await request.Content!.ReadFromJsonAsync<JsonElement>(ct))); return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { ok = true }) }; }
    }
}
