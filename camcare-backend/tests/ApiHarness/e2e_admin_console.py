"""Phase 10.10: the admin console API (overview, bookings, payments, users, suspend/reinstate) over real HTTP against the harness."""
import json, sys, uuid, urllib.request, urllib.error, urllib.parse
from datetime import datetime, timedelta, timezone

BASE = "http://127.0.0.1:5099"
results = []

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
    s, b = call("POST", "/api/v1/auth/otp/verify", {"phone": phone, "code": code})
    return s, b

def upload(token, doc):
    b = "----x" + uuid.uuid4().hex
    body = (f'--{b}\r\nContent-Disposition: form-data; name="file"; filename="d.pdf"\r\nContent-Type: application/pdf\r\n\r\n').encode() + b"%PDF-1.4 x" \
        + f'\r\n--{b}\r\nContent-Disposition: form-data; name="docType"\r\n\r\n{doc}\r\n--{b}--\r\n'.encode()
    return call("POST", "/api/v1/provider/documents", raw=body, token=token, ctype=f"multipart/form-data; boundary={b}")[1]["fileKey"]

admin = f"test.{uuid.uuid4()}.admin.pwd+mfa"
PROVIDER_PHONE, CUSTOMER_PHONE = "+85512600100", "+85512600200"

# Setup: a verified cleaning provider with a $40 service, a customer, and one paid booking.
s, pt = otp(PROVIDER_PHONE); prov = pt["accessToken"]
cats = call("GET", "/api/v1/categories")[1]; cat = [c for c in cats if "clean" in c["name"].lower()][0]
need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=prov)[1]
s, a = call("POST", "/api/v1/provider/application", {"businessName": "Sparkle Cleaners", "type": "company", "bio": None, "categoryIds": [cat["id"]],
                                                   "documents": [{"docType": d, "fileKey": upload(prov, d)} for d in need]}, prov)
pid = a["providerId"]
call("POST", f"/api/v1/admin/provider-applications/{pid}/decision", {"approve": True}, admin)
prov = f"test.{pid}.customer+provider.otp"
s, svc = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "Deep clean", "bookingType": "fixed_price", "basePrice": 40, "currency": "USD", "durationMinutes": 180}, prov)
days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"]
call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "08:00:00", "end": "17:00:00"} for d in days]}, prov)
call("PUT", "/api/v1/provider/schedule/instant-booking", {"enabled": False}, prov)  # these checks are about requests the provider answers
call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Chamkar Mon"]}, prov)
s, ct = otp(CUSTOMER_PHONE); cust = ct["accessToken"]
call("PATCH", "/api/v1/me", {"displayName": "Srey Pov"}, cust)
now = datetime.fromisoformat(call("GET", "/test/now")[1]["now"]); pp = timezone(timedelta(hours=7))
d = (now.astimezone(pp) + timedelta(days=2)).date(); start = datetime(d.year, d.month, d.day, 9, 0, tzinfo=pp)
s, bk = call("POST", "/api/v1/bookings", {"serviceId": svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "Whole flat.",
                                         "preferredStart": start.isoformat(), "preferredEnd": (start + timedelta(hours=3)).isoformat()}, cust)
call("POST", f"/api/v1/bookings/{bk['id']}/accept", token=prov)
s, pay = call("POST", f"/api/v1/bookings/{bk['id']}/payments/khqr", token=cust)
call("POST", f"/api/v1/dev/payments/{pay['id']}/simulate-paid", token=cust); call("GET", f"/api/v1/payments/{pay['id']}", token=cust)
s, bk2 = call("POST", "/api/v1/bookings", {"serviceId": svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "Kitchen only.",
                                          "preferredStart": (start + timedelta(hours=4)).isoformat(), "preferredEnd": (start + timedelta(hours=7)).isoformat()}, cust)
check("setup: a verified provider, a paid booking and a new request", s == 201 and pay.get("id"))

# Who may see the console
for path in ["/api/v1/admin/overview", "/api/v1/admin/bookings", "/api/v1/admin/payments", "/api/v1/admin/users"]:
    s1, _ = call("GET", path, token=cust); s2, _ = call("GET", path, token=f"test.{uuid.uuid4()}.admin.pwd")
    check(f"{path}: a customer (403) and an admin without a second factor (403) are refused", s1 == 403 and s2 == 403)

# Overview
s, o = call("GET", "/api/v1/admin/overview", token=admin)
usd = [m for m in o.get("money", []) if m["currency"] == "USD"] if s == 200 else []
check("overview: today's money includes the $40 payment, with CamCare's commission", s == 200 and usd and usd[0]["paidToday"] >= 40 and usd[0]["commission30Days"] > 0)
check("overview: bookings in motion and today's new bookings are counted", s == 200 and o["activeBookings"] >= 2 and o["bookingsToday"] >= 2
      and o["bookingsByStatus"].get("paid", 0) >= 1 and o["bookingsByStatus"].get("requested", 0) >= 1)
check("overview: 14 days for the chart, ending today in Cambodia time", s == 200 and len([x for x in o["days"] if x["currency"] == "USD"]) == 14
      and o["days"][-1]["day"] == now.astimezone(pp).date().isoformat())
