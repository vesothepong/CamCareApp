"""Phase 10.3: applying to become a provider from the web platform, over real HTTP against the API harness."""
import json, sys, uuid, urllib.request, urllib.error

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

def upload(doc_type, data, token, filename="id.jpg", content_type="image/jpeg"):
    boundary = "----camcare" + uuid.uuid4().hex
    body = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{filename}\"\r\nContent-Type: {content_type}\r\n\r\n").encode() + data
    body += f"\r\n--{boundary}\r\nContent-Disposition: form-data; name=\"docType\"\r\n\r\n{doc_type}\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(BASE + "/api/v1/provider/documents", data=body, method="POST")
    req.add_header("Content-Type", f"multipart/form-data; boundary={boundary}"); req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req) as r: return r.status, json.loads(r.read())
    except urllib.error.HTTPError as e:
        raw = e.read()
        try: return e.code, json.loads(raw)
        except Exception: return e.code, raw.decode()

def check(name, cond):
    results.append(bool(cond)); print(("PASS  " if cond else "FAIL  ") + name)

def jpeg_with_gps():
    def seg(m, p): return bytes([0xFF, m, (len(p)+2) >> 8, (len(p)+2) & 255]) + p
    tiff = b"II*\x00\x08\x00\x00\x00\x01\x00" + b"\x12\x01\x03\x00\x01\x00\x00\x00\x06\x00\x00\x00" + b"\x00\x00\x00\x00" + b"GPS-SECRET 11.55N 104.92E"
    return (b"\xFF\xD8" + seg(0xE0, b"JFIF\x00\x01\x01\x00\x00\x01\x00\x01\x00\x00") + seg(0xE1, b"Exif\x00\x00" + tiff)
            + seg(0xDB, b"\x00" + b"\x01" * 64) + seg(0xC0, b"\x08\x00\x01\x00\x01\x01\x01\x11\x00")
            + seg(0xDA, b"\x01\x01\x00\x00\x3F\x00") + b"\x12\x34\x56\x78\xFF\xD9")

PDF = b"%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n"

def sign_in(phone):
    call("POST", "/api/v1/auth/otp/request", {"phone": phone})
    code = call("GET", "/test/otp/" + urllib.parse.quote(phone))[1]["code"]
    s, b = call("POST", "/api/v1/auth/otp/verify", {"phone": phone, "code": code})
    return b["accessToken"]

import urllib.parse
admin = f"test.{uuid.uuid4()}.admin.pwd+mfa"
s, cat = call("POST", "/api/v1/admin/categories", {"nameEn": "Water pumps", "defaultBookingType": "quote_based", "sortOrder": 9,
                                                   "requiredDocuments": ["national_id", "certificate_or_reference"]}, admin)
check("setup: a category that needs a national ID and a certificate or reference", s == 201)

dara = sign_in("+85511222333")
sokha = sign_in("+85511222444")

s, b = call("GET", "/api/v1/provider/application", token=dara)
check("someone who has not applied gets 404 provider.no_application", s == 404 and b.get("code") == "provider.no_application")

s, req = call("GET", f"/api/v1/provider/required-documents?categoryIds={cat['id']}", token=dara)
check("the form learns which documents the chosen category needs", s == 200 and req == ["certificate_or_reference", "national_id"])

s, id_doc = upload("national_id", jpeg_with_gps(), dara)
check("a photo of the ID card is stored under the applicant's own folder", s == 200 and id_doc["fileKey"].startswith("provider-docs/") and id_doc["contentType"] == "image/jpeg")
check("and its hidden location data is removed (smaller than the original, no GPS text)", id_doc["size"] < len(jpeg_with_gps()))

s, cert = upload("certificate_or_reference", PDF, dara, "cert.pdf", "application/pdf")
check("a PDF certificate is accepted", s == 200 and cert["contentType"] == "application/pdf" and cert["fileKey"].endswith(".pdf"))

s, b = upload("national_id", b"MZ\x90\x00 not a document", dara, "virus.exe", "application/octet-stream")
check("a file that is neither a photo nor a PDF is refused (422)", s == 422 and b.get("code") == "provider.document_file_type")
s, b = upload("National ID!", PDF, dara, "x.pdf", "application/pdf")
check("an invented document type is refused (422)", s == 422 and b.get("code") == "provider.document_type")

