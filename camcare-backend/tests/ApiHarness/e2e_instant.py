"""Instant booking: a fixed-price job is booked by paying, without an answer from the provider, unless they switch it off.
And price requests: when one customer pays for a time, the others who wanted it are closed and told. Real HTTP against the harness."""
import binascii, json, uuid, urllib.request, urllib.error, urllib.parse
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

# Setup: a verified cleaning provider with a $40 service (12% commission = $4.80, provider earns $35.20) and a customer.
pt = otp("+85512900100"); prov = pt["accessToken"]
cat = [c for c in call("GET", "/api/v1/categories")[1] if "clean" in c["name"].lower()][0]
need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=prov)[1]
s, a = call("POST", "/api/v1/provider/application", {"businessName": "Instant Cleaning", "type": "company", "bio": None, "categoryIds": [cat["id"]],
                                                   "documents": [{"docType": d, "fileKey": upload(prov, d)} for d in need]}, prov)
pid = a["providerId"]
call("POST", f"/api/v1/admin/provider-applications/{pid}/decision", {"approve": True}, admin)
prov = f"test.{pid}.customer+provider.otp"
s, svc = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "Deep clean", "bookingType": "fixed_price", "basePrice": 40, "currency": "USD", "durationMinutes": 120}, prov)
days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"]
s, plan = call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "07:00:00", "end": "20:00:00"} for d in days]}, prov)
call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Chamkar Mon"]}, prov)
s, quote = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "Big clean", "bookingType": "quote_based", "currency": "USD", "durationMinutes": 120}, prov)
a, b, c, d = (f"test.{uuid.uuid4()}.customer.otp" for _ in range(4))
day = (now().astimezone(pp) + timedelta(days=3)).replace(hour=0, minute=0, second=0, microsecond=0)
at = lambda hour, plus=0: day + timedelta(days=plus, hours=hour)


def ask(token, start, service=None):
    return call("POST", "/api/v1/bookings", {"serviceId": service or svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "Two rooms",
                                              "preferredStart": start.isoformat(), "preferredEnd": (start + timedelta(hours=2)).isoformat()}, token)


view = lambda bid, token: call("GET", f"/api/v1/bookings/{bid}", token=token)[1]
told = lambda token, bid: [x for x in call("GET", "/api/v1/notifications", token=token)[1]["items"] if x["bookingId"] == bid]
free = lambda start: next(x["available"] for x in call("GET", f"/api/v1/services/{svc['id']}/availability?date={start.date().isoformat()}&include=taken")[1]
                          if datetime.fromisoformat(x["start"].replace("Z", "+00:00")) == start)


def pay(bid, token):
    p = call("POST", f"/api/v1/bookings/{bid}/payments/khqr", token=token)[1]
    call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=token)
    call("GET", f"/api/v1/payments/{p['id']}", token=token)
    return view(bid, token)


# ---------- Fixed price: paying books the job ----------
shown = [x for x in call("GET", f"/api/v1/providers/{pid}")[1]["services"]]
check("instant booking is on for a new provider, and shown on the fixed-price service only",
      plan["instantBooking"] is True and [x["instantBooking"] for x in shown if x["id"] == svc["id"]] == [True] and [x["instantBooking"] for x in shown if x["id"] == quote["id"]] == [False])
s, one = ask(a, at(9))
check("a customer books and can pay at once, without waiting for the provider", s == 201 and one["status"] == "payment_pending" and view(one["id"], a)["total"] == 40)
check("the provider is not told before it is paid, and sees no address", told(prov, one["id"]) == [] and view(one["id"], prov)["addressLine"] is None)
s, e = ask(b, at(9))
check("the time is held: grey for everyone else", s == 409 and e["code"] == "booking.slot_unavailable" and free(at(9)) is False)
s, e = ask(a, at(13))
check("one unpaid booking at a time, so nobody can block a day for free", s == 409 and e["code"] == "booking.pay_first")
call("POST", f"/api/v1/bookings/{one['id']}/cancel", {"reason": "Wrong day"}, a)
check("cancelled before paying: the time is free again and the provider never hears of it", free(at(9)) is True and told(prov, one["id"]) == [])
s, two = ask(b, at(9))
v = pay(two["id"], b)
news = told(prov, two["id"])
check("paid: the job is booked and the provider gets one alert, a new paid job", v["status"] == "paid" and [x["kind"] for x in news] == ["booking_paid"] and news[0]["title"].split(":")[0].split("៖")[0] in ("New paid job", "ការងារថ្មីបានបង់ប្រាក់"))
check("now the provider sees the address", view(two["id"], prov)["addressLine"] == "Street 63")
s, three = ask(c, at(13))
call("POST", "/test/advance/16"); call("POST", "/test/timeouts")
v = view(three["id"], c)
check("not paid within 15 minutes: the booking ends and the time is free again", v["status"] == "expired" and v["cancelReason"] == "The payment was not completed in time." and free(at(13)) is True)

