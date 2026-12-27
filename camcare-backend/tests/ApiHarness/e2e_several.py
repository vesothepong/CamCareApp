"""Ask up to 3 providers for a price: one request, the prices side by side, and the others close when one is paid. Real HTTP against the harness."""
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


def jpeg_with_gps():
    def seg(m, p): return bytes([0xFF, m, (len(p)+2) >> 8, (len(p)+2) & 255]) + p
    tiff = b"II*\x00\x08\x00\x00\x00\x01\x00" + b"\x12\x01\x03\x00\x01\x00\x00\x00\x06\x00\x00\x00" + b"\x00\x00\x00\x00" + b"GPS-SECRET 11.55N 104.92E"
    return (b"\xFF\xD8" + seg(0xE0, b"JFIF\x00\x01\x01\x00\x00\x01\x00\x01\x00\x00") + seg(0xE1, b"Exif\x00\x00" + tiff)
            + seg(0xDB, b"\x00" + b"\x01" * 64) + seg(0xC0, b"\x08\x00\x01\x00\x01\x01\x01\x11\x00")
            + seg(0xDA, b"\x01\x01\x00\x00\x3F\x00") + b"\x12\x34\x56\x78\xFF\xD9")


admin = f"test.{uuid.uuid4()}.admin.pwd+mfa"
admin_nomfa = f"test.{uuid.uuid4()}.admin.pwd"


# Setup: four verified AC providers with a "price first" service in Chamkar Mon, and one far away.
cat = [c for c in call("GET", "/api/v1/categories")[1] if "ac" in c["name"].lower()][0]
days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"]


def provider(phone, name, district="Chamkar Mon", minutes=120, title="AC repair"):
    token = otp(phone)["accessToken"]
    need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=token)[1]
    s, app = call("POST", "/api/v1/provider/application", {"businessName": name, "type": "company", "bio": None, "categoryIds": [cat["id"]],
                                                          "documents": [{"docType": d, "fileKey": upload(token, d)} for d in need]}, token)
    pid = app["providerId"]
    call("POST", f"/api/v1/admin/provider-applications/{pid}/decision", {"approve": True}, admin)
    token = f"test.{pid}.customer+provider.otp"
    svc = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": title, "bookingType": "quote_based", "currency": "USD", "durationMinutes": minutes}, token)[1]
    call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "07:00:00", "end": "20:00:00"} for d in days]}, token)
    call("PUT", "/api/v1/provider/schedule/districts", {"districts": [district]}, token)
    return {"id": pid, "token": token, "svc": svc["id"], "name": name}


p1, p2, p3, p4 = provider("+85512900201", "Sokha Cool"), provider("+85512900202", "Fix Air", minutes=90), provider("+85512900203", "Penh Air"), provider("+85512900204", "Vibol AC")
far = provider("+85512900205", "Far Away AC", district="Sen Sok")
fixed = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "AC cleaning", "bookingType": "fixed_price", "basePrice": 20, "currency": "USD", "durationMinutes": 60}, p4["token"])[1]["id"]
a, b = (f"test.{uuid.uuid4()}.customer.otp" for _ in range(2))
day = (now().astimezone(pp) + timedelta(days=3)).replace(hour=0, minute=0, second=0, microsecond=0)
at = lambda hour, plus=0: day + timedelta(days=plus, hours=hour)


def ask(token, start, first, *also):
    return call("POST", "/api/v1/bookings", {"serviceId": first["svc"], "alsoServiceIds": [x if isinstance(x, str) else x["svc"] for x in also], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon",
                                              "problemDescription": "The AC drips water", "preferredStart": start.isoformat(), "preferredEnd": (start + timedelta(hours=2)).isoformat()}, token)


def others(token, start, first):
    q = urllib.parse.urlencode({"start": start.isoformat(), "district": "Chamkar Mon"})
    return call("GET", f"/api/v1/services/{first['svc']}/providers-to-ask?{q}", token=token)


