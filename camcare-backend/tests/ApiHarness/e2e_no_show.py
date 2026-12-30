"""The provider doesn't come: "I'm coming", the warning to the customer, cancelling for free, "nobody came", the provider's answer, the refund without one, and 2 marks. Real HTTP against the harness."""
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
p2 = otp("+85512900402")["accessToken"]
s2, app2 = call("POST", "/api/v1/provider/application", {"businessName": "Second Hands", "type": "company", "bio": None, "categoryIds": [cat["id"]],
                                                         "documents": [{"docType": d, "fileKey": upload(p2, d)} for d in need]}, p2)
pid2 = app2["providerId"]
call("POST", f"/api/v1/admin/provider-applications/{pid2}/decision", {"approve": True}, admin)
p2 = f"test.{pid2}.customer+provider.otp"
call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "AC repair", "bookingType": "fixed_price", "basePrice": 20, "currency": "USD", "durationMinutes": 60}, p2)
call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "07:00:00", "end": "20:00:00"} for d in days]}, p2)
call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Chamkar Mon"]}, p2)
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

coming = lambda bid, token=None: call("POST", f"/api/v1/bookings/{bid}/coming", token=token or prov)
came = lambda bid, token: call("POST", f"/api/v1/bookings/{bid}/came", token=token)
nobody = lambda bid, token: call("POST", f"/api/v1/bookings/{bid}/nobody-came", token=token)
answer = lambda bid, fields, photo=None, token=None: form(f"/api/v1/bookings/{bid}/nobody-came/answer", token or prov, fields, photo)
cancel = lambda bid, token: call("POST", f"/api/v1/bookings/{bid}/cancel", {"reason": "Not needed"}, token)
others = lambda bid, token: call("GET", f"/api/v1/bookings/{bid}/alternatives", token=token)
record = lambda token: call("GET", "/api/v1/provider/record", token=token)[1]
code = lambda r: r[1].get("code") if isinstance(r[1], dict) else None

j1, j2, j3, j4, j5, j6 = book(a, at(9)), book(b, at(10)), book(c, at(11)), book(a, at(12)), book(b, at(13)), book(c, at(15))
v = view(j1, prov)
check("the provider's page knows from when it can be confirmed", v["confirmFrom"] and v["lateFrom"] and v["askCameFrom"] is None and view(j1, a)["confirmFrom"] is None and view(j1, a)["unconfirmedFrom"])
check("two days before is too early to say it", code(coming(j1)) == "booking.confirm_too_early")

advance_to(at(7)); sweep()
check("2 hours before: the provider is asked", "job_soon" in told(prov, j1))
check("only the provider of the job can say it", coming(j1, p2)[0] == 404 and coming(j1, a)[0] == 403)
s, r = coming(j1); coming(j1)
check("I'm coming: saved, and the customer hears it once", s == 200 and r["providerConfirmedAt"] and r["confirmFrom"] is None and told(a, j1).count("job_coming") == 1 or print(s, r))
advance_to(at(8)); sweep(); sweep()
check("a confirmed job gives no warning", "job_not_confirmed" not in told(a, j1) and view(j1, a)["unconfirmedFrom"] is None)
s, r = call("POST", f"/api/v1/bookings/{j1}/cancel", {"reason": "The provider did not confirm in time."}, a)
check("leaving as 'not confirmed' just after they confirmed: nothing is cancelled", s == 409 and r["code"] == "booking.now_confirmed" and view(j1, a)["status"] == "paid" or print(s, r))
check("an hour before a confirmed job, cancelling costs 20%", money(j1, a)["cancellation"]["providerKeeps"] == 3)
advance_to(at(8) + timedelta(minutes=30)); sweep(); sweep()
check("90 minutes before: the provider is asked once more", told(prov, j2).count("job_ask_coming") == 1 and "job_not_confirmed" not in told(b, j2))
check("before the warning a late cancellation still costs 20%", money(j2, b)["cancellation"]["providerKeeps"] == 3)
advance_to(at(9)); sweep(); sweep()
check("an hour before, still not said: the customer is warned once", told(b, j2).count("job_not_confirmed") == 1)
t = money(j2, b)["cancellation"]
check("and can leave for free", t["allowed"] and t["refund"] == 15 and t["providerKeeps"] == 0 and t["freeUntil"] is None)
s, r = cancel(j2, b)
check("leaving gives everything back", s == 200 and sum(x["amount"] for x in money(j2, b)["refunds"]) == 15 or print(s, r))
s, r = others(j2, b)
check("then other providers who are free today, not the same one", s == 200 and r["freeToday"] and [p["providerId"] for p in r["providers"]] == [pid2] or print(s, r))
check("no mark for the provider", record(prov)["marks"] == [])

