namespace SmsOtp.Services;

public sealed record OtpRecord(
    string CodeHash,
    DateTimeOffset ExpiresAt,
    int Attempts,
    DateTimeOffset LastSentAt,
    int SendsInWindow,
    DateTimeOffset WindowStart);

/// <summary>Kod deposu. Üretimde Redis (SET ... EX) ile uygulayın.</summary>
public interface IOtpStore
{
    Task<OtpRecord?> GetAsync(string phone);
    Task SaveAsync(string phone, OtpRecord record, TimeSpan ttl);
    Task DeleteAsync(string phone);
}

public sealed class InMemoryOtpStore : IOtpStore
{
    private readonly Dictionary<string, (OtpRecord Rec, DateTimeOffset Expire)> _d = new();
    private readonly object _lock = new();

    public Task<OtpRecord?> GetAsync(string phone)
    {
        lock (_lock)
        {
            if (_d.TryGetValue(phone, out var e))
            {
                if (e.Expire > DateTimeOffset.UtcNow) return Task.FromResult<OtpRecord?>(e.Rec);
                _d.Remove(phone);
            }
            return Task.FromResult<OtpRecord?>(null);
        }
    }

    public Task SaveAsync(string phone, OtpRecord record, TimeSpan ttl)
    {
        lock (_lock) _d[phone] = (record, DateTimeOffset.UtcNow + ttl);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string phone)
    {
        lock (_lock) _d.Remove(phone);
        return Task.CompletedTask;
    }
}
