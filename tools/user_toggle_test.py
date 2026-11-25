"""Turning accounts on and off (Users.Disable) — 9 checks. Run ONLY against an API on the disposable ServiceDesk_Tests
database (port 5299). Usage: python tools/user_toggle_test.py"""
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


def login(u, pw):
    return call("POST", "/api/auth/login", body={"login": u, "password": pw})


PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
_, a = login("admin", "Admin@12345")
admin = a["accessToken"]
_, units = call("GET", "/api/units", admin)
unit = next(u["id"] for u in units if u["isActive"])
s, u = call("POST", "/api/admin/users", admin, {"userName": f"tg_{sfx}", "email": f"tg_{sfx}@t.local", "fullName": "T toggle",
                                               "phoneNumber": None, "password": PW, "role": "TechnicalUser", "unitId": unit,
                                               "organizationId": None, "location": None})
_, first = login(u["userName"], PW)
utok, refresh = first["accessToken"], first["refreshToken"]

s, b = call("POST", f"/api/admin/users/{u['id']}/disable", admin)
check("admin turns the account off", s == 200 and b["status"] == "Suspended", (s, b))
s, b = login(u["userName"], PW)
check("a turned-off account can't sign in", s in (401, 403), (s, b))
s, b = call("POST", "/api/auth/refresh", body={"refreshToken": refresh})
check("its sessions ended at once", s in (400, 401, 403), (s, b))
s, b = call("POST", f"/api/admin/users/{u['id']}/enable", admin)
check("admin turns it back on", s == 200 and b["status"] == "Active", (s, b))
s, b = login(u["userName"], PW)
check("it signs in again", s == 200, (s, b))
utok = b["accessToken"]

s, b = call("POST", f"/api/admin/users/{a['user']['id']}/disable", admin)
check("nobody turns their own account off", s == 403, (s, b))
s, b = call("POST", f"/api/admin/users/{u['id']}/disable", utok)
check("without Users.Disable: 403", s == 403, (s, b))
_, cat = call("GET", "/api/admin/permissions", admin)
names = {p["code"]: p for m in cat for p in m["permissions"]}
check("Users.Disable is in the permission catalog", "Users.Disable" in names, list(names)[:5])
s, roles = call("GET", "/api/admin/roles", admin)
cm = next(r for r in roles if r["code"] == "CenterManager")
check("center manager (no users) doesn't hold it", "Users.Disable" not in cm["permissions"], cm["permissions"])

print(f"\n{sum(res)}/{len(res)} passed")