def price(prov, bid, amount, start):
    return call("POST", f"/api/v1/bookings/{bid}/quotation", {"lines": [{"kind": "labor", "description": "Repair", "quantity": 1, "unitPrice": amount}], "note": None,
                "validUntil": (now() + timedelta(days=1)).isoformat(), "proposedStart": start.isoformat(), "proposedEnd": (start + timedelta(hours=2)).isoformat()}, prov["token"])


view = lambda bid, token: call("GET", f"/api/v1/bookings/{bid}", token=token)[1]
told = lambda token, bid: [x for x in call("GET", "/api/v1/notifications", token=token)[1]["items"] if x["bookingId"] == bid]
group = lambda gid, token: call("GET", f"/api/v1/price-requests/{gid}", token=token)
mine = lambda prov: call("GET", "/api/v1/bookings?as=provider", token=prov["token"])[1]["items"]


def chat(bid, token):
    c = call("POST", f"/api/v1/bookings/{bid}/conversation", token=token)[1]
    return call("GET", f"/api/v1/conversations/{c['id']}/messages", token=token)[1]


def accept(bid, token):
    version = call("GET", f"/api/v1/bookings/{bid}/quotation", token=token)[1]["versions"][-1]["id"]
    return call("POST", f"/api/v1/bookings/{bid}/quotation/{version}/decision", {"decision": "accept"}, token)


def pay(bid, token):
    p = call("POST", f"/api/v1/bookings/{bid}/payments/khqr", token=token)[1]
    call("POST", f"/api/v1/dev/payments/{p['id']}/simulate-paid", token=token)
    call("GET", f"/api/v1/payments/{p['id']}", token=token)
    return view(bid, token)


# ---------- Choosing who to ask ----------
s, who = others(a, at(14), p1)
check("the customer sees who else does this job at this place and time, not the far one", s == 200 and who["chosen"]["businessName"] == "Sokha Cool" and {o["businessName"] for o in who["others"]} == {"Fix Air", "Penh Air", "Vibol AC"})
check("only a signed-in customer can ask", others(None, at(14), p1)[0] == 401)
s, e = ask(a, at(14), p1, p2, p3, p4)
check("three providers at most", s in (400, 422) and e["code"] == "booking.too_many_providers")
check("the same provider twice is refused", ask(a, at(14), p1, p1)[1]["code"] == "booking.ask_several")
check("a fixed-price service cannot be asked", ask(a, at(14), p1, fixed)[1]["code"] == "booking.ask_several")
s, e = ask(a, at(14), p1, far)
check("if one cannot take it, nobody is asked", s in (400, 422) and e["code"] == "booking.outside_area" and mine(p1) == [])

# ---------- One request, three providers ----------
s, one = ask(a, at(14), p1, p2, p3)
gid = one.get("requestGroupId")
got = {p["name"]: mine(p) for p in (p1, p2, p3)}
check("one request reaches three providers, one booking each", s == 201 and gid and all(len(x) == 1 for x in got.values()))
b1, b2, b3 = (got[p["name"]][0]["id"] for p in (p1, p2, p3))
check("each provider is told", all([x["kind"] for x in told(p["token"], bid)] == ["booking_requested"] for p, bid in ((p1, b1), (p2, b2), (p3, b3))))
check("the provider sees that 3 were asked, but not which request it belongs to", got["Fix Air"][0]["askedProviders"] == 3 and got["Fix Air"][0]["requestGroupId"] is None)
card = [m for m in chat(b2, p2["token"]) if m.get("request")][0]["request"]
check("the request card in the chat says it too, and never the address", card["askedProviders"] == 3 and "Street 63" not in json.dumps(card))
s, g = group(gid, a)
check("the customer sees all three, waiting, with the time to answer", s == 200 and len(g["offers"]) == 3 and all(o["price"] is None and o["booking"]["respondBy"] for o in g["offers"]) and g["problem"] == "The AC drips water")
check("nobody else can open the comparison", group(gid, b)[0] == 404 and group(gid, p1["token"])[0] == 404)
s, who = others(a, at(14), p1)
check("providers who were asked are not offered again", {o["businessName"] for o in who["others"]} == {"Vibol AC"})
line = "----x" + uuid.uuid4().hex
form = (f'--{line}\r\nContent-Disposition: form-data; name="photo"; filename="p.jpg"\r\nContent-Type: image/jpeg\r\n\r\n').encode() + jpeg_with_gps() + f"\r\n--{line}--\r\n".encode()
s, _ = call("POST", f"/api/v1/bookings/{b1}/photos", raw=form, token=a, ctype=f"multipart/form-data; boundary={line}")
check("a photo is added once and every provider gets it", s == 200 and all(len(view(x, p["token"])["photos"]) == 1 for x, p in ((b1, p1), (b2, p2), (b3, p3))))

