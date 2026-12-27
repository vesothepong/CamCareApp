"""Reviews: a customer rates a finished job once; everyone reads them on the provider page. Real HTTP against the harness."""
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
PROVIDER_PHONE, CUSTOMER_PHONE, OTHER_PHONE = "+85512700100", "+85512700200", "+85512700300"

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
    # To the job's own start time, so the test does not depend on the hour it runs at.
    job = datetime.fromisoformat(call("GET", f"/api/v1/bookings/{booking['id']}", token=prov)[1]["scheduledStart"].replace("Z", "+00:00"))
    clock = datetime.fromisoformat(call("GET", "/test/now")[1]["now"])
    call("POST", "/test/advance/" + str(max(0, int((job - clock).total_seconds() // 60) + 1)))
    a = call("POST", f"/api/v1/bookings/{booking['id']}/start", token=prov)[0]
    b = call("POST", f"/api/v1/bookings/{booking['id']}/done", token=prov)[0]
    c, view = call("POST", f"/api/v1/bookings/{booking['id']}/confirm", token=cust)
    return a == 200 and b == 200 and c == 200 and view["status"] == "completed"

# Before the job is finished
s, st = call("GET", f"/api/v1/bookings/{bk['id']}/review", token=cust)
check("a paid job that is not finished: no rating card yet", s == 200 and st["canReview"] is False and st["review"] is None)
s, e = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 5, "comment": "Too early"}, cust)
check("reviewing before the job is finished is refused (409 review.not_finished)", s == 409 and e.get("code") == "review.not_finished")

check("the provider starts and finishes the job, the customer confirms it", finish(bk))

s, st = call("GET", f"/api/v1/bookings/{bk['id']}/review", token=cust)
check("a finished job shows the rating card", s == 200 and st["canReview"] is True)
s, _ = call("GET", f"/api/v1/bookings/{bk['id']}/review", token=prov)
check("the provider cannot open the customer's review card (404)", s == 404)
s, _ = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 5}, None)
check("signed out: 401", s == 401)
s, ot = otp(OTHER_PHONE)
s, _ = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 1, "reasons": ["late"], "comment": "Not mine"}, ot["accessToken"])
check("another customer cannot review this job (404)", s == 404)
s, e = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 7}, cust)
check("7 stars is refused (422 review.rating)", s == 422 and e.get("code") == "review.rating")

s, e = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 3, "comment": "Not so good"}, cust)
check("3 stars without a reason is refused (422 review.reasons)", s == 422 and e.get("code") == "review.reasons")
s, e = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 2, "reasons": ["other"]}, cust)
check("'something else' without words is refused (422 review.other)", s == 422 and e.get("code") == "review.other")
s, _ = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 2, "reasons": ["ugly"]}, cust)
check("an unknown reason is refused (400)", s == 400)
s, r = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 4, "reasons": ["late"], "comment": "  On time, cleaned both units.  "}, cust)
check("the customer posts 4 stars (201) with the comment trimmed", s == 201 and r["rating"] == 4 and r["comment"] == "On time, cleaned both units." and r["reasons"] == [])
s, e = call("POST", f"/api/v1/bookings/{bk['id']}/review", {"rating": 1, "reasons": ["late"]}, cust)
check("a second review of the same job is refused (409 review.exists)", s == 409 and e.get("code") == "review.exists")
s, st = call("GET", f"/api/v1/bookings/{bk['id']}/review", token=cust)
check("the booking now shows the review instead of the card", s == 200 and st["canReview"] is False and st["review"]["rating"] == 4)

# The provider's page
s, pr = call("GET", f"/api/v1/providers/{pid}")
check("provider page: rating 4 from 1 review, 1 job done, the review shown", s == 200 and float(pr["ratingAvg"]) == 4.0 and pr["ratingCount"] == 1
      and pr["completedJobs"] == 1 and len(pr["recentReviews"]) == 1 and pr["recentReviews"][0]["authorName"] == "Srey P."
      and pr["recentReviews"][0]["serviceTitle"] == "Deep clean")
