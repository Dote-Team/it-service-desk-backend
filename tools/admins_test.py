"""Extra system admins and the single general manager (24 checks). Run ONLY against an API on the disposable ServiceDesk_Tests
database (port 5299). Usage: python tools/admins_test.py"""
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
    s, b = call("POST", "/api/auth/login", body={"login": u, "password": pw})
    return b["accessToken"] if s == 200 else None


PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
s, units = call("GET", "/api/units", admin)
U = {u["name"]: u["id"] for u in units if u["isActive"]}


def body(name, role, unit=None):
    return {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"A {name}", "phoneNumber": None,
            "password": PW, "role": role, "unitId": U.get(unit) if unit else None, "organizationId": None, "location": None}


# Extra system admins
s, a2 = call("POST", "/api/admin/users", admin, body("admin2", "SuperAdmin"))
check("full admin adds a second system admin", s in (200, 201), (s, a2))
s, a3 = call("POST", "/api/admin/users", admin, body("admin3", "SuperAdmin"))
check("and a third", s in (200, 201), (s, a3))
t2 = login(a2["userName"], PW)
_, me2 = call("GET", "/api/auth/me", t2)
check("second admin is a full system admin", me2["access"]["isSuperAdmin"], me2["access"])

s, b = call("PUT", f"/api/admin/users/{a3['id']}/permissions", admin,
            {"overrides": [{"code": "Users.Create", "effect": "Deny", "reason": "مدير نظام بصلاحيات أقل"},
                           {"code": "Roles.Edit", "effect": "Deny"}], "dataScopeOverride": None})
check("restrict third admin by denials", s == 200, (s, b))
s, b = call("PUT", f"/api/admin/users/{a3['id']}/permissions", admin,
            {"overrides": [{"code": "Users.Create", "effect": "Grant"}], "dataScopeOverride": None})
check("grants on an admin are refused (deny only)", s == 400, (s, b))
t3 = login(a3["userName"], PW)
_, me3 = call("GET", "/api/auth/me", t3)
check("restricted admin: not full, lacks denied permissions", not me3["access"]["isSuperAdmin"]
      and "Users.Create" not in me3["access"]["permissions"] and "Users.View" in me3["access"]["permissions"], me3["access"])
s, _ = call("POST", "/api/admin/users", t3, body("x1", "NormalUser"))
check("restricted admin cannot create users", s == 403, s)
s, _ = call("GET", "/api/admin/users", t3)
check("restricted admin keeps the rest", s == 200, s)
s, b = call("PUT", f"/api/admin/users/{a2['id']}/permissions", t3, {"overrides": [{"code": "Users.View", "effect": "Deny"}], "dataScopeOverride": None})
check("restricted admin cannot restrict another admin", s == 403, (s, b))
s, b = call("PUT", f"/api/admin/users/{a3['id']}/permissions", t2, {"overrides": [], "dataScopeOverride": None})
check("a full extra admin can lift the restriction", s == 200, (s, b))
_, me3b = call("GET", "/api/auth/me", t3)
check("third admin is full again", me3b["access"]["isSuperAdmin"], me3b["access"])
s, me_admin = call("GET", "/api/auth/me", admin)
s, b = call("PUT", f"/api/admin/users/{me_admin['id']}/permissions", t2, {"overrides": [{"code": "Users.View", "effect": "Deny"}], "dataScopeOverride": None})
check("the protected primary admin can't be restricted", s == 403, (s, b))

# One general manager
s, roles = call("GET", "/api/roles", admin)
check("the general manager's role is shown to nobody", all(r["code"] != "GeneralManager" for r in roles), [r["code"] for r in roles])
check("roles report userCount and isSingle", all("userCount" in r and "isSingle" in r for r in roles), roles[:1])
s, b = call("POST", "/api/admin/users", admin, body("gm2", "GeneralManager"))
check("the general manager role can't be given from the users screen", s == 400, (s, b))
s, tu = call("POST", "/api/admin/users", admin, body("tu", "TechnicalUser", "الفني"))
s, b = call("PUT", f"/api/admin/users/{tu['id']}", admin, {"email": tu["email"], "fullName": tu["fullName"], "phoneNumber": None,
                                                           "role": "GeneralManager", "unitId": None, "organizationId": None,
                                                           "location": None, "status": "Active"})
check("changing someone into a general manager is refused", s in (400, 403), (s, b))
# The general manager's account is seen by nobody else, the system admin included.
gmt = login("gm", "Gm@12345")
s, gme = call("GET", "/api/auth/me", gmt)
gid = gme["id"]
s, b = call("GET", "/api/admin/users?PageSize=200", admin)
check("hidden from the admin's user list", s == 200 and all(u["id"] != gid for u in b["items"]), s)
s, b = call("GET", "/api/admin/users?Role=GeneralManager", admin)
check("hidden even when filtering by its role", s == 200 and b["totalCount"] == 0, b)
s, _ = call("GET", f"/api/admin/users/{gid}", admin)
check("its record answers 404 to the admin", s == 404, s)
for lst in ("requesters", "users"):
    s, b = call("GET", f"/api/directory/{lst}?PageSize=200", admin)
    check(f"hidden from directory/{lst}", s == 200 and all(u["id"] != gid for u in b["items"]), s)
s, _ = call("POST", f"/api/admin/users/{gid}/disable", admin)
check("can't be switched off by id", s == 404, s)
s, _ = call("GET", f"/api/admin/users/{gid}/permissions", admin)
check("its permissions answer 404", s == 404, s)
s, b = call("GET", "/api/admin/users?Search=gm&PageSize=100", gmt)
check("not even his own list shows the account (his profile page does)", s == 200 and all(u["id"] != gid for u in b["items"])
      and call("GET", f"/api/admin/users/{gid}", gmt)[0] == 200, s)

print(f"\n{sum(res)}/{len(res)} passed")
