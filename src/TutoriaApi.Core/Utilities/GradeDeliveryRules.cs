using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace TutoriaApi.Core.Utilities;

/// <summary>
/// Provas phase 3: sending released grades to outside systems (the institution's REST endpoint
/// and the LMS gradebook through LTI AGS). Rows of ExamGradeDeliveries are an outbox; these are
/// the rules for their life cycle.
/// </summary>
public static class GradeDeliveryRules
{
    public const string ChannelRest = "rest";
    public const string ChannelLti = "lti";

    public const string EventReleased = "released";
    public const string EventWithdrawn = "withdrawn";

    public const string StatusPending = "pending";
    public const string StatusSent = "sent";
    public const string StatusFailed = "failed";
    /// <summary>Nothing to send and nothing will change by retrying (e.g. the student is not in the LMS course).</summary>
    public const string StatusSkipped = "skipped";

    /// <summary>Waits before each retry; after the last one the delivery is failed (a person can resend it).</summary>
    public static readonly TimeSpan[] Backoff =
    {
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15),
        TimeSpan.FromHours(1), TimeSpan.FromHours(4), TimeSpan.FromHours(12),
    };

    public static int MaxAttempts => Backoff.Length + 1;

    /// <summary>When to try again after a failure, or null when the delivery has used all its attempts.</summary>
    public static DateTime? NextRetryAt(int attemptsMade, DateTime now)
        => attemptsMade >= MaxAttempts ? null : now + Backoff[Math.Clamp(attemptsMade - 1, 0, Backoff.Length - 1)];

    public static string Truncate(string? value, int max)
        => string.IsNullOrEmpty(value) || value.Length <= max ? value ?? "" : value[..max];
}

/// <summary>The institution's REST endpoint: secret, signature and the URL rules.</summary>
public static class GradePush
{
    public const string SecretPrefix = "tgs_";

    /// <summary>
    /// The signing secret of an institution. Never stored: HMAC of the server key, the university
    /// and the secret version, so "generate a new secret" only bumps the version. The server key
    /// is GradePush:SigningKey (or Jwt:SecretKey): changing it changes every institution's secret.
    /// </summary>
    public static string DeriveSecret(string serverKey, int universityId, int version)
    {
        if (string.IsNullOrEmpty(serverKey)) throw new InvalidOperationException("Grade push signing key is not configured.");
        using var hmac = new HMACSHA256(SHA256.HashData(Encoding.UTF8.GetBytes(serverKey)));
        var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes($"tutoria-grade-push:{universityId}:{version}"));
        return SecretPrefix + Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>X-Tutoria-Signature: "sha256=" + hex HMAC-SHA256(secret, "{timestamp}.{body}").</summary>
    public static string Sign(string secret, long timestamp, string body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
        return "sha256=" + Convert.ToHexString(mac).ToLowerInvariant();
    }

    /// <summary>Only public https URLs; returns the reason when not acceptable.</summary>
    public static string? ValidateUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "Informe a URL.";
        if (url.Length > 500) return "URL longa demais.";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return "URL inválida.";
        if (uri.Scheme != Uri.UriSchemeHttps) return "A URL precisa começar com https://.";
        if (!string.IsNullOrEmpty(uri.UserInfo)) return "A URL não pode ter usuário ou senha.";
        if (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            return "A URL precisa ser pública.";
        if (IPAddress.TryParse(uri.Host, out var ip) && !IsPublic(ip)) return "A URL precisa ser pública.";
        return null;
    }

    /// <summary>
    /// False for loopback, private, link-local (cloud metadata), CGNAT, multicast and other
    /// non-routable addresses. Checked again on every connection, after DNS (rebinding).
    /// </summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)
            || ip.Equals(IPAddress.Broadcast) || ip.Equals(IPAddress.IPv6None))
            return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)   // CGNAT
                || (b[0] == 169 && b[1] == 254)                 // link-local / metadata
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19))
                || b[0] >= 224);
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return false;
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return false;  // fc00::/7 unique local
            return true;
        }
        return false;
    }
}