# ---------- The provider's switch ----------
s, plan = call("PUT", "/api/v1/provider/schedule/instant-booking", {"enabled": False}, prov)
s2, four = ask(c, at(13))
check("switched off: the request waits for the provider, who is told", s == 200 and plan["instantBooking"] is False and four["status"] == "requested" and [x["kind"] for x in told(prov, four["id"])] == ["booking_requested"])
check("a customer cannot change it", call("PUT", "/api/v1/provider/schedule/instant-booking", {"enabled": True}, c)[0] == 403)
call("PUT", "/api/v1/provider/schedule/instant-booking", {"enabled": True}, prov)

# ---------- Price requests for one time ----------
def price(bid, start, amount=30):
    return call("POST", f"/api/v1/bookings/{bid}/quotation", {
        "lines": [{"kind": "labor", "description": "Clean", "quantity": 1, "unitPrice": amount}], "validUntil": (start + timedelta(days=1)).isoformat(),
        "proposedStart": start.isoformat(), "proposedEnd": (start + timedelta(hours=2)).isoformat()}, prov)


answer = lambda bid, q, token: call("POST", f"/api/v1/bookings/{bid}/quotation/{q['versions'][-1]['id']}/decision", {"decision": "accept"}, token)
ids = [ask(t, at(14, 1), quote["id"])[1]["id"] for t in (a, b, c, d)]
s, e = price(ids[0], at(9))
check("a price cannot be for a time that has a paid job", s == 409 and e["code"] == "quotation.time_taken" and view(ids[0], a)["status"] == "requested")
qa = price(ids[0], at(14, 1))[1]
qb = price(ids[1], at(14, 1))[1]
qd = price(ids[3], at(17, 1))[1]  # the same day, another time
check("the first to accept gets the time", answer(ids[0], qa, a)[1]["status"] == "payment_pending")
s, e = answer(ids[1], qb, b)
check("the other hears that someone is paying, and keeps their price", s == 409 and e["code"] == "booking.time_held" and view(ids[1], b)["status"] == "quoted")
pay(ids[0], a)
gone = [view(ids[1], b), view(ids[2], c)]
check("once it is paid, a waiting request and a price for that time close by themselves",
      [x["status"] for x in gone] == ["declined", "declined"] and all(x["cancelReason"] == "The provider took another booking for this time." for x in gone))
check("both customers are told", all(any(x["kind"] == "booking_declined" for x in told(t, i)) for t, i in ((b, ids[1]), (c, ids[2]))))
chat = call("POST", f"/api/v1/bookings/{ids[2]}/conversation", token=c)[1]
lines = call("GET", f"/api/v1/conversations/{chat['id']}/messages", token=c)[1]
check("the chat says so too, and the request's card is closed", lines[0]["body"] == "The provider took another booking for this time." and next(x for x in lines if x.get("request"))["request"]["status"] == "declined")
check("a price for another time stays open", view(ids[3], d)["status"] == "quoted" and answer(ids[3], qd, d)[1]["status"] == "payment_pending")
s, other = call("GET", f"/api/v1/bookings/{ids[2]}/alternatives", token=c)
check("and other providers of that kind of work are offered", s == 200 and other["categoryId"] == cat["id"])

print(f"\n{sum(results)}/{len(results)} passed")
raise SystemExit(0 if all(results) else 1)
