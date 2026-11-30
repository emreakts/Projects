using SmsOtp.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<OtpOptions>(builder.Configuration.GetSection("Otp"));
builder.Services.AddSingleton<IOtpStore, InMemoryOtpStore>();   // Üretimde: Redis uygulaması
builder.Services.AddSingleton<ISmsSender, ConsoleSmsSender>();  // Üretimde: Netgsm/Twilio vb.
builder.Services.AddSingleton<OtpService>();

var app = builder.Build();

var secret = app.Configuration["Otp:HmacSecret"] ?? "";
if (secret.Length < 32) throw new InvalidOperationException("Otp:HmacSecret en az 32 karakter olmalı (ör. Otp__HmacSecret ortam değişkeni).");
if (!app.Environment.IsDevelopment() && secret.StartsWith("DEGISTIR"))
    throw new InvalidOperationException("Varsayılan HmacSecret üretimde kullanılamaz.");

app.MapPost("/otp/send", async (SendRequest req, OtpService otp, HttpResponse res, CancellationToken ct) =>
{
    var (result, retry) = await otp.SendAsync(req.Phone, ct);
    if (retry > 0) res.Headers.RetryAfter = retry.ToString();
    return result switch
    {
        SendResult.Sent => Results.Ok(new { message = "Kod gönderildi." }),
        SendResult.InvalidPhone => Results.BadRequest(new { error = "Telefon E.164 formatında olmalı (ör. +905551234567)." }),
        SendResult.Cooldown => Results.Json(new { error = "Lütfen biraz bekleyin.", retryAfterSeconds = retry }, statusCode: 429),
        _ => Results.Json(new { error = "Saatlik gönderim limiti aşıldı.", retryAfterSeconds = retry }, statusCode: 429),
    };
});

app.MapPost("/otp/verify", async (VerifyRequest req, OtpService otp, CancellationToken ct) =>
{
    var result = await otp.VerifyAsync(req.Phone, req.Code, ct);
    return result switch
    {
        VerifyResult.Success => Results.Ok(new { verified = true }),
        VerifyResult.InvalidPhone => Results.BadRequest(new { error = "Geçersiz telefon." }),
        VerifyResult.TooManyAttempts => Results.Json(new { error = "Çok fazla hatalı deneme. Yeni kod isteyin." }, statusCode: 429),
        VerifyResult.Expired => Results.BadRequest(new { error = "Kodun süresi doldu veya kod yok." }),
        _ => Results.BadRequest(new { error = "Kod hatalı." }),
    };
});

app.Run();

record SendRequest(string Phone);
record VerifyRequest(string Phone, string Code);
