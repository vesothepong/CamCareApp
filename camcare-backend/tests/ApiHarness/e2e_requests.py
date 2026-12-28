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
call("PUT", "/api/v1/provider/schedule/instant-booking", {"enabled": False}, prov)  # these checks are about requests the provider answers
call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Chamkar Mon"]}, prov)
cust = otp("+85512800200")["accessToken"]
call("PATCH", "/api/v1/me", {"displayName": "Money Customer"}, cust)
check("setup: a verified provider with a fixed-price service, and customer A", s == 201 and svc.get("id"))

b_ = f"test.{uuid.uuid4()}.customer.otp"
c_ = f"test.{uuid.uuid4()}.customer.otp"


first_day = now().astimezone(pp).date()


def at(day, hour, minute=0):
    d = first_day + timedelta(days=day)  # the clock may pass midnight while this runs
    return datetime(d.year, d.month, d.day, hour, minute, tzinfo=pp)


def ask(token, start, service=None):
    body = {"serviceId": service or svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "Kitchen and two bathrooms" if service else None}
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

# ---------- Cancelling: the customer learns who cancelled ----------
s, d1 = ask(cust, at(4, 9))
call("POST", f"/api/v1/bookings/{d1['id']}/accept", token=prov)
call("POST", f"/api/v1/bookings/{d1['id']}/cancel", {"reason": "My car broke down"}, prov)
v = view(d1["id"], cust)
check("when the provider cancels, the customer sees that and the reason", v["status"] == "cancelled" and v["cancelledByProvider"] is True and v["cancelReason"] == "My car broke down")
s, other = call("GET", f"/api/v1/bookings/{d1['id']}/alternatives", token=cust)
check("and can ask for other providers", s == 200 and all(x["providerId"] != d1["providerId"] for x in other["providers"]))
check("a customer's own cancellation says so", view(a2["id"], cust)["cancelledByProvider"] is False and view(b1["id"], b_)["cancelledByProvider"] is None)

# ---------- 3. Quotation service without a time ----------
s, quote = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "Big clean", "bookingType": "quote_based", "currency": "USD"}, prov)
s1, q1 = ask(cust, None, quote["id"])
s2, e = ask(cust, None, quote["id"])
check("one open request for a quotation service without a time", s1 == 201 and s2 == 409 and e["code"] == "booking.already_requested")
s, _ = ask(b_, None, quote["id"])
check("another customer can ask for the same quotation service", s == 201)

# ---------- Quotation: the visit, the provider's share, and a time that clashes ----------
from urllib.parse import quote as enc


def quotation_check(start, token, bid=q1["id"]):
    return call("GET", f"/api/v1/bookings/{bid}/quotation/check?start={enc(start.isoformat())}&end={enc((start + timedelta(hours=2)).isoformat())}", token=token)


moment = lambda text: datetime.fromisoformat(text.replace("Z", "+00:00"))


def png(n=0):
    """A small real PNG."""
    import struct, zlib
    chunk = lambda kind, data: struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    rows = b"".join(b"\x00" + bytes([40 * n % 256, 90, 160]) * 8 for _ in range(8))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 8, 8, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b"")


def add_photo(bid, token, data=None):
    b = "----x" + uuid.uuid4().hex
    body = f'--{b}\r\nContent-Disposition: form-data; name="photo"; filename="p.png"\r\nContent-Type: image/png\r\n\r\n'.encode() + (data or png()) + f"\r\n--{b}--\r\n".encode()
    return call("POST", f"/api/v1/bookings/{bid}/photos", raw=body, token=token, ctype=f"multipart/form-data; boundary={b}")


def talk(bid, token):
    chat = call("POST", f"/api/v1/bookings/{bid}/conversation", token=token)[1]
    found = call("GET", f"/api/v1/conversations/{chat['id']}/messages", token=token)[1]
    return found["items"] if isinstance(found, dict) else found


# The request is a card in the chat, with its photos.
s, p = add_photo(q1["id"], cust)
check("the customer adds a photo of the problem to the request", s == 200 and p["kind"] == "photo" and p["bookingId"] == q1["id"])
check("nobody else can add one", add_photo(q1["id"], prov)[0] in (403, 404) and add_photo(q1["id"], b_)[0] == 404)
check("a file that is not a photo is refused", add_photo(q1["id"], cust, b"hello there")[0] == 422)
v = view(q1["id"], prov)
check("the provider sees the photo and the words, but no address", len(v["photos"]) == 1 and v["problemDescription"] and v["addressLine"] is None)
cards = [x["request"] for x in talk(q1["id"], prov) if x.get("request")]
card = next(x for x in cards if x["bookingId"] == q1["id"])
check("the request is a card in the chat with the service and its state, and no address",
      card["status"] == "requested" and card["serviceTitle"] == "Big clean" and card["problem"] == v["problemDescription"] and "addressLine" not in card and card["respondBy"])
