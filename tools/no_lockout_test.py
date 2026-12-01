"""Account lockout is off (owner's decision): wrong passwords never lock an account (ServiceDesk_Tests, API on 5299).
Usage: python tools/no_lockout_test.py"""
import json, sys, uuid, urllib.request, urllib.error

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
res = []


def check(name, cond, info=""):
    res.append(bool(cond))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"  -> {str(info)[:300]}"))


def call(m, p, tok=None, body=None):
    r = urllib.request.Request(BASE + p, data=json.dumps(body).encode() if body is not None else None, method=m)
    r.add_header("Content-Type", "application/json")
    if tok:
        r.add_header("Authorization", "Bearer " + tok)
    try:
        with urllib.request.urlopen(r) as x:
            d = x.read()
            return x.status, (json.loads(d) if d else None)
    except urllib.error.HTTPError as e:
        d = e.read()
        try:
            return e.code, json.loads(d)
        except Exception:
            return e.code, d.decode(errors="replace")


s, b = call("POST", "/api/auth/login", body={"login": "admin", "password": "Admin@12345"})
admin = b["accessToken"]
sfx = uuid.uuid4().hex[:6]
_, units = call("GET", "/api/units", admin)
s, u = call("POST", "/api/admin/users", admin, {"userName": f"nl_{sfx}", "email": f"nl_{sfx}@t.local", "fullName": "No lock", "phoneNumber": None,
                                              "password": "Passw0rd!x", "role": "TechnicalUser", "unitId": units[0]["id"], "organizationId": None, "location": None})
codes = [call("POST", "/api/auth/login", body={"login": f"nl_{sfx}", "password": "wrong-password"})[1].get("code") for _ in range(10)]
check("10 wrong passwords all answer invalid_credentials (never account_locked)", set(codes) == {"invalid_credentials"}, codes)
s, b = call("POST", "/api/auth/login", body={"login": f"nl_{sfx}", "password": "Passw0rd!x"})
check("the right password still signs in right after", s == 200, (s, b))
s, b = call("GET", f"/api/admin/users/{u['id']}", admin)
check("the account isn't shown as locked", s == 200 and b.get("isLockedOut") in (False, None), b)
codes = [call("POST", "/api/auth/login", body={"login": f"ghost_{sfx}", "password": "x"})[1].get("code") for _ in range(8)]
check("unknown accounts answer the same (no lock simulation)", set(codes) == {"invalid_credentials"}, codes)
print(f"\n{sum(res)}/{len(res)} passed")
