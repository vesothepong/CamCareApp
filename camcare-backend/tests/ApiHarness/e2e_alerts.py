"""Step 1: alerts. The bell inbox, Telegram linking and delivery, the fair reply window with its 30-minute reminder,
and other providers to try after a request ends without an answer. Real HTTP against the harness."""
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


def respond_by(asked, job):
    """The rule in Python: 2 hours counted from 07:00 to 21:00 Phnom Penh, ending 1 hour before the job, at least 15 minutes."""
    cur, left = asked.astimezone(pp), timedelta(hours=2)
    while left > timedelta(0):
        start = cur.replace(hour=7, minute=0, second=0, microsecond=0)
        end = cur.replace(hour=21, minute=0, second=0, microsecond=0)
        if cur < start:
            cur = start
        elif cur >= end:
            cur = start + timedelta(days=1); continue
        if left <= end - cur:
            cur = cur + left; left = timedelta(0); break
        left -= end - cur
        cur = start + timedelta(days=1)
    due = cur
    if job is not None and job - timedelta(hours=1) < due:
        due = job - timedelta(hours=1)
    return max(due, asked + timedelta(minutes=15))


admin = f"test.{uuid.uuid4()}.admin.pwd+mfa"
cat = [c for c in call("GET", "/api/v1/categories")[1] if "clean" in c["name"].lower()][0]
days = ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"]


def verified_provider(phone, name, price):
    t = otp(phone)["accessToken"]
    need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=t)[1]
    a = call("POST", "/api/v1/provider/application", {"businessName": name, "type": "company", "bio": None, "categoryIds": [cat["id"]],
                                                      "documents": [{"docType": d, "fileKey": upload(t, d)} for d in need]}, t)[1]
    pid = a["providerId"]
    call("POST", f"/api/v1/admin/provider-applications/{pid}/decision", {"approve": True}, admin)
    tok = f"test.{pid}.customer+provider.otp"
    s, svc = call("POST", "/api/v1/provider/services", {"categoryId": cat["id"], "titleEn": "Deep clean", "bookingType": "fixed_price", "basePrice": price,
                                                       "currency": "USD", "durationMinutes": 120}, tok)
    call("PUT", "/api/v1/provider/schedule/hours", {"blocks": [{"weekday": d, "start": "07:00:00", "end": "20:00:00"} for d in days]}, tok)
    call("PUT", "/api/v1/provider/schedule/instant-booking", {"enabled": False}, tok)  # these checks are about requests the provider answers
    call("PUT", "/api/v1/provider/schedule/districts", {"districts": ["Toul Kork"]}, tok)
    return pid, tok, svc


pid, prov, svc = verified_provider("+85512810100", "Alert Test Cleaning", 40)
pid2, prov2, svc2 = verified_provider("+85512810101", "Second Choice Cleaning", 35)
call("PATCH", "/api/v1/me", {"displayName": "Alert Provider", "language": "en"}, prov)
cust = otp("+85512810200")["accessToken"]
call("PATCH", "/api/v1/me", {"displayName": "Alert Customer"}, cust)
stranger = f"test.{uuid.uuid4()}.customer.otp"
check("setup: two verified cleaning providers in Toul Kork and a customer", svc.get("id") and svc2.get("id"))

day = [3]


def book(hour=10, service=None):
    day[0] += 1
    d = (now().astimezone(pp) + timedelta(days=day[0])).date()
    start = datetime(d.year, d.month, d.day, hour, 0, tzinfo=pp)
    s, bk = call("POST", "/api/v1/bookings", {"serviceId": (service or svc)["id"], "addressLine": "Street 315, house 12", "addressDistrict": "Toul Kork",
                                             "problemDescription": "Kitchen and two rooms.", "preferredStart": start.isoformat(),
                                             "preferredEnd": (start + timedelta(hours=2)).isoformat()}, cust)
    return s, bk, start


def inbox(token):
    return call("GET", "/api/v1/notifications?page=1&pageSize=50", token=token)


def kinds(token):
    return [n["kind"] for n in inbox(token)[1]["items"]]


# ---------- 1. A new request: the bell, the answer-by time ----------
s, _ = call("GET", "/api/v1/notifications")
check("the bell needs a signed-in person (401)", s == 401)
s, bk, start = book()
s, view = call("GET", f"/api/v1/bookings/{bk['id']}", token=prov)
due = datetime.fromisoformat(view["respondBy"])
check("the request shows when the provider must answer (2 daytime hours, 07:00 to 21:00)",
      abs((due - respond_by(datetime.fromisoformat(view["statusChangedAt"]), start)).total_seconds()) < 2)
