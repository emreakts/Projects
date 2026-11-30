using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var cfg = app.Configuration.GetSection("Inbox");
var apiKey = cfg["ApiKey"] ?? "";
var twilioToken = cfg["TwilioAuthToken"] ?? "";
var baseUrl = (cfg["PublicBaseUrl"] ?? "").TrimEnd('/');
var twilioSid = cfg["TwilioAccountSid"] ?? "";
var twilioApi = (cfg["TwilioApiBase"] ?? "https://api.twilio.com").TrimEnd('/');
var cs = $"Data Source={cfg["DbPath"] ?? "inbox.db"}";

if (apiKey.Length < 24) throw new InvalidOperationException("Inbox__ApiKey en az 24 karakter olmalı.");
if (twilioToken.Length == 0 || baseUrl.Length == 0)
    throw new InvalidOperationException("Inbox__TwilioAuthToken ve Inbox__PublicBaseUrl gerekli (webhook imzası doğrulanır).");

using (var c = new SqliteConnection(cs))
{
    c.Open();
    var cmd = c.CreateCommand();
    cmd.CommandText = @"CREATE TABLE IF NOT EXISTS messages(
        id INTEGER PRIMARY KEY AUTOINCREMENT, sid TEXT UNIQUE, to_number TEXT, from_number TEXT,
        body TEXT, received_at TEXT);
        CREATE INDEX IF NOT EXISTS ix_to ON messages(to_number, id);";
    cmd.ExecuteNonQuery();
}

// Sağlayıcı webhook'u (Twilio biçimi). İmza doğrulanmadan hiçbir mesaj kabul edilmez.
app.MapPost("/webhook/twilio", async (HttpRequest req) =>
{
    var form = await req.ReadFormAsync();
    var url = baseUrl + "/webhook/twilio";
    var data = new StringBuilder(url);
    foreach (var k in form.Keys.OrderBy(k => k, StringComparer.Ordinal)) data.Append(k).Append(form[k].ToString());
    using var h = new HMACSHA1(Encoding.UTF8.GetBytes(twilioToken));
    var expected = Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(data.ToString())));
    var given = req.Headers["X-Twilio-Signature"].ToString();
    if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given)))
        return Results.StatusCode(403);

    using var c = new SqliteConnection(cs);
    c.Open();
    var cmd = c.CreateCommand();
    cmd.CommandText = "INSERT OR IGNORE INTO messages(sid,to_number,from_number,body,received_at) VALUES($s,$t,$f,$b,$r)";
    cmd.Parameters.AddWithValue("$s", form["MessageSid"].ToString());
    cmd.Parameters.AddWithValue("$t", form["To"].ToString());
    cmd.Parameters.AddWithValue("$f", form["From"].ToString());
    cmd.Parameters.AddWithValue("$b", form["Body"].ToString());
    cmd.Parameters.AddWithValue("$r", DateTimeOffset.UtcNow.ToString("O"));
    cmd.ExecuteNonQuery();
    return Results.Content("<Response/>", "text/xml");
});

bool Authorized(HttpRequest r) =>
    CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(r.Headers["X-Api-Key"].ToString()), Encoding.UTF8.GetBytes(apiKey));

// GET /messages?to=+90555...&afterId=0
app.MapGet("/messages", (HttpRequest req, string to, long? afterId) =>
{
    if (!Authorized(req)) return Results.Unauthorized();
    using var c = new SqliteConnection(cs);
    c.Open();
    var cmd = c.CreateCommand();
    cmd.CommandText = "SELECT id,from_number,body,received_at FROM messages WHERE to_number=$t AND id>$a ORDER BY id DESC LIMIT 100";
    cmd.Parameters.AddWithValue("$t", to);
    cmd.Parameters.AddWithValue("$a", afterId ?? 0);
    var list = new List<object>();
    using var r = cmd.ExecuteReader();
    while (r.Read()) list.Add(new { id = r.GetInt64(0), from = r.GetString(1), body = r.GetString(2), receivedAt = r.GetString(3) });
    return Results.Ok(list);
});

// ---- Numara yönetimi (yalnızca sahibi: X-Api-Key). Twilio hesabınızdaki numaraları siteden yönetir. ----
var http = new HttpClient();
if (twilioSid.Length > 0)
    http.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{twilioSid}:{twilioToken}")));
string Acc(string path) => $"{twilioApi}/2010-04-01/Accounts/{twilioSid}/{path}";
async Task<IResult> Relay(HttpResponseMessage r) =>
    Results.Content(await r.Content.ReadAsStringAsync(), "application/json", statusCode: (int)r.StatusCode);

// Satın alınabilir numaraları ara: GET /numbers/available?country=US&contains=555
app.MapGet("/numbers/available", async (HttpRequest req, string country, string? contains) =>
{
    if (!Authorized(req)) return Results.Unauthorized();
    if (twilioSid.Length == 0) return Results.Problem("Inbox__TwilioAccountSid ayarlı değil.");
    if (country.Length != 2 || !country.All(char.IsLetter)) return Results.BadRequest(new { error = "country 2 harfli ülke kodu olmalı." });
    var q = "SmsEnabled=true&PageSize=20" + (string.IsNullOrEmpty(contains) ? "" : "&Contains=" + Uri.EscapeDataString(contains));
    return await Relay(await http.GetAsync(Acc($"AvailablePhoneNumbers/{country.ToUpperInvariant()}/Mobile.json?{q}")));
});

// Numara kirala (ÜCRETLİ): POST /numbers {"phoneNumber":"+1...","confirm":true}
app.MapPost("/numbers", async (HttpRequest req, RentRequest body) =>
{
    if (!Authorized(req)) return Results.Unauthorized();
    if (twilioSid.Length == 0) return Results.Problem("Inbox__TwilioAccountSid ayarlı değil.");
    if (!body.Confirm) return Results.BadRequest(new { error = "Kiralama ücretlidir; onaylamak için confirm:true gönderin." });
    var form = new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["PhoneNumber"] = body.PhoneNumber,
        ["SmsUrl"] = baseUrl + "/webhook/twilio",   // gelen SMS'ler otomatik bu servise gelir
        ["SmsMethod"] = "POST",
    });
    return await Relay(await http.PostAsync(Acc("IncomingPhoneNumbers.json"), form));
});

// Kiraladığım numaralar
app.MapGet("/numbers", async (HttpRequest req) =>
{
    if (!Authorized(req)) return Results.Unauthorized();
    if (twilioSid.Length == 0) return Results.Problem("Inbox__TwilioAccountSid ayarlı değil.");
    return await Relay(await http.GetAsync(Acc("IncomingPhoneNumbers.json")));
});

// Numarayı bırak (kira durur): DELETE /numbers/{sid}
app.MapDelete("/numbers/{sid}", async (HttpRequest req, string sid) =>
{
    if (!Authorized(req)) return Results.Unauthorized();
    if (twilioSid.Length == 0) return Results.Problem("Inbox__TwilioAccountSid ayarlı değil.");
    if (!System.Text.RegularExpressions.Regex.IsMatch(sid, "^PN[0-9a-fA-F]{32}$")) return Results.BadRequest(new { error = "Geçersiz numara SID'i." });
    var r = await http.DeleteAsync(Acc($"IncomingPhoneNumbers/{sid}.json"));
    return r.IsSuccessStatusCode ? Results.NoContent() : await Relay(r);
});

app.Run();

record RentRequest(string PhoneNumber, bool Confirm);
