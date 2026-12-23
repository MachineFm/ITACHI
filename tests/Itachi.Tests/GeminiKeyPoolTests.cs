using Itachi.Core;
using Itachi.Service;

namespace Itachi.Tests;

public sealed class GeminiKeyPoolTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "itachi-gemini-pool-" + Guid.NewGuid().ToString("n"));
    readonly Kernel _kernel;
    public GeminiKeyPoolTests() => _kernel = new(_dir, minds: _ => [new Scripted("local")]);
    public void Dispose() { _kernel.Dispose(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Loads_env_assignments_raw_lines_and_encrypted_secrets_without_duplicates()
    {
        var file = Path.Combine(_dir, "keys.env");
        File.WriteAllText(file, "# comment\nGEMINI_API_KEY_01=first-key\nGEMINI_API_KEY_02=second-key\nraw-key\nOTHER_SECRET=ignored");
        _kernel.Settings.Set("gemini.keys_file", file, Origin.Owner);
        _kernel.Secrets.Set("gemini.pool", "second-key\nthird-key");
        var pool = new GeminiKeyPool(_kernel.Settings, _kernel.Secrets);

        Assert.Equal(4, pool.Count);
        Assert.Equal("first-key", pool.Current());
    }

    [Fact]
    public void Rotation_cools_only_the_failed_key_and_persists_active_index()
    {
        _kernel.Secrets.Set("gemini.pool", "first-key\nsecond-key");
        var pool = new GeminiKeyPool(_kernel.Settings, _kernel.Secrets, new FakeClock(DateTimeOffset.UtcNow));

        var first = pool.Current();
        pool.Rotate(first);

        Assert.Equal("second-key", pool.Current());
        Assert.Equal("1", _kernel.Settings.Get("gemini.active_index"));
    }

    [Fact]
    public void All_keys_exhausted_returns_a_turkish_safe_error_without_a_key_value()
    {
        _kernel.Secrets.Set("gemini", "only-secret-key");
        var pool = new GeminiKeyPool(_kernel.Settings, _kernel.Secrets, new FakeClock(DateTimeOffset.UtcNow));
        pool.Rotate(pool.Current());

        var error = Assert.Throws<InvalidOperationException>(() => pool.Current());
        Assert.Contains("Gemini", error.Message);
        Assert.DoesNotContain("only-secret-key", error.Message);
    }
}
