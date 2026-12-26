import json, sys, uuid, urllib.request, urllib.error
from datetime import datetime, timedelta, timezone, date

BASE = "http://127.0.0.1:5099"
results = []

def call(method, path, body=None, token=None):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(BASE + path, data=data, method=method)
    if data is not None: req.add_header("Content-Type", "application/json")
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req) as r:
            raw = r.read(); return r.status, (json.loads(raw) if raw else None)
    except urllib.error.HTTPError as e:
        raw = e.read()
        try: return e.code, json.loads(raw)
        except Exception: return e.code, raw.decode()

def check(name, cond):
    results.append(cond); print(("PASS  " if cond else "FAIL  ") + name)

def tok(uid, roles, methods="otp"): return f"test.{uid}.{roles}.{methods}"

admin = tok(uuid.uuid4(), "admin", "pwd+mfa"); admin_nomfa = tok(uuid.uuid4(), "admin", "pwd")
P, Q, C, C2, X = (str(uuid.uuid4()) for _ in range(5))
prov, provQ = tok(P, "provider"), tok(Q, "provider")
cust, cust2, stranger = tok(C, "customer"), tok(C2, "customer"), tok(X, "customer")

# Categories
s, _ = call("POST", "/api/v1/admin/categories", {"nameEn": "Pest control", "defaultBookingType": "quote_based", "sortOrder": 1, "commissionOverride": 10, "requiredDocuments": ["national_id"]}, admin_nomfa)
check("admin without a second factor cannot create a category (403)", s == 403)
s, ac = call("POST", "/api/v1/admin/categories", {"nameEn": "Pest control", "nameKm": "[km]", "defaultBookingType": "quote_based", "sortOrder": 1, "commissionOverride": 10, "requiredDocuments": ["national_id"]}, admin)
check("admin with a second factor creates Pest control (201)", s == 201 and ac["commissionOverride"] == 10)
s, cl = call("POST", "/api/v1/admin/categories", {"nameEn": "Window cleaning", "defaultBookingType": "fixed_price", "sortOrder": 6, "requiredDocuments": ["national_id"]}, admin)
s2, dup = call("POST", "/api/v1/admin/categories", {"nameEn": "window CLEANING", "defaultBookingType": "fixed_price", "sortOrder": 7, "requiredDocuments": ["national_id"]}, admin)
check("a duplicate category name gets 409", s2 == 409 and dup.get("code") == "category.duplicate")
s, cats = call("GET", "/api/v1/categories?lang=km")
check("anyone can list categories: 4 seeded + 2 new, Khmer name when present", s == 200 and len(cats) == 6 and "[km]" in [c["name"] for c in cats] and "Window cleaning" in [c["name"] for c in cats])

call("POST", f"/test/provider/{P}/true/{ac['id']},{cl['id']}")
call("POST", f"/test/provider/{Q}/false/{ac['id']}")

# Services
svc = {"categoryId": cl["id"], "titleEn": "Standard clean", "bookingType": "fixed_price", "basePrice": 25, "currency": "USD", "durationMinutes": 60}
s, b = call("POST", "/api/v1/provider/services", {**svc, "categoryId": ac["id"]}, provQ)
check("an unverified provider cannot list a service (403 provider.not_verified)", s == 403 and b.get("code") == "provider.not_verified")
s, _ = call("POST", "/api/v1/provider/services", svc, cust)
check("a customer token cannot use provider routes (403)", s == 403)
s, b = call("POST", "/api/v1/provider/services", {**svc, "durationMinutes": 50}, prov)
check("a duration off the 15-minute steps is a business-rule error (422 service.duration)", s == 422 and b.get("code") == "service.duration")
s, clean = call("POST", "/api/v1/provider/services", svc, prov)
check("a verified provider lists a fixed-price service (201)", s == 201 and clean["basePrice"] == 25)
s, acs = call("POST", "/api/v1/provider/services", {"categoryId": ac["id"], "titleEn": "AC check and quote", "bookingType": "quote_based", "currency": "USD", "durationMinutes": 60}, prov)
check("and a quote-based service (201)", s == 201)

