using System.Text.Json;
using System.Text.Json.Nodes;
using Itachi.Core;
using Itachi.Core.Security;
using Itachi.Service;

namespace Itachi.Tests;

public sealed class CouncilWinnersTests
{
    [Fact]
    public void SensitiveRedactor_masks_credentials_and_iban()
    {
        var input = "AIzaSyABC123 sk-test-secret gho_token Bearer abc.def TR330006100519786457841326";
        var output = SensitiveRedactor.Redact(input);
        Assert.DoesNotContain("AIza", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sk-test", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("gho_", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Bearer abc", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TR330006100519786457841326", output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("1Password vault")]
    [InlineData("Bitwarden")]
    [InlineData("KeePass")]
    [InlineData("Banka hesabı")]
    public void Sensitive_windows_are_detected(string title) => Assert.True(SensitiveRedactor.IsSensitiveWindow(title));

    [Fact]
    public void ActivityTimeline_is_ram_only_bounded_and_queryable()
    {
        var timeline = new ActivityTimeline(); var start = DateTimeOffset.UtcNow;
        for (var i = 0; i < 65; i++) timeline.Record(start.AddSeconds(i), "app", "title " + i);
        timeline.Record(start.AddSeconds(70), "bank", "Banka giriş");
        var rows = timeline.Query(start, start.AddMinutes(2));
        Assert.Equal(60, rows.Length);
        Assert.Equal("title 5", rows[0].Title);
        Assert.Equal("title 64", timeline.At(start.AddSeconds(69))?.Title);
        Assert.Null(timeline.At(start.AddSeconds(71)));
        Assert.DoesNotContain(rows, x => x.Title.Contains("Banka", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(rows, x => x.Title == "title 64");
    }

    [Fact]
    public async Task Screen_watch_validates_and_stops_on_cancellation()
    {
        Ecosystem.ValidateScreenWatch(null, null);
        Assert.Throws<ArgumentException>(() => Ecosystem.ValidateScreenWatch(null, new string('x', 501)));
        Assert.Throws<ArgumentException>(() => Ecosystem.ValidateScreenWatch("1Password", "ready"));
        using var c = new CancellationTokenSource(); c.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ecosystem.WatchAsync("ready", _ => Task.FromResult<string?>("ready"), c.Token));
    }

    [Fact]
    public async Task Screen_watch_returns_once_when_target_appears()
    {
        var count = 0;
        var result = await Ecosystem.WatchAsync("ready", _ => Task.FromResult<string?>(++count == 1 ? "ready" : "idle"), CancellationToken.None);
        Assert.Equal(1, count);
        Assert.Equal("Ekran nöbetçisi: Aradığınız metin bulundu.", result);
    }

    [Fact]
    public void Handoff_payload_is_redacted_and_shaped_for_neo()
    {
        var json = JsonSerializer.Serialize(Ecosystem.HandoffPayload("Bearer secret", "TR330006100519786457841326"));
        Assert.Equal("desktop", JsonSerializer.Deserialize<JsonElement>(json).GetProperty("channel").GetString());
        Assert.Contains("pending_action", json);
        Assert.Contains("source", json);
        Assert.DoesNotContain("Bearer secret", json);
        Assert.DoesNotContain("TR330006100519786457841326", json);
    }

    [Fact]
    public void Cloud_and_memory_filter_nested_credentials()
    {
        using var r = new Rig();
        var token = Guid.NewGuid().ToString("N");
        var messages = new JsonArray(new JsonObject { ["content"] = "Bearer " + token, ["tool_calls"] = new JsonArray("sk-" + token) });
        CloudMind.RedactMessages(messages);
        Assert.DoesNotContain(token, messages.ToJsonString());
        var entity = r.Memory.Entity("topic", "gho_" + token);
        r.Memory.Learn(entity.Id, "note", "Bearer " + token, Certainty.Confirmed, 1, Origin.Owner, "test");
        Assert.DoesNotContain(token, r.Memory.Export());
    }

    [Fact]
    public async Task Watch_ignores_small_changes_and_cancels_during_read()
    {
        Assert.False(Ecosystem.SignificantChange("one two", "one two three"));
        Assert.True(Ecosystem.SignificantChange("queued", "complete"));
        using var stop = new CancellationTokenSource();
        var watch = Ecosystem.WatchAsync(null, async ct => { await Task.Delay(Timeout.Infinite, ct); return null; }, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch);
    }

    [Fact]
    public void Automatic_handoff_skips_sensitive_turns_and_bounds_summary()
    {
        Assert.Null(Assistant.HandoffSummary("Banka", "Tamamlandı"));
        Assert.Null(Assistant.HandoffSummary("Bearer " + Guid.NewGuid(), "Tamamlandı"));
        Assert.Null(Assistant.HandoffSummary("Göster", "sk-" + Guid.NewGuid()));
        Assert.Equal(400, Assistant.HandoffSummary("Kaydet", new string('x', 500))!.Length);
    }

    [Fact]
    public async Task Unconfigured_handoff_is_silent()
    {
        using var r = new Rig();
        var eco = new Ecosystem(r.Settings);
        Assert.Empty(await eco.PullHandoffAsync());
        Assert.Empty(await eco.PushHandoffAsync("test", null));
    }
}