s, sokha_id = upload("national_id", PDF, sokha, "sokha.pdf", "application/pdf")
application = {"businessName": "Dara Water Pumps", "type": "individual", "bio": "Ten years fixing pumps in Phnom Penh.",
               "categoryIds": [cat["id"]], "documents": [{"docType": "national_id", "fileKey": sokha_id["fileKey"]},
                                                         {"docType": "certificate_or_reference", "fileKey": cert["fileKey"]}]}
s, b = call("POST", "/api/v1/provider/application", application, dara)
check("an application cannot list someone else's uploaded ID (422 provider.document_unknown)", s == 422 and b.get("code") == "provider.document_unknown")

application["documents"][0]["fileKey"] = id_doc["fileKey"]
s, b = call("POST", "/api/v1/provider/application", application, dara)
check("with their own files the application is sent and waits (pending)", s == 200 and b["status"] == "pending")

s, mine = call("GET", "/api/v1/provider/application", token=dara)
check("the applicant sees it pending, with both documents waiting for review",
      s == 200 and mine["status"] == "pending" and mine["businessName"] == "Dara Water Pumps"
      and sorted(d["docType"] for d in mine["documents"]) == ["certificate_or_reference", "national_id"]
      and all(d["status"] == "pending" for d in mine["documents"]) and mine["categoryIds"] == [cat["id"]] and mine["submittedAt"])

s, rv = call("GET", f"/api/v1/admin/provider-applications/{mine['providerId']}", token=admin)
check("an admin opens the application: who applied, what they offer, and both documents with private links",
      s == 200 and rv["status"] == "pending" and rv["businessName"] == "Dara Water Pumps" and rv["phone"]
      and rv["categoryIds"] == [cat["id"]] and len(rv["documents"]) == 2 and all(d["current"] and d["url"] for d in rv["documents"])
      and [d["isPdf"] for d in sorted(rv["documents"], key=lambda d: d["docType"])] == [True, False] and len(rv["history"]) == 1)

# While it waits, the applicant may correct it; the admin then decides on the new version only
import time; time.sleep(5.2)
seen = rv["version"]
s, better_id = upload("national_id", PDF, dara, "id2.pdf", "application/pdf")
s, b = call("PUT", "/api/v1/provider/application", {**application, "businessName": "Dara Pumps", "documents": [{"docType": "national_id", "fileKey": better_id["fileKey"]}]}, dara)
s2, rv = call("GET", f"/api/v1/admin/provider-applications/{mine['providerId']}", token=admin)
check("a waiting application can be changed with one new document; the other one stays",
      s == 200 and b["status"] == "pending" and rv["businessName"] == "Dara Pumps" and len(rv["documents"]) == 2 and all(d["current"] for d in rv["documents"])
      and len(rv["history"]) == 1 and rv["changedAt"] and all(d["isPdf"] for d in rv["documents"]))
s, b = call("POST", f"/api/v1/admin/provider-applications/{mine['providerId']}/decision", {"approve": True, "version": seen}, admin)
check("approving the version from before the change is refused (409 provider.changed)", s == 409 and b.get("code") == "provider.changed")
s, _ = call("GET", f"/api/v1/admin/provider-applications/{mine['providerId']}", token=dara)
check("the applicant cannot open the admin review (403)", s == 403)
s, _ = call("GET", f"/api/v1/admin/provider-applications/{uuid.uuid4()}", token=admin)
check("an unknown application is 404", s == 404)
s, b = call("POST", f"/api/v1/admin/provider-applications/{mine['providerId']}/decision", {"approve": False, "reason": "The ID photo is blurry.", "version": rv["version"]}, admin)
check("an admin rejects it with a reason", s == 200 and b["status"] == "rejected")
s, mine = call("GET", "/api/v1/provider/application", token=dara)
check("the applicant sees the reason, so they can fix it", mine["status"] == "rejected" and mine["decisionNote"] == "The ID photo is blurry.")

