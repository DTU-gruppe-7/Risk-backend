using System.Collections.Concurrent;

namespace Risk.Application.Auth;

/// <summary>
/// Allows at most one email of each kind to an address per cooldown, so nobody can use
/// "resend" or "forgot password" to flood someone's inbox. The rate limit per IP does not stop
/// that on its own. In memory, which is enough because the API runs as a single instance.
/// </summary>
public sealed class EmailThrottle(AuthEmailSettings settings, TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastSent = new();

    /// <summary>True if the email may be sent now, and records it as sent.</summary>
    public bool TryAcquire(string kind, string email)
    {
        if (settings.Cooldown <= TimeSpan.Zero)
            return true;

        var now = clock.GetUtcNow();
        RemoveExpired(now);

        var key = $"{kind}:{email.Trim().ToLowerInvariant()}";
        while (true)
        {
            if (_lastSent.TryGetValue(key, out var last))
            {
                if (now - last < settings.Cooldown)
                    return false;
                if (_lastSent.TryUpdate(key, now, last))
                    return true;
            }
            else if (_lastSent.TryAdd(key, now))
            {
                return true;
            }
        }
    }

    // Keeps the dictionary small: an entry older than the cooldown no longer blocks anything.
    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var (key, last) in _lastSent)
            if (now - last >= settings.Cooldown)
                _lastSent.TryRemove(new KeyValuePair<string, DateTimeOffset>(key, last));
    }
}