# Schedule
days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday"]
s, sch = call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "08:00:00", "end": "17:00:00"} for d in days]}, prov)
call("PUT", "/api/v1/provider/schedule/instant-booking", {"enabled": False}, prov)  # these checks are about requests the provider answers
check("the provider sets Monday to Saturday, 08:00 to 17:00", s == 200 and len(sch["workingHours"]) == 6)
s, b = call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": "monday", "start": "08:00:00", "end": "12:00:00"}, {"weekday": "monday", "start": "11:00:00", "end": "13:00:00"}]}, prov)
check("overlapping hours are refused (422 hours.overlap)", s == 422 and b.get("code") == "hours.overlap")
s, sch = call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Daun Penh", "Chamkar Mon"]}, prov)
check("the provider sets two districts", s == 200 and len(sch["districts"]) == 2)

s, _ = call("PUT", "/api/v1/provider/schedule/work-area", {"latitude": 11.5782, "longitude": 104.9004, "radiusKm": 5}, cust)
check("a customer cannot set a work area (403)", s == 403)
s, b = call("PUT", "/api/v1/provider/schedule/work-area", {"latitude": 11.5782, "longitude": 104.9004, "radiusKm": 25}, prov)
check("25 km is too far (422 area.radius)", s == 422 and b.get("code") == "area.radius")
s, sch = call("PUT", "/api/v1/provider/schedule/work-area", {"latitude": 11.5782, "longitude": 104.9004, "radiusKm": 5}, prov)
check("the provider sets a base and 5 km", s == 200 and sch["workArea"] == {"latitude": 11.578, "longitude": 104.9, "radiusKm": 5})
close, far = "latitude=11.585&longitude=104.91", "latitude=11.495&longitude=104.88"
s, r = call("GET", f"/api/v1/providers?sort=distance&{close}")
check("a search near the base finds them, about 1 km away", s == 200 and r["total"] == 1 and r["items"][0]["distanceKm"] == 1 and r["items"][0]["serves"] is True)
s, r = call("GET", f"/api/v1/providers?sort=distance&{far}")
check("a search 9 km away does not", s == 200 and r["total"] == 0)
s, r = call("GET", f"/api/v1/providers?sort=distance&anywhere=true&{far}")
check("unless it asks for anyone: then they are marked as not travelling there", s == 200 and r["items"][0]["serves"] is False)
s, b = call("GET", "/api/v1/providers?latitude=11.5")
check("half a place is refused (422)", s == 422)
s, r = call("GET", f"/api/v1/providers/{P}/reach?{far}")
check("the app can ask first: not in reach", s == 200 and r["serves"] is False and r["radiusKm"] == 5)
s, r = call("GET", f"/api/v1/providers/{P}")
check("the public profile shows the distance but not the base", s == 200 and r["radiusKm"] == 5 and "latitude" not in json.dumps(r).lower())

# Pick a working day at least 2 days ahead (Phnom Penh time)
_, n = call("GET", "/test/now")
now = datetime.fromisoformat(n["now"])
pp = timezone(timedelta(hours=7))
d = (now.astimezone(pp) + timedelta(days=2)).date()
while d.weekday() == 6: d += timedelta(days=1)
def at(h, m=0): return datetime(d.year, d.month, d.day, h, m, tzinfo=pp)
def iso(t): return t.isoformat()

s, slots = call("GET", f"/api/v1/services/{clean['id']}/availability?date={d.isoformat()}")
check(f"a full day has 17 one-hour start times ({d})", s == 200 and len(slots) == 17)

book = {"serviceId": clean["id"], "addressLine": "[Street 1]", "addressDistrict": "Daun Penh", "problemDescription": "Two rooms", "latitude": 11.5563751, "longitude": 104.9282095}
s, b = call("POST", "/api/v1/bookings", {**book, "preferredStart": iso(at(8, 15)), "preferredEnd": iso(at(9, 15))}, cust)
check("a time off the 30-minute grid gets 409 booking.slot_unavailable", s == 409 and b.get("code") == "booking.slot_unavailable")
s, b = call("POST", "/api/v1/bookings", {**book, "latitude": 11.495, "longitude": 104.88, "preferredStart": iso(at(9)), "preferredEnd": iso(at(10))}, cust)
check("a pin outside the provider's 5 km is refused, whatever district is written (422 booking.outside_area)", s == 422 and b.get("code") == "booking.outside_area")
s, b = call("POST", "/api/v1/bookings", {**book, "latitude": None, "longitude": None, "preferredStart": iso(at(9)), "preferredEnd": iso(at(10))}, cust)
check("a provider with a base needs a pin (422 booking.pin_required)", s == 422 and b.get("code") == "booking.pin_required")
s, bk = call("POST", "/api/v1/bookings", {**book, "preferredStart": iso(at(9)), "preferredEnd": iso(at(10))}, cust)
check("the customer requests 09:00 (201, requested)", s == 201 and bk["status"] == "requested")
bid = bk["id"]

