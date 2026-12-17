"""Phase 11.2: security checks over real HTTP against the harness (fresh start). Takes about a minute (rate limits)."""
import json, sys, time, uuid, urllib.request, urllib.error

BASE = "http://127.0.0.1:5099"
results = []

def call(method, path, body=None, token=None, raw=None, ctype="application/json", headers=None):
    data = raw if raw is not None else (json.dumps(body).encode() if body is not None else None)
    req = urllib.request.Request(BASE + path, data=data, method=method)
    if data is not None: req.add_header("Content-Type", ctype)
    if token: req.add_header("Authorization", "Bearer " + token)
    for k, v in (headers or {}).items(): req.add_header(k, v)
    try:
        with urllib.request.urlopen(req) as r: return r.status, dict(r.headers), r.read()
    except urllib.error.HTTPError as e: return e.code, dict(e.headers), e.read()

def check(name, cond):
    results.append(bool(cond)); print(("PASS  " if cond else "FAIL  ") + name)

customer = f"test.{uuid.uuid4()}.customer.otp"

s, h, _ = call("GET", "/api/v1/categories")
check("every answer carries nosniff, frame-deny and no-referrer headers",
      h.get("X-Content-Type-Options") == "nosniff" and h.get("X-Frame-Options") == "DENY" and h.get("Referrer-Policy") == "no-referrer")

s, _, _ = call("GET", "/api/v1/me")
check("no token: 401", s == 401)
s, _, _ = call("GET", "/api/v1/me", token="not.a.token")
check("a made-up token: 401", s == 401)
s, _, _ = call("GET", "/api/v1/admin/overview", token=customer)
check("a customer on an admin route: 403", s == 403)
s, _, _ = call("GET", "/api/v1/provider/earnings", token=customer)
check("a customer on a provider route: 403", s == 403)
s, _, _ = call("GET", f"/api/v1/bookings/{uuid.uuid4()}", token=customer)
check("someone else's (or no) booking: 404, so ids cannot be probed", s == 404)
s, _, _ = call("GET", f"/api/v1/conversations/{uuid.uuid4()}/messages", token=customer)
check("someone else's chat: 404", s == 404)
s, _, _ = call("GET", f"/api/v1/payments/{uuid.uuid4()}", token=customer)
check("someone else's payment: 404", s == 404)

for key, why in [("chat/../../etc/passwd", "a path outside the files folder"), (f"chat/{'a'*32}/{'b'*32}.jpg", "a real-looking name without a signature")]:
    s, _, body = call("GET", f"/api/v1/files/{key}?expires=9999999999&sig=00")
    check(f"files: {why} is refused (got {s}), never a file", s in (401, 404) and b"root:" not in body)

def oversized():
    """Announces an 11 MB body; the server answers 413 (and may close the connection before it has all arrived)."""
    import http.client
    conn = http.client.HTTPConnection("127.0.0.1", 5099, timeout=30)
    conn.putrequest("POST", "/api/v1/provider/documents")
    for k, v in {"Authorization": "Bearer " + customer, "Content-Type": "multipart/form-data; boundary=x", "Content-Length": str(11 * 1024 * 1024)}.items():
        conn.putheader(k, v)
    conn.endheaders()
    try:
        for _ in range(11):
            conn.send(b"x" * (1024 * 1024))
    except OSError:
        pass
    try:
        return conn.getresponse().status
    except OSError:
        return "closed"
s = oversized()
check(f"a body over the 10 MB limit is refused (got {s})", s == 413)

s, _, _ = call("GET", "/api/v1/dev/payments/x/simulate-paid")
check("the development payment simulator is not reachable without signing in", s in (401, 404, 405))

# Sign-in limit: 10 calls a minute per address. The test client stands in for the trusted reverse proxy (it connects
# from this machine), which adds the real client address at the end of X-Forwarded-For. Only that last entry counts,
# so a client that writes its own made-up addresses in front does not get around the limit.
time.sleep(61)
codes = [call("POST", "/api/v1/auth/otp/request", {"phone": f"+8551270{i:04d}"}, headers={"X-Forwarded-For": f"203.0.113.{i}, 198.51.100.7"})[0] for i in range(12)]
check("sign-in routes stop after 10 calls a minute, even with made-up addresses in X-Forwarded-For",
      codes[:10].count(429) == 0 and codes[10] == 429 and codes[11] == 429)
codes = [call("POST", "/api/v1/auth/otp/request", {"phone": f"+8551280{i:04d}"}, headers={"X-Forwarded-For": "198.51.100.8"})[0] for i in range(2)]
check("another real client (another address from the proxy) is not blocked by the first one", 429 not in codes)

print(f"\n{sum(results)}/{len(results)} passed")
sys.exit(0 if all(results) else 1)
