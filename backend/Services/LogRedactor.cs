using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Coeurva.Api.Services;

/// <summary>
/// Redaction applied on WRITE to the error and activity logs (CRVA-101, FR-L-8): tokens, emails, TINs, card/bank numbers and
/// key=value secrets never reach the database. Also produces the fingerprint used to group repeated errors.
/// </summary>
public static partial class LogRedactor
{
    public const string Mask = "[redacted]";

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*")] private static partial Regex Jwt();
    [GeneratedRegex(@"(?i)\b(bearer|basic)\s+[A-Za-z0-9._~+/=-]{8,}")] private static partial Regex AuthHeader();
    [GeneratedRegex(@"(?i)\b(password|passwd|pwd|secret|token|api[_-]?key|apikey|authorization|access[_-]?key|service[_-]?role[_-]?key)\b(""?\s*[=:]\s*)(""[^""]*""|'[^']*'|[^\s,;&]+)")] private static partial Regex KeyValue();
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")] private static partial Regex Email();
    [GeneratedRegex(@"\b\d{3}[- ]?\d{3}[- ]?\d{3}(?:[- ]?\d{3,5})?\b")] private static partial Regex Tin();
    [GeneratedRegex(@"\b(?:\d[ -]?){12,19}\b")] private static partial Regex LongNumber();
    [GeneratedRegex(@"(?<![\w.])(?:\+?63|0)9\d{9}\b")] private static partial Regex PhMobile();
    [GeneratedRegex(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b")] private static partial Regex Guid();
    [GeneratedRegex(@"\b\d+\b")] private static partial Regex Digits();

    public static string? Redact(string? text, int maxLength = 4000)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var s = text.Length > maxLength ? text[..maxLength] : text;
        s = Jwt().Replace(s, Mask);
        s = AuthHeader().Replace(s, m => $"{m.Groups[1].Value} {Mask}");
        s = KeyValue().Replace(s, m => $"{m.Groups[1].Value}{m.Groups[2].Value}{Mask}");
        s = Email().Replace(s, Mask);
        s = PhMobile().Replace(s, Mask);
        s = Tin().Replace(s, Mask);
        s = LongNumber().Replace(s, Mask);
        return s;
    }

    /// <summary>Same error ⇒ same fingerprint: ids and numbers are normalised out of the route and message.</summary>
    public static string Fingerprint(string errorType, string source, string message)
    {
        static string Norm(string v) => Digits().Replace(Guid().Replace(v ?? "", "{id}"), "#").Trim().ToLowerInvariant();
        var key = $"{errorType}|{Norm(source)}|{Norm(message.Length > 200 ? message[..200] : message)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
    }
}
