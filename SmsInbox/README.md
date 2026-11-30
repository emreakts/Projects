# SmsInbox – kendi numaranıza gelen SMS'leri okuma servisi

Sağlayıcıdan (Twilio biçimi) gelen SMS webhook'unu imza doğrulayarak SQLite'a kaydeder.

- `POST /webhook/twilio` – sağlayıcı çağırır (X-Twilio-Signature doğrulanır)
- `GET /messages?to=+90...&afterId=0` – `X-Api-Key` başlığı gerekir

Ortam değişkenleri: `Inbox__ApiKey` (>=24 karakter), `Inbox__TwilioAuthToken`, `Inbox__PublicBaseUrl`
(sağlayıcıya girdiğiniz herkese açık adres, ör. https://sms.example.com), `Inbox__DbPath`.
Sağlayıcı panelinde numaranın "A message comes in" webhook'unu `<PublicBaseUrl>/webhook/twilio` yapın.

## Numara yönetimi (yalnızca sahibi, `X-Api-Key`)
Ek ayar: `Inbox__TwilioAccountSid` (kendi Twilio hesabınız).
- `GET /numbers/available?country=US&contains=555` – kiralanabilir SMS'li numaraları ara
- `POST /numbers` `{"phoneNumber":"+1...","confirm":true}` – kirala (ÜCRETLİ, `confirm` şart); SMS webhook'u otomatik bu servise bağlanır
- `GET /numbers` – kiraladığınız numaralar
- `DELETE /numbers/{sid}` – numarayı bırak
