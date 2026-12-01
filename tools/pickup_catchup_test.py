"""مخالفات الاستلام: المتابعة المتأخرة وتنبيه "لا أحد ليستلم" (ServiceDesk_Tests ONLY, API on 5299). Sets
Violations.PickupMinutes to 1 and empties the current shift for the run, then restores both. Takes ~5 minutes.
Usage: python tools/pickup_catchup_test.py"""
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
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"C {name} {sfx}",
                                                   "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                   "organizationId": org, "location": None})
    assert s in (200, 201), b
    return b


techs = [mk(f"t{i}", "TechnicalUser", "التقني") for i in (1, 2, 3)]
um = mk("um", "UnitManager", "التقني")
ben = mk("ben", "NormalUser", org=orgs[0]["id"])
T_um, T_ben = login(um["userName"], PW), login(ben["userName"], PW)

_, settings = call("GET", "/api/admin/settings", admin)
old_minutes = next((s["value"] for s in settings if s["key"] == "Violations.PickupMinutes"), "15")
call("PUT", "/api/admin/settings/Violations.PickupMinutes", admin, {"value": "1"})
_, cur = call("GET", "/api/shifts/current", admin)
slot = cur["current"]
old_members = [{"userId": m["user"]["id"] if "user" in m else m["userId"], "isStandby": m.get("isStandby", False)}
               for m in slot.get("members", [])]


def schedule(members):
    return call("PUT", "/api/shifts/schedule", admin, {"workDate": slot["workDate"], "shiftId": slot["shift"]["id"], "members": members})


try:
    s, b = schedule([])
    check("the current shift is emptied (nobody on duty)", s == 200, (s, b))
    s, t = call("POST", "/api/me/tickets", T_ben, {"description": f"الحاسبة لا تعمل {sfx}"})
    tid = t["id"]
    check("a ticket arrives with nobody on duty", s in (200, 201), (s, t))

    print("waiting for the unattended alert (~2 minutes)…")
    time.sleep(140)
    _, notes = call("GET", "/api/notifications?PageSize=100", T_um)
    alerts = [n for n in notes["items"] if n.get("ticketId") == tid and n["message"].startswith("تنبيه استلام:")]
    check("the unit manager is told the ticket waits with nobody on duty", len(alerts) == 1 and "لا يوجد أحد" in alerts[0]["message"],
          [n["message"][:80] for n in notes["items"][:4]])
    _, d = call("GET", f"/api/tickets/{tid}", admin)
    check("the ticket's trail records it", any("نُبّه مسؤول الوحدة" in (u["body"] or "") for u in d["updates"]), [u["body"] for u in d["updates"]][:5])
    _, vs = call("GET", "/api/violations", T_um)
    check("no violation while nobody was on duty", not any(v["ticket"]["id"] == tid for v in vs))

    s, b = schedule([{"userId": x["id"], "isStandby": False} for x in techs])
    check("three technicians come on duty while it still waits", s == 200, (s, b))
    print("waiting for the late watch to run out (~3 minutes)…")
    time.sleep(185)
    _, vs = call("GET", "/api/violations", T_um)
    on_t = {v["user"]["id"] for v in vs if v["ticket"]["id"] == tid}
    check("those who came on duty and left it waiting get the violation", on_t == {x["id"] for x in techs},
          [(v["user"]["fullName"], v["ticket"]["ticketNumber"]) for v in vs if v["ticket"]["id"] == tid])
    _, notes = call("GET", "/api/notifications?PageSize=100", T_um)
    alerts = [n for n in notes["items"] if n.get("ticketId") == tid and n["message"].startswith("تنبيه استلام:")]
    check("the unattended alert was sent only once", len(alerts) == 1, len(alerts))
    viol_msgs = [n for n in notes["items"] if n.get("ticketId") == tid and n["message"].startswith("مخالفة استلام")]
    check("the manager gets the violation report, with the real waiting time", viol_msgs and "دقيقة" in viol_msgs[0]["message"],
          [n["message"][:90] for n in viol_msgs])

    # A ticket taken in time leaves nobody at fault.
    s, t2 = call("POST", "/api/me/tickets", T_ben, {"description": f"الطابعة لا تطبع {sfx}"})
    tok1 = login(techs[0]["userName"], PW)
    s, _ = call("POST", f"/api/tickets/{t2['id']}/take", tok1)
    time.sleep(130)
    _, vs = call("GET", "/api/violations", T_um)
    check("a ticket taken in time gives no violation", not any(v["ticket"]["id"] == t2["id"] for v in vs))
finally:
    schedule(old_members)
    call("PUT", "/api/admin/settings/Violations.PickupMinutes", admin, {"value": old_minutes})

print(f"\n{sum(res)}/{len(res)} passed")
sys.exit(0 if all(res) else 1)