advance_to(at(9) + timedelta(minutes=15)); sweep(); sweep()
check("15 minutes late: the provider is told once", told(prov, j1).count("job_start_reminder") == 1 and "job_ask_came" not in told(a, j1))
check("nobody came: not before 30 minutes", code(nobody(j1, a)) == "booking.nobody_came_early" and code(came(j1, a)) == "problem.not_open")
advance_to(at(9) + timedelta(minutes=30)); sweep(); sweep()
check("30 minutes late: the customer is asked once", told(a, j1).count("job_ask_came") == 1)
check("cancelling is no longer the way, so it can't cost anything", not money(j1, a)["cancellation"]["allowed"] and code(cancel(j1, a)) == "booking.nobody_came_instead")
check("only the customer can answer", came(j1, prov)[0] == 403 and nobody(j1, prov)[0] == 403 and nobody(j1, stranger)[0] == 404)
s, r = came(j1, a)
check("yes, they came: the job is in progress and the provider hears it", s == 200 and r["status"] == "in_progress" and "job_started_by_customer" in told(prov, j1))
check("a second tap changes nothing", came(j1, a)[0] == 200)

coming(j3)
advance_to(at(11) + timedelta(minutes=31)); sweep()
s, r = nobody(j3, c)
d = r["dispute"]
check("nobody came: the money waits and the provider has 2 hours", s == 200 and view(j3, c)["status"] == "disputed" and d["kind"] == "nobody_came" and d["refundIfAgreed"] == 15
      and timedelta(minutes=118) < datetime.fromisoformat(d["answerBy"]) - now() <= timedelta(hours=2) and "nobody_came" in told(prov, j3) or print(s, r))
check("it can be said once", nobody(j3, c)[0] >= 400)
check("the customer sees who is free today while they wait", others(j3, c)[1]["freeToday"])
check("the customer can't answer for the provider, or as if the provider had reported it", answer(j3, {"came": "false"}, token=c)[0] == 403 and form(f"/api/v1/bookings/{j3}/problem/answer", c, {"agrees": "true"})[0] == 409)
check("an admin does not see it yet", j3 not in [x["bookingId"] for x in call("GET", "/api/v1/admin/money", token=admin)[1]["disputes"]])
s, r = answer(j3, {"came": "false"})
check("the provider says it is right: everything goes back", s == 200 and view(j3, c)["status"] == "cancelled" and view(j3, c)["cancelReason"] == "The provider did not come."
      and sum(x["amount"] for x in money(j3, c)["refunds"]) == 15 and "no_show_refund" in told(c, j3) and "no_show_marks" in told(prov, j3) or print(s, r))
rec = record(prov)
check("it counts as 2 marks", [(m["reason"], m["points"]) for m in rec["marks"]] == [("no_show", 2)] and not rec["paused"] or print(rec))

advance_to(at(12) + timedelta(minutes=31)); sweep()
nobody(j4, a)
check("I came needs a few words", answer(j4, {"came": "true", "text": "I came"})[0] == 422)
s, r = answer(j4, {"came": "true", "text": "I did the job, but forgot to start it."}, png(1))
check("I came: an admin decides", s == 200 and r["dispute"]["providerResponse"] and "nobody_came_denied" in told(a, j4) and view(j4, a)["status"] == "disputed" or print(s, r))
check("the provider answers once", answer(j4, {"came": "false"})[0] == 409)
row = [x for x in call("GET", "/api/v1/admin/money", token=admin)[1]["disputes"] if x["bookingId"] == j4]
check("the admin reads both sides and sees the photo", row and row[0]["kind"] == "nobody_came" and row[0]["providerResponse"] and row[0]["providerPhotoUrl"] and row[0]["recentMarks"] == 2 or print(row))
s, r = call("POST", f"/api/v1/admin/disputes/{row[0]['id']}/decision", {"decision": "refund", "refundAmount": None, "mark": False, "note": None}, admin)
check("a refund goes by whose fault it was", s == 422 and r["code"] == "dispute.choose_fault")
s, r = call("POST", f"/api/v1/admin/disputes/{row[0]['id']}/decision", {"decision": "release", "refundAmount": None, "mark": False, "note": "The photo shows the finished work"}, admin)
check("the job was done: the provider is paid, with no mark", s == 200 and view(j4, a)["status"] == "completed" and len(record(prov)["marks"]) == 1 or print(s, r))

advance_to(at(13) + timedelta(minutes=31)); sweep()
nobody(j5, b)
advance_to(at(15) + timedelta(minutes=25)); sweep()
check("before the 2 hours are over nothing happens", view(j5, b)["status"] == "disputed")
s, r = call("POST", f"/api/v1/bookings/{j6}/done", token=prov)
check("I finished this job: not before its end", s == 422 or print(s, r))
advance_to(at(15) + timedelta(minutes=33)); sweep(); sweep()
check("no answer in 2 hours: everything goes back by itself, once", view(j5, b)["status"] == "cancelled" and [x["amount"] for x in money(j5, b)["refunds"]] == [15] and told(b, j5).count("no_show_refund") == 1)
rec = record(prov)
check("4 points: new customers can't find the provider", rec["paused"] and sum(m["points"] for m in rec["marks"]) == 4 or print(rec))

o = money(j6, prov)["problemOptions"]
check("'I can't do it' after the job's time counts 2 as well", [x["marks"] for x in o if x["kind"] == "cant_do"] == [2])
advance_to(at(16)); sweep()
s, r = call("POST", f"/api/v1/bookings/{j6}/done", token=prov)
check("a forgotten job: done in one step after its end", s == 200 and r["status"] == "awaiting_confirmation" or print(s, r))
print(f"\n{sum(results)} of {len(results)} passed")