s, v = call("GET", f"/api/v1/bookings/{bid}", token=prov)
check("before accepting, the provider sees the district but not the street", s == 200 and v["addressLine"] is None and v["addressDistrict"] == "Daun Penh")
check("the map pin is hidden with the street until the provider accepts", v["latitude"] is None and v["longitude"] is None)
s, _ = call("GET", f"/api/v1/bookings/{bid}", token=stranger)
check("a stranger gets 404 for someone else's booking", s == 404)
s, _ = call("GET", f"/api/v1/bookings/{bid}")
check("without signing in, 401", s == 401)
s, b = call("POST", f"/api/v1/bookings/{bid}/accept", token=provQ)
check("another provider cannot accept it (404, ids reveal nothing)", s == 404)

s, v = call("POST", f"/api/v1/bookings/{bid}/accept", token=prov)
check("accepting moves it to payment_pending at 25.00", s == 200 and v["status"] == "payment_pending" and v["total"] == 25)
check("cleaning has no override, so commission is 12% = 3.00 and earnings 22.00", v["commissionAmount"] == 3 and v["providerEarnings"] == 22)
s, v = call("GET", f"/api/v1/bookings/{bid}", token=cust)
check("the customer does not see the commission", v["commissionAmount"] is None and v["addressLine"] == "[Street 1]")
check("the booking keeps the exact place from the map", v["latitude"] == 11.556375 and v["longitude"] == 104.92821)
s, b = call("POST", "/api/v1/bookings", {**book, "latitude": 37.785834, "longitude": -122.406417}, cust)
check("a pin outside Phnom Penh is refused (422 booking.pin_outside)", s == 422 and b.get("code") == "booking.pin_outside")
s, b = call("POST", "/api/v1/bookings", {**book, "longitude": None}, cust)
check("half a pin is refused (422 booking.pin)", s == 422 and b.get("code") == "booking.pin")
s, slots = call("GET", f"/api/v1/services/{clean['id']}/availability?date={d.isoformat()}")
check("the held 09:00 time is gone; 08:30 and 09:30 overlap it too (17 - 3 = 14)", len(slots) == 14)
s, b = call("POST", "/api/v1/bookings", {**book, "preferredStart": iso(at(9)), "preferredEnd": iso(at(10))}, cust2)
check("another customer cannot request the held time (409)", s == 409)

call("POST", "/test/advance/14"); _, r = call("POST", "/test/timeouts")
check("the hold is still there after 14 minutes", r["changed"] == 0)
call("POST", "/test/advance/1"); _, r = call("POST", "/test/timeouts")
s, v = call("GET", f"/api/v1/bookings/{bid}", token=cust)
check("after 15 minutes unpaid the booking expires and the time is free again", r["changed"] == 1 and v["status"] == "expired"
      and len(call("GET", f"/api/v1/services/{clean['id']}/availability?date={d.isoformat()}")[1]) == 17)

