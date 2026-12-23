using Itachi.Core;
using Itachi.Service;
using Itachi.Voice;

namespace Itachi.Tests;

public sealed class PerfectionTests
{
    [Fact]
    public void Gemini_key_pool_distinguishes_unreadable_file_and_keeps_message_utf8()
    {
        using var r = new Rig();
        var secrets = new Secrets(r.File + ".secrets");
        var pool = new GeminiKeyPool(r.Settings, secrets);
        string Error() => Assert.Throws<InvalidOperationException>(() => pool.Current()).Message;
        Assert.Equal("Gemini anahtarı bulunamadı. Anahtar dosyasını veya kayıtlı anahtarları kontrol edin.", Error());
        r.Settings.Set("gemini.keys_file", Path.GetDirectoryName(r.File)!, Origin.Owner);
        Assert.False(pool.HasKeys);
        Assert.Equal("Gemini anahtar dosyası okunamadı. Dosya yolunu ve erişim izinlerini kontrol edin.", Error());
    }

    [Fact]
    public void Oracle_ssh_accepts_new_hosts_without_disabling_host_key_checks()
    {
        var args = Ecosystem.BuildOracleArguments(nameof(Rig), Environment.MachineName, Path.GetRandomFileName(), "uname -a");
        Assert.Contains("StrictHostKeyChecking=accept-new", args);
        Assert.DoesNotContain("StrictHostKeyChecking=no", args);
    }

    [Fact]
    public void Live_session_dispose_is_idempotent()
    {
        using var r = new Rig();
        using var session = new LiveSession(new(r.File + ".secrets"), r.Settings, new(r.Db, r.Settings, r.Clock), "test", new Continuity());
        session.Dispose();
        session.Dispose();
    }

    [Fact]
    public void Live_transient_statuses_and_reconnect_backoff_are_bounded()
    {
        foreach (var status in new[] { 500, 502, 503, 504 }) Assert.True(LiveSession.IsTransientStatus(status));
        foreach (var status in new[] { 400, 429, 501 }) Assert.False(LiveSession.IsTransientStatus(status));
        Assert.Equal(TimeSpan.FromSeconds(1), LiveSession.ReconnectBackoff(0, 0));
        Assert.Equal(TimeSpan.FromSeconds(2.25), LiveSession.ReconnectBackoff(1, 0.25));
        Assert.Equal(TimeSpan.FromSeconds(4.75), LiveSession.ReconnectBackoff(2, 0.75));
        Assert.Equal(TimeSpan.FromSeconds(30), LiveSession.ReconnectBackoff(10, 0.5));
    }
}
