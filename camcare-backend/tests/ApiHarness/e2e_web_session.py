"""Phase 10.2: the web app's sign-in cookie, over real HTTP against the API harness (start it with harness/start.sh)."""
import json, sys, time, urllib.request, urllib.error

BASE = "http://127.0.0.1:5099"
results = []

def call(method, path, body=None, web=False, cookie=None):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(BASE + path, data=data, method=method)
    if data is not None: req.add_header("Content-Type", "application/json")
    if web: req.add_header("X-CamCare-Client", "web")
    if cookie: req.add_header("Cookie", cookie)
    try:
        with urllib.request.urlopen(req) as r:
            raw = r.read(); return r.status, (json.loads(raw) if raw else None), r.headers.get_all("Set-Cookie") or []
    except urllib.error.HTTPError as e:
        raw = e.read()
        try: body = json.loads(raw)
        except Exception: body = raw.decode()
        return e.code, body, e.headers.get_all("Set-Cookie") or []

def check(name, cond):
    results.append(bool(cond)); print(("PASS  " if cond else "FAIL  ") + name)

def cookie_value(headers):
    for h in headers:
        if h.startswith("camcare_refresh="):
            return h.split(";")[0]
    return None

login = {"email": "admin@camcare.local", "password": "Phnom-Penh-2026!"}

# iOS (no header): unchanged
s, b, set_cookie = call("POST", "/api/v1/auth/login", login)
check("the iOS app still gets the refresh token in the body and no cookie", s == 200 and len(b["refreshToken"]) >= 40 and not cookie_value(set_cookie))
ios_refresh = b["refreshToken"]
s, b, _ = call("POST", "/api/v1/auth/refresh", {"refreshToken": ios_refresh})
check("the iOS app refreshes with the token in the body", s == 200 and b["refreshToken"] and b["refreshToken"] != ios_refresh)

# Web: cookie
s, b, set_cookie = call("POST", "/api/v1/auth/login", login, web=True)
c1 = cookie_value(set_cookie)
raw = next((h for h in set_cookie if h.startswith("camcare_refresh=")), "").lower()
check("the web app gets an access token and no refresh token in the body", s == 200 and b["accessToken"] and b["refreshToken"] is None)
check("the refresh token arrives as an HttpOnly, SameSite=Strict cookie limited to /api/v1/auth",
      c1 and "httponly" in raw and "samesite=strict" in raw and "path=/api/v1/auth" in raw and "expires=" in raw)

s, b, set_cookie = call("POST", "/api/v1/auth/refresh", {}, web=True, cookie=c1)
c2 = cookie_value(set_cookie)
check("the web app refreshes with only the cookie and gets a new one (rotation)", s == 200 and b["accessToken"] and b["refreshToken"] is None and c2 and c2 != c1)

s, b, _ = call("POST", "/api/v1/auth/refresh", {}, cookie=c2)
check("without the web header the cookie is ignored (forged cross-site requests cannot use it)", s == 401 and b.get("code") == "auth.refresh_missing")

s, b, set_cookie = call("POST", "/api/v1/auth/refresh", {}, web=True, cookie=c1)
c3 = cookie_value(set_cookie)
check("a second tab that renews at the same moment stays signed in too", s == 200 and c3 and c3 not in (c1, c2))
call("POST", "/test/advance/1")
s, b, set_cookie = call("POST", "/api/v1/auth/refresh", {}, web=True, cookie=c1)
check("replaying the old cookie is caught as reuse, and the cookie is cleared", s == 401 and any(h.startswith("camcare_refresh=;") for h in set_cookie))

s, b, _ = call("POST", "/api/v1/auth/refresh", {}, web=True, cookie=c2)
s = s if s != 401 else call("POST", "/api/v1/auth/refresh", {}, web=True, cookie=c3)[0]
check("reuse detection ended the whole family, so the newer cookies stop working too", s == 401)

# Sign-in routes allow 10 calls a minute from one address; wait for a fresh minute.
time.sleep(61)
s, b, set_cookie = call("POST", "/api/v1/auth/login", login, web=True)
c3 = cookie_value(set_cookie)
s, _, set_cookie = call("POST", "/api/v1/auth/logout", {}, web=True, cookie=c3)
check("signing out on the web answers 204 and clears the cookie", s == 204 and any(h.startswith("camcare_refresh=;") for h in set_cookie))
s, b, _ = call("POST", "/api/v1/auth/refresh", {}, web=True, cookie=c3)
check("after signing out, the old cookie cannot refresh", s == 401)

s, b, _ = call("POST", "/api/v1/auth/refresh", {}, web=True)
check("a web refresh with no cookie at all is 401 auth.refresh_missing (the app shows sign-in)", s == 401 and b.get("code") == "auth.refresh_missing")

print(f"\n{sum(results)} of {len(results)} passed")
sys.exit(0 if all(results) else 1)
