"""Report a problem on a paid job: what the provider can say, what the customer answers, what an admin decides, marks, and the question after the job. Real HTTP against the harness."""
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


TEXT = "The compressor is broken and this model has no spare part."
report = lambda bid, kind, text=TEXT, photo=None, token=None: form(f"/api/v1/bookings/{bid}/problem", token or prov, {"kind": kind, "text": text}, photo)
answer = lambda bid, agrees, token, text="", photo=None: form(f"/api/v1/bookings/{bid}/problem/answer", token, {"agrees": str(agrees).lower(), "text": text}, photo)
queue = lambda: call("GET", "/api/v1/admin/money", token=admin)[1]
waiting = lambda bid: next((d for d in queue()["disputes"] if d["bookingId"] == bid), None)
fault = lambda did, who, note=None, token=None: call("POST", f"/api/v1/admin/disputes/{did}/fault", {"fault": who, "note": note}, token or admin)
earned = lambda: next((x["earned"] for x in call("GET", "/api/v1/provider/payouts", token=prov)[1]["balances"]), 0)

# ---------- "I can't do this job" ----------
j1 = book(a, at(9))
s, e = call("POST", f"/api/v1/bookings/{j1}/cancel", {"reason": "Something else came up"}, prov)
check("a paid job can't simply be cancelled by the provider (422 booking.report_instead)", s == 422 and e["code"] == "booking.report_instead" and view(j1, prov)["status"] == "paid")
m = money(j1, prov)
check("the provider's form has three choices with what each does to the $15",
      [(o["kind"], o["refund"], o["providerKeeps"]) for o in m["problemOptions"]] == [("cant_do", 15, 0), ("cant_repair", 15, 0), ("customer_absent", 12, 3)])
check("two days before the job only the first can be chosen", [o["allowed"] for o in m["problemOptions"]] == [True, False, False])
check("the customer doesn't see those choices", money(j1, a)["problemOptions"] is None)
check("the customer, a stranger and a guest can't report as the provider", report(j1, "cant_do", token=a)[0] == 403 and report(j1, "cant_do", token=stranger)[0] in (403, 404) and call("POST", f"/api/v1/bookings/{j1}/problem", raw=b"", ctype="multipart/form-data; boundary=x")[0] == 401)
check("an unknown kind and a text that is too short are refused", report(j1, "bored")[0] == 400 and report(j1, "cant_do", "No time")[0] == 422)
s, m = report(j1, "cant_do", "My motorbike broke down today")
v = view(j1, a)
check("'I can't do this job' needs no photo and no question: cancelled at once", s == 200 and v["status"] == "cancelled" and v["cancelledByProvider"] is True and v["cancelReason"] == "My motorbike broke down today")
check("the customer is owed all $15, and the provider earns nothing", [r["amount"] for r in money(j1, a)["refunds"]] == [15] and earned() == 0)
check("the provider sees the mark on this job, the customer doesn't", m["marked"] is True and money(j1, a)["marked"] is False)
check("the customer is told", "booking_cancelled" in told(a, j1) or "cancelled_by_provider" in told(a, j1))
check("it can't be reported twice", report(j1, "cant_do")[0] in (409, 422))

# ---------- "It can't be repaired", and the customer agrees ----------
j2 = book(a, at(11))
check("'can't be repaired' is refused before the provider can be there (422 problem.too_early)", report(j2, "cant_repair", photo=png())[1]["code"] == "problem.too_early")
advance_to(at(10) + timedelta(minutes=5))
s, e = report(j2, "cant_repair")
check("without a photo it is refused (422 problem.photo)", s == 422 and e["code"] == "problem.photo")
check("something that is not a photo is refused", report(j2, "cant_repair", photo=b"hello there")[0] == 422 and view(j2, a)["status"] == "paid")
s, m = report(j2, "cant_repair", photo=png())
check("an hour before the job it can be reported, with a photo", s == 200 and m["dispute"]["kind"] == "cant_repair" and view(j2, a)["status"] == "disputed")
d = money(j2, a)["dispute"]
check("the customer sees the words, the photo, what they get back, and until when they can answer",
      d["reason"] == TEXT and d["providerPhotoUrl"] and d["refundIfAgreed"] == 15 and d["providerKeepsIfAgreed"] == 0 and d["isOpen"]
      and abs((datetime.fromisoformat(d["answerBy"]) - now() - timedelta(hours=24)).total_seconds()) < 120)
with urllib.request.urlopen(d["providerPhotoUrl"]) as r:
    check("the photo opens", r.status == 200 and r.headers["Content-Type"] == "image/png")
