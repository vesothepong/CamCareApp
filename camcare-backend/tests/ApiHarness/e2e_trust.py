"""Step 2, trust: provider photos, the verified checks, reports between the two sides, the admin queue and review moderation. Real HTTP."""
import io, json, sys, uuid, urllib.request, urllib.error, urllib.parse
from PIL import Image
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
PROVIDER_PHONE, CUSTOMER_PHONE, OTHER_PHONE = "+85512710100", "+85512710200", "+85512710300"

# Setup: a verified cleaning provider with a $40 service, a customer, and one paid booking.
s, pt = otp(PROVIDER_PHONE); prov = pt["accessToken"]
cats = call("GET", "/api/v1/categories")[1]; cat = [c for c in cats if "clean" in c["name"].lower()][0]
need = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=prov)[1]
s, a = call("POST", "/api/v1/provider/application", {"businessName": "Sokha Cool Air", "type": "company", "bio": None, "categoryIds": [cat["id"]],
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
check("setup: a verified provider, one paid booking and one new request", s == 201 and pay.get("id"))


def finish(booking):
    # To the job itself, whatever time of day this runs.
    start = datetime.fromisoformat(call("GET", f"/api/v1/bookings/{booking['id']}", token=prov)[1]["scheduledStart"].replace("Z", "+00:00"))
    call("POST", f"/test/advance/{max(0, int((start - datetime.fromisoformat(call('GET', '/test/now')[1]['now'])).total_seconds() // 60) + 1)}")
    a = call("POST", f"/api/v1/bookings/{booking['id']}/start", token=prov)[0]
    b = call("POST", f"/api/v1/bookings/{booking['id']}/done", token=prov)[0]
    c, view = call("POST", f"/api/v1/bookings/{booking['id']}/confirm", token=cust)
    return a == 200 and b == 200 and c == 200 and view["status"] == "completed"


def photo(token, kind, caption=None, fmt="JPEG", raw_bytes=None):
    if raw_bytes is None:
        buf = io.BytesIO(); Image.new("RGB", (64, 48), (30, 90, 200)).save(buf, fmt); raw_bytes = buf.getvalue()
    b = "----x" + uuid.uuid4().hex
    mime = "image/png" if fmt == "PNG" else "image/jpeg"
    parts = f'--{b}\r\nContent-Disposition: form-data; name="photo"; filename="p.jpg"\r\nContent-Type: {mime}\r\n\r\n'.encode() + raw_bytes
    parts += f'\r\n--{b}\r\nContent-Disposition: form-data; name="kind"\r\n\r\n{kind}'.encode()
    if caption is not None:
        parts += f'\r\n--{b}\r\nContent-Disposition: form-data; name="caption"\r\n\r\n{caption}'.encode()
    parts += f'\r\n--{b}--\r\n'.encode()
    return call("POST", "/api/v1/provider/photos", raw=parts, token=token, ctype=f"multipart/form-data; boundary={b}")

def fetch(url):
    full = url if url.startswith("http") else BASE + url
    with urllib.request.urlopen(full) as r:
        return r.status, r.headers.get("Content-Type"), r.read()

def alerts_of(token):
    return [n["kind"] for n in call("GET", "/api/v1/notifications", token=token)[1]["items"]]

# ---------- Photos ----------
s, e = photo(cust, "profile")
check("a customer cannot add provider photos (403)", s == 403)
s, e = photo(prov, "banner")
check("an unknown kind is refused (400, like the other upload forms)", s == 400 and "kind" in e.get("errors", {}))
s, e = photo(prov, "work", raw_bytes=b"GIF89a not a photo")
check("a file that is not a JPEG or PNG is refused (422 photo.type)", s == 422 and e.get("code") == "photo.type")
s, mine = photo(prov, "profile")
check("the provider adds a profile photo", s == 200 and mine["profile"] and mine["maxWork"] == 8)
first_url = mine["profile"]["url"]
s, ctype, data = fetch(first_url)
check("the profile photo link opens and serves an image", s == 200 and ctype.startswith("image/") and len(data) > 100)
s, mine = photo(prov, "profile", fmt="PNG")
check("a new profile photo replaces the old one", s == 200 and mine["profile"]["url"] != first_url)
try:
    fetch(first_url); old_gone = False
except urllib.error.HTTPError as err:
    old_gone = err.code == 404
check("the old profile photo's file is gone", old_gone)
s, mine = photo(prov, "work", caption="Cleaned the indoor unit")
check("a work photo with a caption", s == 200 and len(mine["work"]) == 1 and mine["work"][0]["caption"] == "Cleaned the indoor unit")
for _ in range(7): photo(prov, "work")
s, e = photo(prov, "work")
check("a ninth work photo is refused (409 photo.limit)", s == 409 and e.get("code") == "photo.limit")
s, mine = call("GET", "/api/v1/provider/photos", token=prov)
gone = mine["work"][-1]["id"]
s, mine = call("DELETE", f"/api/v1/provider/photos/{gone}", token=prov)
check("the provider deletes a work photo (7 left)", s == 200 and len(mine["work"]) == 7)
s, _ = call("DELETE", f"/api/v1/provider/photos/{gone}", token=prov)
check("deleting it again: 404", s == 404)

s, pr = call("GET", f"/api/v1/providers/{pid}")
check("provider page: profile photo, 7 work photos and the documents CamCare checked",
      s == 200 and pr["photoUrl"] and len(pr["workPhotos"]) == 7 and "national_id" in pr["checkedDocuments"])
s, found = call("GET", f"/api/v1/providers?categoryId={cat['id']}")
check("search: the result carries the profile photo", s == 200 and any(i["providerId"] == pid and i["photoUrl"] for i in found["items"]))

s, ap = call("GET", f"/api/v1/admin/providers/{pid}/photos", token=admin)
check("the admin sees the provider's photos", s == 200 and len(ap["work"]) == 7)
s, ap = call("DELETE", f"/api/v1/admin/providers/{pid}/photos/{ap['work'][0]['id']}", token=admin)
check("the admin removes a photo that breaks the rules (6 left)", s == 200 and len(ap["work"]) == 6)
s, _ = call("GET", f"/api/v1/admin/providers/{pid}/photos", token=cust)
check("a customer cannot use the admin photo routes (403)", s == 403)

# ---------- A finished job with a review, then reports ----------
check("the job is finished and confirmed", finish(bk))
call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 1, "reasons": ["rude"], "comment": "Thief. Call me on 012 999 888"}, cust)
review_id = call("GET", f"/api/v1/providers/{pid}/reviews")[1]["items"][0]["id"]

