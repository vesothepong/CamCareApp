#!/usr/bin/env python3
"""
Phase 11.3 smoke test: one real customer journey against the running Docker stack (database, API, Bakong simulator).

Run from camcare-backend while `docker compose up` is running:   python3 tools/smoke-test.py

It needs nothing installed (Python 3 standard library only). Sign-in codes are read from the API's development log,
exactly as you would read them by hand. For the admin part it asks for the admin password and a code from your
authenticator app: you type them here on your Mac; they are only sent to your local API.

It creates new test accounts each run (phones +855 12 9xx xxxx, a business called "Smoke test NNNN"). They are ordinary
development data; delete the database volume (docker compose down -v) whenever you want a clean slate.
"""
import getpass, json, os, random, re, subprocess, sys, time, urllib.error, urllib.request, uuid
from datetime import datetime, timedelta, timezone

API = os.environ.get("CAMCARE_API", "http://localhost:8080")
PP = timezone(timedelta(hours=7))
results = []


def call(method, path, body=None, token=None, raw=None, ctype="application/json"):
    data = raw if raw is not None else (json.dumps(body).encode() if body is not None else None)
    req = urllib.request.Request(API + path, data=data, method=method)
    if data is not None:
        req.add_header("Content-Type", ctype)
    if token:
        req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            b = r.read()
            try:
                return r.status, (json.loads(b) if b else None)
            except ValueError:
                return r.status, b.decode(errors="replace")  # e.g. "Healthy"
    except urllib.error.HTTPError as e:
        b = e.read()
        try:
            return e.code, json.loads(b)
        except ValueError:
            return e.code, b.decode(errors="replace")
    except urllib.error.URLError as e:
        sys.exit(f"Cannot reach the API at {API} ({e.reason}). Is `docker compose up` running?")


def check(name, ok, detail=""):
    results.append(bool(ok))
    print(("  PASS  " if ok else "  FAIL  ") + name + ("" if ok or not detail else f"\n          → {detail}"))
    return ok


def step(title):
    print(f"\n{title}")


def otp_code(phone, since):
    """The development API writes each code to its log; read the newest one for this phone."""
    if os.environ.get("CAMCARE_HARNESS"):  # Claude's test copy of the API has a route for this instead of a log.
        return call("GET", "/test/otp/" + urllib.request.quote(phone))[1]["code"]
    for _ in range(20):
        out = subprocess.run(["docker", "compose", "logs", "--no-log-prefix", "--since", since, "api"], capture_output=True, text=True).stdout
        # The container logs JSON, where "+" is written as \u002B, so match the number by its digits.
        codes = re.findall(r"one-time code for (?:\+|\\u002B)" + re.escape(phone.lstrip("+")) + r" is (\d{6})", out)
        if codes:
            return codes[-1]
        time.sleep(0.5)
    seen = [l for l in out.splitlines() if "one-time code" in l][-1:] or ["(no 'one-time code' lines at all)"]
    sys.exit(f"No sign-in code for {phone} in the API log. Is the API running in Development (it is in docker-compose.yml)?\n"
             f"Last code line in the log: {seen[0][:200]}")


def sign_in(phone):
    since = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    s, b = call("POST", "/api/v1/auth/otp/request", {"phone": phone})
    if s != 202:
        sys.exit(f"Requesting a code for {phone} failed: {s} {b}")
    s, b = call("POST", "/api/v1/auth/otp/verify", {"phone": phone, "code": otp_code(phone, since)})
    if s != 200:
        sys.exit(f"Signing in {phone} failed: {s} {b}")
    return b["accessToken"], b["refreshToken"]


