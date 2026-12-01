"""Intake unit, AI level and pickup violations (ServiceDesk_Tests, API on 5299). Sets Violations.PickupMinutes to 1 for the
run and restores it. Takes ~2 minutes. Usage: python tools/intake_violations_test.py"""
import json, sys, time, uuid, urllib.request, urllib.error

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
_, units = call("GET", "/api/units", admin)
U = {u["name"]: u["id"] for u in units if u["isActive"]}
_, orgs = call("GET", "/api/organizations/all", admin)


def mk(name, role, unit=None, org=None):
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"V {name}",
                                                   "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                   "organizationId": org, "location": None})
    assert s in (200, 201), b
    return b


t1, t2, t3 = mk("t1", "TechnicalUser", "التقني"), mk("t2", "TechnicalUser", "التقني"), mk("t3", "TechnicalUser", "التقني")
um = mk("um", "UnitManager", "التقني")
ben = mk("ben", "NormalUser", org=orgs[0]["id"])
T = {k: login(v["userName"], PW) for k, v in {"t1": t1, "t2": t2, "t3": t3, "um": um, "ben": ben}.items()}

# The rule applies with the default minimum (3 on the shift); the wait is shortened for the test.
_, settings = call("GET", "/api/admin/settings", admin)
old_minutes = next((s["value"] for s in settings if s["key"] == "Violations.PickupMinutes"), "15")
intake = next((s["value"] for s in settings if s["key"] == "Tickets.IntakeUnitId"), "")
check("intake unit setting points at التقني", intake == U["التقني"], intake)
call("PUT", "/api/admin/settings/Violations.PickupMinutes", admin, {"value": "1"})

_, cur = call("GET", "/api/shifts/current", admin)
slot = cur["current"]
s, b = call("PUT", "/api/shifts/schedule", admin, {"workDate": slot["workDate"], "shiftId": slot["shift"]["id"],
                                                   "members": [{"userId": x["id"], "isStandby": False} for x in (t1, t2, t3)]})
check("three technicians on the current shift", s == 200, (s, b))


def new_ticket(text):
    s, t = call("POST", "/api/me/tickets", T["ben"], {"description": text, "location": None, "contactPhone": None, "firstSeenAt": None})
    assert s in (200, 201), t
    return t["id"]


a = new_ticket(f"الطابعة لا تطبع {sfx} أ")
_, d = call("GET", f"/api/tickets/{a}", admin)
check("a new ticket lands in التقني", d["assignedUnit"] and d["assignedUnit"]["id"] == U["التقني"], d.get("assignedUnit"))
s, _ = call("POST", f"/api/tickets/{a}/take", T["t1"])
check("taking a ticket the moment it arrives works (no clash with the AI analysis)", s == 204, s)
b_ = new_ticket(f"البريد لا يفتح {sfx} ب")
s, _ = call("POST", f"/api/tickets/{b_}/take", T["t2"])
check("second technician takes the next one", s == 204, s)
c = new_ticket(f"الشاشة سوداء في المكتب {sfx} ج")      # only t3 is free now

# Routing: التقني sends a ticket on to الفني
s, _ = call("POST", f"/api/tickets/{b_}/assign", T["t2"], {"assigneeId": None, "unitId": U["الفني"], "note": "للدعم الفني"})
check("التقني routes a ticket to الفني", s in (200, 204), s)

# Level: set by the AI, changed by the unit manager only
urgent = new_ticket(f"توقف القسم كامل ولا يعمل أي جهاز {sfx}")
for _ in range(20):
    _, du = call("GET", f"/api/tickets/{urgent}", admin)
    if du["priority"]["code"] in ("P1", "P2"):
        break
    time.sleep(1)
check("the AI model sets the level from the wording", du["priority"]["code"] in ("P1", "P2"), du["priority"])
_, pr = call("GET", "/api/priorities", admin)
_, da = call("GET", f"/api/tickets/{a}", admin)
p4 = next(p for p in pr if p["id"] != da["priority"]["id"])  # any level other than the current one
s, b = call("POST", f"/api/tickets/{a}/classify", T["t1"], {"priorityId": p4["id"], "categoryId": None, "note": None})
check("a technician can't change the level", s == 403 and b.get("code") == "priority_requires_unit_manager", (s, b))
s, b = call("POST", f"/api/tickets/{a}/classify", T["t1"], {"priorityId": None, "categoryId": None, "note": "تصنيف"})
check("but can classify without sending a level", s in (200, 204), (s, b))
s, b = call("POST", f"/api/tickets/{a}/classify", T["t1"], {"priorityId": da["priority"]["id"], "categoryId": None, "note": "تصنيف"})
check("or with the current level unchanged", s in (200, 204), (s, b))
s, b = call("POST", f"/api/tickets/{a}/classify", T["um"], {"priorityId": p4["id"], "categoryId": None, "note": None})
check("the unit manager changes the level", s in (200, 204), (s, b))

print("waiting for the pickup deadline (about 2 minutes)…")
time.sleep(125)
_, vs = call("GET", "/api/violations", T["um"])
on_c = [v for v in vs if v["ticket"]["id"] == c]
check("a violation in the free technician's name for the waiting ticket", len(on_c) == 1 and on_c[0]["user"]["id"] == t3["id"],
      [(v["user"]["fullName"], v["ticket"]["ticketNumber"]) for v in vs][:6])
check("no violation for tickets taken in time", not any(v["ticket"]["id"] in (a, b_) for v in vs))
check("no violation for the busy technicians", not any(v["user"]["id"] in (t1["id"], t2["id"]) for v in on_c))
_, sm = call("GET", "/api/violations/summary", T["um"])
check("summary counts per person", any(x["user"]["id"] == t3["id"] and x["count"] >= 1 for x in sm), sm)
_, notes = call("GET", "/api/notifications", T["um"])
check("the unit manager is notified", any("مخالفة استلام" in n["message"] for n in notes["items"]), [n["message"][:50] for n in notes["items"][:3]])
s, _ = call("GET", "/api/violations", T["t3"])
check("a technician can't see violations", s == 403, s)

call("PUT", "/api/admin/settings/Violations.PickupMinutes", admin, {"value": old_minutes})
print(f"\n{sum(res)}/{len(res)} passed")
