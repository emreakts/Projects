namespace SmsOtp.Services;

/// <summary>SMS sağlayıcısı arayüzü. Netgsm, İleti Merkezi, Twilio vb. için bunu uygulayın.</summary>
public interface ISmsSender
{
    Task SendAsync(string phoneE164, string message, CancellationToken ct = default);
}

/// <summary>Geliştirme için: SMS göndermek yerine konsola yazar.</summary>
public sealed class ConsoleSmsSender(ILogger<ConsoleSmsSender> log) : ISmsSender
{
    public Task SendAsync(string phoneE164, string message, CancellationToken ct = default)
    {
        log.LogInformation("[SMS -> {Phone}] {Message}", phoneE164, message);
        return Task.CompletedTask;
    }
}