s, old = call("GET", "/api/v1/admin/provider-applications/decided?status=rejected", token=admin)
row = next((x for x in old["items"] if x["providerId"] == mine["providerId"]), None)
s2, queue = call("GET", "/api/v1/admin/provider-applications", token=admin)
check("a rejected application leaves the queue and is in the history with the reason and the date",
      s == 200 and row and row["status"] == "rejected" and row["note"] == "The ID photo is blurry." and row["decidedAt"]
      and all(x["providerId"] != mine["providerId"] for x in queue))
s, _ = call("GET", "/api/v1/admin/provider-applications/decided?status=rejected", token=dara)
s2, _ = call("GET", "/api/v1/admin/provider-applications/decided?status=other", token=admin)
check("the history is for admins only (403), and an unknown status is refused (400)", s == 403 and s2 == 400)

s, new_id = upload("national_id", PDF, dara, "id-scan.pdf", "application/pdf")
application["documents"][0]["fileKey"] = new_id["fileKey"]
application["businessName"] = "Dara Water Pumps & Pipes"
s, b = call("POST", "/api/v1/provider/application", application, dara)
s, mine = call("GET", "/api/v1/provider/application", token=dara)
id_now = next(d for d in mine["documents"] if d["docType"] == "national_id")
check("after a fix it can be sent again: pending, the new ID counts, and the old reason is gone",
      b["status"] == "pending" and mine["status"] == "pending" and mine["businessName"] == "Dara Water Pumps & Pipes" and id_now["status"] == "pending" and mine["decisionNote"] is None)
s, rv = call("GET", f"/api/v1/admin/provider-applications/{mine['providerId']}", token=admin)
current = [d for d in rv["documents"] if d["current"]]
check("the admin sees the new documents to decide on, the rejected ones as history, and the earlier reason",
      s == 200 and len(current) == 2 and all(d["status"] == "pending" for d in current)
      and sum(1 for d in rv["documents"] if not d["current"] and d["status"] == "rejected") == 2
      and [h["status"] for h in rv["history"]] == ["pending", "rejected"] and rv["history"][1]["note"] == "The ID photo is blurry.")

s, b = call("POST", f"/api/v1/admin/provider-applications/{mine['providerId']}/decision", {"approve": True}, admin)
s, mine = call("GET", "/api/v1/provider/application", token=dara)
check("once approved the applicant is verified", mine["status"] == "verified" and mine["verifiedAt"])
s, b = call("PUT", "/api/v1/provider/application", {**application, "businessName": "Someone Else", "documents": []}, dara)
check("after approval it can no longer be changed (409 provider.already_decided)", s == 409 and b.get("code") == "provider.already_decided")
s, ok = call("GET", "/api/v1/admin/provider-applications/decided?status=approved", token=admin)
s, old = call("GET", "/api/v1/admin/provider-applications/decided?status=rejected", token=admin)
check("the history moves it from rejected to approved",
      any(x["providerId"] == mine["providerId"] for x in ok["items"]) and all(x["providerId"] != mine["providerId"] for x in old["items"]))

# Settings (Phase 10.11): the description can change without a new review
prov_tok = f"test.{mine['providerId']}.customer+provider.otp"
s, b = call("PATCH", "/api/v1/provider/profile", {"bio": "  Pumps, pipes and water tanks since 2015.  "}, prov_tok)
s2, pub = call("GET", f"/api/v1/providers/{mine['providerId']}")
check("a provider changes their description; it is trimmed, shows on the public profile, and the status stays verified",
      s == 200 and b["bio"] == "Pumps, pipes and water tanks since 2015." and b["status"] == "verified" and s2 == 200 and pub.get("bio") == b["bio"])
s, b = call("PATCH", "/api/v1/provider/profile", {"bio": "x" * 2001}, prov_tok)
check("a description over 2000 characters is refused (422 provider.bio)", s == 422 and b.get("code") == "provider.bio")
s, b = call("PATCH", "/api/v1/provider/profile", {"bio": "Hi"}, f"test.{uuid.uuid4()}.customer.otp")
check("a customer cannot change a provider profile (403)", s == 403)

print(f"\n{sum(results)} of {len(results)} passed")
sys.exit(0 if all(results) else 1)