s, page = inbox(prov)
alert = page["items"][0] if page["items"] else {}
check("the provider's bell has the new request, unread, in English", s == 200 and page["unread"] >= 1 and alert.get("kind") == "booking_requested"
      and alert.get("title") == "New request: Deep clean" and alert.get("bookingId") == bk["id"] and not alert.get("read"))
check("the alert says the district and time, never the street address",
      "Toul Kork" in alert.get("body", "") and "Street 315" not in json.dumps(page))
check("the customer's bell does not get the provider's alert", "booking_requested" not in kinds(cust))

# ---------- 2. Linking Telegram ----------
s, st = call("GET", "/api/v1/me/telegram", token=prov)
check("Telegram alerts are available and not linked yet", s == 200 and st["available"] and not st["linked"] and st["botUsername"] == "camcare_test_bot")
s, link = call("POST", "/api/v1/me/telegram/link", token=prov)
code = link["url"].split("start=")[1]
check("the app gets a one-time link that opens the CamCare bot (valid 10 minutes)",
      s == 200 and link["url"].startswith("https://t.me/camcare_test_bot?start=") and len(code) >= 40
      and abs((datetime.fromisoformat(link["expiresAt"]) - now()).total_seconds() - 600) < 5)
s, r = call("POST", "/test/telegram/update/9001/" + urllib.parse.quote("/start " + code, safe=""))
check("opening the link in Telegram connects the chat", r["reply"].startswith("Connected.") and call("GET", "/api/v1/me/telegram", token=prov)[1]["linked"])
s, r = call("POST", "/test/telegram/update/9002/" + urllib.parse.quote("/start " + code, safe=""))
check("the same link cannot connect a second chat", "expired or was already used" in r["reply"])
s, _ = call("POST", "/api/v1/me/telegram/link")
check("making a link needs a signed-in person (401)", s == 401)

# ---------- 3. Accept, pay: alerts on both sides, and on Telegram ----------
call("POST", f"/api/v1/bookings/{bk['id']}/accept", token=prov)
check("accepting alerts the customer (in Khmer, their language)", "booking_accepted" in kinds(cust)
      and inbox(cust)[1]["items"][0]["title"].startswith("បានទទួលយក"))
s, view = call("GET", f"/api/v1/bookings/{bk['id']}", token=prov)
check("an answered request has no answer-by time any more", view.get("respondBy") is None)
s, pay = call("POST", f"/api/v1/bookings/{bk['id']}/payments/khqr", token=cust)
call("POST", f"/api/v1/dev/payments/{pay['id']}/simulate-paid", token=cust)
call("GET", f"/api/v1/payments/{pay['id']}", token=cust)
check("the payment alerts the provider", "booking_paid" in kinds(prov))
s, d = call("POST", "/test/telegram/deliver")
sent = call("GET", "/test/telegram/sent/9001")[1]["messages"]
check("the provider's new alerts reach Telegram, title first", d["sent"] >= 1 and any(m.startswith("New paid job: Deep clean\n") and "$40.00 is held by CamCare" in m for m in sent))
check("alerts from before the link are not sent to Telegram", not any(m.startswith("New request") for m in sent))
s, d = call("POST", "/test/telegram/deliver")
check("each alert reaches Telegram once", d["sent"] == 0)

# ---------- 4. Chat messages: one alert, no message text ----------
s, conv = call("POST", f"/api/v1/bookings/{bk['id']}/conversation", token=cust)
call("POST", f"/api/v1/conversations/{conv['id']}/messages", {"body": "The gate code is 4512"}, cust)
call("POST", f"/api/v1/conversations/{conv['id']}/messages", {"body": "Please bring a ladder"}, cust)
msgs = [n for n in inbox(prov)[1]["items"] if n["kind"] == "message"]
check("two messages in a row give one alert", len(msgs) == 1 and msgs[0]["conversationId"] == conv["id"] and msgs[0]["title"] == "New message from Alert Customer")
check("the alert never shows what the message says", "4512" not in json.dumps(inbox(prov)[1]))
call("POST", "/test/telegram/deliver")
check("the message alert goes to Telegram without the text", any(m.startswith("New message from Alert Customer") for m in call("GET", "/test/telegram/sent/9001")[1]["messages"])
      and not any("4512" in m for m in call("GET", "/test/telegram/sent/9001")[1]["messages"]))

