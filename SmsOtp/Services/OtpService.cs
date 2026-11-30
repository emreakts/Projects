using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SmsOtp.Services;

public sealed class OtpOptions
{
    public int CodeLength { get; set; } = 6;
    public int TtlSeconds { get; set; } = 300;
    public int ResendCooldownSeconds { get; set; } = 60;
    public int MaxVerifyAttempts { get; set; } = 5;
    public int MaxSendsPerHour { get; set; } = 5;
    public string HmacSecret { get; set; } = "";
}

public enum SendResult { Sent, InvalidPhone, Cooldown, RateLimited }
public enum VerifyResult { Success, Invalid, Expired, TooManyAttempts, InvalidPhone }

public sealed partial class OtpService(IOtpStore store, ISmsSender sender, Microsoft.Extensions.Options.IOptions<OtpOptions> opt)
{
    private readonly OtpOptions _o = opt.Value;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$")]
    private static partial Regex E164();

    public static bool IsValidPhone(string? p) => p is not null && E164().IsMatch(p);

    private SemaphoreSlim LockFor(string phone) => _locks.GetOrAdd(phone, _ => new SemaphoreSlim(1, 1));

    public async Task<(SendResult Result, int RetryAfterSeconds)> SendAsync(string phone, CancellationToken ct = default)
    {
        if (!IsValidPhone(phone)) return (SendResult.InvalidPhone, 0);

        var gate = LockFor(phone);
        await gate.WaitAsync(ct);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var existing = await store.GetAsync(phone);
            var windowStart = existing?.WindowStart ?? now;
            var sends = existing?.SendsInWindow ?? 0;
            if (now - windowStart >= TimeSpan.FromHours(1)) { windowStart = now; sends = 0; }

            if (existing is not null)
            {
                var wait = existing.LastSentAt.AddSeconds(_o.ResendCooldownSeconds) - now;
                if (wait > TimeSpan.Zero) return (SendResult.Cooldown, (int)Math.Ceiling(wait.TotalSeconds));
            }
            if (sends >= _o.MaxSendsPerHour)
                return (SendResult.RateLimited, (int)Math.Ceiling((windowStart.AddHours(1) - now).TotalSeconds));

            var code = GenerateCode(_o.CodeLength);
            var rec = new OtpRecord(Hash(phone, code), now.AddSeconds(_o.TtlSeconds), 0, now, sends + 1, windowStart);
            // Kayıt, 1 saatlik gönderim penceresi boyunca da tutulur (kod süresi dolsa bile hız sınırı işlesin).
            await store.SaveAsync(phone, rec, TimeSpan.FromHours(1));
            await sender.SendAsync(phone, $"Dogrulama kodunuz: {code}. {_o.TtlSeconds / 60} dk gecerlidir. Kimseyle paylasmayin.", ct);
            return (SendResult.Sent, 0);
        }
        finally { gate.Release(); }
    }

    public async Task<VerifyResult> VerifyAsync(string phone, string? code, CancellationToken ct = default)
    {
        if (!IsValidPhone(phone)) return VerifyResult.InvalidPhone;

        var gate = LockFor(phone);
        await gate.WaitAsync(ct);
        try
        {
            var rec = await store.GetAsync(phone);
            if (rec is null || rec.ExpiresAt <= DateTimeOffset.UtcNow) return VerifyResult.Expired;
            if (rec.Attempts >= _o.MaxVerifyAttempts) return VerifyResult.TooManyAttempts;

            var ok = code is not null && CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(rec.CodeHash), Convert.FromHexString(Hash(phone, code)));
            if (ok)
            {
                // Tek kullanımlık: kodu geçersiz kıl, ama gönderim sayacını koru.
                await store.SaveAsync(phone, rec with { ExpiresAt = DateTimeOffset.MinValue, Attempts = int.MaxValue },
                    TimeSpan.FromHours(1));
                return VerifyResult.Success;
            }
            await store.SaveAsync(phone, rec with { Attempts = rec.Attempts + 1 }, TimeSpan.FromHours(1));
            return VerifyResult.Invalid;
        }
        finally { gate.Release(); }
    }

    private static string GenerateCode(int length)
    {
        var sb = new StringBuilder(length);
        for (var i = 0; i < length; i++) sb.Append(RandomNumberGenerator.GetInt32(0, 10));
        return sb.ToString();
    }

    private string Hash(string phone, string code)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(_o.HmacSecret));
        return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes($"{phone}:{code}")));
    }
}
