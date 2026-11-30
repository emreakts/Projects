# SmsOtp – kendi SMS onay servisi

ASP.NET Core 8 minimal API.

- `POST /otp/send`   `{ "phone": "+905551234567" }`
- `POST /otp/verify` `{ "phone": "+905551234567", "code": "123456" }`

Çalıştırma: `ASPNETCORE_ENVIRONMENT=Development dotnet run`
(Varsayılan gönderici kodu konsola yazar.) Üretimde `Otp__HmacSecret` ortam değişkenini verin.

Genişletme noktaları: `ISmsSender` (Netgsm/Twilio...), `IOtpStore` (Redis).
Güvenlik: kodlar HMAC ile hashlenir, tek kullanımlık, 5 dk geçerli, 5 hatalı deneme sınırı, 60 sn bekleme, saatte 5 gönderim.