def upload_pdf(token, doc_type):
    pdf = b"%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[]/Count 0>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF"
    boundary = "----camcare" + uuid.uuid4().hex
    body = (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{doc_type}.pdf"\r\nContent-Type: application/pdf\r\n\r\n').encode() + pdf \
        + f'\r\n--{boundary}\r\nContent-Disposition: form-data; name="docType"\r\n\r\n{doc_type}\r\n--{boundary}--\r\n'.encode()
    s, b = call("POST", "/api/v1/provider/documents", raw=body, token=token, ctype=f"multipart/form-data; boundary={boundary}")
    return b["fileKey"] if s in (200, 201) else sys.exit(f"Upload failed: {s} {b}")


def admin_sign_in():
    env = {}
    if os.path.exists(".env"):
        for line in open(".env"):
            if "=" in line and not line.lstrip().startswith("#"):
                k, v = line.split("=", 1)
                env[k.strip()] = v.strip()
    if os.environ.get("CAMCARE_HARNESS"):
        return f"test.{uuid.uuid4()}.admin.pwd+mfa"
    email = input(f"   Admin email [{env.get('SEED_ADMIN_EMAIL', '')}]: ").strip() or env.get("SEED_ADMIN_EMAIL", "")
    password = getpass.getpass("   Admin password (not shown): ")
    code = input("   6-digit code from your authenticator app: ").strip()
    s, b = call("POST", "/api/v1/auth/login", {"email": email, "password": password, "totpCode": code})
    password = None
    if not check("the admin signs in with password and authenticator code", s == 200, f"{s} {b}"):
        sys.exit("Stopping: the remaining steps need the admin. (No authenticator yet? Sign in once on the admin website to set it up.)")
    return b["accessToken"]


def main():
    print(f"CamCare smoke test against {API}")
    s, _ = call("GET", "/health/ready")
    if not check("the API and the database are up (/health/ready)", s == 200):
        sys.exit(1)

    run = random.randint(1000, 9999)
    provider_phone = f"+855129{run}1"[:13]
    customer_phone = f"+855129{run}2"[:13]
    business = f"Smoke test {run}"

    # ---------------------------------------------------------------- provider applies
    step(f"1. A provider applies ({business}, phone {provider_phone})")
    prov, prov_refresh = sign_in(provider_phone)
    check("the provider signs in with a code from the log", bool(prov))
    cats = call("GET", "/api/v1/categories")[1]
    cleaning = next((c for c in cats if "clean" in c["name"].lower()), cats[0])
    need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cleaning['id']}", token=prov)[1]
    docs = [{"docType": d, "fileKey": upload_pdf(prov, d)} for d in need]
    check(f"required documents uploaded ({', '.join(need)})", len(docs) == len(need) and len(docs) > 0)
    s, app = call("POST", "/api/v1/provider/application", {"businessName": business, "type": "individual",
        "bio": "Created by the smoke test.", "categoryIds": [cleaning["id"]], "documents": docs}, prov)
    check("the application is sent and waits for review", s in (200, 201) and app.get("status") == "pending", f"{s} {app}")
    provider_id = app["providerId"]

    # ---------------------------------------------------------------- admin approves
    step("2. The admin approves it (your admin account)")
    admin = admin_sign_in()
    s, review = call("GET", f"/api/v1/admin/provider-applications/{provider_id}", token=admin)
    check("the admin opens the application with its documents", s == 200 and len(review["documents"]) == len(docs))
    s, b = call("POST", f"/api/v1/admin/provider-applications/{provider_id}/decision", {"approve": True}, admin)
    check("the admin approves it", s == 200 and b.get("status") == "verified", f"{s} {b}")
    # The provider role is in new tokens only: refresh, as the apps do after approval.
    s, b = call("POST", "/api/v1/auth/refresh", {"refreshToken": prov_refresh})
    check("the provider's refreshed sign-in now includes the provider role", s == 200 and "provider" in b.get("roles", ["provider"]), f"{s} {b}")
    prov = b["accessToken"]

    # ---------------------------------------------------------------- provider sets up
    step("3. The provider sets up a service, hours and an area")
    s, svc = call("POST", "/api/v1/provider/services", {"categoryId": cleaning["id"], "titleEn": "Smoke test clean", "bookingType": "fixed_price",
        "basePrice": 25, "currency": "USD", "durationMinutes": 120}, prov)
    check("a $25 fixed-price service is added", s in (200, 201), f"{s} {svc}")
    days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"]
    s, _ = call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "08:00:00", "end": "18:00:00"} for d in days]}, prov)
    check("working hours set, every day 08:00–18:00", s == 200)
    s, _ = call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Daun Penh"]}, prov)
    check("works in Daun Penh", s == 200)

    # ---------------------------------------------------------------- customer books and pays
    step(f"4. A customer finds the provider, books and pays (phone {customer_phone})")
    cust, _ = sign_in(customer_phone)
    call("PATCH", "/api/v1/me", {"displayName": f"Smoke customer {run}"}, cust)
    s, found = call("GET", f"/api/v1/providers?categoryId={cleaning['id']}&district=Daun%20Penh&pageSize=50")
    items = found.get("items", found) if isinstance(found, dict) else found
    check("the new provider shows in search", s == 200 and any(p.get("providerId", p.get("id")) == provider_id for p in items))
    day = (datetime.now(PP) + timedelta(days=2)).date()
    s, slots = call("GET", f"/api/v1/services/{svc['id']}/availability?date={day.isoformat()}")
    check(f"free times on {day}", s == 200 and len(slots) > 0, f"{s} {slots}")
    slot = slots[0]
    s, bk = call("POST", "/api/v1/bookings", {"serviceId": svc["id"], "addressLine": "House 1, Street 13", "addressDistrict": "Daun Penh",
        "problemDescription": "Smoke test booking", "preferredStart": slot["start"], "preferredEnd": slot["end"]}, cust)
    local = datetime.fromisoformat(slot["start"].replace("Z", "+00:00")).astimezone(PP)
    check(f"the customer books {local:%a %d %b, %H:%M} (Phnom Penh)", s == 201, f"{s} {bk}")
    s, b = call("POST", f"/api/v1/bookings/{bk['id']}/accept", token=prov)
    check("the provider accepts; the booking waits for payment", s == 200 and b.get("status") == "payment_pending", f"{s} {b}")
    s, pay = call("POST", f"/api/v1/bookings/{bk['id']}/payments/khqr", token=cust)
    check("a KHQR code is made for $25", s in (200, 201) and pay.get("qr"), f"{s} {pay}")
    s, _ = call("POST", f"/api/v1/dev/payments/{pay['id']}/simulate-paid", token=cust)
    check("the Bakong simulator marks it paid (development only)", s in (200, 202, 204), f"{s}")
    s, p = call("GET", f"/api/v1/payments/{pay['id']}", token=cust)
    check("the payment is confirmed", s == 200 and p.get("status") == "succeeded", f"{s} {p}")
    s, b = call("GET", f"/api/v1/bookings/{bk['id']}", token=prov)
    check("the booking is paid", s == 200 and b.get("status") == "paid", f"{s} {b.get('status') if isinstance(b, dict) else b}")
    earnings = b.get("providerEarnings")

    # ---------------------------------------------------------------- chat
    step("5. They chat")
    s, conv = call("POST", f"/api/v1/bookings/{bk['id']}/conversation", token=cust)
    s2, _ = call("POST", f"/api/v1/conversations/{conv['id']}/messages", {"body": "Hello, please bring a ladder."}, cust)
    check("the customer writes", s in (200, 201) and s2 in (200, 201))
    s, lst = call("GET", "/api/v1/conversations", token=prov)
    mine = next((c for c in lst.get("items", []) if c["id"] == conv["id"]), None)
    check("the provider sees 1 unread message", s == 200 and mine and mine["unread"] == 1)
    call("POST", f"/api/v1/conversations/{conv['id']}/messages", {"body": "Sure, see you then."}, prov)
    s, msgs = call("GET", f"/api/v1/conversations/{conv['id']}/messages", token=cust)
    check("the customer gets the reply", s == 200 and msgs and msgs[0]["body"] == "Sure, see you then.")

    # ---------------------------------------------------------------- money and admin views
    step("6. Earnings and the admin console")
    s, e = call("GET", "/api/v1/provider/earnings", token=prov)
    usd = next((x for x in e.get("balances", []) if x["currency"] == "USD"), {}) if s == 200 else {}
    check(f"the provider's ${earnings} is on hold until the job is done", s == 200 and usd.get("onHold") == earnings)
    s, o = call("GET", "/api/v1/admin/overview", token=admin)
    money = next((m for m in o.get("money", []) if m["currency"] == "USD"), {}) if s == 200 else {}
    check("the admin overview counts the payment", s == 200 and money.get("paid30Days", 0) >= 25)
    s, found = call("GET", f"/api/v1/admin/bookings?q={bk['code']}", token=admin)
    check(f"the admin finds booking {bk['code']}", s == 200 and found["total"] == 1)
    s, found = call("GET", f"/api/v1/admin/payments?q={bk['code']}&status=succeeded", token=admin)
    check("the admin finds the payment", s == 200 and found["total"] == 1)
    s, found = call("GET", f"/api/v1/admin/users?q={run}", token=admin)
    check("the admin finds both test accounts", s == 200 and found["total"] >= 2)

    # ---------------------------------------------------------------- suspend
    step("7. Suspending and reinstating the provider")
    s, u = call("POST", f"/api/v1/admin/users/{provider_id}/status", {"suspend": True}, admin)
    s2, _ = call("GET", f"/api/v1/providers/{provider_id}")
    check("suspended: hidden from customers", s == 200 and u["status"] == "suspended" and s2 == 404)
    s, u = call("POST", f"/api/v1/admin/users/{provider_id}/status", {"suspend": False}, admin)
    s2, _ = call("GET", f"/api/v1/providers/{provider_id}")
    check("reinstated: back in search", s == 200 and u["status"] == "active" and s2 == 200)

    passed = sum(results)
    print(f"\n{passed}/{len(results)} passed" + ("" if passed == len(results) else "  ← paste the FAIL lines to Claude"))
    print(f"Test data: provider {provider_phone} ({business}), customer {customer_phone}, booking {bk['code']}.")
    sys.exit(0 if passed == len(results) else 1)


if __name__ == "__main__":
    main()
