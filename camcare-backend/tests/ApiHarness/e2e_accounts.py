"""Email and password accounts over HTTP: sign up, sign in, forgot password, phone on the profile.
Run against the API harness:  python3 tests/ApiHarness/e2e_accounts.py  (API on 127.0.0.1:5099)."""
import json, sys, time, uuid, urllib.request, urllib.error

BASE = "http://127.0.0.1:5099"
passed = failed = 0

def call(method, path, body=None, token=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    if token:
        req.add_header("Authorization", "Bearer " + token)
    while True:
        try:
            with urllib.request.urlopen(req) as r:
                text = r.read().decode()
                return r.status, (json.loads(text) if text else None)
        except urllib.error.HTTPError as e:
            text = e.read().decode()
            if e.code == 429 and "/auth/" in path:  # the sign-in routes allow 10 calls a minute: wait and retry
                time.sleep(61)
                continue
            return e.code, (json.loads(text) if text else None)

def check(name, ok):
    global passed, failed
    if ok:
        passed += 1
    else:
        failed += 1
        print("FAIL:", name)

tag = uuid.uuid4().hex[:8]
email = f"Srey.{tag}@Gmail.com"
phone = "0" + "1" + str(int(tag, 16) % 10**7).zfill(7)
pw = "Phnom-Penh-77"

s, b = call("POST", "/api/v1/auth/register", {"email": email, "password": "short", "displayName": "Srey Pov", "phone": phone})
check("a short password is refused with a reason", s == 422 and b.get("code") == "user.password")
s, b = call("POST", "/api/v1/auth/register", {"email": "not-an-email", "password": pw, "displayName": "Srey Pov", "phone": phone})
check("a bad email is refused", s == 422 and b.get("code") == "user.email")
s, b = call("POST", "/api/v1/auth/register", {"email": email, "password": pw, "displayName": "Srey Pov", "phone": "123"})
check("a bad phone number is refused", s == 422 and b.get("code") == "phone.invalid")
s, b = call("POST", "/api/v1/auth/register", {"email": email, "password": pw, "displayName": "", "phone": phone})
check("a missing name is refused", s == 422 and b.get("code") == "user.name")

s, b = call("POST", "/api/v1/auth/register", {"email": email, "password": pw, "displayName": "Srey Pov", "phone": phone, "language": "en"})
check("sign-up works and signs the person in", s == 200 and b.get("accessToken") and b.get("refreshToken") and b.get("isNewUser") is True)
token = b.get("accessToken") if s == 200 else None
s, me = call("GET", "/api/v1/me", token=token)
check("the new account is a customer with the email in lower case and the phone", s == 200 and me["email"] == email.lower()
      and me["phone"].startswith("+855") and me["roles"] == ["customer"] and me["language"] == "en")

s, b = call("POST", "/api/v1/auth/register", {"email": email.upper(), "password": pw, "displayName": "Other", "phone": "012999888"})
check("the same email in other capitals cannot sign up again", s == 409 and b.get("code") == "auth.email_taken")
s, b = call("POST", "/api/v1/auth/register", {"email": f"other.{tag}@gmail.com", "password": pw, "displayName": "Other", "phone": phone})
check("the same phone number cannot be used by a second account", s == 409 and b.get("code") == "auth.phone_taken")

s, b = call("POST", "/api/v1/auth/login", {"email": email, "password": pw})
check("sign-in with email and password works, any capitals in the email", s == 200 and b.get("accessToken"))
s, b = call("POST", "/api/v1/auth/login", {"email": email, "password": "Wrong-password-1"})
check("a wrong password is refused without saying which part is wrong", s == 401 and b.get("code") == "auth.invalid_credentials")
s, b = call("POST", "/api/v1/auth/login", {"email": f"nobody.{tag}@gmail.com", "password": pw})
check("an unknown email gets the same answer", s == 401 and b.get("code") == "auth.invalid_credentials")

s, b = call("PATCH", "/api/v1/me", {"phone": "099 123 456"}, token=token)
check("the phone number can be changed on the profile", s == 200 and b["phone"] == "+85599123456")
s, b = call("PATCH", "/api/v1/me", {"phone": "12"}, token=token)
check("a bad phone number on the profile is refused", s == 422 and b.get("code") == "phone.invalid")

# Forgot password
s, b = call("POST", "/api/v1/auth/password/forgot", {"email": f"nobody.{tag}@gmail.com"})
check("forgot password answers the same for an unknown email", s == 202 and b.get("expiresInSeconds") == 900)
s, b = call("POST", "/api/v1/auth/password/forgot", {"email": email})
check("forgot password sends a code", s == 202)
_, mail = call("GET", "/test/email/" + email.lower())
code = mail.get("code")
check("the code arrives by email", code is not None and len(code) == 6 and code.isdigit())
s, b = call("POST", "/api/v1/auth/password/forgot", {"email": email})
_, mail2 = call("GET", "/test/email/" + email.lower())
check("asking again within a minute sends nothing new but answers the same", s == 202 and mail2.get("code") == code)

wrong = "000000" if code != "000000" else "111111"
s, b = call("POST", "/api/v1/auth/password/reset", {"email": email, "code": wrong, "newPassword": "New-password-88"})
check("a wrong code is refused", s == 401 and b.get("code") == "reset.invalid")
s, b = call("POST", "/api/v1/auth/password/reset", {"email": email, "code": code, "newPassword": "short"})
check("a weak new password is refused before the code is used", s == 422 and b.get("code") == "user.password")
s, b = call("POST", "/api/v1/auth/password/reset", {"email": email, "code": code, "newPassword": "New-password-88"})
check("the right code sets the new password and signs in", s == 200 and b.get("accessToken"))
s, b = call("POST", "/api/v1/auth/password/reset", {"email": email, "code": code, "newPassword": "Another-pass-99"})
check("the same code cannot be used twice", s == 401)
s, b = call("POST", "/api/v1/auth/login", {"email": email, "password": pw})
check("the old password no longer works", s == 401)
s, b = call("POST", "/api/v1/auth/login", {"email": email, "password": "New-password-88"})
check("the new password works", s == 200)

# Five wrong codes lock the code
call("GET", "/test/advance/2")
call("POST", "/api/v1/auth/password/forgot", {"email": email})
_, mail3 = call("GET", "/test/email/" + email.lower())
c3 = mail3.get("code")
bad = "000000" if c3 != "000000" else "111111"
for _ in range(5):
    call("POST", "/api/v1/auth/password/reset", {"email": email, "code": bad, "newPassword": "Locked-out-123"})
s, b = call("POST", "/api/v1/auth/password/reset", {"email": email, "code": c3, "newPassword": "Locked-out-123"})
check("after five wrong guesses even the right code no longer works", s == 401)

# Admins are not reset by email
s, b = call("POST", "/api/v1/auth/password/forgot", {"email": "admin@camcare.local"})
_, am = call("GET", "/test/email/admin@camcare.local")
check("an admin account gets no reset email", s == 202 and am.get("code") is None)

print(f"{passed} passed, {failed} failed")
sys.exit(1 if failed else 0)
