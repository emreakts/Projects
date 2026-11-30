"""Birleşik gelen kutusu: kendi Gmail / Outlook / Proton hesaplarınızı IMAP ile okur.

Hesaplar accounts.json dosyasından okunur (bkz. accounts.example.json).
Şifre olarak uygulama şifresi kullanın (Gmail/Outlook), Proton için Bridge şifresi.
"""
import email
import imaplib
import json
import re
from email.header import decode_header, make_header
from email.utils import parsedate_to_datetime
from pathlib import Path

from fastapi import FastAPI, HTTPException
from fastapi.responses import FileResponse
from fastapi.staticfiles import StaticFiles

BASE = Path(__file__).parent
ACCOUNTS_FILE = BASE / "accounts.json"

PRESETS = {
    "gmail": ("imap.gmail.com", 993),
    "outlook": ("outlook.office365.com", 993),
    "proton": ("127.0.0.1", 1143),  # Proton Mail Bridge
}

from aliases import router as alias_router  # noqa: E402

app = FastAPI(title="Mail Paneli")
app.include_router(alias_router)


def load_accounts() -> list[dict]:
    if not ACCOUNTS_FILE.exists():
        return []
    return json.loads(ACCOUNTS_FILE.read_text(encoding="utf-8"))


def get_account(name: str) -> dict:
    for a in load_accounts():
        if a["name"] == name:
            return a
    raise HTTPException(404, "Hesap bulunamadı")


def connect(acc: dict) -> imaplib.IMAP4:
    host, port = PRESETS.get(acc["provider"], (acc.get("host"), acc.get("port", 993)))
    if acc["provider"] == "proton":
        # Bridge yerel çalışır; STARTTLS kullanır, sertifikası kendinden imzalıdır.
        import ssl

        ctx = ssl.create_default_context()
        ctx.check_hostname = False
        ctx.verify_mode = ssl.CERT_NONE
        m = imaplib.IMAP4(host, port)
        m.starttls(ssl_context=ctx)
    else:
        m = imaplib.IMAP4_SSL(host, port)
    m.login(acc["email"], acc["password"])
    return m


def dec(value) -> str:
    if not value:
        return ""
    try:
        return str(make_header(decode_header(value)))
    except Exception:
        return str(value)


def body_text(msg: email.message.Message) -> str:
    if msg.is_multipart():
        for part in msg.walk():
            if part.get_content_type() == "text/plain" and not part.get_filename():
                return _payload(part)
        for part in msg.walk():
            if part.get_content_type() == "text/html":
                return re.sub(r"<[^>]+>", " ", _payload(part))
        return ""
    return _payload(msg)


def _payload(part) -> str:
    raw = part.get_payload(decode=True) or b""
    return raw.decode(part.get_content_charset() or "utf-8", errors="replace")


CODE_RE = re.compile(r"\b(\d{6})\b")


@app.get("/api/accounts")
def accounts():
    return [{"name": a["name"], "email": a["email"], "provider": a["provider"]} for a in load_accounts()]


@app.get("/api/messages")
def messages(account: str | None = None, limit: int = 20):
    result = []
    targets = [get_account(account)] if account else load_accounts()
    for acc in targets:
        try:
            m = connect(acc)
            m.select("INBOX", readonly=True)
            _, data = m.search(None, "ALL")
            ids = data[0].split()[-limit:]
            for i in reversed(ids):
                _, d = m.fetch(i, "(BODY.PEEK[HEADER.FIELDS (FROM SUBJECT DATE)] FLAGS)")
                msg = email.message_from_bytes(d[0][1])
                try:
                    ts = parsedate_to_datetime(msg["Date"]).timestamp()
                except Exception:
                    ts = 0
                result.append({
                    "account": acc["name"],
                    "id": i.decode(),
                    "from": dec(msg["From"]),
                    "subject": dec(msg["Subject"]),
                    "date": ts,
                    "unread": b"\\Seen" not in d[0][0],
                })
            m.logout()
        except Exception as e:
            result.append({"account": acc["name"], "error": str(e)})
    return sorted(result, key=lambda r: r.get("date", 0), reverse=True)


@app.get("/api/message/{account}/{msg_id}")
def message(account: str, msg_id: str):
    acc = get_account(account)
    m = connect(acc)
    m.select("INBOX", readonly=True)
    _, d = m.fetch(msg_id, "(BODY.PEEK[])")
    msg = email.message_from_bytes(d[0][1])
    text = body_text(msg)
    m.logout()
    return {
        "from": dec(msg["From"]),
        "subject": dec(msg["Subject"]),
        "body": text,
        "codes": CODE_RE.findall(text),
    }


@app.get("/")
def index():
    return FileResponse(BASE / "static" / "index.html")


app.mount("/static", StaticFiles(directory=BASE / "static"), name="static")
