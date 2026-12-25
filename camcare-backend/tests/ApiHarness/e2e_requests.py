"""Many requests for one time: one customer cannot repeat a request, several customers can ask for the same time, and
when one of them pays the others are closed and told. Real HTTP against the harness."""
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
pt = otp("+85512800100"); prov = pt["accessToken"]
cat = [c for c in call("GET", "/api/v1/categories")[1] if "clean" in c["name"].lower()][0]
need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=prov)[1]
s, a = call("POST", "/api/v1/provider/application", {"businessName": "Same Time Cleaning", "type": "company", "bio": None, "categoryIds": [cat["id"]],
                                                   "documents": [{"docType": d, "fileKey": upload(prov, d)} for d in need]}, prov)
pid = a["providerId"]
call("POST", f"/api/v1/admin/provider-applications/{pid}/decision", {"approve": True}, admin)
prov = f"test.{pid}.customer+provider.otp"
s, svc = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "Deep clean", "bookingType": "fixed_price", "basePrice": 40, "currency": "USD", "durationMinutes": 120}, prov)
days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"]
call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "07:00:00", "end": "20:00:00"} for d in days]}, prov)
call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Chamkar Mon"]}, prov)
cust = otp("+85512800200")["accessToken"]
call("PATCH", "/api/v1/me", {"displayName": "Money Customer"}, cust)
check("setup: a verified provider with a fixed-price service, and customer A", s == 201 and svc.get("id"))

b_ = f"test.{uuid.uuid4()}.customer.otp"
c_ = f"test.{uuid.uuid4()}.customer.otp"


def at(day, hour, minute=0):
    d = (now().astimezone(pp) + timedelta(days=day)).date()
    return datetime(d.year, d.month, d.day, hour, minute, tzinfo=pp)


def ask(token, start, service=None):
    body = {"serviceId": service or svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": None}
    if start is not None:
        body |= {"preferredStart": start.isoformat(), "preferredEnd": (start + timedelta(hours=2)).isoformat()}
    return call("POST", "/api/v1/bookings", body, token)


def view(bid, token):
    return call("GET", f"/api/v1/bookings/{bid}", token=token)[1]


def pay(bid, token):
    s, p = call("POST", f"/api/v1/bookings/{bid}/payments/khqr", token=token)
    call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=token)
    return call("GET", f"/api/v1/payments/{p['id']}", token=token)[1]


# ---------- 1. The same customer ----------
nine = at(3, 9)
s, a1 = ask(cust, nine)
check("customer A asks for 9:00", s == 201)
s, e = ask(cust, nine)
check("the same request again is refused, and names the booking that is waiting", s == 409 and e["code"] == "booking.already_requested" and a1["code"] in e["title"])
s, e = ask(cust, at(3, 10))
check("a time that overlaps it is refused too (10:00, the job takes 2 hours)", s == 409 and e["code"] == "booking.already_requested")
s, a2 = ask(cust, at(3, 11))
check("a time right after it is fine (11:00)", s == 201)
call("POST", f"/api/v1/bookings/{a2['id']}/cancel", {"reason": "Not needed"}, cust)
s, a2 = ask(cust, at(3, 11))
check("after cancelling, the same time can be asked for again", s == 201)
call("POST", f"/api/v1/bookings/{a2['id']}/cancel", {"reason": "Not needed"}, cust)

# ---------- 2. Three customers, one time ----------
s, b1 = ask(b_, nine)
s2, c1 = ask(c_, nine)
check("customers B and C can ask for the same time", s == 201 and s2 == 201)
v = view(a1["id"], prov)
check("the provider sees that 2 other customers want this time", v["othersWaiting"] == 2 and v["timeHeld"] is False)
check("a customer does not see how many others asked", view(a1["id"], cust)["othersWaiting"] == 0)
s, _ = call("POST", f"/api/v1/bookings/{a1['id']}/accept", token=prov)
check("the provider accepts A", s == 200)
s, e = call("POST", f"/api/v1/bookings/{b1['id']}/accept", token=prov)
check("accepting B now is refused with a clear reason", s == 409 and e["code"] == "booking.time_held")
check("B still waits, and both sides see that the time is held", view(b1["id"], b_)["status"] == "requested" and view(b1["id"], b_)["timeHeld"] and view(b1["id"], prov)["timeHeld"])
s, e = ask(f"test.{uuid.uuid4()}.customer.otp", nine)
check("nobody new can ask for the held time", s == 409 and e["code"] == "booking.slot_unavailable")

# A does not pay: the time opens again and B can be accepted
call("POST", "/test/advance/16")
call("POST", "/test/timeouts")  # the job the server runs every minute
check("after 15 minutes without payment A's booking expires", view(a1["id"], cust)["status"] == "expired")
check("B is still waiting and the time is free again", view(b1["id"], b_)["status"] == "requested" and not view(b1["id"], b_)["timeHeld"])
s, _ = call("POST", f"/api/v1/bookings/{b1['id']}/accept", token=prov)
check("the provider can now accept B", s == 200)

# B pays: C is closed and told
p = pay(b1["id"], b_)
check("B pays", p["status"] == "succeeded" and view(b1["id"], b_)["status"] == "paid")
v = view(c1["id"], c_)
check("C's request is closed at once, with the reason", v["status"] == "declined" and "another booking" in v["cancelReason"])
alerts = call("GET", "/api/v1/notifications", token=c_)[1]
check("C is told straight away", any(x["bookingId"] == c1["id"] and x["kind"] == "booking_declined" and "$" not in (x["body"] or "") for x in alerts["items"]))
s, _ = call("POST", f"/api/v1/bookings/{c1['id']}/accept", token=prov)
check("the provider cannot accept C any more", s in (409, 422))

# ---------- 3. Quotation service without a time ----------
s, quote = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "Big clean", "bookingType": "quote_based", "currency": "USD"}, prov)
s1, q1 = ask(cust, None, quote["id"])
s2, e = ask(cust, None, quote["id"])
check("one open request for a quotation service without a time", s1 == 201 and s2 == 409 and e["code"] == "booking.already_requested")
s, _ = ask(b_, None, quote["id"])
check("another customer can ask for the same quotation service", s == 201)

# ---------- 4. At most five waiting ----------
made = [ask(c_, at(d, 9))[0] for d in range(5, 10)]
s, e = ask(c_, at(11, 9))
check("a customer can have 5 requests waiting, not 6", made == [201] * 5 and s == 409 and e["code"] == "booking.too_many_waiting")

print(f"\n{sum(results)}/{len(results)} passed")
raise SystemExit(0 if all(results) else 1)