chat = call("POST", f"/api/v1/bookings/{q1['id']}/conversation", token=prov)[1]
s, _ = call("POST", f"/api/v1/conversations/{chat['id']}/messages", {"body": "How many rooms?"}, prov)
check("the provider can ask something before giving a price", s == 200 and view(q1["id"], cust)["status"] == "requested")

s, c = quotation_check(at(2, 16), prov)
check("the quotation form gets the commission rate, and no clash at a free time", s == 200 and c["commissionRate"] == 12 and c["clashStart"] is None)
s, c = quotation_check(at(3, 10), prov)
check("it is told about the paid job at 9:00", s == 200 and datetime.fromisoformat(c["clashStart"].replace("Z", "+00:00")) == nine)
check("only the provider can ask", quotation_check(at(2, 16), cust)[0] == 403 and quotation_check(at(2, 16), c_)[0] in (403, 404))

# ---------- 3b. A price in the chat, accepted and paid before anyone travels ----------
def send_price(bid, amount, start, token=prov, hours=2):
    return call("POST", f"/api/v1/bookings/{bid}/quotation", {
        "lines": [{"kind": "labor", "description": "Clean the house", "quantity": 1, "unitPrice": amount - 5}, {"kind": "material", "description": "Soap", "quantity": 1, "unitPrice": 5}],
        "validUntil": (start + timedelta(days=2)).isoformat(), "proposedStart": start.isoformat(), "proposedEnd": (start + timedelta(hours=hours)).isoformat()}, token)


def price_card(bid, token):
    return [x["quotation"] for x in talk(bid, token) if x["kind"] == "quotation" and x["quotation"]["bookingId"] == bid][0]


s, q = send_price(q1["id"], 45, at(2, 14))
check("the provider sends a price straight from the request", s == 200 and view(q1["id"], cust)["status"] == "quoted")
card = price_card(q1["id"], cust)
check("the price card has the lines, the job time and ends when the job would start",
      card["total"] == 45 and [x["description"] for x in card["lines"]] == ["Clean the house", "Soap"] and moment(card["jobStart"]) == at(2, 14)
      and moment(card["validUntil"]) == at(2, 14) and card["bookingStatus"] == "quoted")
s, q = send_price(q1["id"], 40, at(2, 14))
check("a lower price replaces it", s == 200 and price_card(q1["id"], cust)["versionNo"] == 2)
s, v = call("POST", f"/api/v1/bookings/{q1['id']}/quotation/{q['versions'][-1]['id']}/decision", {"decision": "accept"}, cust)
check("accepting it waits for the payment, and the provider still has no address", s == 200 and v["status"] == "payment_pending" and v["total"] == 40 and view(q1["id"], prov)["addressLine"] is None)
s, pay = call("POST", f"/api/v1/bookings/{q1['id']}/payments/khqr", token=cust)
call("POST", f"/api/v1/dev/payments/{pay['id']}/simulate-paid", token=cust)
call("GET", f"/api/v1/payments/{pay['id']}", token=cust)
v = view(q1["id"], prov)
check("once paid, the provider sees the address and the chat says so", v["status"] == "paid" and v["addressLine"] and any((x["body"] or "").startswith("Paid $40.00 in CamCare") for x in talk(q1["id"], prov))
      and price_card(q1["id"], prov)["bookingStatus"] == "paid")
s, e = send_price(q1["id"], 60, at(2, 14))
check("a higher price for the same job after payment is refused", s == 422 and e["code"] == "quotation.wrong_status")
s, e = add_photo(q1["id"], cust)
check("photos go into the chat once the price is settled", s == 422 and e["code"] == "booking.photo_closed")

q2 = next(x for x in call("GET", "/api/v1/bookings?as=provider&status=requested", token=prov)[1]["items"] if x["serviceId"] == quote["id"])
s, _ = call("POST", f"/api/v1/bookings/{q2['id']}/decline", {"reason": "I don't have the tools"}, prov)
check("the provider can say he can't do a job, and the chat shows it", s == 200 and any(x["body"] == "Can't do this job: I don't have the tools" for x in talk(q2["id"], prov)))
s, q3 = ask(b_, None, quote["id"])
s, q = send_price(q3["id"], 30, at(3, 15))
s, v = call("POST", f"/api/v1/bookings/{q3['id']}/quotation/{q['versions'][0]['id']}/decision", {"decision": "reject"}, b_)
check("the customer can say no, thank you", s == 200 and v["status"] == "rejected" and any(x["body"] == "Said no to the price: $30.00." for x in talk(q3["id"], b_)))
s, e = send_price(c1["id"], 30, at(3, 15))
check("a fixed-price job never gets a price", s == 422 and e["code"] == "booking.not_quote_based")

# ---------- 4. At most five waiting ----------
made = [ask(c_, at(d, 9))[0] for d in range(5, 10)]
s, e = ask(c_, at(11, 9))
check("a customer can have 5 requests waiting, not 6", made == [201] * 5 and s == 409 and e["code"] == "booking.too_many_waiting")

print(f"\n{sum(results)}/{len(results)} passed")
raise SystemExit(0 if all(results) else 1)
