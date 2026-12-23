using System.Text.RegularExpressions;
using Itachi.Core;
using Itachi.Core.Store;

namespace Itachi.Service;

public sealed class GeminiKeyPool(Settings settings, Secrets secrets, IClock? clock = null)
{
    const string Index = "gemini.active_index";
    public const string Exhausted = "Tüm Gemini anahtarları kota, hız sınırı veya yetkilendirme nedeniyle kullanım dışı. Anahtarları kontrol edin veya biraz sonra tekrar deneyin.";
    readonly Lock _gate = new();
    readonly Dictionary<string, DateTimeOffset> _until = new(StringComparer.Ordinal);
    DateTimeOffset Now => clock?.Now ?? DateTimeOffset.UtcNow;

    static IEnumerable<string> Parse(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var value = line.Split('#', 2)[0].Trim();
            if (value.StartsWith("export ")) value = value[7..].TrimStart();
            var i = value.IndexOf('=');
            if (i >= 0)
            {
                var name = value[..i].Trim();
                // A shared .env may contain unrelated credentials. Ignore non-Gemini assignments.
                if (Regex.IsMatch(name, @"^(?:(?:GOOGLE|GEMINI)_(?:API_)?KEY|KEY)(?:_?\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) value = value[(i + 1)..].Trim();
                else continue;
            }
            value = value.Trim('"', '\'');
            if (value.Length > 0 && value.All(ch => ch > ' ' && ch < 127)) yield return value;
        }
    }

    bool _unreadable;
    string[] Load()
    {
        string[] lines = [];
        bool failed = false;
        if (settings.Get("gemini.keys_file") is { Length: > 0 } path)
            try { lines = File.ReadAllLines(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                failed = true;
                if (!_unreadable) Log.Info($"WARN Gemini anahtar dosyası okunamadı ({e.GetType().Name}).");
            }
        _unreadable = failed;
        var stored = (secrets.Get("gemini.pool") ?? "").Split('\n').Append(secrets.Get("gemini") ?? "");
        return Parse(lines.Concat(stored)).Distinct(StringComparer.Ordinal).ToArray();
    }

    public int Count { get { lock (_gate) return Load().Length; } }
    public bool HasKeys => Count != 0;
    public string Current(ISet<string>? attempted = null)
    {
        lock (_gate) return Select(Load(), attempted) ?? throw new InvalidOperationException(Exhausted);
    }

    // A late failure must cool only the credential that was actually sent.
    public void Rotate(string failed)
    {
        lock (_gate)
        {
            _until[failed] = Now.AddMinutes(2);
            Select(Load(), null);
        }
    }

    string? Select(string[] keys, ISet<string>? attempted)
    {
        if (keys.Length == 0) throw new InvalidOperationException(_unreadable
            ? "Gemini anahtar dosyası okunamadı. Dosya yolunu ve erişim izinlerini kontrol edin."
            : "Gemini anahtarı bulunamadı. Anahtar dosyasını veya kayıtlı anahtarları kontrol edin.");
        var saved = settings.Get(Index);
        if (!int.TryParse(saved, out var start) || start < 0 || start >= keys.Length) start = 0;
        var now = Now;
        foreach (var expired in _until.Where(x => x.Value <= now).Select(x => x.Key).ToArray()) _until.Remove(expired);
        for (int n = 0; n < keys.Length; n++)
        {
            var i = (start + n) % keys.Length;
            if (_until.ContainsKey(keys[i]) || attempted?.Contains(keys[i]) == true) continue;
            var index = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (saved != index) settings.Set(Index, index, Origin.Owner);
            return keys[i];
        }
        return null;
    }

    public static bool Retry(int status, string? reason) => status is 401 or 403 or 429 ||
        Regex.IsMatch(reason ?? "", @"\b(401|403|429|resource_exhausted|quota|limit(?:ed|s)?|rate[_ -]?limit(?:ed|s)?|unauthenticated|permission_denied|unauthorized|forbidden|api[_ ]key[_ ](?:not valid|invalid)|invalid api key|too many requests)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
