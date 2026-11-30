using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var cfg = app.Configuration.GetSection("Inbox");
var apiKey = cfg["ApiKey"] ?? "";
var twilioToken = cfg["TwilioAuthToken"] ?? "";
var baseUrl = (cfg["PublicBaseUrl"] ?? "").TrimEnd('/');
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

app.Run();
