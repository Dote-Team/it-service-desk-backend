"""Resolution-time extension (تمديد وقت الحل) on ServiceDesk_Tests (API on 5299): once per ticket, up to 4 hours, reason
required, applied at once, center + unit managers told, internal only, late tickets stay late, separate report category.
Moves one ticket's deadline into the past directly in ServiceDesk_Tests to test the late case.
Usage: python tools/sla_extension_test.py"""
import json, subprocess, sys, time, uuid, urllib.request, urllib.error
from datetime import datetime, timedelta, timezone

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
res = []


def check(name, cond, info=""):
    res.append(bool(cond))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"  -> {str(info)[:400]}"))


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
    assert s == 200, (u, s, b)
    return b["accessToken"]


def iso(s):
    return datetime.fromisoformat(s.replace("Z", "+00:00"))


PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
gm = login("gm", "Gm@12345")
_, units = call("GET", "/api/units", admin)
U = {u["name"]: u["id"] for u in units if u["isActive"]}
_, orgs = call("GET", "/api/organizations/all", admin)
ids = {}


def mk(name, role, unit=None, org=None):
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"تمديد {name} {sfx}",
                                                   "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                   "organizationId": org, "location": None})
    assert s in (200, 201), (name, s, b)
    ids[name] = b["id"]
    return login(f"{name}_{sfx}", PW)


tt = mk("tt", "TechnicalUser", "التقني")
tt2 = mk("tt2", "TechnicalUser", "التقني")
umt = mk("umt", "UnitManager", "التقني")
umk = mk("umk", "UnitManager", "الكور")
cm = mk("cm", "CenterManager", "الكور")
ben = mk("ben", "NormalUser", org=orgs[0]["id"])
start = (datetime.now(timezone.utc) - timedelta(minutes=1)).strftime("%Y-%m-%dT%H:%M:%SZ")
end = (datetime.now(timezone.utc) + timedelta(hours=2)).strftime("%Y-%m-%dT%H:%M:%SZ")


def ticket(text):
    s, t = call("POST", "/api/me/tickets", ben, {"description": f"{text} {sfx}"})
    assert s == 201, t
    s, _ = call("POST", f"/api/tickets/{t['id']}/take", tt)
    assert s == 204, s
    return t["id"]


def detail(tid):
    return call("GET", f"/api/tickets/{tid}", admin)[1]


def notified(tok, tid):
    _, n = call("GET", "/api/notifications?pageSize=50", tok)
    return [x for x in n["items"] if x.get("ticketId") == tid and x["type"] == "SlaExtended"]


_, before = call("GET", f"/api/reports/kpis?from={start}&to={end}", admin)

# ---- 1. Extending within time
print("— تمديد ضمن الوقت —")
a = ticket("الشبكة بطيئة جداً في القسم")
due0 = iso(detail(a)["sla"]["resolutionDueAt"])
check("someone who doesn't work the ticket can't extend it", call("POST", f"/api/tickets/{a}/extend", tt2, {"minutes": 30, "reason": "أحتاج وقتاً إضافياً للفحص"})[0] == 403)
check("more than 4 hours is refused", call("POST", f"/api/tickets/{a}/extend", tt, {"minutes": 241, "reason": "أحتاج وقتاً إضافياً للفحص"})[0] == 400)
check("the reason is mandatory", call("POST", f"/api/tickets/{a}/extend", tt, {"minutes": 30, "reason": ""})[0] == 400)
check("a vague reason is refused (10 letters at least)", call("POST", f"/api/tickets/{a}/extend", tt, {"minutes": 30, "reason": "وقت"})[0] == 400)
s, b = call("POST", f"/api/tickets/{a}/extend", tt, {"minutes": 60, "reason": "بانتظار وصول كابل بديل من المخزن"})
check("the technician extends by an hour", s == 204, (s, b))
d = detail(a)
due1 = iso(d["sla"]["resolutionDueAt"])
check("the deadline moves by exactly 60 minutes, no approval needed", abs((due1 - due0).total_seconds() - 3600) < 2, (due0, due1))
e = d.get("extension") or {}
check("the ticket shows the extension: who, how long, why", e.get("technician", {}).get("id") == ids["tt"] and e.get("minutes") == 60
      and "كابل" in e.get("reason", "") and e.get("wasLate") is False, e)
check("…with the time used before extending", isinstance(e.get("elapsedMinutes"), int) and e["elapsedMinutes"] >= 0, e)
check("not counted as late", d["sla"]["resolutionBreached"] is False)
s, b = call("POST", f"/api/tickets/{a}/extend", tt, {"minutes": 30, "reason": "أحتاج وقتاً إضافياً مرة أخرى"})
check("only once per ticket", s == 409 and b.get("code") == "already_extended", (s, b))

check("the center manager is told", len(notified(cm, a)) == 1, notified(cm, a))
n = notified(umt, a)
check("the unit manager (التقني) is told", len(n) == 1, n)
check("…with the technician's name, the duration and the reason", n and "تمديد" in n[0]["message"] and "كابل" in n[0]["message"], n)
check("another unit's manager (الكور) isn't", not notified(umk, a))
check("the requester isn't told", not notified(ben, a))
_, mine = call("GET", f"/api/me/tickets/{a}", ben)
check("…and never sees it in his ticket", "مُدّد" not in json.dumps(mine, ensure_ascii=False) and "كابل" not in json.dumps(mine, ensure_ascii=False))