# Quote-based path
s, q = call("POST", "/api/v1/bookings", {**book, "serviceId": acs["id"], "problemDescription": "AC leaks water"}, cust)
qid = q["id"]
s, b = call("POST", f"/api/v1/bookings/{qid}/accept", token=prov)
check("a price request is not accepted, it is answered with a price (422 booking.price_first)", s == 422 and b.get("code") == "booking.price_first")
s, b = call("POST", "/api/v1/bookings", {**book, "serviceId": acs["id"], "problemDescription": "  "}, cust2)
check("a price request needs a description (422 booking.problem_required)", s == 422 and b.get("code") == "booking.problem_required")
lines = [{"kind": "labor", "description": "Labor", "quantity": 1.5, "unitPrice": 30}, {"kind": "material", "description": "Drain pipe", "quantity": 1, "unitPrice": 30}, {"kind": "inspection", "description": "Inspection fee", "quantity": 1, "unitPrice": 10}]
job = (at(9) + timedelta(days=1), at(11) + timedelta(days=1))
if job[0].weekday() == 6: job = (job[0] + timedelta(days=1), job[1] + timedelta(days=1))
quote = {"lines": lines, "validUntil": iso(now + timedelta(days=5)), "proposedStart": iso(job[0]), "proposedEnd": iso(job[1])}
s, qv = call("POST", f"/api/v1/bookings/{qid}/quotation", quote, prov)
check("the provider answers the request with a price of 85.00", s == 200 and qv["versions"][0]["total"] == 85)
s, b = call("POST", f"/api/v1/bookings/{qid}/quotation", quote, cust)
check("a customer cannot send a quotation (403)", s == 403)
v1id = qv["versions"][0]["id"]
s, _ = call("POST", f"/api/v1/bookings/{qid}/quotation/{v1id}/decision", {"decision": "request_revision"}, cust)
check("the customer asks for a revision", s == 200)
s, lst = call("GET", "/api/v1/bookings?as=provider&pageSize=50", token=prov)
mine = next((x for x in lst["items"] if x["id"] == qid), {})
check("the provider's list shows the booking still quoted, with quotationStatus revision_requested (their move)",
      mine.get("status") == "quoted" and mine.get("quotationStatus") == "revision_requested")
s, qv = call("POST", f"/api/v1/bookings/{qid}/quotation", {**quote, "lines": lines[:2], "note": "No inspection fee"}, prov)
check("version 2 (75.00) supersedes version 1", s == 200 and len(qv["versions"]) == 2 and qv["versions"][0]["status"] == "superseded")
s, b = call("POST", f"/api/v1/bookings/{qid}/quotation/{v1id}/decision", {"decision": "accept"}, cust)
check("version 1 can no longer be accepted (422 quotation.not_pending)", s == 422 and b.get("code") == "quotation.not_pending")
s, v = call("POST", f"/api/v1/bookings/{qid}/quotation/{qv['versions'][1]['id']}/decision", {"decision": "accept"}, cust)
check("accepting version 2: payment_pending, 75.00, job time from the quotation", s == 200 and v["status"] == "payment_pending" and v["total"] == 75
      and datetime.fromisoformat(v["scheduledStart"]) == job[0])
s, v = call("GET", f"/api/v1/bookings/{qid}", token=prov)
check("the provider still does not see the address: the customer has not paid", v["addressLine"] is None and v["latitude"] is None and v["addressDistrict"] == "Daun Penh")
check("the category's 10% override applies to labour only: 10% of the 45.00 labour (the pipe is a material) is 4.50", v["commissionAmount"] == 4.5)

s, lst = call("GET", "/api/v1/bookings", token=cust)
row = next((b for b in lst["items"] if b["id"] == qid), None)
check("the customer's booking list carries the service title and the provider's name", s == 200 and bool(row and row["serviceTitle"] and row["otherPartyName"]))

# Paying with KHQR (Phase 8)
s, b = call("POST", f"/api/v1/bookings/{qid}/payments/khqr", token=prov)
check("a provider cannot start a payment (403: customers only)", s == 403)
s, b = call("POST", f"/api/v1/bookings/{qid}/payments/khqr", token=stranger)
check("a stranger cannot pay someone else's booking (404)", s == 404)
s, pay = call("POST", f"/api/v1/bookings/{qid}/payments/khqr", token=cust)
check("the customer gets a KHQR code for 75.00 with the booking code",
      s == 200 and pay["status"] == "pending" and pay["amount"] == 75 and pay["qr"].startswith("000201010212")
      and pay["bookingCode"].startswith("CC-") and len(pay["md5"]) == 32)
s, again = call("POST", f"/api/v1/bookings/{qid}/payments/khqr", token=cust)
check("asking twice returns the same code", s == 200 and again["id"] == pay["id"])
s, p2 = call("GET", f"/api/v1/payments/{pay['id']}", token=cust)
check("before paying, the payment is pending", s == 200 and p2["status"] == "pending" and p2["bookingStatus"] == "payment_pending")
s, _ = call("GET", f"/api/v1/payments/{pay['id']}", token=stranger)
check("a stranger cannot see the payment (404)", s == 404)
s, _ = call("POST", f"/api/v1/dev/payments/{pay['id']}/simulate-paid", token=cust)
check("development: simulate the bank transfer (204)", s == 204)
s, p2 = call("GET", f"/api/v1/payments/{pay['id']}", token=cust)
check("the next check finds the transfer: payment succeeded, booking paid, code hidden",
      s == 200 and p2["status"] == "succeeded" and p2["bookingStatus"] == "paid" and p2["qr"] is None and p2["paidAt"] is not None)