check("the customer is asked in an alert", "provider_report" in told(a, j2))
check("the admin isn't asked while the customer still has time", waiting(j2) is None and fault(d["id"], "nobody")[1]["code"] == "problem.waiting")
check("only the customer can answer", answer(j2, True, prov)[0] in (403, 422) and answer(j2, True, stranger)[0] in (403, 404))
check("nothing is owed while it is open", money(j2, a)["refunds"] == [])
s, m = answer(j2, True, a)
v = view(j2, a)
check("yes: the job is closed and all $15 is owed, without an admin", s == 200 and v["status"] == "cancelled" and not v["cancelledByProvider"] and [r["amount"] for r in m["refunds"]] == [15] and m["dispute"]["fault"] == "nobody")
check("no mark, and the provider is told", money(j2, prov)["marked"] is False and "report_agreed" in told(prov, j2))
check("answering again is refused", answer(j2, False, a, "I changed my mind about this")[0] == 409)

# ---------- "The customer isn't home", and the customer agrees ----------
j3 = book(b, at(15))
advance_to(at(14) + timedelta(minutes=5))
check("'isn't home' can't be said before the time of the job", report(j3, "customer_absent", "Nobody opens the door", png())[1]["code"] == "problem.too_early")
advance_to(at(15))
s, m = report(j3, "customer_absent", "Nobody opens the door", png())
check("from the time of the job it can", s == 200 and m["dispute"]["refundIfAgreed"] == 12 and m["dispute"]["providerKeepsIfAgreed"] == 3)
before = earned()
s, m = answer(j3, True, b)
check("yes: $12 back, and the provider keeps $3 with no commission", s == 200 and [r["amount"] for r in m["refunds"]] == [12] and earned() - before == 3 and money(j3, prov)["marked"] is False)

# ---------- The customer doesn't agree: an admin decides ----------
def reported(token, start, kind="cant_repair"):
    bid = book(token, start)
    advance_to(start)
    report(bid, kind, photo=png())
    return bid

j4 = reported(b, at(33))
check("no without saying why is refused", answer(j4, False, b, "no")[0] == 422)
s, m = answer(j4, False, b, "He never opened the unit and wanted cash", png())
d = m["dispute"]
check("no: both sides are kept, with both photos, and the money stays", s == 200 and d["customerAgreed"] is False and d["customerPhotoUrl"] and d["isOpen"] and m["refunds"] == [])
check("the provider sees the customer's side too, and is told", money(j4, prov)["dispute"]["customerResponse"] == "He never opened the unit and wanted cash" and "report_not_agreed" in told(prov, j4))
w = waiting(j4)
check("the admin sees both sides, both photos, the marks this month and what the provider would keep",
      w["kind"] == "cant_repair" and w["reason"] == TEXT and w["customerResponse"] and w["providerPhotoUrl"] and w["customerPhotoUrl"] and w["recentMarks"] == 1 and w["providerKeeps"] == 3)
check("only an admin with a second factor decides", fault(w["id"], "provider", token=admin_nomfa)[0] == 403 and fault(w["id"], "provider", token=prov)[0] == 403)
s, e = call("POST", f"/api/v1/admin/disputes/{w['id']}/decision", {"decision": "release"}, admin)
check("the decision for the customer's own reports doesn't fit here", s == 422 and e["code"] == "dispute.choose_fault")
s, _ = fault(w["id"], "provider", "The photo shows a unit that was not opened.")
m = money(j4, b)
check("the provider's fault: all $15 back, the note for both, and a mark", s == 200 and [r["amount"] for r in m["refunds"]] == [15] and m["dispute"]["fault"] == "provider" and m["dispute"]["adminNote"].startswith("The photo") and money(j4, prov)["marked"])
check("the customer sees that the provider didn't do it, and both are told", view(j4, b)["cancelledByProvider"] is True and "dispute_decided" in told(b, j4) and "dispute_decided" in told(prov, j4))
check("it can't be decided twice, and it left the queue", fault(w["id"], "customer")[0] == 409 and waiting(j4) is None)

# ---------- The customer doesn't answer ----------
j5 = reported(c, at(37), "customer_absent")
advance_to(now() + timedelta(hours=24))
w = waiting(j5)
check("after 24 hours without an answer it goes to the admin", w is not None and w["customerResponse"] is None and w["recentMarks"] == 2)
before = earned()
fault(w["id"], "customer")
check("the customer's fault: $12 back, $3 for the provider, no mark", [r["amount"] for r in money(j5, c)["refunds"]] == [12] and earned() - before == 3 and money(j5, prov)["marked"] is False)

j6 = reported(c, at(81))
advance_to(now() + timedelta(hours=25))
did = waiting(j6)["id"]
check("a late yes still counts while no admin has decided", answer(j6, True, c)[0] == 200 and waiting(j6) is None and fault(did, "provider")[0] == 409)