s, e = call("POST", "/api/v1/reports", {"bookingId": bk["id"], "reason": "rude"}, None)
check("reporting signed out: 401", s == 401)
s, ot = otp(OTHER_PHONE); other = ot["accessToken"]
s, e = call("POST", "/api/v1/reports", {"bookingId": bk["id"], "reason": "rude"}, other)
check("someone outside the booking cannot report on it (404)", s == 404)
s, e = call("POST", "/api/v1/reports", {"bookingId": bk["id"], "reason": "fake_review"}, cust)
check("a customer cannot use a review reason on a booking (422 report.reason)", s == 422 and e.get("code") == "report.reason")
s, e = call("POST", "/api/v1/reports", {"bookingId": bk["id"], "reason": "other", "details": "bad"}, cust)
check("\"other\" needs a sentence (422 report.details)", s == 422 and e.get("code") == "report.details")
s, rep = call("POST", "/api/v1/reports", {"bookingId": bk["id"], "reason": "pay_outside", "details": "Asked me to pay him in cash next time."}, cust)
check("the customer reports the provider for asking to be paid outside the app", s == 200 and rep["status"] == "open" and rep["reason"] == "pay_outside")
s, e = call("POST", "/api/v1/reports", {"bookingId": bk["id"], "reason": "late"}, cust)
check("a second open report on that booking is refused (409 report.open)", s == 409 and e.get("code") == "report.open")
check("the customer gets a \"report received\" alert", "report_received" in alerts_of(cust))
s, e = call("POST", "/api/v1/reports", {"bookingId": bk["id"], "reviewId": review_id, "reason": "no_show"}, prov)
check("a review cannot be reported as a no-show (422)", s == 422)
s, rrep = call("POST", "/api/v1/reports", {"reviewId": review_id, "reason": "abusive_review", "details": "Insults and a phone number."}, prov)
check("the provider reports the abusive review by its id alone", s == 200 and rrep["reviewId"] == review_id and rrep["bookingId"] == bk["id"])
s, e = call("POST", "/api/v1/reports", {"reviewId": review_id, "reason": "fake_review"}, cust)
check("the review's author cannot report it (404)", s == 404)
s, mine = call("GET", "/api/v1/reports/mine", token=cust)
check("the customer sees their report in their list", s == 200 and len(mine) == 1 and mine[0]["bookingCode"] == bk["code"])

# ---------- The admin's queue ----------
s, _ = call("GET", "/api/v1/admin/reports", token=cust)
check("a customer cannot open the report queue (403)", s == 403)
s, _ = call("GET", "/api/v1/admin/reports", token=f"test.{uuid.uuid4()}.admin.pwd")
check("an admin without a second factor cannot open it (403)", s == 403)
s, q = call("GET", "/api/v1/admin/reports?status=open", token=admin)
check("the admin sees both open reports", s == 200 and q["total"] == 2)
s, _ = call("GET", "/api/v1/admin/reports?status=maybe", token=admin)
check("an unknown status filter is refused (422)", s == 422)
s, q = call("GET", f"/api/v1/admin/reports?q={bk['code'].lower()}", token=admin)
check("searching by booking code finds them", s == 200 and q["total"] == 2)
s, o = call("GET", "/api/v1/admin/overview", token=admin)
check("the overview counts 2 open reports", s == 200 and o["attention"]["openReports"] == 2)