s, v = call("GET", f"/api/v1/bookings/{qid}", token=prov)
check("now that it is paid, the provider sees the address and the pin", v["addressLine"] == "[Street 1]" and v["latitude"] == 11.556375)
s, b = call("POST", f"/api/v1/bookings/{qid}/payments/khqr", token=cust)
check("a paid booking gets no new code (409 payment.not_due)", s == 409 and b.get("code") == "payment.not_due")

# Earnings (Phase 10.8): the paid job is on hold until it is finished
s, pb = call("GET", f"/api/v1/bookings/{qid}", token=prov)
s, earn = call("GET", "/api/v1/provider/earnings", token=prov)
usd = [x for x in earn.get("balances", []) if x["currency"] == "USD"] if s == 200 else []
mine = [i for i in earn.get("items", []) if i["bookingId"] == qid] if s == 200 else []
check("the provider's earnings show the paid job on hold (total minus commission)",
      s == 200 and usd and usd[0]["onHold"] == pb["providerEarnings"] and usd[0]["earned"] == 0
      and mine and mine[0]["state"] == "on_hold" and mine[0]["commission"] == pb["commissionAmount"] and len(earn["months"]) == 6)
s, _ = call("GET", "/api/v1/provider/earnings", token=cust)
check("a customer cannot open provider earnings (403)", s == 403)
s, b = call("GET", "/api/v1/provider/earnings?month=2099-01", token=prov)
check("a future month is refused (422 earnings.month)", s == 422 and b.get("code") == "earnings.month")

# Paid path to completion
s, m = call("GET", f"/api/v1/bookings/{qid}/money", token=cust)
check("a paid booking can be cancelled for a full refund days before the job (cancelling itself: e2e_money.py)",
      s == 200 and m["heldByCamCare"] and m["cancellation"]["allowed"] and m["cancellation"]["refund"] == 75 and m["cancellation"]["providerKeeps"] == 0)
s, b = call("POST", f"/api/v1/bookings/{qid}/start", token=prov)
check("the job cannot start a day early (422 booking.too_early)", s == 422 and b.get("code") == "booking.too_early")

# Chat (Phase 8.4)
s, conv = call("POST", f"/api/v1/bookings/{qid}/conversation", token=cust)
check("the customer opens the booking chat", s == 200 and conv["bookingId"] == qid and conv["canWrite"] is True)
s, conv2 = call("POST", f"/api/v1/bookings/{qid}/conversation", token=prov)
check("the provider gets the same chat", s == 200 and conv2["id"] == conv["id"])
s, _ = call("POST", f"/api/v1/bookings/{qid}/conversation", token=stranger)
check("a stranger cannot open it (404)", s == 404)
cid = conv["id"]
s, early = call("GET", f"/api/v1/conversations/{cid}/messages?limit=20", token=cust)
cards = [x for x in reversed(early) if x["kind"] == "quotation"]
notes = [x for x in reversed(early) if x["kind"] == "system"]
check("the booking chat already holds the quotation cards (version 1 superseded, version 2 accepted)",
      s == 200 and [c["quotation"]["versionNo"] for c in cards] == [1, 2]
      and [c["quotation"]["status"] for c in cards] == ["superseded", "accepted"] and cards[1]["quotation"]["total"] == 75)
check("and the customer's decisions as notes", [n["body"] for n in notes if not n.get("request")] == ["Asked for a new price.", "Accepted the price: $75.00.", "Paid $75.00 in CamCare. The provider can now see the address."])

# The provider's app is connected to the hub (SignalR long polling, the plain-HTTP fallback of WebSockets).
import threading
def hub_connect(token):
    s, neg = call("POST", "/hubs/chat/negotiate?negotiateVersion=1", token=token)
    tok = neg["connectionToken"]
    req = urllib.request.Request(BASE + f"/hubs/chat?id={tok}", data=b'{"protocol":"json","version":1}\x1e', method="POST")
    req.add_header("Authorization", "Bearer " + token)
    urllib.request.urlopen(req).read()
    return tok
