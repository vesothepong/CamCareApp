"""Extra work found during a job: asked by the provider, paid in the app or not done, and what it does to the money. Real HTTP against the harness."""
import json, uuid, urllib.request, urllib.error, urllib.parse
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
pt = otp("+85512900301"); prov = pt["accessToken"]
cat = [c for c in call("GET", "/api/v1/categories")[1] if "clean" in c["name"].lower()][0]
need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=prov)[1]
s, app = call("POST", "/api/v1/provider/application", {"businessName": "Fix It", "type": "company", "bio": None, "categoryIds": [cat["id"]],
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


one, two, three = book(a, at(9)), book(b, at(11)), book(c, at(13))

# ---------- Asking ----------
s, e = ask(one, "The fan motor is broken too", 3, 5)
check("not before the job is started", s == 422 and e["code"] == "extra.not_started")
advance_to(at(9)); call("POST", f"/api/v1/bookings/{one}/start", token=prov)
check("only the provider can ask, and only on their own job", ask(one, "Pay me more", 3, 0, a)[0] == 403 and ask(one, "Pay me more", 3, 0, stranger)[0] in (403, 404))
check("it needs a reason and a price", ask(one, "x", 3, 0)[1]["code"] == "extra.description" and ask(one, "The fan motor", 0, 0)[1]["code"] == "extra.amount" and ask(one, "The fan motor", -1, 5)[1]["code"] == "extra.amount")
s, x = ask(one, "The fan motor is broken too", 3, 5)
check("the provider asks $3 work and $5 parts for a new problem", s == 200 and x["amount"] == 8 and x["status"] == "asked")
check("the first price did not change", view(one, a)["total"] == 15)
card = [m for m in cards(one, a) if m.get("extra")][0]["extra"]
check("the customer gets an alert, and a card with what they paid already", "extra_asked" in told(a, one) and card["amount"] == 8 and card["alreadyPaid"] == 15)
check("one question at a time", ask(one, "And the pipe too", 5, 0)[1]["code"] == "extra.waiting")
s, e = call("POST", f"/api/v1/bookings/{one}/done", token=prov)
check("the job cannot be finished while it waits for an answer", s == 409 and e["code"] == "extra.waiting_answer")
check("others cannot see or answer it", extras(one, stranger)[0] == 404 and call("POST", f"/api/v1/extra-work/{x['id']}/decline", token=stranger)[0] == 404 and call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=stranger)[0] == 404)
check("the commission rate is only for the provider", extras(one, prov)[1]["commissionRate"] == 12 and extras(one, a)[1]["commissionRate"] is None)

# ---------- Paying ----------
s, p = call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=a)
s2, again = call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=a)
check("the customer gets a KHQR for exactly $8, and the same one again", s == 200 and p["amount"] == 8 and again["id"] == p["id"])
s, e = call("POST", f"/api/v1/extra-work/{x['id']}/withdraw", token=prov)
check("the provider cannot take it back while the customer is paying", s == 409 and e["code"] == "extra.paying")
call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=a)
s, p = call("GET", f"/api/v1/payments/{p['id']}", token=a)
v = view(one, prov)
check("paid: it joins the job, total $23", p["status"] == "succeeded" and v["total"] == 23 and extras(one, a)[1]["items"][0]["status"] == "paid")
check("commission on the work only: $1.80 + $0.36, the provider gets $20.84", v["commissionAmount"] == 2.16 and v["providerEarnings"] == 20.84)
check("the provider is told they can start", "extra_paid" in told(prov, one) and any(m["body"] == "Paid $8.00 for the extra work. The provider can start it." for m in cards(one, prov)))
s, e = call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=a)
check("it cannot be paid twice", s == 409 and e["code"] == "payment.not_due")
check("an answer is final", call("POST", f"/api/v1/extra-work/{x['id']}/decline", token=a)[1]["code"] == "extra.closed")
pays = [r for r in call("GET", "/api/v1/admin/payments?page=1&pageSize=50", token=admin)[1]["items"] if r["bookingId"] == one]
check("the admin sees two payments, each with its own commission", sorted((r["amount"], r["commission"]) for r in pays) == [(8, 0.36), (15, 1.8)])
call("POST", f"/api/v1/bookings/{one}/done", token=prov); s, v = call("POST", f"/api/v1/bookings/{one}/confirm", token=a)
check("the job finishes as usual", s == 200 and v["status"] == "completed")