# A new level keeps the extension inside the deadline.
_, pr = call("GET", "/api/priorities", admin)
other = next(p for p in pr if p["id"] != d["priority"]["id"])
call("POST", f"/api/tickets/{a}/classify", umt, {"priorityId": other["id"], "note": "تغيير المستوى"})
d2 = detail(a)
created = iso(d2["createdAt"])
check("a level change keeps the extension (15 + 60 minutes)", abs((iso(d2["sla"]["resolutionDueAt"]) - created).total_seconds() - 75 * 60) < 5,
      (d2["createdAt"], d2["sla"]["resolutionDueAt"]))

# ---- 2. Extending after the time ran out
print("— تمديد بعد التجاوز —")
b_ = ticket("الخادم لا يستجيب")
subprocess.run(["sqlcmd", "-S", r".\SQLEXPRESS", "-d", "ServiceDesk_Tests", "-E", "-I", "-b", "-Q",
                f"UPDATE tickets SET resolution_due_at = DATEADD(MINUTE, -5, SYSUTCDATETIME()) WHERE id = '{b_}'"], check=True, capture_output=True)
s, bb = call("POST", f"/api/tickets/{b_}/extend", tt, {"minutes": 120, "reason": "تحتاج إعادة تثبيت النظام بالكامل"})
check("extending after the deadline is allowed", s == 204, (s, bb))
d = detail(b_)
check("…the deadline moves on", iso(d["sla"]["resolutionDueAt"]) > datetime.now(timezone.utc))
check("…but the ticket stays late", d["sla"]["resolutionBreached"] is True and d["extension"]["wasLate"] is True, (d["sla"], d["extension"]))

# ---- 3. Resolved tickets and the report
print("— التقارير —")
c = ticket("الطابعة لا تطبع")
check("a solved ticket can't be extended", call("POST", f"/api/tickets/{c}/resolve", tt, {"resolutionSummary": "أعيد تشغيل الطابعة"})[0] == 204
      and call("POST", f"/api/tickets/{c}/extend", tt, {"minutes": 30, "reason": "أحتاج وقتاً إضافياً للفحص"})[0] == 422)
call("POST", f"/api/tickets/{a}/resolve", tt, {"resolutionSummary": "رُكّب الكابل البديل"})
call("POST", f"/api/tickets/{b_}/resolve", tt, {"resolutionSummary": "أعيد تثبيت النظام"})
_, after = call("GET", f"/api/reports/kpis?from={start}&to={end}", admin)
db_, da = before["sla"], after["sla"]
check("report: +1 within the set time", da["onTime"] - db_["onTime"] >= 1, (db_, da))
check("report: +1 within the extended time (its own category)", da["withinExtension"] - db_["withinExtension"] == 1, (db_, da))
check("report: +1 late (extended after the deadline)", da["late"] - db_["late"] >= 1, (db_, da))
comp = next(k for k in after["kpis"] if k["code"] == "sla_compliance")
check("compliance doesn't count the extended ticket as on time", comp["sample"] >= 3, comp)

# ---- 4. The extensions page
print("— صفحة التمديدات —")
s, lst = call("GET", f"/api/sla-extensions?From={start}", cm)
mine_rows = {x["ticket"]["id"]: x for x in lst} if s == 200 else {}
check("the center manager sees both extensions", a in mine_rows and b_ in mine_rows, s)
check("…outcome: solved within the extended time", mine_rows.get(a, {}).get("outcome") == "ResolvedWithinExtension", mine_rows.get(a))
check("…outcome: solved late", mine_rows.get(b_, {}).get("outcome") == "ResolvedLate", mine_rows.get(b_))
check("…with the shift, the time used and both deadlines", all(k in mine_rows.get(a, {}) for k in ("shiftName", "elapsedMinutes", "previousDueAt", "newDueAt")))
s, lst = call("GET", f"/api/sla-extensions?From={start}", umt)
check("the التقني unit manager sees his unit's", s == 200 and a in {x["ticket"]["id"] for x in lst}, s)
s, lst = call("GET", f"/api/sla-extensions?From={start}", umk)
check("the الكور unit manager doesn't see التقني's", s == 200 and a not in {x["ticket"]["id"] for x in lst}, s)
check("the general manager sees them (view only)", call("GET", f"/api/sla-extensions?From={start}", gm)[0] == 200)
check("a technician can't open the page", call("GET", "/api/sla-extensions", tt)[0] == 403)
s, sm = call("GET", f"/api/sla-extensions/summary?From={start}", cm)
row = next((x for x in sm if x["technician"]["id"] == ids["tt"]), None) if s == 200 else None
check("summary per technician: count, minutes, late", row and row["count"] == 2 and row["totalMinutes"] == 180 and row["late"] == 1, row)

print(f"\n{sum(res)}/{len(res)} passed")