s, e = call("POST", f"/api/v1/admin/reports/{rep['id']}/decision", {"outcome": "warned", "note": ""}, admin)
check("a decision without a note is refused (422 report.note)", s == 422 and e.get("code") == "report.note")
s, e = call("POST", f"/api/v1/admin/reports/{rep['id']}/decision", {"outcome": "review_hidden", "note": "No review here."}, admin)
check("hiding a review on a report without one is refused (422 report.outcome)", s == 422 and e.get("code") == "report.outcome")
s, d = call("POST", f"/api/v1/admin/reports/{rep['id']}/decision", {"outcome": "warned", "note": "First warning about cash."}, admin)
check("the admin warns the provider; the report is closed", s == 200 and d["status"] == "closed" and d["outcome"] == "warned" and d["decisionNote"] == "First warning about cash.")
check("the provider gets the warning alert", "report_warning" in alerts_of(prov))
check("the customer is told action was taken", "report_action_taken" in alerts_of(cust))
s, e = call("POST", f"/api/v1/admin/reports/{rep['id']}/decision", {"outcome": "no_action", "note": "Again"}, admin)
check("a closed report cannot be decided again (409 report.closed)", s == 409 and e.get("code") == "report.closed")

s, d = call("POST", f"/api/v1/admin/reports/{rrep['id']}/decision", {"outcome": "review_hidden", "note": "Insults and a phone number."}, admin)
check("the admin hides the reported review", s == 200 and d["reviewHidden"] is True)
s, page = call("GET", f"/api/v1/providers/{pid}/reviews")
s2, pr = call("GET", f"/api/v1/providers/{pid}")
check("the hidden review is off the provider page and out of the rating", page["total"] == 0 and pr["ratingCount"] == 0)
check("the review's author is told it was hidden", "review_hidden" in alerts_of(cust))
s, o = call("GET", "/api/v1/admin/overview", token=admin)
check("no open reports are left", o["attention"]["openReports"] == 0)

# ---------- Review moderation ----------
s, rv = call("GET", "/api/v1/admin/reviews?filter=hidden", token=admin)
check("the hidden filter lists the review with its reason", s == 200 and rv["total"] == 1 and rv["items"][0]["hiddenReason"] == "Insults and a phone number.")
s, _ = call("GET", "/api/v1/admin/reviews?filter=nonsense", token=admin)
check("an unknown review filter is refused (422)", s == 422)
s, shown = call("POST", f"/api/v1/admin/reviews/{review_id}/show", token=admin)
check("the admin shows it again", s == 200 and shown["hidden"] is False and shown["hiddenReason"] is None)
check("it counts in the rating again", call("GET", f"/api/v1/providers/{pid}")[1]["ratingCount"] == 1)
s, e = call("POST", f"/api/v1/admin/reviews/{review_id}/hide", {"reason": "x"}, admin)
check("hiding needs a reason of 3 characters or more (422)", s == 422 and e.get("code") == "review.hide_reason")
s, hid = call("POST", f"/api/v1/admin/reviews/{review_id}/hide", {"reason": "Personal phone number"}, admin)
check("the admin hides it directly, with a reason", s == 200 and hid["hidden"] is True and hid["hiddenReason"] == "Personal phone number")
s, _ = call("POST", f"/api/v1/admin/reviews/{review_id}/hide", {"reason": "Personal phone number"}, cust)
check("a customer cannot hide reviews (403)", s == 403)
s, rv = call("GET", "/api/v1/admin/reviews?q=sokha", token=admin)
check("searching reviews by provider name", s == 200 and rv["total"] == 1 and rv["items"][0]["providerName"] == "Sokha Cool Air")

# ---------- Suspension through a report ----------
bk3_start = datetime.fromisoformat(call("GET", "/test/now")[1]["now"]).astimezone(pp) + timedelta(days=2)
bk3_start = bk3_start.replace(hour=9, minute=0, second=0, microsecond=0)
s, bk3 = call("POST", "/api/v1/bookings", {"serviceId": svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "AC again.",
                                         "preferredStart": bk3_start.isoformat(), "preferredEnd": (bk3_start + timedelta(hours=3)).isoformat()}, cust)
s, srep = call("POST", "/api/v1/reports", {"bookingId": bk3["id"], "reason": "unsafe", "details": "He threatened me on the phone."}, cust)
check("a safety report on a new booking", s == 200)
s, q = call("GET", "/api/v1/admin/reports?status=open", token=admin)
check("the admin sees it, with the earlier warning counted against the provider", q["items"][0]["id"] == srep["id"] and q["items"][0]["actionsAgainst"] >= 1)
s, d = call("POST", f"/api/v1/admin/reports/{srep['id']}/decision", {"outcome": "suspended", "note": "Threat to a customer."}, admin)
check("the admin suspends the provider through the report", s == 200 and d["reportedStatus"] == "suspended")
s, found = call("GET", f"/api/v1/providers?categoryId={cat['id']}")
check("the suspended provider is gone from search", not any(i["providerId"] == pid for i in found["items"]))
s, _ = call("GET", f"/api/v1/providers/{pid}")
check("and their page is gone (404)", s == 404)

print(f"\n{sum(results)}/{len(results)} passed")
sys.exit(0 if all(results) else 1)
