"""A provider's record: three marks pause them for new customers until an admin has checked, and the receipt photo for parts. Real HTTP against the harness."""
import binascii, json, struct, uuid, zlib, urllib.request, urllib.error, urllib.parse
from datetime import datetime, timedelta, timezone

BASE = "http://127.0.0.1:5099"
results = []
pp = timezone(timedelta(hours=7))


def call(method, path, body=None, token=None, raw=None, ctype="application/json"):
    data = raw if raw is not None else (json.dumps(body).encode() if body is not None else None)
    req = urllib.request.Request(BASE + path, data=data, method=method)
    if data is not None: req.add_header("Content-Type", ctype)
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req) as r:
            b = r.read(); return r.status, (json.loads(b) if b else None)
    except urllib.error.HTTPError as e:
        b = e.read()
        try: return e.code, json.loads(b)
        except Exception: return e.code, b.decode()


def check(name, cond):
    results.append(bool(cond)); print(("PASS  " if cond else "FAIL  ") + name)


def otp(phone):
    call("POST", "/api/v1/auth/otp/request", {"phone": phone})
    code = call("GET", "/test/otp/" + urllib.parse.quote(phone))[1]["code"]
    return call("POST", "/api/v1/auth/otp/verify", {"phone": phone, "code": code})[1]


def upload(token, doc):
    b = "----x" + uuid.uuid4().hex
    body = (f'--{b}\r\nContent-Disposition: form-data; name="file"; filename="d.pdf"\r\nContent-Type: application/pdf\r\n\r\n').encode() + b"%PDF-1.4 x" \
        + f'\r\n--{b}\r\nContent-Disposition: form-data; name="docType"\r\n\r\n{doc}\r\n--{b}--\r\n'.encode()
    return call("POST", "/api/v1/provider/documents", raw=body, token=token, ctype=f"multipart/form-data; boundary={b}")[1]["fileKey"]


def now():
    return datetime.fromisoformat(call("GET", "/test/now")[1]["now"])


def advance_to(moment):
    minutes = int((moment - now()).total_seconds() // 60) + 1
    if minutes > 0:
        call("POST", f"/test/advance/{minutes}")


admin = f"test.{uuid.uuid4()}.admin.pwd+mfa"
admin_nomfa = f"test.{uuid.uuid4()}.admin.pwd"


# Setup: a verified cleaning provider with a $15 instant service, and customers.
pt = otp("+85512900501"); prov = pt["accessToken"]
cat = [c for c in call("GET", "/api/v1/categories")[1] if "clean" in c["name"].lower()][0]
need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=prov)[1]
s, app = call("POST", "/api/v1/provider/application", {"businessName": "Cool Hands", "type": "company", "bio": None, "categoryIds": [cat["id"]],
                                                      "documents": [{"docType": d, "fileKey": upload(prov, d)} for d in need]}, prov)
pid = app["providerId"]
call("POST", f"/api/v1/admin/provider-applications/{pid}/decision", {"approve": True}, admin)
prov = f"test.{pid}.customer+provider.otp"
svc = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "AC repair", "bookingType": "fixed_price", "basePrice": 15, "currency": "USD", "durationMinutes": 60}, prov)[1]
days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"]
call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "07:00:00", "end": "20:00:00"} for d in days]}, prov)
call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Chamkar Mon"]}, prov)
a, b, c, stranger = (f"test.{uuid.uuid4()}.customer.otp" for _ in range(4))
day = (now().astimezone(pp) + timedelta(days=2)).replace(hour=0, minute=0, second=0, microsecond=0)
at = lambda hour: day + timedelta(hours=hour)

view = lambda bid, token: call("GET", f"/api/v1/bookings/{bid}", token=token)[1]
told = lambda token, bid: [x["kind"] for x in call("GET", "/api/v1/notifications", token=token)[1]["items"] if x["bookingId"] == bid]
extras = lambda bid, token: call("GET", f"/api/v1/bookings/{bid}/extra-work", token=token)
ask = lambda bid, text, labor, parts, token=None: call("POST", f"/api/v1/bookings/{bid}/extra-work", {"description": text, "labor": labor, "parts": parts}, token or prov)
money = lambda bid, token: call("GET", f"/api/v1/bookings/{bid}/money", token=token)[1]