# ---------- Comparing prices ----------
price(p2, b2, 18, at(15.5)); price(p1, b1, 15, at(14))
g = group(gid, a)[1]
check("prices come cheapest first, with the time each one can come", [(o["booking"]["otherPartyName"], o["price"]) for o in g["offers"]] == [("Sokha Cool", 15), ("Fix Air", 18), ("Penh Air", None)]
      and datetime.fromisoformat(g["offers"][1]["priceStart"].replace("Z", "+00:00")) == at(15.5))
s, v = accept(b2, a)
s2, e = accept(b1, a)
check("one price at a time: while one waits for the payment, another cannot be accepted", s == 200 and v["status"] == "payment_pending" and s2 == 409 and e["code"] == "booking.pay_first")
call("POST", f"/api/v1/bookings/{b2}/cancel", {"reason": "I want the other one"}, a)
s, v = accept(b1, a)
check("after cancelling it, the other price can be accepted", s == 200 and v["status"] == "payment_pending")
check("nobody is closed before the money arrives", view(b3, a)["status"] == "requested")

# ---------- Paying one closes the rest ----------
v = pay(b1, a)
closed = view(b3, p3["token"])
check("paid: the job is booked and the other request closes by itself", v["status"] == "paid" and closed["status"] == "cancelled" and closed["choseAnother"] is True and closed["cancelledByProvider"] is False)
news = told(p3["token"], b3)
check("that provider is told someone else was chosen", len(news) == 2 and any(x["title"].startswith(("Customer chose someone else", "អតិថិជនបានជ្រើសរើសអ្នកផ្សេង")) for x in news))
check("and sees it in the chat", any(m["body"] == "The customer chose another provider." for m in chat(b3, p3["token"])))
check("one the customer cancelled themselves is not called that", view(b2, a)["choseAnother"] is False)
check("the closed provider cannot send a price any more", price(p3, b3, 9, at(16))[0] in (400, 409, 422))
g = group(gid, a)[1]
check("the comparison shows the booked one first", g["offers"][0]["booking"]["id"] == b1 and g["offers"][0]["booking"]["status"] == "paid" and g["offers"][0]["price"] == 15)

# ---------- One of the three has the time taken; and an ordinary request ----------
s, two = ask(b, at(9, 1), p3, p2)
bb = [x for x in mine(p3) if x["status"] == "requested"][0]["id"]
call("POST", f"/api/v1/bookings/{bb}/decline", {"reason": "I am away"}, p3["token"])
g = group(two["requestGroupId"], b)[1]
check("one says no: the other can still answer", {o["booking"]["status"] for o in g["offers"]} == {"declined", "requested"})
alt = call("GET", f"/api/v1/bookings/{bb}/alternatives", token=b)[1]["providers"]
check("other providers to try leaves out those already asked", {x["businessName"] for x in alt}.isdisjoint({"Fix Air", "Penh Air"}) and len(alt) > 0)
s, three = ask(b, at(16, 1), p4)
check("asking one provider works as before", s == 201 and three["requestGroupId"] is None and view(three["id"], b)["askedProviders"] == 1)
print(f"\n{sum(results)}/{len(results)} passed")
raise SystemExit(0 if all(results) else 1)