check("overview: users counted (customers, verified providers)", s == 200 and o["users"]["customers"] >= 2 and o["users"]["verifiedProviders"] >= 1)
late_before = o["attention"]["lateRequests"]
by = datetime.fromisoformat(call("GET", f"/api/v1/bookings/{bk2['id']}", token=prov)[1]["respondBy"].replace("Z", "+00:00"))
call("POST", f"/test/advance/{int((by - now).total_seconds() // 60) - 40}")
early = call("GET", "/api/v1/admin/overview", token=admin)[1]["attention"]["lateRequests"]
call("POST", "/test/advance/15")
s, o = call("GET", "/api/v1/admin/overview", token=admin)
check("overview: a request shows only when less than 30 minutes are left to answer it", early == late_before and s == 200 and o["attention"]["lateRequests"] >= late_before + 1)

# Bookings
s, b = call("GET", f"/api/v1/admin/bookings?q={bk['code'].lower()}", token=admin)
check("bookings: found by code, ignoring case, with customer, provider and service names",
      s == 200 and b["total"] == 1 and b["items"][0]["customerName"] == "Srey Pov" and b["items"][0]["providerName"] == "Sparkle Cleaners" and b["items"][0]["serviceTitle"] == "Deep clean")
s, b = call("GET", "/api/v1/admin/bookings?q=012600200", token=admin)
check("bookings: a local phone number finds the customer's bookings", s == 200 and b["total"] == 2)
s, b = call("GET", "/api/v1/admin/bookings?q=sparkle&status=requested", token=admin)
check("bookings: filtered by status (requested)", s == 200 and b["total"] == 1 and b["items"][0]["id"] == bk2["id"])
s, b = call("GET", "/api/v1/admin/bookings?status=nonsense", token=admin)
check("bookings: an unknown status is refused (422 admin.filter)", s == 422 and b.get("code") == "admin.filter")
s, b = call("GET", "/api/v1/admin/bookings?pageSize=500", token=admin)
check("bookings: at most 50 per page", s == 200 and b["pageSize"] == 50)

# Payments
s, p = call("GET", f"/api/v1/admin/payments?status=succeeded&q={bk['code']}", token=admin)
check("payments: the succeeded KHQR payment, with booking code, amount and commission",
      s == 200 and p["total"] == 1 and p["items"][0]["amount"] == 40 and p["items"][0]["method"] == "khqr" and p["items"][0]["commission"] > 0 and p["items"][0]["paidAt"])

# Users
s, u = call("GET", "/api/v1/admin/users?role=provider&q=sparkle", token=admin)
row = u["items"][0] if s == 200 and u["items"] else {}
check("users: the provider is found by business name, with roles and provider status",
      s == 200 and u["total"] == 1 and row["id"] == pid and "provider" in row["roles"] and row["providerStatus"] == "verified" and row["status"] == "active")
s, u = call("GET", "/api/v1/admin/users?role=admin", token=admin)
admin_row = u["items"][0] if s == 200 and u["items"] else None
check("users: the seeded admin is listed under admins", admin_row and admin_row["email"])

# Suspend and reinstate
s, r = call("POST", f"/api/v1/admin/users/{admin_row['id']}/status", {"suspend": True}, admin)
check("an admin account cannot be suspended here (409 user.admin_protected)", s == 409 and r.get("code") == "user.admin_protected")
me_admin = f"test.{admin_row['id']}.admin.pwd+mfa"
s, r = call("POST", f"/api/v1/admin/users/{admin_row['id']}/status", {"suspend": True}, me_admin)
check("admins cannot suspend themselves (409 user.self)", s == 409 and r.get("code") == "user.self")

s, r = call("POST", f"/api/v1/admin/users/{pid}/status", {"suspend": True}, admin)
check("suspending the provider: account suspended and provider hidden", s == 200 and r["status"] == "suspended" and r["providerStatus"] == "suspended")
s, _ = call("GET", f"/api/v1/providers/{pid}")
check("the suspended provider's public profile is gone (404)", s == 404)
s, r = otp(PROVIDER_PHONE)
check("the suspended person cannot sign in again", s in (401, 403, 423))
s, r = call("POST", "/api/v1/auth/refresh", {"refreshToken": pt["refreshToken"]})
check("and their existing session is ended (refresh refused)", s == 401)
s, r = call("POST", f"/api/v1/admin/users/{pid}/status", {"suspend": True}, admin)
check("suspending twice changes nothing", s == 200 and r["status"] == "suspended")

s, r = call("POST", f"/api/v1/admin/users/{pid}/status", {"suspend": False}, admin)
check("reinstating brings back the account and the provider listing", s == 200 and r["status"] == "active" and r["providerStatus"] == "verified")
s, _ = call("GET", f"/api/v1/providers/{pid}")
check("the provider's public profile is back (200)", s == 200)
s, r = call("POST", f"/api/v1/admin/users/{uuid.uuid4()}/status", {"suspend": True}, admin)
check("an unknown account is 404", s == 404)

print(f"\n{sum(results)}/{len(results)} passed")
sys.exit(0 if all(results) else 1)