def book(token, start):
    bid = call("POST", "/api/v1/bookings", {"serviceId": svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "The AC drips",
                                            "preferredStart": start.isoformat(), "preferredEnd": (start + timedelta(hours=1)).isoformat()}, token)[1]["id"]
    p = call("POST", f"/api/v1/bookings/{bid}/payments/khqr", token=token)[1]
    call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=token)
    call("GET", f"/api/v1/payments/{p['id']}", token=token)
    return bid


def cards(bid, token):
    conv = call("POST", f"/api/v1/bookings/{bid}/conversation", token=token)[1]
    return call("GET", f"/api/v1/conversations/{conv['id']}/messages", token=token)[1]


def png(n=0):
    """A small real PNG."""
    import struct, zlib
    chunk = lambda kind, data: struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    rows = b"".join(b"\x00" + bytes([40 * n % 256, 90, 160]) * 8 for _ in range(8))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 8, 8, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b"")


def form(path, token, fields, photo=None):
    b = "----x" + uuid.uuid4().hex
    body = "".join(f'--{b}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n' for k, v in fields.items()).encode()
    if photo:
        body += f'--{b}\r\nContent-Disposition: form-data; name="photo"; filename="p.png"\r\nContent-Type: image/png\r\n\r\n'.encode() + photo + b"\r\n"
    return call("POST", path, raw=body + f"--{b}--\r\n".encode(), token=token, ctype=f"multipart/form-data; boundary={b}")


TEXT = "The compressor is broken and this model has no spare part."
report = lambda bid, kind, text=TEXT, photo=None, token=None: form(f"/api/v1/bookings/{bid}/problem", token or prov, {"kind": kind, "text": text}, photo)
answer = lambda bid, agrees, token, text="", photo=None: form(f"/api/v1/bookings/{bid}/problem/answer", token, {"agrees": str(agrees).lower(), "text": text}, photo)
queue = lambda: call("GET", "/api/v1/admin/money", token=admin)[1]
waiting = lambda bid: next((d for d in queue()["disputes"] if d["bookingId"] == bid), None)
fault = lambda did, who, note=None, token=None: call("POST", f"/api/v1/admin/disputes/{did}/fault", {"fault": who, "note": note}, token or admin)
earned = lambda: next((x["earned"] for x in call("GET", "/api/v1/provider/payouts", token=prov)[1]["balances"]), 0)

record = lambda: call("GET", "/api/v1/provider/record", token=prov)[1]
checks = lambda: call("GET", "/api/v1/admin/provider-checks", token=admin)[1]
checked = lambda note, token=None: call("POST", f"/api/v1/admin/provider-checks/{pid}", {"note": note}, token or admin)
receipt = lambda bid, photo=None, token=None: form(f"/api/v1/bookings/{bid}/receipts", token or prov, {}, photo)

# ---------- Three marks ----------
kept = book(c, at(15))
pid = view(kept, prov)["providerId"]
r = record()
check("a new provider has a clean record", r["paused"] is False and r["marks"] == [] and r["limit"] == 3)
bad = [book(a, at(9)), book(b, at(33))]
for bid in bad:
    report(bid, "cant_do", "My motorbike broke down today")
r = record()
check("two marks: on the record, with the job and why, and still bookable", [m["reason"] for m in r["marks"]] == ["cant_do"] * 2 and r["paused"] is False and checks() == [])
third = book(a, at(57))
report(third, "cant_do", "My helper is sick this week")
check("the third mark in 30 days pauses the provider", record()["paused"] is True and len(record()["marks"]) == 3)
check("the provider is told", any(n["kind"] == "provider_paused" for n in call("GET", "/api/v1/notifications?page=1&pageSize=50", token=prov)[1]["items"]))

