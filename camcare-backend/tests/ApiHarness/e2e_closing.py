"""Step 3: deleting an account, the Help contacts, the policy pages, the admin settings and the CSV exports. Real HTTP against the harness."""
import json, time, uuid, urllib.request, urllib.error, urllib.parse
from datetime import datetime, timedelta, timezone

BASE = "http://127.0.0.1:5099"
results = []
pp = timezone(timedelta(hours=7))


def call(method, path, body=None, token=None, raw=None, ctype="application/json"):
    # The sign-in routes (and deleting an account) allow 10 calls a minute: wait and retry.
    while True:
        s, b = _call(method, path, body, token, raw, ctype)
        if s != 429:
            return s, b
        time.sleep(61)


def _call(method, path, body=None, token=None, raw=None, ctype="application/json"):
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
pt = otp("+85512830100"); prov = pt["accessToken"]
cat = [c for c in call("GET", "/api/v1/categories")[1] if "clean" in c["name"].lower()][0]
need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=prov)[1]
s, a = call("POST", "/api/v1/provider/application", {"businessName": "Closing Test Cleaning", "type": "company", "bio": None, "categoryIds": [cat["id"]],
                                                   "documents": [{"docType": d, "fileKey": upload(prov, d)} for d in need]}, prov)
pid = a["providerId"]
call("POST", f"/api/v1/admin/provider-applications/{pid}/decision", {"approve": True}, admin)
prov = f"test.{pid}.customer+provider.otp"
s, svc = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "Deep clean", "bookingType": "fixed_price", "basePrice": 40, "currency": "USD", "durationMinutes": 120}, prov)
days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"]
call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "07:00:00", "end": "20:00:00"} for d in days]}, prov)
call("PUT", "/api/v1/provider/schedule/instant-booking", {"enabled": False}, prov)  # these checks are about requests the provider answers
call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Chamkar Mon"]}, prov)
cust = otp("+85512830200")["accessToken"]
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



def raw_get(path, token):
    req = urllib.request.Request(BASE + path)
    req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type", ""), r.headers.get("Content-Disposition", ""), r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.headers.get("Content-Type", ""), "", e.read()


def finish(bid, start):
    advance_to(start)
    call("POST", f"/api/v1/bookings/{bid}/start", token=prov)
    call("POST", f"/api/v1/bookings/{bid}/done", token=prov)
    return call("POST", f"/api/v1/bookings/{bid}/confirm", token=cust)[0] == 200


# ---------- Public: Help contacts and policy pages ----------
s, sup = call("GET", "/api/v1/support")
check("support: anyone can see the Help contacts, with a t.me link", s == 200 and sup["available"] and sup["telegramUrl"] == "https://t.me/CamCareSupport" and sup["email"])
s, doc = call("GET", "/api/v1/legal/privacy?lang=km")
check("legal: the privacy policy in Khmer, without signing in", s == 200 and doc["language"] == "km" and doc["title"] == "គោលការណ៍ឯកជនភាព" and len(doc["sections"]) >= 10)
s, doc = call("GET", "/api/v1/legal/terms")
check("legal: the terms in English by default, dated", s == 200 and doc["language"] == "en" and doc["updated"] == "2026-12-23")
s, _ = call("GET", "/api/v1/legal/cookies")
check("legal: an unknown page is 404", s == 404)

# ---------- Admin settings ----------
s, st = call("GET", "/api/v1/admin/settings", token=admin)
check("settings: the launch commission of 12% with the cancellation rules and the payout day", s == 200 and st["commissionRate"] == 12 and st["freeCancelHours"] == 3
      and st["lateCancelFeePercent"] == 20 and st["payoutSchedule"] == "Every Monday" and st["support"]["telegram"] == "CamCareSupport")
s, _ = call("GET", "/api/v1/admin/settings", token=admin_nomfa)
check("settings: an admin without a second factor is refused (403)", s == 403)
s, _ = call("GET", "/api/v1/admin/settings", token=cust)
check("settings: a customer is refused (403)", s == 403)
s, e = call("PUT", "/api/v1/admin/settings/commission", {"ratePercent": 60, "note": "Too high"}, admin)
check("settings: a rate over 50% is refused (422 settings.rate)", s == 422 and e.get("code") == "settings.rate")
s, e = call("PUT", "/api/v1/admin/settings/commission", {"ratePercent": 10}, admin)
check("settings: a change without a reason is refused (422 settings.note)", s == 422 and e.get("code") == "settings.note")
s, st = call("PUT", "/api/v1/admin/settings/commission", {"ratePercent": 12.5, "note": "Covers the KHQR fee"}, admin)
check("settings: the rate changes to 12.5% from now, with the reason kept", s == 200 and st["commissionRate"] == 12.5 and st["commissionHistory"][0]["note"] == "Covers the KHQR fee")

