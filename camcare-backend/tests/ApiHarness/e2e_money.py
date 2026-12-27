"""Money safety: cancel a paid booking with a refund, report a problem, admin decisions, refunds sent, weekly payouts.
Real HTTP against the harness (CamCare's rules: free cancel until 3 h before, then the provider keeps 20%)."""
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
s, a = call("POST", "/api/v1/provider/application", {"businessName": "Money Test Cleaning", "type": "company", "bio": None, "categoryIds": [cat["id"]],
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
check("setup: a verified provider with a $40 service and a customer", s == 201 and svc.get("id"))

job_day = [2]


def book_paid(hour=9):
    """Books the $40 clean on a new day (so slots never overlap), the provider accepts, the customer pays by KHQR."""
    job_day[0] += 1
    d = (now().astimezone(pp) + timedelta(days=job_day[0])).date()
    start = datetime(d.year, d.month, d.day, hour, 0, tzinfo=pp)
    s, bk = call("POST", "/api/v1/bookings", {"serviceId": svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "Whole flat.",
                                             "preferredStart": start.isoformat(), "preferredEnd": (start + timedelta(hours=2)).isoformat()}, cust)
    call("POST", f"/api/v1/bookings/{bk['id']}/accept", token=prov)
    s, pay = call("POST", f"/api/v1/bookings/{bk['id']}/payments/khqr", token=cust)
    call("POST", f"/api/v1/dev/payments/{pay['id']}/simulate-paid", token=cust)
    s, paid = call("GET", f"/api/v1/payments/{pay['id']}", token=cust)
    return bk["id"], pay["id"], start


def earning(bid):
    lines = []
    for month in {now().astimezone(pp).strftime("%Y-%m"), (now().astimezone(pp) - timedelta(days=31)).strftime("%Y-%m")}:
        lines += call("GET", f"/api/v1/provider/earnings?month={month}", token=prov)[1]["items"]
    return next((x for x in lines if x["bookingId"] == bid), None)


def money(bid, token=cust):
    return call("GET", f"/api/v1/bookings/{bid}/money", token=token)


def admin_queue():
    return call("GET", "/api/v1/admin/money", token=admin)[1]


# ---------- 1. Early cancellation: full refund ----------
b1, p1, start1 = book_paid()
s, m = money(b1)
check("paid booking: CamCare holds the money, free cancellation until 3 h before, full $40 refund",
      s == 200 and m["paidAmount"] == 40 and m["heldByCamCare"] and m["cancellation"]["allowed"] and m["cancellation"]["refund"] == 40
      and m["cancellation"]["providerKeeps"] == 0 and datetime.fromisoformat(m["cancellation"]["freeUntil"]) == start1 - timedelta(hours=3))
check("before the job time the customer can cancel, not report", m["canReport"] is False)
s, _ = money(b1, f"test.{uuid.uuid4()}.customer.otp")
check("someone else's booking money is not found (404)", s == 404)
s, c = call("POST", f"/api/v1/bookings/{b1}/cancel", {"reason": "Plans changed"}, cust)
check("the customer cancels the paid booking (200, cancelled)", s == 200 and c["status"] == "cancelled")
s, m = money(b1)
check("a $40 refund is now owed to the customer (pending until CamCare sends it)",
      len(m["refunds"]) == 1 and m["refunds"][0]["amount"] == 40 and m["refunds"][0]["state"] == "pending" and not m["heldByCamCare"])
e = earning(b1)
check("the provider's earnings show the booking as refunded, $0", e and e["state"] == "refunded" and e["earnings"] == 0)
msgs = call("GET", f"/api/v1/conversations?page=1&pageSize=50", token=cust)[1]

# ---------- 2. Admin sends the refund ----------
s, _ = call("GET", "/api/v1/admin/money", token=admin_nomfa)
check("an admin without a second factor cannot open the money queue (403)", s == 403)
s, _ = call("GET", "/api/v1/admin/money", token=prov)
check("a provider cannot open the money queue (403)", s == 403)
q = admin_queue()
r1 = next((r for r in q["refunds"] if r["bookingId"] == b1), None)
check("the admin's queue lists the $40 refund with the customer's name and the payment reference",
      r1 and r1["amount"] == 40 and r1["customerName"] == "Money Customer" and r1["paymentReference"])

def refund_account(bid, number="000 123 456", token=cust, bank="ABA"):
    return call("POST", f"/api/v1/bookings/{bid}/refund-account", {"bankName": bank, "accountName": "Money Customer", "accountNumber": number}, token)

check("no account given yet: the customer and the admin both see that it is missing", m["refundAccount"] is None and r1["account"] is None)
s, e = refund_account(b1, "12")
check("an account number that is too short is refused (422 refund.number)", s == 422 and e.get("code") == "refund.number")
check("the provider can't choose where the refund goes (403)", refund_account(b1, token=prov)[0] == 403)
check("nor can a stranger (404)", refund_account(b1, token=f"test.{uuid.uuid4()}.customer.otp")[0] == 404)
s, m = refund_account(b1)
check("the customer says where to send it; only the last 4 digits come back", s == 200 and m["refundAccount"]["accountNumberMasked"] == "•••• 3456" and "000123456" not in json.dumps(m))
check("the provider doesn't see the customer's account", money(b1, prov)[1]["refundAccount"] is None and "3456" not in json.dumps(money(b1, prov)[1]))
r1 = next(r for r in admin_queue()["refunds"] if r["bookingId"] == b1)
check("the admin sees the full account to send to", r1["account"]["accountNumber"] == "000123456" and r1["account"]["bankName"] == "ABA" and r1["account"]["accountName"] == "Money Customer")
s, e = call("POST", f"/api/v1/admin/refunds/{r1['id']}/sent", {"reference": " "}, admin)
check("marking it sent needs the transfer reference (422 refund.reference)", s == 422 and e.get("code") == "refund.reference")
s, q = call("POST", f"/api/v1/admin/refunds/{r1['id']}/sent", {"reference": "ABA 1234567"}, admin)
check("the admin marks the refund sent; it leaves the queue", s == 200 and not any(r["id"] == r1["id"] for r in q["refunds"]))
s, e = call("POST", f"/api/v1/admin/refunds/{r1['id']}/sent", {"reference": "ABA 1234567"}, admin)
check("marking it sent twice is refused (409 refund.already_sent)", s == 409 and e.get("code") == "refund.already_sent")
s, b = call("GET", f"/api/v1/bookings/{b1}", token=cust)
s2, pay = call("GET", f"/api/v1/payments/{p1}", token=cust)
check("the booking is now refunded and the payment marked refunded", b["status"] == "refunded" and pay["status"] == "refunded")
m = money(b1)[1]
check("the customer sees the refund as sent, and to which account", m["refunds"][0]["state"] == "sent" and m["refunds"][0]["sentAt"] and m["refunds"][0]["sentTo"] == "ABA •••• 3456")
check("the provider sees it was sent, not to where", money(b1, prov)[1]["refunds"][0]["sentTo"] is None)
s, e = refund_account(b1)
check("with nothing left to send, no account is asked for (409 refund.nothing_to_send)", s == 409 and e.get("code") == "refund.nothing_to_send")

# ---------- 3. Late cancellation: the provider keeps 20% ----------
b2, p2, start2 = book_paid()
advance_to(start2 - timedelta(hours=2))
m = money(b2)[1]
check("2 h before the job: cancelling refunds $32 and the provider keeps $8", m["cancellation"]["refund"] == 32 and m["cancellation"]["providerKeeps"] == 8)
call("POST", f"/api/v1/bookings/{b2}/cancel", {"reason": "Something came up"}, cust)
e = earning(b2)
check("the provider's earnings: $8 earned for the late cancellation (no commission on it)", e and e["state"] == "earned" and e["earnings"] == 8)
r2 = next(r for r in admin_queue()["refunds"] if r["bookingId"] == b2)
check("the next refund already has the saved account", r2["account"]["accountNumber"] == "000123456" and money(b2)[1]["refundAccount"]["bankName"] == "ABA")
s, m = refund_account(b2, "money.customer@aclb", bank="Bakong")
check("a typed account has no KHQR for the admin to scan", next(r for r in admin_queue()["refunds"] if r["bookingId"] == b2)["account"]["khqr"] is None)
check("the customer changes it to a Bakong ID", s == 200 and m["refundAccount"]["accountNumberMasked"] == "mo•••@aclb")
call("POST", f"/api/v1/admin/refunds/{r2['id']}/sent", {"reference": "Bakong 998877"}, admin)
pay = call("GET", f"/api/v1/payments/{p2}", token=cust)[1]
check("after sending $32 of $40 back, the payment is partially refunded", pay["status"] == "partially_refunded")

# ---------- 4. The provider can't do it, at the last minute: full refund (the other reports are in e2e_problem.py) ----------
b3, p3, start3 = book_paid()
advance_to(start3 - timedelta(minutes=30))
m = money(b3, prov)[1]
check("the provider has no cancel button after the payment", m["cancellation"]["allowed"] is False and "Report a problem" in m["cancellation"]["notAllowedReason"])
b = "----x" + uuid.uuid4().hex
form = "".join(f'--{b}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n' for k, v in {"kind": "cant_do", "text": "My motorbike broke down"}.items()) + f"--{b}--\r\n"
s, m = call("POST", f"/api/v1/bookings/{b3}/problem", raw=form.encode(), token=prov, ctype=f"multipart/form-data; boundary={b}")
check("30 minutes before the job the provider says they can't do it", s == 200 and call("GET", f"/api/v1/bookings/{b3}", token=prov)[1]["status"] == "cancelled")
check("the customer is owed the full $40", money(b3)[1]["refunds"][0]["amount"] == 40)


def khqr(amount=None):
    f = lambda tag, value: f"{tag}{len(value):02d}{value}"
    text = f("00", "01") + f("01", "11") + f("29", f("00", "srey_pov@aclb") + f("01", "555666777") + f("02", "ACLEDA Bank")) + f("53", "840") \
        + (f("54", amount) if amount else "") + f("58", "KH") + f("59", "SREY POV") + f("60", "Phnom Penh") + "6304"
    return text + f"{binascii.crc_hqx(text.encode(), 0xFFFF):04X}"

def by_khqr(text):
    return call("POST", f"/api/v1/bookings/{b3}/refund-account", {"khqr": text}, cust)

s, e = by_khqr("https://example.com/not-a-khqr")
check("a QR that is not a KHQR is refused (422 refund.khqr)", s == 422 and e.get("code") == "refund.khqr")
s, e = by_khqr(khqr("40.00"))
check("a KHQR with a fixed amount is refused (422 refund.khqr)", s == 422 and e.get("code") == "refund.khqr")
s, m = by_khqr(khqr())
check("the customer gives their KHQR: name and bank are read from it, the code itself doesn't come back",
      s == 200 and m["refundAccount"]["accountName"] == "SREY POV" and m["refundAccount"]["bankName"] == "ACLEDA Bank"
      and m["refundAccount"]["accountNumberMasked"] == "•••• 6777" and "555666777" not in json.dumps(m) and "000201" not in json.dumps(m))
r3 = next(r for r in admin_queue()["refunds"] if r["bookingId"] == b3)
check("the admin gets the same KHQR to scan", r3["account"]["khqr"] == khqr() and r3["account"]["accountNumber"] == "555666777")

def valid_for(code, amount):
    return code and f"54{len(amount):02d}{amount}58" in code and code[-4:] == f"{binascii.crc_hqx(code[:-4].encode(), 0xFFFF):04X}"

check("and a code with the $40.00 already inside", valid_for(r3["payKhqr"], "40.00") and "srey_pov@aclb" in r3["payKhqr"])

# ---------- 5. A job in progress: no cancelling, but a problem can be reported ----------
b4, p4, start4 = book_paid()
advance_to(start4)
call("POST", f"/api/v1/bookings/{b4}/start", token=prov)
s, e = call("POST", f"/api/v1/bookings/{b4}/cancel", {"reason": "Too slow"}, cust)
check("the customer cannot cancel a job in progress (422 booking.cannot_cancel)", s == 422 and e.get("code") == "booking.cannot_cancel")
m = money(b4)[1]
check("the customer can report a problem on a job in progress", m["canReport"] and m["cancellation"]["allowed"] is False)
s, e = call("POST", f"/api/v1/bookings/{b4}/report", {"reason": "Bad"}, cust)
check("a problem needs a real description (422 dispute.reason)", s == 422 and e.get("code") == "dispute.reason")
s, e = call("POST", f"/api/v1/bookings/{b4}/report", {"reason": "The cleaner left after 30 minutes and the kitchen is not done."}, prov)
check("a provider cannot report a problem on their own job (403)", s == 403)
s, m = call("POST", f"/api/v1/bookings/{b4}/report", {"reason": "The cleaner left after 30 minutes and the kitchen is not done."}, cust)
check("the customer reports the problem; it is open and CamCare holds the money", s == 200 and m["dispute"]["isOpen"] and m["heldByCamCare"] and not m["canReport"])
s, e = call("POST", f"/api/v1/bookings/{b4}/report", {"reason": "Reporting the same problem a second time."}, cust)
check("a second report on the same booking is refused (409 dispute.exists)", s == 409 and e.get("code") == "dispute.exists")
check("the provider's earnings show the job under review", earning(b4)["state"] == "under_review")
s, m = call("POST", f"/api/v1/bookings/{b4}/report/response", {"response": "The customer asked me to stop because of a visitor; I can come back tomorrow."}, prov)
check("the provider answers the report", s == 200 and m["dispute"]["providerResponse"].startswith("The customer asked"))
s, e = call("POST", f"/api/v1/bookings/{b4}/report/response", {"response": "Answering a second time, which is not allowed."}, prov)
check("the provider can answer only once (409 dispute.answered)", s == 409 and e.get("code") == "dispute.answered")
d4 = next((d for d in admin_queue()["disputes"] if d["bookingId"] == b4), None)
check("the admin's queue shows the problem with both sides of the story", d4 and d4["reason"].startswith("The cleaner") and d4["providerResponse"] and d4["total"] == 40)
s, e = call("POST", f"/api/v1/admin/disputes/{d4['id']}/decision", {"decision": "partial_refund", "refundAmount": 40}, admin)
check("a part refund of everything is refused: choose a full refund (422 dispute.refund_amount)", s == 422 and e.get("code") == "dispute.refund_amount")
s, q = call("POST", f"/api/v1/admin/disputes/{d4['id']}/decision", {"decision": "partial_refund", "refundAmount": 10, "note": "Half the kitchen was done."}, admin)
check("the admin refunds $10 of $40; the problem leaves the queue", s == 200 and not any(d["id"] == d4["id"] for d in q["disputes"]))
s, e = call("POST", f"/api/v1/admin/disputes/{d4['id']}/decision", {"decision": "release"}, admin)
check("a decided problem cannot be decided again (409 dispute.decided)", s == 409 and e.get("code") == "dispute.decided")
b = call("GET", f"/api/v1/bookings/{b4}", token=cust)[1]
m = money(b4)[1]
check("the booking counts as completed, a $10 refund is owed, and both sides see the decision",
      b["status"] == "completed" and m["refunds"][0]["amount"] == 10 and m["dispute"]["decision"] == "partial_refund" and m["dispute"]["adminNote"] == "Half the kitchen was done.")
e = earning(b4)
check("the provider keeps $35.20 − $8.80 = $26.40 (CamCare gives back its $1.20 share of the commission)", e["state"] == "earned" and e["earnings"] == 26.4 and e["commission"] == 3.6)

# ---------- 6. "The provider did not come": full refund decided ----------
b5, p5, start5 = book_paid()
s, e = call("POST", f"/api/v1/bookings/{b5}/report", {"reason": "Nobody came and nobody answered the phone."}, cust)
check("'nobody came' can't be reported before the job time (422 booking.cannot_report)", s == 422 and e.get("code") == "booking.cannot_report")
advance_to(start5 + timedelta(minutes=45))
s, m = call("POST", f"/api/v1/bookings/{b5}/report", {"reason": "Nobody came and nobody answered the phone."}, cust)
check("45 minutes after the job time, 'nobody came' is reported", s == 200 and m["dispute"]["isOpen"])
d5 = next(d for d in admin_queue()["disputes"] if d["bookingId"] == b5)
s, q = call("POST", f"/api/v1/admin/disputes/{d5['id']}/decision", {"decision": "refund"}, admin)
b = call("GET", f"/api/v1/bookings/{b5}", token=cust)[1]
check("a full refund: the booking is refunded and $40 is owed to the customer", s == 200 and b["status"] == "refunded"
      and any(r["bookingId"] == b5 and r["amount"] == 40 for r in q["refunds"]))
check("the provider's earnings show it refunded, $0", earning(b5)["state"] == "refunded" and earning(b5)["earnings"] == 0)

# ---------- 7. A problem released to the provider ----------
b6, p6, start6 = book_paid()
advance_to(start6)
call("POST", f"/api/v1/bookings/{b6}/start", token=prov); call("POST", f"/api/v1/bookings/{b6}/done", token=prov)
call("POST", f"/api/v1/bookings/{b6}/report", {"reason": "There is a stain on the sofa that was not there before."}, cust)
d6 = next(d for d in admin_queue()["disputes"] if d["bookingId"] == b6)
s, _ = call("POST", f"/api/v1/admin/disputes/{d6['id']}/decision", {"decision": "release", "note": "Photos show the stain was there before."}, admin)
b = call("GET", f"/api/v1/bookings/{b6}", token=cust)[1]
check("released: the job is completed, nothing refunded, the provider earns the full $35.20",
      s == 200 and b["status"] == "completed" and money(b6)[1]["refunds"] == [] and earning(b6)["earnings"] == 35.2)

# ---------- 8. Weekly payouts ----------
s, po = call("GET", "/api/v1/provider/payouts", token=prov)
usd = next(x for x in po["balances"] if x["currency"] == "USD")
check("the provider sees $69.60 available (8.00 + 26.40 + 35.20), nothing paid out yet, paid every Monday",
      s == 200 and po["account"] is None and round(usd["available"], 2) == 69.6 and usd["paidOut"] == 0 and po["schedule"] == "Every Monday")
s, _ = call("GET", "/api/v1/provider/payouts", token=cust)
check("a customer cannot open payouts (403)", s == 403)
s, e = call("POST", "/api/v1/admin/payouts", {"providerId": pid, "amount": 10, "currency": "USD", "reference": "ABA 555"}, admin)
check("no payout without a payout account (422 payout.no_account)", s == 422 and e.get("code") == "payout.no_account")
s, e = call("PUT", "/api/v1/provider/payout-account", {"type": "bank", "bankName": "ABA", "accountName": "Money Test Cleaning", "accountNumber": "12"}, prov)
check("an account number that is too short is refused (422 payout.number)", s == 422 and e.get("code") == "payout.number")
s, po = call("PUT", "/api/v1/provider/payout-account", {"type": "bank", "bankName": "ABA", "accountName": "Money Test Cleaning", "accountNumber": "000 123 456"}, prov)
check("the provider saves an ABA account; only the last 4 digits come back", s == 200 and po["account"]["accountNumberMasked"] == "•••• 3456"
      and "000123456" not in json.dumps(po))
payee = next((p for p in admin_queue()["payouts"] if p["providerId"] == pid), None)
check("the admin's payouts list shows the provider, $69.60 owed, and the full account number to send to",
      payee and payee["account"]["accountNumber"] == "000123456" and payee["account"]["bankName"] == "ABA"
      and round(next(b for b in payee["balances"] if b["currency"] == "USD")["available"], 2) == 69.6)
s, e = call("POST", "/api/v1/admin/payouts", {"providerId": pid, "amount": 70, "currency": "USD", "reference": "ABA 555"}, admin)
check("paying more than is owed is refused (422 payout.amount)", s == 422 and e.get("code") == "payout.amount")
s, e = call("POST", "/api/v1/admin/payouts", {"providerId": pid, "amount": 69.6, "currency": "USD", "reference": ""}, admin)
check("a payout needs the transfer reference (422 payout.reference)", s == 422 and e.get("code") == "payout.reference")
s, q = call("POST", "/api/v1/admin/payouts", {"providerId": pid, "amount": 69.6, "currency": "USD", "reference": "ABA 20261221-01"}, admin)
check("the admin records the $69.60 payout; the provider leaves the list", s == 200 and not any(p["providerId"] == pid for p in q["payouts"]))
po = call("GET", "/api/v1/provider/payouts", token=prov)[1]
usd = next(x for x in po["balances"] if x["currency"] == "USD")
check("the provider sees $69.60 paid out, $0 available, and the payout in their history",
      round(usd["paidOut"], 2) == 69.6 and usd["available"] == 0 and po["history"][0]["reference"] == "ABA 20261221-01")
s, _ = call("PUT", "/api/v1/provider/payout-account", {"type": "wallet", "bankName": "Wing", "accountName": "Money Test", "accountNumber": "012345678"}, prov)
check("the provider can change to a Wing wallet", s == 200)
s, e = call("PUT", "/api/v1/provider/payout-account", {"type": "bank", "khqr": khqr("5.00")}, prov)
check("a provider's KHQR with a fixed amount is refused (422 payout.khqr)", s == 422 and e.get("code") == "payout.khqr")
s, po2 = call("PUT", "/api/v1/provider/payout-account", {"type": "bank", "khqr": khqr()}, prov)
check("the provider gives their KHQR; only the last 4 digits come back", s == 200 and po2["account"]["accountNumberMasked"] == "•••• 6777" and "000201" not in json.dumps(po2))
check("the next payout date is a Monday, today or within a week", datetime.fromisoformat(po["nextPayoutOn"]).weekday() == 0)

# ---------- 9. Held for 7 days, while the customer can still report a problem ----------
def usd_balance():
    return next(x for x in call("GET", "/api/v1/provider/payouts", token=prov)[1]["balances"] if x["currency"] == "USD")

def finished_job():
    bid, _, start = book_paid()
    advance_to(start)
    for step, who in (("start", prov), ("done", prov), ("confirm", cust)):
        call("POST", f"/api/v1/bookings/{bid}/{step}", token=who)
    return bid

def pay(amount, reference):
    return call("POST", "/api/v1/admin/payouts", {"providerId": pid, "amount": amount, "currency": "USD", "reference": reference}, admin)

b7 = finished_job()
usd = usd_balance()
check("a job finished today is held: $0 ready, $35.20 clearing", usd["available"] == 0 and round(usd["clearing"], 2) == 35.2)
check("it is not in the payouts to make, and paying it early is refused (422 payout.amount)",
      not any(p["providerId"] == pid for p in admin_queue()["payouts"]) and pay(35.2, "ABA early")[1].get("code") == "payout.amount")
call("POST", f"/api/v1/bookings/{b7}/report", {"reason": "The oven was never cleaned, only the outside."}, cust)
d7 = next(d for d in admin_queue()["disputes"] if d["bookingId"] == b7)
s, _ = call("POST", f"/api/v1/admin/disputes/{d7['id']}/decision", {"decision": "refund", "note": "Not done."}, admin)
usd = usd_balance()
check("reported within the 7 days and refunded: CamCare paid nothing out, so nobody owes anything", s == 200 and usd["available"] == 0 and usd["clearing"] == 0 and usd["owed"] == 0)

b8 = finished_job()
call("POST", f"/test/advance/{7 * 24 * 60 + 5}")
usd = usd_balance()
s, e = call("POST", f"/api/v1/bookings/{b8}/report", {"reason": "Too late to report this problem now."}, cust)
check("after 7 days the $35.20 is ready to pay out, and the customer can no longer report", round(usd["available"], 2) == 35.2 and usd["clearing"] == 0 and s >= 400)
payee = next(p for p in admin_queue()["payouts"] if p["providerId"] == pid)
check("the admin gets the provider's KHQR with the $35.20 already inside", valid_for(payee["payKhqr"], "35.20"))
check("the admin can pay it now", pay(35.2, "ABA 20261230-01")[0] == 200 and usd_balance()["available"] == 0)

# ---------- 10. The monthly statement ----------
def statement(token, query=""):
    req = urllib.request.Request(BASE + "/api/v1/provider/earnings/statement.csv" + query, headers={"Authorization": "Bearer " + token})
    try:
        with urllib.request.urlopen(req) as r: return r.status, r.headers.get("Content-Type", ""), r.headers.get("Content-Disposition", ""), r.read().decode("utf-8-sig")
    except urllib.error.HTTPError as e: return e.code, "", "", ""

month = call("GET", "/api/v1/provider/earnings", token=prov)[1]
s, ctype, disp, text = statement(prov, f"?month={month['month']}")
check("the statement is a CSV named after the month, one row per paid job on the page", s == 200 and ctype.startswith("text/csv")
      and f"camcare-earnings-{month['month']}.csv" in disp and len(text.strip().split("\r\n")) == 1 + len(month["items"]))
check("a future month is refused (422), a customer too (403)", statement(prov, "?month=2099-01")[0] == 422 and statement(cust)[0] == 403)

print(f"\n{sum(results)} passed, {len(results) - sum(results)} failed")