def hub_poll(token, tok, out):
    deadline = datetime.now() + timedelta(seconds=15)
    while datetime.now() < deadline and not any('"target":"message"' in x for x in out):
        req = urllib.request.Request(BASE + f"/hubs/chat?id={tok}", method="GET")
        req.add_header("Authorization", "Bearer " + token)
        try:
            with urllib.request.urlopen(req, timeout=20) as r: out.extend(r.read().decode().split("\x1e"))
        except Exception as e: out.append("error " + str(e)); break
hub_tok = hub_connect(prov)
received = []
poller = threading.Thread(target=hub_poll, args=(prov, hub_tok, received)); poller.start()
import time; time.sleep(1)
s, msg = call("POST", f"/api/v1/conversations/{cid}/messages", {"body": "  Is 9:00 on Friday still fine?  "}, cust)
check("the customer sends a message (trimmed)", s == 200 and msg["body"] == "Is 9:00 on Friday still fine?" and msg["kind"] == "text")
poller.join(20)
live = [json.loads(x) for x in received if '"target":"message"' in x]
check("the provider's connected app receives it live over SignalR", len(live) == 1 and live[0]["arguments"][0]["id"] == msg["id"]
      and live[0]["arguments"][0]["body"] == "Is 9:00 on Friday still fine?")
s, b = call("POST", f"/api/v1/conversations/{cid}/messages", {"body": "hi"}, stranger)
check("a stranger cannot write in the chat (404)", s == 404)
s, b = call("POST", f"/api/v1/conversations/{cid}/messages", {"body": "   "}, cust)
check("an empty message is refused (422 chat.body)", s == 422 and b.get("code") == "chat.body")
s, page = call("GET", "/api/v1/conversations", token=prov)
row = next(r for r in page["items"] if r["id"] == cid)
check("the provider's chat list shows the unread with the booking code", s == 200 and row["unread"] >= 1 and row["bookingCode"].startswith("CC-"))
s, rr = call("POST", f"/api/v1/conversations/{cid}/read", token=prov)
check("the provider reads it (with the customer's earlier notes)", s == 200 and msg["id"] in rr["messageIds"])
s, page = call("GET", "/api/v1/conversations", token=prov)
check("nothing unread afterwards", next(r for r in page["items"] if r["id"] == cid)["unread"] == 0)
s, msgs = call("GET", f"/api/v1/conversations/{cid}/messages?limit=10", token=cust)
check("the customer sees their message marked read", s == 200 and msgs[0]["id"] == msg["id"] and msgs[0]["readAt"] is not None)
# Photos (Phase 8.5): a phone JPEG with a GPS block, sent as multipart/form-data
def jpeg_with_gps():
    def seg(m, p): return bytes([0xFF, m, (len(p)+2) >> 8, (len(p)+2) & 255]) + p
    tiff = b"II*\x00\x08\x00\x00\x00\x01\x00" + b"\x12\x01\x03\x00\x01\x00\x00\x00\x06\x00\x00\x00" + b"\x00\x00\x00\x00" + b"GPS-SECRET 11.55N 104.92E"
    return (b"\xFF\xD8" + seg(0xE0, b"JFIF\x00\x01\x01\x00\x00\x01\x00\x01\x00\x00") + seg(0xE1, b"Exif\x00\x00" + tiff)
            + seg(0xDB, b"\x00" + b"\x01" * 64) + seg(0xC0, b"\x08\x00\x01\x00\x01\x01\x01\x11\x00")
            + seg(0xDA, b"\x01\x01\x00\x00\x3F\x00") + b"\x12\x34\x56\x78\xFF\xD9")
def upload(path, data, caption, token, filename="leak.jpg"):
    boundary = "----camcare" + uuid.uuid4().hex
    body = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"photo\"; filename=\"{filename}\"\r\nContent-Type: image/jpeg\r\n\r\n").encode() + data
    body += f"\r\n--{boundary}\r\nContent-Disposition: form-data; name=\"caption\"\r\n\r\n{caption}\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(BASE + path, data=body, method="POST")
    req.add_header("Content-Type", f"multipart/form-data; boundary={boundary}"); req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req) as r: return r.status, json.loads(r.read())
    except urllib.error.HTTPError as e: return e.code, json.loads(e.read() or b"{}")