# ---------- A provider with earnings waits for the payout ----------
b1, p1, start1 = book_paid()
check("a paid job is finished and confirmed", finish(b1, start1))
call("POST", f"/api/v1/bookings/{b1}/review", {"rating": 2, "reasons": ["late"], "comment": "Late, but the flat is clean."}, cust)
s, chk = call("GET", "/api/v1/me/deletion", token=prov)
check("delete: the provider is told earnings must be paid out first", s == 200 and not chk["canDelete"] and any(b["code"] == "unpaid_earnings" for b in chk["blockers"]))
check("overview: nobody is waiting for a payout while the 7 days run", call("GET", "/api/v1/admin/overview", token=admin)[1]["attention"]["payoutsDue"] == 0)
call("POST", f"/test/advance/{7 * 24 * 60 + 5}")
s, o = call("GET", "/api/v1/admin/overview", token=admin)
check("overview: one provider is waiting for a payout", s == 200 and o["attention"]["payoutsDue"] == 1)

# ---------- Exports ----------
call("PUT", "/api/v1/provider/payout-account", {"type": "bank", "bankName": "ABA", "accountName": "Closing Test Cleaning", "accountNumber": "000 123 456"}, prov)
s, ctype, disp, data = raw_get("/api/v1/admin/exports/payouts-due.csv", admin)
text = data.decode("utf-8-sig")
check("exports: payouts due is a CSV file to download, with a byte order mark", s == 200 and ctype.startswith("text/csv") and "attachment" in disp and data[:3] == b"\xef\xbb\xbf")
check("exports: it lists the provider with the full account number and the amount to pay", "Closing Test Cleaning" in text and "000123456" in text and ",USD,35.20," in text)
s, ctype, disp, data = raw_get("/api/v1/admin/exports/payouts-due.csv", cust)
check("exports: a customer cannot download it (403)", s == 403)
s, ctype, disp, data = raw_get("/api/v1/admin/exports/bookings.csv?from=2026-12-10&to=2026-12-01", admin)
check("exports: an end before the start is refused (422)", s == 422)
s, ctype, disp, data = raw_get("/api/v1/admin/exports/bookings.csv", admin)
check("exports: the bookings file has the header with CamCare's commission", s == 200 and "Booking,Completed on,Service,Provider,District,Currency,Total,CamCare commission,Provider earnings" in data.decode("utf-8-sig"))

payee = next(p for p in admin_queue()["payouts"] if p["providerId"] == pid)
amount = payee["balances"][0]["available"]
s, _ = call("POST", "/api/v1/admin/payouts", {"providerId": pid, "amount": amount, "currency": "USD", "reference": "ABA 777"}, admin)
check("the admin pays the provider", s == 200)
s, ctype, disp, data = raw_get("/api/v1/admin/exports/payouts.csv", admin)
check("exports: the payout history (the harness has no history store, so just the header)", s == 200 and data.decode("utf-8-sig").startswith("Paid on,Provider,Currency,Amount,Transfer reference,Paid by"))

# ---------- The customer deletes their account ----------
b2, p2, start2 = book_paid()
s, chk = call("GET", "/api/v1/me/deletion", token=cust)
check("delete: an open (paid) booking blocks deletion, with its code", s == 200 and not chk["canDelete"] and chk["blockers"][0]["code"] == "open_bookings"
      and len(chk["blockers"][0]["bookingCodes"]) == 1 and chk["needsPassword"] is False)
