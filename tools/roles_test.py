"""End-to-end checks of the role/unit structure (46 checks). Run ONLY against an API started on the disposable
ServiceDesk_Tests database (Development settings, port 5299): it creates users and tickets. Usage: python tools/roles_test.py
The auth endpoints allow 10 sign-ins a minute per IP: wait a minute between runs."""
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
    return (b["accessToken"], b["user"]) if s == 200 else (None, b)


PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin, au = login("admin", "Admin@12345")
check("admin login", admin)

s, units = call("GET", "/api/units", admin)
names = sorted(u["name"] for u in units if u["isActive"])
check("GET /api/units returns the three active units", s == 200 and names == sorted(["الكور", "الفني", "التقني"]), (s, names))
s, _ = call("GET", "/api/departments", admin)
check("old /api/departments is gone", s == 404, s)
unit = {u["name"]: u["id"] for u in units if u["isActive"]}

s, roles = call("GET", "/api/roles", admin)
codes = {r["code"]: r for r in roles}
check("roles = the core roles (the general manager's is hidden)", set(codes) >= {"SuperAdmin", "CenterManager", "UnitManager", "TechnicalUser", "NormalUser"}
      and "GeneralManager" not in codes
      and not {"SystemsSpecialist", "FieldTechnician", "DepartmentManager"} & set(codes), list(codes))
check("fixed flags", codes["CenterManager"]["isFixed"] and codes["NormalUser"]["isFixed"]
      and not codes["UnitManager"]["isFixed"] and not codes["TechnicalUser"]["isFixed"], {k: v.get("isFixed") for k, v in codes.items()})


s, orgs = call("GET", "/api/organizations/all", admin)
ORG = orgs[0]["id"]


def mk(name, role, unit_name=None, org=None):
    body = {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"U {name}", "phoneNumber": None,
            "password": PW, "role": role, "unitId": unit.get(unit_name) if unit_name else None, "organizationId": org, "location": None}
    s, b = call("POST", "/api/admin/users", admin, body)
    check(f"create {role}", s in (200, 201) and "userType" not in b, (s, b))
    return b


# The general manager is one account the system creates (Development: gm / Gm@12345) and hides from everyone else.
GM_PW = "Gm@12345"
gm = {"userName": "gm"}
cm = mk("cm", "CenterManager")
um = mk("um", "UnitManager", "الفني")
uu = mk("uu", "TechnicalUser", "الفني")
uu2 = mk("uu2", "TechnicalUser", "التقني")
ben = mk("ben", "NormalUser", org=ORG)


def bad(label, role, unit_name, org, field):
    body = {"userName": f"bad{len(res)}_{sfx}", "email": f"bad{len(res)}_{sfx}@t.local", "fullName": "x", "phoneNumber": None,
            "password": PW, "role": role, "unitId": unit.get(unit_name) if unit_name else None, "organizationId": org, "location": None}
    s, b = call("POST", "/api/admin/users", admin, body)
    check(label, s == 400 and field in (b.get("errors") or {}), (s, b))


bad("staff with an organization is refused", "TechnicalUser", "الفني", ORG, "organizationId")
bad("beneficiary without organization is refused", "NormalUser", None, None, "organizationId")
bad("beneficiary with a unit is refused", "NormalUser", "الكور", ORG, "unitId")
bad("unit manager without unit is refused", "UnitManager", None, None, "unitId")
bad("technical user without unit is refused", "TechnicalUser", None, None, "unitId")

T = {}
for k, u in {"gm": gm, "cm": cm, "um": um, "uu": uu, "uu2": uu2, "ben": ben}.items():
    T[k], prof = login(u["userName"], GM_PW if k == "gm" else PW)
    T[k + "_p"] = prof
check("profiles carry unit, no userType", T["uu_p"]["unit"]["name"] == "الفني" and "userType" not in T["uu_p"], T["uu_p"])
check("beneficiary profile carries organization, no unit", T["ben_p"]["organization"] and not T["ben_p"]["unit"], T["ben_p"])

gp = set(T["gm_p"]["access"]["permissions"])
check("GM: every permission, all data", T["gm_p"]["access"]["isSuperAdmin"] and T["gm_p"]["access"]["dataScope"] == "All"
      and {"Users.View", "Tickets.Work", "Settings.Manage"} <= gp, sorted(gp))
check("GM data scope All", T["gm_p"]["access"]["dataScope"] == "All")
cp = set(T["cm_p"]["access"]["permissions"])
check("CM: everything but users/roles/permissions", not any(p.startswith(("Users.", "Roles.", "Permissions.")) for p in cp)
      and {"Tickets.Work", "Units.Manage", "Settings.Manage", "Registrations.Approve"} <= cp, sorted(cp))
bp = set(T["ben_p"]["access"]["permissions"])
check("beneficiary: MyTickets + the problem board (Kb.View)", bp == {"MyTickets.Create", "MyTickets.View", "Kb.View"} and T["ben_p"]["access"]["portalOnly"], bp)
check("unit scopes", T["um_p"]["access"]["dataScope"] == "Unit" and T["uu_p"]["access"]["dataScope"] == "Unit")