# ---------- Everything back: two payments, two refunds ----------
call("POST", f"/api/v1/bookings/{one}/report", {"reason": "It stopped working again the same evening."}, a)
d = next(x for x in call("GET", "/api/v1/admin/money", token=admin)[1]["disputes"] if x["bookingId"] == one)
s, q = call("POST", f"/api/v1/admin/disputes/{d['id']}/decision", {"decision": "refund", "note": None}, admin)
back = sorted(r["amount"] for r in q["refunds"] if r["bookingId"] == one)
check("a full refund gives back all $23, on the two payments it came from", s == 200 and d["total"] == 23 and back == [8, 15])
s1 = [call("POST", f"/api/v1/admin/refunds/{r['id']}/sent", {"reference": "ABA 1234"}, admin)[0] for r in q["refunds"] if r["bookingId"] == one]
check("both can be marked sent", s1 == [200, 200] and all(r["state"] == "sent" for r in money(one, a)["refunds"]))
check("nothing is left for the provider on this job", money(one, prov)["refunds"] != [] and view(one, a)["status"] == "refunded")

# ---------- Only the first job ----------
advance_to(at(11)); call("POST", f"/api/v1/bookings/{two}/start", token=prov)
x = ask(two, "The pipe is broken too", 6, 0)[1]
s, x = call("POST", f"/api/v1/extra-work/{x['id']}/decline", token=b)
check("the customer keeps only the first job; the provider is told", s == 200 and x["status"] == "declined" and "extra_declined" in told(prov, two) and view(two, b)["total"] == 15)
x = ask(two, "The remote is broken too", 2, 0)[1]
p = call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=b)[1]
call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=b)
s, x = call("POST", f"/api/v1/extra-work/{x['id']}/decline", token=b)
check("paid a moment before saying no: the payment counts", s == 200 and x["status"] == "paid" and view(two, b)["total"] == 17)
x = ask(two, "The cover is broken too", 2, 0)[1]
s, x = call("POST", f"/api/v1/extra-work/{x['id']}/withdraw", token=prov)
check("the provider can take it back", s == 200 and x["status"] == "withdrawn")
x = ask(two, "The filter is broken too", 2, 0)[1]; call("POST", f"/api/v1/extra-work/{x['id']}/decline", token=b)
check("at most 3 questions on one job", ask(two, "One more thing here", 2, 0)[1]["code"] == "extra.limit")
check("then the job can be finished", call("POST", f"/api/v1/bookings/{two}/done", token=prov)[0] == 200)

# ---------- The job stops while the extra waits ----------
advance_to(at(13)); call("POST", f"/api/v1/bookings/{three}/start", token=prov)
x = ask(three, "The motor is broken too", 9, 0)[1]
p = call("POST", f"/api/v1/extra-work/{x['id']}/payments/khqr", token=c)[1]
call("POST", f"/api/v1/bookings/{three}/report", {"reason": "He broke my AC and left the house."}, c)
check("a reported problem takes it back", extras(three, c)[1]["items"][0]["status"] == "withdrawn")
call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=c)
call("GET", f"/api/v1/payments/{p['id']}", token=c)
check("money that still arrives is kept apart and does not change the job", view(three, c)["total"] == 15 and money(three, c)["paidAmount"] == 15)

print(f"\n{sum(results)}/{len(results)} passed")
raise SystemExit(0 if all(results) else 1)