s, e = call("POST", "/api/v1/me/delete", {"confirm": True}, cust)
check("delete: trying anyway is refused (409 account.open_bookings)", s == 409 and e.get("code") == "account.open_bookings")
check("the second job is finished too", finish(b2, start2))
s, e = call("POST", "/api/v1/me/delete", {"confirm": False}, cust)
check("delete: the confirmation is needed (422)", s == 422 and e.get("code") == "account.confirm")
s, _ = call("POST", "/api/v1/me/delete", {"confirm": True}, cust)
check("delete: the customer (a phone-code account) deletes the account (204)", s == 204)
s, e = call("GET", "/api/v1/me", token=cust)
check("delete: the same session stops working at once (401 auth.account_deleted)", s == 401 and e.get("code") == "auth.account_deleted")
s, page = call("GET", f"/api/v1/providers/{pid}/reviews")
check("delete: the review stays, shown as by a former customer", s == 200 and page["items"][0]["authorName"] == "Former customer" and page["items"][0]["rating"] == 2)

# ---------- An email account needs its password ----------
tag = uuid.uuid4().hex[:8]
email = f"person.{tag}@gmail.com"
s, reg = call("POST", "/api/v1/auth/register", {"email": email, "password": "Leaving-Soon-9", "displayName": "Leaving Person", "phone": "0" + "17" + str(int(tag, 16) % 10**6).zfill(6)})
tok = reg["accessToken"]
s, chk = call("GET", "/api/v1/me/deletion", token=tok)
check("delete: an email account can delete and needs its password", s == 200 and chk["canDelete"] and chk["needsPassword"])
s, e = call("POST", "/api/v1/me/delete", {"password": "wrong", "confirm": True}, tok)
check("delete: a wrong password is refused (422 account.password)", s == 422 and e.get("code") == "account.password")
s, _ = call("POST", "/api/v1/me/delete", {"password": "Leaving-Soon-9", "confirm": True}, tok)
check("delete: with the password it is deleted (204)", s == 204)
s, e = call("POST", "/api/v1/auth/login", {"email": email, "password": "Leaving-Soon-9"})
check("delete: the email no longer signs in", s in (400, 401, 422))
s, reg2 = call("POST", "/api/v1/auth/register", {"email": email, "password": "Coming-Back-9", "displayName": "Back Again", "phone": "0" + "18" + str(int(tag, 16) % 10**6).zfill(6)})
check("delete: the same email can make a new account later", s == 200)

# ---------- The provider deletes their account once paid ----------
s, chk = call("GET", "/api/v1/me/deletion", token=prov)
check("delete: the second job's earnings must be paid out first", s == 200 and [b["code"] for b in chk["blockers"]] == ["unpaid_earnings"])
call("POST", f"/test/advance/{7 * 24 * 60 + 5}")
payee = next(p for p in admin_queue()["payouts"] if p["providerId"] == pid)
call("POST", "/api/v1/admin/payouts", {"providerId": pid, "amount": payee["balances"][0]["available"], "currency": "USD", "reference": "ABA 778"}, admin)
s, chk = call("GET", "/api/v1/me/deletion", token=prov)
check("delete: once paid out, nothing blocks the provider", s == 200 and chk["canDelete"])
s, _ = call("POST", "/api/v1/me/delete", {"confirm": True}, prov)
check("delete: the provider deletes the account (204)", s == 204)
s, found = call("GET", f"/api/v1/providers?categoryId={cat['id']}")
check("delete: the provider is gone from search", not any(i["providerId"] == pid for i in found["items"]))
s, _ = call("GET", f"/api/v1/providers/{pid}")
check("delete: and their page is gone (404)", s == 404)
s, e = call("GET", "/api/v1/provider/photos", token=prov)
check("delete: their session no longer works (401)", s == 401)

# ---------- Suspension also applies at once ----------
victim = otp("+85512830300")
vt = victim["accessToken"]
vid = call("GET", "/api/v1/me", token=vt)[1]["id"]
s, _ = call("POST", f"/api/v1/admin/users/{vid}/status", {"suspend": True}, admin)
s2, e = call("GET", "/api/v1/me", token=vt)
check("suspension: a suspended person's session stops at once (401 auth.account_suspended)", s == 200 and s2 == 401 and e.get("code") == "auth.account_suspended")
s, _ = call("POST", f"/api/v1/admin/users/{vid}/status", {"suspend": False}, admin)
s2, _ = call("GET", "/api/v1/me", token=vt)
check("suspension: reinstated, the same session works again", s == 200 and s2 == 200)

print(f"\n{sum(results)}/{len(results)} passed")
import sys; sys.exit(0 if all(results) else 1)
