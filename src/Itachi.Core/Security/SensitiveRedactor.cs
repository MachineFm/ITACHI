using System.Text.RegularExpressions;

namespace Itachi.Core.Security;

/// <summary>Removes credentials and private-window context before it leaves the desktop.</summary>
public static partial class SensitiveRedactor
{
    static readonly Regex SensitiveTitle = new("password|bitwarden|keepass|lastpass|dashlane|parola|şifre|bank", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [GeneratedRegex(@"(?i)\b(AIza[0-9A-Za-z_-]+|sk-[0-9A-Za-z_-]+|gho_[0-9A-Za-z_-]+)")]
    private static partial Regex ApiKey();
    [GeneratedRegex(@"(?i)Bearer\s+[A-Za-z0-9._~+\-/]+=*")]
    private static partial Regex Bearer();
    [GeneratedRegex(@"(?i)\bTR\d{24}\b")]
    private static partial Regex Iban();

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        var result = Bearer().Replace(text, "Bearer [REDACTED]");
        result = ApiKey().Replace(result, "[REDACTED]");
        return Iban().Replace(result, "[REDACTED-IBAN]");
    }

    public static bool IsSensitiveWindow(string? title) => !string.IsNullOrWhiteSpace(title) && SensitiveTitle.IsMatch(title.Replace('İ', 'i'));
}
