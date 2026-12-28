"""Paid jobs nobody closed, and lists that keep every open job: reminders, the question to the customer, their answer, and the admin without one. Real HTTP against the harness."""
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
pt = otp("+85512900401"); prov = pt["accessToken"]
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


sweep = lambda: call("GET", "/test/timeouts")
start = lambda bid: call("POST", f"/api/v1/bookings/{bid}/start", token=prov)
done = lambda bid: call("POST", f"/api/v1/bookings/{bid}/done", token=prov)
confirm = lambda bid, token: call("POST", f"/api/v1/bookings/{bid}/confirm", token=token)
listed = lambda token, q: [x["id"] for x in call("GET", "/api/v1/bookings?" + q, token=token)[1]["items"]]

j1, j2, j3, j4 = book(a, at(8)), book(b, at(10)), book(c, at(12)), book(a, at(14))
advance_to(day - timedelta(hours=4, minutes=5)); sweep()
check("the evening before at 19:55: no reminder yet", "job_soon" not in told(a, j1))
advance_to(day - timedelta(hours=4)); sweep(); sweep()
check("a job at 08:00: both sides are reminded once, at 20:00 the evening before", told(a, j1).count("job_soon") == 1 and told(prov, j1).count("job_soon") == 1)
check("a job later in the day is not reminded of yet", "job_soon" not in told(b, j2))
advance_to(at(8)); sweep(); sweep()
check("a job at 10:00: reminded once, 2 hours before", told(b, j2).count("job_soon") == 1 and "job_soon" not in told(c, j3))
advance_to(at(9)); sweep(); sweep()
check("one hour late: the provider is asked once if they started", told(prov, j1).count("job_start_reminder") == 1)
check("jobs that are not late are left alone", "job_start_reminder" not in told(prov, j2))
start(j2) if now() >= at(9) else None
check("a job started early is not asked about", view(j2, prov)["status"] == "in_progress")
advance_to(at(12)); sweep(); sweep()
check("one hour after the end: the provider is asked once to mark it done", told(prov, j2).count("job_done_reminder") == 1 and "job_start_reminder" not in told(prov, j2))
check("the customer is not asked yet", not view(j1, a)["askDone"] and "job_question" not in told(a, j1))
check("before the question, the customer cannot confirm a job that was not started", confirm(j1, a)[0] >= 400 and view(j1, a)["status"] == "paid")

advance_to(at(8) + timedelta(hours=24)); sweep(); sweep()
check("a day late: the customer is asked once if the job was done", view(j1, a)["askDone"] and told(a, j1).count("job_question") == 1)
check("the provider sees that the customer is asked", view(j1, prov)["askDone"])
check("the job stays paid: the app decided nothing", view(j1, a)["status"] == "paid")
check("only the customer can answer", confirm(j1, prov)[0] == 403 and confirm(j1, stranger)[0] == 404)
s, r = confirm(j1, a)
check("yes, it's done: the job is completed and the provider hears it", s == 200 and r["status"] == "completed" and not r["askDone"] and "job_confirmed" in told(prov, j1) or print(s, r, told(prov, j1)))

advance_to(at(11) + timedelta(hours=24)); sweep()
check("a started job is asked about a day after its end", view(j2, b)["askDone"])
s, r = done(j2)
check("the provider can still mark it done: the question goes away and the normal 48 hours start", s == 200 and r["status"] == "awaiting_confirmation" and not view(j2, b)["askDone"])

advance_to(at(14) + timedelta(hours=24)); sweep()
check("the other two are asked", view(j3, c)["askDone"] and view(j4, a)["askDone"])
s, r = call("POST", f"/api/v1/bookings/{j4}/report", {"reason": "Nobody came to my house."}, a)
check("no: the customer reports it and the money waits for an admin", s == 200 and view(j4, a)["status"] == "disputed" and not view(j4, a)["askDone"] or print(s, r))

advance_to(at(12) + timedelta(hours=71)); sweep()
check("47 hours without an answer: still asking", view(j3, c)["status"] == "paid")
advance_to(at(14) + timedelta(hours=73)); sweep(); sweep()
check("48 hours without an answer: an admin decides, and both sides hear it once", view(j3, c)["status"] == "disputed"
      and told(c, j3).count("job_checked") == 1 and told(prov, j3).count("job_checked") == 1)
check("the app says that nobody reported it", money(j3, c)["dispute"]["automatic"] and money(j3, prov)["dispute"]["automatic"] and not money(j4, a)["dispute"]["automatic"])
m = call("GET", "/api/v1/admin/money", token=admin)[1]
row = {d["bookingId"]: d for d in m["disputes"]}
check("the admin sees both, and which one the app opened", row[j3]["automatic"] and not row[j4]["automatic"])
s, r = call("POST", f"/api/v1/admin/disputes/{row[j3]['id']}/decision", {"decision": "refund", "refundAmount": None, "mark": False, "note": None}, admin)
check("the admin can send the money back", s == 200 and view(j3, c)["status"] == "refunded" or print(s, r))
check("the overview counts refunds to send", call("GET", "/api/v1/admin/overview", token=admin)[1]["attention"]["refundsToSend"] == len(r["refunds"]) > 0)

# Lists: what goes on and what is over
soon = (now().astimezone(pp) + timedelta(days=2)).replace(hour=9, minute=0, second=0, microsecond=0)
j5 = book(a, soon)
check("active=true gives only what goes on", listed(a, "active=true") == [j4, j5] or sorted(listed(a, "active=true")) == sorted([j4, j5]))
check("active=false gives only what is over", listed(a, "active=false") == [j1])
check("the provider's list is split the same way", j5 in listed(prov, "as=provider&active=true") and j1 not in listed(prov, "as=provider&active=true") and j1 in listed(prov, "as=provider&active=false"))
check("without it both come, as before", set(listed(a, "pageSize=100")) == {j1, j4, j5})

# Errors in the language of the app
def refused(language, path, body):
    req = urllib.request.Request(BASE + path, data=json.dumps(body).encode(), method="POST", headers={"Content-Type": "application/json", "Accept-Language": language, "Authorization": "Bearer " + a})
    try:
        urllib.request.urlopen(req); return None
    except urllib.error.HTTPError as e:
        return json.loads(e.read())

khmer = lambda text: any("\u1780" <= ch <= "\u17ff" for ch in text or "")
login = {"email": "nobody@camcare.test", "password": "wrong-password-1"}
km, en = refused("km", "/api/v1/auth/login", login), refused("en-US", "/api/v1/auth/login", login)
check("a wrong password is told in Khmer to a Khmer app, with the same code", khmer(km["title"]) and km["code"] == en["code"] and en["title"] == "The email or password is not correct.")
km = refused("km-KH", f"/api/v1/bookings/{j5}/confirm", {})
check("a broken rule too", khmer(km["detail"]) and khmer(km["title"]) or print(km))
print(f"\n{sum(results)} of {len(results)} passed")