# ---------- 5. Reading ----------
page = inbox(prov)[1]
first = page["items"][0]
s, after = call("POST", f"/api/v1/notifications/{first['id']}/read", token=prov)
check("opening one alert marks it read", s == 200 and after["unread"] == page["unread"] - 1)
s, _ = call("POST", f"/api/v1/notifications/{inbox(cust)[1]['items'][0]['id']}/read", token=prov)
check("someone else's alert stays unread", inbox(cust)[1]["items"][0]["read"] is False)
s, after = call("POST", "/api/v1/notifications/read-all", token=prov)
check("mark all as read clears the bell", s == 200 and after["unread"] == 0)

# ---------- 6. The reminder and the expired request ----------
s, late, start2 = book(hour=11)
s, view = call("GET", f"/api/v1/bookings/{late['id']}", token=cust)
due = datetime.fromisoformat(view["respondBy"])
advance_to(due - timedelta(minutes=33))
call("POST", "/test/timeouts")
check("no reminder while more than 30 minutes are left", "request_reminder" not in kinds(prov))
advance_to(due - timedelta(minutes=29))
call("POST", "/test/timeouts"); call("POST", "/test/timeouts")
check("with 30 minutes left the provider gets one reminder", kinds(prov).count("request_reminder") == 1)
call("POST", "/test/telegram/deliver")
check("the reminder reaches Telegram", any(m.startswith("30 minutes left to accept") for m in call("GET", "/test/telegram/sent/9001")[1]["messages"]))
advance_to(due + timedelta(minutes=1))
call("POST", "/test/timeouts")
s, view = call("GET", f"/api/v1/bookings/{late['id']}", token=cust)
check("after the deadline the request expires and the customer is told", view["status"] == "expired" and "booking_expired" in kinds(cust))

s, alt = call("GET", f"/api/v1/bookings/{late['id']}/alternatives", token=cust)
ids = [p["providerId"] for p in alt.get("providers", [])] if s == 200 else []
check("the customer sees other providers of the same service nearby, not the one who did not answer",
      s == 200 and pid2 in ids and pid not in ids and alt["district"] == "Toul Kork")
s, _ = call("GET", f"/api/v1/bookings/{late['id']}/alternatives", token=stranger)
check("someone else's booking has no suggestions (404)", s == 404)
s, _ = call("GET", f"/api/v1/bookings/{late['id']}/alternatives", token=prov)
check("the provider of the booking gets no suggestions either (404)", s == 404)

# ---------- 7. Turning Telegram off ----------
s, r = call("POST", "/test/telegram/update/9001/" + urllib.parse.quote("/stop", safe=""))
check("/stop in Telegram turns the alerts off", "alerts are off" in r["reply"] and not call("GET", "/api/v1/me/telegram", token=prov)[1]["linked"])
before = len(call("GET", "/test/telegram/sent/9001")[1]["messages"])
s, again, _ = book(hour=13)
call("POST", "/test/telegram/deliver")
check("after /stop nothing more goes to Telegram", len(call("GET", "/test/telegram/sent/9001")[1]["messages"]) == before and "booking_requested" in kinds(prov))

s, link = call("POST", "/api/v1/me/telegram/link", token=prov)
call("POST", "/test/telegram/update/9003/" + urllib.parse.quote("/start " + link["url"].split("start=")[1], safe=""))
call("POST", "/test/telegram/block/9003")
call("POST", f"/api/v1/bookings/{again['id']}/decline", {"reason": "Fully booked that day"}, prov)
s, _, _ = book(hour=15)
call("POST", "/test/telegram/deliver")
check("a provider who blocked the bot is unlinked", not call("GET", "/api/v1/me/telegram", token=prov)[1]["linked"])
check("a declined request alerts the customer", "booking_declined" in kinds(cust))

s, link = call("POST", "/api/v1/me/telegram/link", token=cust)
call("POST", "/test/telegram/update/9004/" + urllib.parse.quote("/start " + link["url"].split("start=")[1], safe=""))
s, st = call("DELETE", "/api/v1/me/telegram", token=cust)
check("unlinking from the app works", s == 200 and not st["linked"])

print(f"\n{sum(results)} passed, {len(results) - sum(results)} failed")