# ---------- With extra work already paid, and extra work still open ----------
day2 = at(24 * 5)
j7 = book(a, day2 + timedelta(hours=9))
advance_to(day2 + timedelta(hours=9))
call("POST", f"/api/v1/bookings/{j7}/start", token=prov)
x = ask(j7, "New drain pipe", 6, 2)[1]
p = call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=a)[1]
call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=a)
call("GET", f"/api/v1/payments/{p['id']}", token=a)
ask(j7, "Clean the outdoor unit", 5, 0)
s, m = report(j7, "customer_absent", "He told me to stop and leave", png())
total = view(j7, a)["total"]
check("during a job: the 20% counts on everything that was paid", s == 200 and total == 23 and m["dispute"]["providerKeepsIfAgreed"] == 4.6 and m["dispute"]["refundIfAgreed"] == 18.4)
check("extra work that was not paid yet is taken back", [i["status"] for i in extras(j7, a)[1]["items"]].count("asked") == 0 and len(extras(j7, a)[1]["items"]) == 2)
answer(j7, False, a, "He broke the pipe and then left")
fault(waiting(j7)["id"], "nobody")
check("nobody's fault: both payments go back", sorted(r["amount"] for r in money(j7, a)["refunds"]) == [8, 15])

# ---------- A customer's own report can give a mark too ----------
j8 = book(b, day2 + timedelta(hours=33))
advance_to(day2 + timedelta(hours=35))
call("POST", f"/api/v1/bookings/{j8}/report", {"reason": "Nobody came and nobody called me"}, b)
w = waiting(j8)
check("the customer's own report still goes straight to the admin", w["kind"] is None and w["reason"].startswith("Nobody came"))
check("whose fault doesn't fit a customer's report", fault(w["id"], "provider")[0] == 404)
s, _ = call("POST", f"/api/v1/admin/disputes/{w['id']}/decision", {"decision": "refund", "refundAmount": None, "note": None, "mark": True}, admin)
check("a full refund with a mark", s == 200 and [r["amount"] for r in money(j8, b)["refunds"]] == [15] and money(j8, prov)["marked"] is True)

# Three marks paused the provider (see e2e_record.py); the admin lets them go on, so the test can too.
pid = view(j8, prov)["providerId"]
check("three marks in 30 days paused the provider", call("GET", "/api/v1/provider/record", token=prov)[1]["paused"] is True)
call("POST", f"/api/v1/admin/provider-checks/{pid}", {"note": "Spoke with the provider"}, admin)

# ---------- After the job: "Did you pay the provider anything outside CamCare?" ----------
def finished(token, start):
    bid = book(token, start)
    advance_to(start)
    call("POST", f"/api/v1/bookings/{bid}/start", token=prov); call("POST", f"/api/v1/bookings/{bid}/done", token=prov)
    call("POST", f"/api/v1/bookings/{bid}/confirm", token=token)
    return bid

outside = lambda bid, token, **body: call("POST", f"/api/v1/bookings/{bid}/outside-payment", body, token)
j9 = book(a, day2 + timedelta(hours=57))
check("not asked before the job is done", money(j9, a)["askOutsidePayment"] is False and outside(j9, a, paid=False)[0] == 422)
advance_to(day2 + timedelta(hours=57))
call("POST", f"/api/v1/bookings/{j9}/start", token=prov); call("POST", f"/api/v1/bookings/{j9}/done", token=prov); call("POST", f"/api/v1/bookings/{j9}/confirm", token=a)
check("asked once the job is confirmed, and only the customer", money(j9, a)["askOutsidePayment"] is True and money(j9, prov)["askOutsidePayment"] is False)
check("the provider and strangers can't answer it", outside(j9, prov, paid=False)[0] in (403, 404) and outside(j9, stranger, paid=False)[0] == 404)
s, m = outside(j9, a, paid=False)
check("no: thank you, and not asked again", s == 200 and m["askOutsidePayment"] is False and outside(j9, a, paid=True, amount=5)[0] == 409)
j10 = finished(b, day2 + timedelta(hours=60))
check("yes needs an amount", outside(j10, b, paid=True)[0] == 422 and outside(j10, b, paid=True, amount=0)[0] == 422 and outside(j10, b, paid=True, amount=1.234)[0] == 422)
prior = told(prov, j10)
s, _ = outside(j10, b, paid=True, amount=5, note="He said it is cheaper in cash")
reports = call("GET", "/api/v1/admin/reports", token=admin)[1]
items = reports["items"] if isinstance(reports, dict) else reports
mine = [r for r in items if "cheaper in cash" in (r.get("details") or "")]
check("yes goes into the admin's reports, with the amount", s == 200 and len(mine) == 1 and mine[0]["reason"] == "pay_outside" and "$5" in mine[0]["details"])
check("the provider is told nothing and sees nothing", told(prov, j10) == prior and "outside" not in json.dumps({k: v for k, v in money(j10, prov).items() if k != "askOutsidePayment"}).lower())

# ---------- Both sides see it in the chat ----------
talk = cards(j2, a)
talk = talk["items"] if isinstance(talk, dict) else talk
check("the report and the answer are in the chat", any("can't be repaired" in (x.get("body") or "") for x in talk) and any("Agreed" in (x.get("body") or "") for x in talk))

print(f"\n{sum(results)} passed, {len(results) - sum(results)} failed")
raise SystemExit(0 if all(results) else 1)