svc_id = view(kept, c)["serviceId"]
s, e = call("POST", "/api/v1/bookings", {"serviceId": svc_id, "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "x",
                                         "preferredStart": at(81).isoformat(), "preferredEnd": (at(81) + timedelta(hours=2)).isoformat()}, b)
check("a new booking is refused (422 provider.paused)", s == 422 and e["code"] == "provider.paused")
advance_to(at(15))
check("the job they already have goes on", call("POST", f"/api/v1/bookings/{kept}/start", token=prov)[0] == 200)

# ---------- The admin checks ----------
w = checks()
check("the admin sees them with the three marks", len(w) == 1 and w[0]["providerId"] == pid and w[0]["pausedAt"] and len(w[0]["marks"]) == 3)
check("it counts on the overview", call("GET", "/api/v1/admin/overview", token=admin)[1]["attention"]["providerChecks"] == 1)
check("only an admin with a second factor", checked("Looks fine", prov)[0] == 403 and checked("Looks fine", admin_nomfa)[0] == 403)
check("a note is needed (422 check.note)", checked(" ")[1]["code"] == "check.note")
check("an unknown provider: 404", call("POST", f"/api/v1/admin/provider-checks/{uuid.uuid4()}", {"note": "Looks fine"}, admin)[0] == 404)
s, w = checked("Called him. He was ill, and is back now.")
check("after the check they are shown again, and the list is empty", s == 200 and w == [] and record()["paused"] is False)
check("the marks start again from zero", record()["marks"] == [])
check("the provider is told that too", any(n["kind"] == "provider_shown" for n in call("GET", "/api/v1/notifications?page=1&pageSize=50", token=prov)[1]["items"]))
again = book(b, at(81))
check("and can be booked again", view(again, b)["status"] == "paid")
report(again, "cant_do", "Something else came up now")
check("one new mark doesn't pause them", len(record()["marks"]) == 1 and record()["paused"] is False)

# ---------- The receipt for parts ----------
check("without parts there is nothing to add", money(kept, prov)["receiptNeeded"] is False and money(kept, prov)["partsTotal"] == 0)
x = ask(kept, "New circuit board", 5, 20)[1]
p = call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=c)[1]
call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=c); call("GET", f"/api/v1/payments/{p['id']}", token=c)
check("exactly $20 of parts needs no receipt", money(kept, prov)["partsTotal"] == 20 and money(kept, prov)["receiptNeeded"] is False)
x = ask(kept, "One more fuse for it", 0, 1)[1]
p = call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=c)[1]
call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=c); call("GET", f"/api/v1/payments/{p['id']}", token=c)
check("$21 does, and only the provider is asked", money(kept, prov)["receiptNeeded"] is True and money(kept, c)["receiptNeeded"] is False)
s, e = call("POST", f"/api/v1/bookings/{kept}/done", token=prov)
check("the job can't be marked done without it (422 receipt.needed)", s == 422 and e["code"] == "receipt.needed" and view(kept, prov)["status"] == "in_progress")
check("only the provider of the job adds it, and it must be a photo", receipt(kept, png(), c)[0] == 403 and receipt(kept)[0] == 400 and receipt(kept, b"no photo")[0] == 422)
s, m = receipt(kept, png())
check("with a photo", s == 200 and m["receiptNeeded"] is False and len(m["receiptUrls"]) == 1)
check("the customer sees it", len(money(kept, c)["receiptUrls"]) == 1)
receipt(kept, png()); receipt(kept, png())
check("three photos at most (409 receipt.limit)", receipt(kept, png())[1]["code"] == "receipt.limit")
check("now it can be marked done", call("POST", f"/api/v1/bookings/{kept}/done", token=prov)[0] == 200)
check("and no more photos after that (409 receipt.not_now)", receipt(kept, png())[1]["code"] == "receipt.not_now")

print(f"\n{sum(results)} passed, {len(results) - sum(results)} failed")
raise SystemExit(0 if all(results) else 1)