# GM: absolute authority
s, _ = call("GET", "/api/admin/users", T["gm"]); check("GM sees users", s == 200, s)
s, _ = call("GET", "/api/tickets", T["gm"]); check("GM sees tickets", s == 200, s)
s, _ = call("GET", "/api/admin/permissions/matrix", T["gm"]); check("GM sees permission matrix", s == 200, s)
s, _ = call("POST", "/api/admin/users", T["gm"], {"userName": f"x_{sfx}", "email": f"x_{sfx}@t.local", "fullName": "x", "phoneNumber": None, "password": PW, "role": "NormalUser", "unitId": None, "organizationId": None, "location": None})
check("GM may create users (no permission refusal)", s != 403, s)
s, _ = call("PUT", f"/api/units/{unit['الكور']}", T["gm"], {"name": "الكور", "parentId": None, "isSpecialist": True, "location": None, "isActive": True})
check("GM edits units", s == 200, s)

# CM: no users
s, _ = call("GET", "/api/admin/users", T["cm"]); check("CM cannot list users", s == 403, s)
s, _ = call("GET", "/api/admin/roles", T["cm"]); check("CM cannot see roles", s == 403, s)
s, _ = call("GET", "/api/directory/agents", T["cm"]); check("CM uses pickers", s == 200, s)

# Fixed roles cannot be customized
s, b = call("PUT", f"/api/admin/roles/{codes['CenterManager']['id']}/permissions", admin, {"permissions": ["Tickets.View"]})
check("admin cannot change CenterManager permissions", s == 403 and b.get("code") == "fixed_role", (s, b))
s, b = call("PUT", f"/api/admin/users/{cm['id']}/permissions", admin, {"overrides": [{"code": "Users.View", "effect": "Grant"}], "dataScopeOverride": None})
check("no per-user grants on CenterManager", s == 403 and b.get("code") == "fixed_role", (s, b))
s, b = call("PUT", f"/api/admin/users/{ben['id']}/permissions", admin, {"overrides": [{"code": "Kb.View", "effect": "Grant"}], "dataScopeOverride": None})
check("no per-user grants on beneficiary", s == 403, (s, b))

# Unit roles are customizable by the system admin
s, b = call("PUT", f"/api/admin/users/{uu['id']}/permissions", admin, {"overrides": [{"code": "FieldVisits.Perform", "effect": "Grant", "reason": "فني"}], "dataScopeOverride": None})
check("grant FieldVisits.Perform to unit user", s == 200, (s, b))
_, me = call("GET", "/api/auth/me", T["uu"])
check("unit user now performs visits", "FieldVisits.Perform" in me["access"]["permissions"])
s, r = call("GET", f"/api/admin/roles/{codes['TechnicalUser']['id']}", admin)
perms = r["permissions"]
s, b = call("PUT", f"/api/admin/roles/{codes['TechnicalUser']['id']}/permissions", admin, {"permissions": perms + ["Reports.Dashboard"]})
check("admin customizes TechnicalUser role", s == 200 and "Reports.Dashboard" in b["permissions"], (s, b))
call("PUT", f"/api/admin/roles/{codes['TechnicalUser']['id']}/permissions", admin, {"permissions": perms})

# Beneficiary flow + unit scope
s, t = call("POST", "/api/me/tickets", T["ben"], {"description": "الطابعة في الطابق الثاني لا تطبع منذ الصباح", "title": None, "affectedItem": None,
                                                   "location": None, "contactPhone": None, "categoryId": None, "errorCode": None,
                                                   "firstSeenAt": None, "isRecurring": False, "whatChanged": None})
check("beneficiary opens ticket", s in (200, 201), (s, t))
s, _ = call("GET", "/api/kb", T["ben"]); check("beneficiary reads the problem board", s == 200, s)
s, _ = call("GET", "/api/kb/manage", T["ben"]); check("beneficiary can't manage the KB", s == 403, s)
s, _ = call("GET", "/api/tickets", T["ben"]); check("beneficiary has no staff board", s == 403, s)
s, mine = call("GET", "/api/me/tickets", T["ben"]); check("beneficiary follows own ticket", s == 200 and mine["totalCount"] >= 1, s)
tid = t["id"]
s, _ = call("GET", f"/api/tickets/{tid}", T["uu2"]); check("unit user sees new unrouted ticket (shared queue)", s == 200, s)
s, _ = call("POST", f"/api/tickets/{tid}/assign", T["cm"], {"assigneeId": None, "unitId": unit["الفني"], "note": None})
check("CM routes ticket to الفني", s in (200, 204), s)
s, _ = call("GET", f"/api/tickets/{tid}", T["uu"]); check("الفني user sees routed ticket", s == 200, s)
s, _ = call("GET", f"/api/tickets/{tid}", T["uu2"]); check("التقني user no longer sees it", s == 404, s)
call("POST", f"/api/tickets/{tid}/take", T["uu"])
s, b = call("POST", f"/api/tickets/{tid}/escalate", T["uu"], {"reasonId": call("GET", "/api/escalation-reasons", T["uu"])[1][0]["id"],
                                                               "stepsTried": "إعادة تشغيل", "toUserId": None, "toUnitId": unit["التقني"], "reasonNote": None})
check("escalate to unit (toUnitId)", s in (200, 201), (s, b))

# Unit manager sees only own unit's users
s, b = call("GET", "/api/admin/users?PageSize=200", T["um"])
check("unit manager lists only الفني users", s == 200 and b["items"] and all(u.get("unitName") == "الفني" or u["id"] == um["id"] for u in b["items"]), (s, [u.get("unitName") for u in b.get("items", [])][:10]))

print(f"\n{sum(res)}/{len(res)} passed")
