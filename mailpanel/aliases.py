"""Servis başına tek alias üretici ve kayıt defteri.

- Gmail   : kullanici+servis@gmail.com (plus-adresleme)
- Proton  : SimpleLogin API ile alias (SIMPLELOGIN_API_KEY gerekir)
- Outlook : herkese açık API yok; elle eklenen alias kayda geçirilir

Kural: bir servis için yalnızca bir alias tutulur. Aynı servis tekrar istenirse
mevcut alias döner.
"""
import hashlib
import json
import os
import re
import urllib.request
from pathlib import Path

from fastapi import APIRouter, HTTPException
from pydantic import BaseModel

BASE = Path(__file__).parent
REGISTRY = BASE / "aliases.json"
ACCOUNTS = BASE / "accounts.json"

router = APIRouter(prefix="/api")


class AliasRequest(BaseModel):
    provider: str  # gmail | proton | outlook
    service: str
    account: str | None = None  # accounts.json içindeki hesap adı (gmail için)
    alias: str | None = None  # outlook için elle eklenen adres
    style: str = "plus"  # gmail için: plus (+etiket) | dot (servis başına tek noktalı varyant)


def norm(service: str) -> str:
    s = re.sub(r"[^a-z0-9-]+", "-", service.strip().lower()).strip("-")[:30]
    if not s:
        raise HTTPException(400, "Geçerli bir servis adı girin")
    return s


def load() -> list[dict]:
    return json.loads(REGISTRY.read_text(encoding="utf-8")) if REGISTRY.exists() else []


def save(items: list[dict]) -> None:
    REGISTRY.write_text(json.dumps(items, indent=2, ensure_ascii=False), encoding="utf-8")


def find(provider: str, service: str) -> dict | None:
    return next((a for a in load() if a["provider"] == provider and a["service"] == service), None)


def gmail_alias(service: str, account: str | None, style: str = "plus") -> str:
    accounts = json.loads(ACCOUNTS.read_text(encoding="utf-8")) if ACCOUNTS.exists() else []
    gm = [a for a in accounts if a["provider"] == "gmail" and (account is None or a["name"] == account)]
    if not gm:
        raise HTTPException(404, "Gmail hesabı bulunamadı (accounts.json)")
    local, domain = gm[0]["email"].split("@")
    local = local.split("+")[0]
    if style == "dot":
        return f"{dot_variant(local, service)}@{domain}"
    return f"{local}+{service}@{domain}"


def dot_variant(local: str, service: str) -> str:
    """Servis adından türetilen, her servis için sabit tek bir noktalı varyant."""
    base = local.replace(".", "")
    slots = len(base) - 1
    if slots < 1:
        raise HTTPException(400, "Adres noktalı varyant için çok kısa")
    h = int(hashlib.sha256(f"{service}:{base}".encode()).hexdigest(), 16)
    mask = h % (2**slots - 1) + 1  # 0 olamaz: en az bir nokta
    out = base[0]
    for i in range(1, len(base)):
        if mask >> (i - 1) & 1:
            out += "."
        out += base[i]
    return out


def proton_alias(service: str) -> str:
    key = os.environ.get("SIMPLELOGIN_API_KEY")
    if not key:
        raise HTTPException(400, "SIMPLELOGIN_API_KEY ortam değişkeni tanımlı değil")
    url = f"https://app.simplelogin.io/api/alias/random/new?hostname={service}.com"
    req = urllib.request.Request(
        url,
        data=json.dumps({"note": f"{service} için"}).encode(),
        headers={"Authentication": key, "Content-Type": "application/json"},
        method="POST",
    )
    try:
        with urllib.request.urlopen(req, timeout=20) as r:
            return json.loads(r.read())["email"]
    except Exception as e:
        raise HTTPException(502, f"SimpleLogin hatası: {e}")


@router.get("/aliases")
def list_aliases():
    return load()


@router.post("/alias")
def create_alias(req: AliasRequest):
    service = norm(req.service)
    existing = find(req.provider, service)
    if existing:
        return {**existing, "existing": True}

    if req.provider == "gmail":
        if req.style not in ("plus", "dot"):
            raise HTTPException(400, "Bilinmeyen stil")
        addr = gmail_alias(service, req.account, req.style)
    elif req.provider == "proton":
        addr = proton_alias(service)
    elif req.provider == "outlook":
        if not req.alias:
            raise HTTPException(
                400,
                "Outlook için API yok. account.microsoft.com > Hesap bilgileri > "
                "E-posta takma adı ekle bölümünden alias ekleyin, sonra adresi buraya girin.",
            )
        addr = req.alias.strip()
    else:
        raise HTTPException(400, "Bilinmeyen sağlayıcı")

    item = {"provider": req.provider, "service": service, "alias": addr}
    save(load() + [item])
    return {**item, "existing": False}
