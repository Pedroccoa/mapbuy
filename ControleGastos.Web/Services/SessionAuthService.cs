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
    private int _lockoutEscalationLevel;
    private DateTimeOffset? _lockoutUntil;
    private volatile bool _allSessionsExpired;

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
        _allSessionsExpired = false;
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
            CleanupExpired();
            if (_sessions.IsEmpty)
            {
                _allSessionsExpired = true;
            }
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
                TimeSpan duration = _lockoutEscalationLevel switch
                {
                    0 => LockoutDuration,               // 30s
                    1 => TimeSpan.FromMinutes(2),       // 2m
                    _ => TimeSpan.FromMinutes(5)        // 5m
                };
                _lockoutEscalationLevel = Math.Min(_lockoutEscalationLevel + 1, 5);
                _lockoutUntil = DateTimeOffset.UtcNow.Add(duration);
            }
        }
    }

    public void ResetFailedUnlocks()
    {
        lock (_attemptLock)
        {
            _failedAttempts = 0;
            _lockoutEscalationLevel = 0;
            _lockoutUntil = null;
        }
    }

    public bool ConsumeExpiredAllSessionsSignal()
    {
        CleanupExpired();
        if (_allSessionsExpired && _sessions.IsEmpty)
        {
            _allSessionsExpired = false;
            return true;
        }
        return false;
    }

    private void CleanupExpired()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        bool removedAny = false;
        foreach (KeyValuePair<string, SessionEntry> kv in _sessions)
        {
            if (kv.Value.ExpiresAt <= now)
            {
                if (_sessions.TryRemove(kv.Key, out _))
                {
                    removedAny = true;
                }
            }
        }
        if (removedAny && _sessions.IsEmpty)
        {
            _allSessionsExpired = true;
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