check("provider page: the reviewer's phone number is nowhere in it", "012700200" not in json.dumps(pr) and "85512700200" not in json.dumps(pr))

# A second finished job, 5 stars, no comment (the earlier request expired while the clock moved on)
now = datetime.fromisoformat(call("GET", "/test/now")[1]["now"])
d = (now.astimezone(pp) + timedelta(days=2)).date(); start = datetime(d.year, d.month, d.day, 9, 0, tzinfo=pp)
s, bk2 = call("POST", "/api/v1/bookings", {"serviceId": svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "Again.",
                                          "preferredStart": start.isoformat(), "preferredEnd": (start + timedelta(hours=3)).isoformat()}, cust)
call("POST", f"/api/v1/bookings/{bk2['id']}/accept", token=prov)
s, pay2 = call("POST", f"/api/v1/bookings/{bk2['id']}/payments/khqr", token=cust)
call("POST", f"/api/v1/dev/payments/{pay2['id']}/simulate-paid", token=cust); call("GET", f"/api/v1/payments/{pay2['id']}", token=cust)
finish(bk2)
s, r = call("POST", f"/api/v1/bookings/{bk2['id']}/review", {"rating": 5, "comment": "   "}, cust)
check("a blank comment is saved as no comment", s == 201 and r["comment"] is None)
s, page = call("GET", f"/api/v1/providers/{pid}/reviews?pageSize=1")
check("all reviews: newest first, one per page, total 2", s == 200 and page["total"] == 2 and len(page["items"]) == 1 and page["items"][0]["rating"] == 5)
s, page = call("GET", f"/api/v1/providers/{pid}/reviews?page=2&pageSize=1")
check("all reviews: page 2 has the older one", s == 200 and page["items"][0]["rating"] == 4)
s, pr = call("GET", f"/api/v1/providers/{pid}")
check("provider page: the average follows (4.5 from 2), 2 jobs done", s == 200 and float(pr["ratingAvg"]) == 4.5 and pr["ratingCount"] == 2 and pr["completedJobs"] == 2)
s, e = call("GET", f"/api/v1/providers/{pid}/reviews?pageSize=500")
check("more than 50 per page is refused (422 reviews.paging)", s == 422 and e.get("code") == "reviews.paging")
s, _ = call("GET", f"/api/v1/providers/{uuid.uuid4()}/reviews")
check("an unknown provider: 404", s == 404)

# A third job, 2 stars with reasons and no words
now = datetime.fromisoformat(call("GET", "/test/now")[1]["now"])
d = (now.astimezone(pp) + timedelta(days=2)).date(); start = datetime(d.year, d.month, d.day, 9, 0, tzinfo=pp)
s, bk3 = call("POST", "/api/v1/bookings", {"serviceId": svc["id"], "addressLine": "Street 63", "addressDistrict": "Chamkar Mon", "problemDescription": "Once more.",
                                          "preferredStart": start.isoformat(), "preferredEnd": (start + timedelta(hours=3)).isoformat()}, cust)
call("POST", f"/api/v1/bookings/{bk3['id']}/accept", token=prov)
s, pay3 = call("POST", f"/api/v1/bookings/{bk3['id']}/payments/khqr", token=cust)
call("POST", f"/api/v1/dev/payments/{pay3['id']}/simulate-paid", token=cust); call("GET", f"/api/v1/payments/{pay3['id']}", token=cust)
finish(bk3)
s, r = call("POST", f"/api/v1/bookings/{bk3['id']}/review", {"rating": 2, "reasons": ["poor_work", "late"]}, cust)
check("2 stars with two reasons and no words is posted (201)", s == 201 and r["reasons"] == ["late", "poor_work"] and r["comment"] is None)
s, page = call("GET", f"/api/v1/providers/{pid}/reviews?pageSize=1")
s, st = call("GET", f"/api/v1/bookings/{bk3['id']}/review", token=cust)
check("everyone sees the reasons, and the customer on the booking", page["items"][0]["reasons"] == ["late", "poor_work"] and st["review"]["reasons"] == ["late", "poor_work"])

print(f"\n{sum(results)}/{len(results)} passed")
sys.exit(0 if all(results) else 1)
