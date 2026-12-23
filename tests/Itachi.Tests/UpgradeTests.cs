using Itachi.Core;
using Itachi.Core.Guardian;
using Itachi.Service;

namespace Itachi.Tests;

public sealed class UpgradeTests
{
    [Fact]
    public async Task Turkish_commands_use_local_replies_without_a_model()
    {
        using var r = new Rig();
        var mind = new Scripted("local");
        using var k = new Kernel(r.File + ".kernel", new FakeClock(r.At(23, 5, 25)), _ => [mind]);
        async Task<string> Ask(string words) => (await k.Assistant.Ask(words, "cli", false)).Text;
        Assert.Equal("Saat 05:25, 23 Aralık Çarşamba.", await Ask("Saat kaç?"));
        Assert.StartsWith("It's ", await Ask("what time is it"));
        Assert.StartsWith("Hangi şehir", await Ask("hava nasıl"));
        Assert.StartsWith("Bugün", await Ask("bugün ne var"));
        Assert.Equal("Sessiz moda geçtim.", await Ask("sessiz mod"));
        Assert.Equal("Sessiz modu kapattım.", await Ask("sessiz modu kapat"));
        Assert.Contains("5 dakika sonra", await Ask("5 dakika sonra su içmeyi hatırlat"));
        Assert.Contains("05:30", await Ask("hatırlatıcılarım"));
        Assert.Equal(0, mind.Calls);
    }

    [Fact]
    public void Local_status_uses_Turkish_without_touching_hardware()
    {
        Assert.Equal("Ses düzeyi %42.", Assistant.VolumeReply(new { now = 42, off = false }));
        Assert.Equal("Sesi kapattım.", Assistant.VolumeReply(new { now = 42, off = true }));
        Assert.Equal("Duraklattım.", Assistant.MediaReply(new(true, "Paused.", true)));
        Assert.Contains("doğrulamadı", Assistant.MediaReply(new(true, "", false)));
        Assert.Equal("parçalı bulutlu", Assistant.SkyTr(2));
    }

    [Fact]
    public async Task Clipboard_worker_is_STA_and_cancellation_prevents_access()
    {
        Assert.Equal("STA", await Ecosystem.ClipboardOnSta(() => Thread.CurrentThread.GetApartmentState().ToString(), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ecosystem.ClipboardOnSta(() => throw new Exception(), new CancellationToken(true)));
        Assert.Equal(7999, Ecosystem.ClipboardText(new string('x', 7999) + "🌙").Length);
        Assert.Throws<ArgumentException>(() => Ecosystem.ValidateClipboard(new string('x', 8001)));
    }

    [Fact]
    public async Task Deep_think_requests_one_deep_pass()
    {
        var mind = new Scripted("cloud").Say(" Önce günlükleri kontrol et. ");
        Assert.Equal("Önce günlükleri kontrol et.", await Tools.DeepThink(mind, "Hata nerede?", default));
        Assert.True(mind.LastDeep);
        Assert.Single(mind.Saw);
    }

    [Fact]
    public void Clipboard_text_is_capped_and_rejects_empty_or_nul()
    {
        Assert.Equal(8000, Ecosystem.ClipboardText(new string('x', 9000)).Length);
        Assert.Throws<ArgumentException>(() => Ecosystem.ValidateClipboard(""));
        Assert.Throws<ArgumentException>(() => Ecosystem.ValidateClipboard("a\0b"));
    }

    [Fact]
    public void Deep_think_and_clipboard_tools_are_registered()
    {
        using var r = new Rig(); using var k = new Kernel(r.File + ".kernel");
        var tools = Tools.For(k, k.Assistant, "test", "tr", new Run(), (_, _) => { }, _ => { });
        Assert.Contains(tools, x => x.Name == "deep_think");
        Assert.Contains(tools, x => x.Name == "clipboard_read");
        Assert.Contains(tools, x => x.Name == "clipboard_write");
    }

    [Fact]
    public void Alarm_read_operations_are_allowed_but_mutation_is_not()
    {
        using var r = new Rig();
        Decision Ask(string action) => r.Guardian.Evaluate(new("ecosystem.alarm_sync", new { action, @params = new { } }, Origin.Model, "test", "alarm"));
        Assert.Equal(Verdict.Allow, Ask("list").Verdict);
        Assert.Equal(Verdict.Allow, Ask("devices").Verdict);
        Assert.Equal(Verdict.Allow, Ask("history").Verdict);
        Assert.Equal(Verdict.Allow, Ask("vacation_get").Verdict);
        foreach (var action in Ecosystem.AlarmActions.Except(["list", "devices", "history", "vacation_get"]).Append("unknown"))
            Assert.Equal(Verdict.Ask, Ask(action).Verdict);
        foreach (var name in new[] { "clipboard_read", "screen_vision", "neo_status", "deep_think" })
            Assert.Equal(Verdict.Allow, r.Guardian.Evaluate(new("ecosystem." + name, new { }, Origin.Model, "test", name)).Verdict);
        foreach (var name in new[] { "clipboard_write", "oracle_ssh", "codex_run" })
            Assert.Equal(Verdict.Ask, r.Guardian.Evaluate(new("ecosystem." + name, new { }, Origin.Model, "test", name)).Verdict);
    }
}
