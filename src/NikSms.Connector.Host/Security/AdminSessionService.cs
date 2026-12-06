using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace NikSms.Connector.Host.Security;

/// <summary>
/// Manages in-memory HttpOnly admin sessions and per-IP brute-force protection for the management panel.
/// </summary>
public sealed class AdminSessionService(TimeProvider? timeProvider = null)
{
    public const string CookieName = "niksms_connector_session";
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(24);
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private sealed class LoginFailureTracker
    {
        public int Count;
        public DateTimeOffset? LockedUntilUtc;
    }

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LoginFailureTracker> _loginFailures = new(StringComparer.Ordinal);
    private readonly Lock _failureLock = new();

    public string CreateSession()
    {
        PruneExpiredSessions();
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        _sessions[token] = _timeProvider.GetUtcNow().Add(SessionLifetime);
        return token;
    }

    public bool ValidateSession(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return false;

        if (!_sessions.TryGetValue(token, out var expiresAt))
            return false;

        var now = _timeProvider.GetUtcNow();
        if (expiresAt <= now)
        {
            _sessions.TryRemove(token, out _);
            return false;
        }

        _sessions[token] = now.Add(SessionLifetime);
        return true;
    }

    public void RevokeSession(string? token)
    {
        if (!string.IsNullOrWhiteSpace(token))
            _sessions.TryRemove(token, out _);
    }

    public void RevokeAllSessions() => _sessions.Clear();

    public bool IsLoginLockedOut(string ip, out int retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        var now = _timeProvider.GetUtcNow();

        lock (_failureLock)
        {
            if (!_loginFailures.TryGetValue(ip, out var tracker) || !tracker.LockedUntilUtc.HasValue)
                return false;

            if (tracker.LockedUntilUtc.Value <= now)
            {
                tracker.Count = 0;
                tracker.LockedUntilUtc = null;
                return false;
            }

            retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((tracker.LockedUntilUtc.Value - now).TotalSeconds));
            return true;
        }
    }

    public void RecordFailedLogin(string ip)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_failureLock)
        {
            var tracker = _loginFailures.GetOrAdd(ip, _ => new LoginFailureTracker());
            if (tracker.LockedUntilUtc.HasValue && tracker.LockedUntilUtc.Value <= now)
            {
                tracker.Count = 0;
                tracker.LockedUntilUtc = null;
            }

            tracker.Count++;
            if (tracker.Count >= MaxFailedAttempts)
                tracker.LockedUntilUtc = now.Add(LockoutDuration);
        }
    }

    public void ClearFailedLogins(string ip)
    {
        lock (_failureLock)
        {
            _loginFailures.TryRemove(ip, out _);
        }
    }

    public static void AppendSessionCookie(HttpResponse response, HttpRequest request, string token)
    {
        response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = request.IsHttps,
            IsEssential = true,
            Path = "/",
            Expires = DateTimeOffset.UtcNow.Add(SessionLifetime)
        });
    }

    public static void DeleteSessionCookie(HttpResponse response)
    {
        response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });
    }

    public static string GetClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "local";

    private void PruneExpiredSessions()
    {
        var now = _timeProvider.GetUtcNow();
        foreach (var (key, exp) in _sessions)
        {
            if (exp <= now)
                _sessions.TryRemove(key, out _);
        }
    }
}