s, ph = upload(f"/api/v1/conversations/{cid}/photos", jpeg_with_gps(), "The leak is here", cust)
check("the customer sends a photo (multipart upload)", s == 200 and ph["kind"] == "photo" and ph["body"] == "The leak is here" and bool(ph["photoUrl"]))
with urllib.request.urlopen(ph["photoUrl"]) as r: served = r.read(); served_type = r.headers.get("Content-Type")
check("the photo link serves the cleaned JPEG, without its GPS block", served_type == "image/jpeg" and served.startswith(b"\xFF\xD8") and b"GPS-SECRET" not in served)
try:
    urllib.request.urlopen(ph["photoUrl"].replace("sig=", "sig=0")); tampered = 200
except urllib.error.HTTPError as e: tampered = e.code
check("a tampered photo link is refused (404)", tampered == 404)
s, b = upload(f"/api/v1/conversations/{cid}/photos", b"<?php echo 1; ?>", "", cust, filename="evil.jpg")
check("a file that only pretends to be a JPEG is refused (422 photo.type)", s == 422 and b.get("code") == "photo.type")
s, b = upload(f"/api/v1/conversations/{cid}/photos", jpeg_with_gps(), "", stranger)
check("a stranger cannot send a photo into the chat (404)", s == 404)
s, msgs = call("GET", f"/api/v1/conversations/{cid}/messages?limit=10", token=prov)
check("the provider sees the photo message with a fresh link", s == 200 and msgs[0]["kind"] == "photo" and "sig=" in msgs[0]["photoUrl"])

s, enq = call("POST", f"/api/v1/providers/{P}/conversation", token=cust)
check("Message on the provider's page opens the same chat as the booking, with its history", s == 200 and enq["id"] == cid and enq["canWrite"] is True)
s, page = call("GET", "/api/v1/conversations", token=cust)
check("the customer sees this provider once in the chat list", s == 200 and page["total"] == 1)
check("a quotation card names its booking", cards[0]["quotation"]["bookingId"] == qid)
s, _ = call("POST", f"/api/v1/providers/{Q}/conversation", token=cust)
check("no enquiry to an unverified provider (404)", s == 404)
s, _ = call("POST", f"/api/v1/providers/{P}/conversation", token=prov)
check("a provider cannot start an enquiry (403)", s == 403)

# Lists, search, profile
s, page = call("GET", "/api/v1/bookings?as=provider&pageSize=10", token=prov)
check("the provider's list shows the two bookings they received", s == 200 and page["total"] == 2)
s, page = call("GET", "/api/v1/bookings?status=expired", token=cust)
check("the customer filters their bookings by status", s == 200 and page["total"] == 1)
s, b = call("GET", "/api/v1/bookings?status=nonsense", token=cust)
check("an unknown status filter is a 400", s == 400)
s, _ = call("GET", "/api/v1/providers?pageSize=51")
check("search refuses a page size over 50 (422)", s == 422)
s, sr = call("GET", "/api/v1/providers?district=Daun%20Penh&sort=price")
check("search is public", s == 200)
s, pr = call("GET", f"/api/v1/providers/{P}")
check("a verified provider's public profile lists 2 services and 2 districts", s == 200 and len(pr["services"]) == 2 and len(pr["districts"]) == 2)
s, _ = call("GET", f"/api/v1/providers/{Q}")
check("an unverified provider has no public profile (404)", s == 404)
s, b = call("POST", "/api/v1/bookings", {**book, "preferredStart": iso(at(11)), "preferredEnd": iso(at(12))}, cust)
s, b = call("POST", f"/api/v1/bookings/{b['id']}/cancel", {"reason": " "}, cust)
check("cancelling needs a reason (422 booking.reason)", s == 422 and b.get("code") == "booking.reason")
s, _ = call("POST", f"/api/v1/admin/categories/{cl['id']}/retire", token=admin)
s, b = call("POST", "/api/v1/bookings", {**book, "preferredStart": iso(at(13)), "preferredEnd": iso(at(14))}, cust)
check("after the admin retires Window cleaning, its service cannot be booked (422)", s == 422 and b.get("code") == "service.inactive")

print(f"\n{sum(results)} passed, {len(results) - sum(results)} failed")
sys.exit(0 if all(results) else 1)
