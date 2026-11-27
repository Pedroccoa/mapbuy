using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ControleGastos.Web.Services;

public sealed class SessionEntry
{
    public string SessionToken { get; init; } = "";
    public string CsrfToken { get; init; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class SessionAuthService
{
    public const string SessionCookieName = "cg_session";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(30);
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, SessionEntry> _sessions = new(StringComparer.Ordinal);
    private readonly object _attemptLock = new();
    private int _failedAttempts;
    private DateTimeOffset? _lockoutUntil;

    public SessionEntry CreateSession()
    {
        CleanupExpired();
        string sessionToken = GenerateToken();
        string csrfToken = GenerateToken();

        var entry = new SessionEntry
        {
            SessionToken = sessionToken,
            CsrfToken = csrfToken,
            ExpiresAt = DateTimeOffset.UtcNow.Add(SessionLifetime)
        };

        _sessions[sessionToken] = entry;
        return entry;
    }

    public SessionEntry? ValidateSession(string? sessionToken)
    {
        if (string.IsNullOrWhiteSpace(sessionToken)) return null;

        if (!_sessions.TryGetValue(sessionToken, out SessionEntry? entry))
        {
            return null;
        }

        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            _sessions.TryRemove(sessionToken, out _);
            return null;
        }

        entry.ExpiresAt = DateTimeOffset.UtcNow.Add(SessionLifetime);
        return entry;
    }

    public bool ValidateCsrf(SessionEntry session, string? headerToken)
    {
        if (string.IsNullOrWhiteSpace(headerToken)) return false;
        byte[] expected = Encoding.UTF8.GetBytes(session.CsrfToken);
        byte[] actual = Encoding.UTF8.GetBytes(headerToken);
        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    public void InvalidateAll()
    {
        _sessions.Clear();
    }

    public bool IsUnlockRateLimited(out int retryAfterSeconds)
    {
        lock (_attemptLock)
        {
            if (_lockoutUntil.HasValue)
            {
                TimeSpan remaining = _lockoutUntil.Value - DateTimeOffset.UtcNow;
                if (remaining > TimeSpan.Zero)
                {
                    retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
                    return true;
                }
                _lockoutUntil = null;
                _failedAttempts = 0;
            }
            retryAfterSeconds = 0;
            return false;
        }
    }

    public void RegisterFailedUnlock()
    {
        lock (_attemptLock)
        {
            _failedAttempts++;
            if (_failedAttempts >= MaxFailedAttempts)
            {
                _lockoutUntil = DateTimeOffset.UtcNow.Add(LockoutDuration);
            }
        }
    }

    public void ResetFailedUnlocks()
    {
        lock (_attemptLock)
        {
            _failedAttempts = 0;
            _lockoutUntil = null;
        }
    }

    private void CleanupExpired()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (KeyValuePair<string, SessionEntry> kv in _sessions)
        {
            if (kv.Value.ExpiresAt <= now)
            {
                _sessions.TryRemove(kv.Key, out _);
            }
        }
    }

    private static string GenerateToken()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}
