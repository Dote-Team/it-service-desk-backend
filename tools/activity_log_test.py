"""Activity log (سجل النشاط) on ServiceDesk_Tests (API on 5299): every user operation recorded with who / what / record /
result; failures and refused calls too; secrets never stored; polling not logged; visibility rules; CSV export.
Usage: python tools/activity_log_test.py"""
import json, sys, time, uuid, urllib.request, urllib.error

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
res = []


def check(name, cond, info=""):
    res.append(bool(cond))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"  -> {str(info)[:400]}"))


def call(m, p, tok=None, body=None, raw=False):
    r = urllib.request.Request(BASE + p, data=json.dumps(body).encode() if body is not None else None, method=m)
    r.add_header("Content-Type", "application/json")
    r.add_header("User-Agent", "activity-test/1.0")
    if tok:
        r.add_header("Authorization", "Bearer " + tok)
    try:
        with urllib.request.urlopen(r) as x:
            d = x.read()
            if raw:
                return x.status, d, dict(x.headers)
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


PW = "Passw0rd!x"
SECRET = "Sup3r-Secret-" + uuid.uuid4().hex[:6]
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
gm = login("gm", "Gm@12345")
_, units = call("GET", "/api/units", admin)
U = {u["name"]: u["id"] for u in units if u["isActive"]}
_, orgs = call("GET", "/api/organizations/all", admin)
ids = {}


def mk(name, role, unit=None, org=None):
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"نشاط {name} {sfx}",
                                                   "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                   "organizationId": org, "location": None})
    assert s in (200, 201), (name, s, b)
    ids[name] = b["id"]
    return login(f"{name}_{sfx}", PW)


tt = mk("tt", "TechnicalUser", "التقني")
cm = mk("cm", "CenterManager", "الكور")
ben = mk("ben", "NormalUser", org=orgs[0]["id"])

# ---- What people do
s, t = call("POST", "/api/me/tickets", ben, {"description": f"الحاسوب يعيد التشغيل وحده {sfx}"})
tid = t["id"]
call("POST", f"/api/tickets/{tid}/take", tt)
call("POST", f"/api/tickets/{tid}/updates", tt, {"body": "فحص مبدئي", "visibleToRequester": True})
for _ in range(3):
    call("GET", f"/api/tickets/{tid}", tt)                      # the same view, three times
call("POST", f"/api/tickets/{tid}/extend", tt, {"minutes": 30, "reason": "قصير"})       # refused: reason too short
call("GET", "/api/admin/users", tt)                                  # refused: no permission
for _ in range(5):
    call("GET", "/api/notifications/unread-count", tt)              # polling
call("POST", "/api/auth/login", body={"login": f"tt_{sfx}", "password": SECRET})        # wrong password
s, _ = call("POST", "/api/auth/change-password", tt, {"currentPassword": PW, "newPassword": SECRET + "Aa1!"})
call("POST", "/api/auth/login", body={"login": "gm", "password": "Gm@12345"})
time.sleep(3)  # the background writer stores in batches


def find(tok, **q):
    qs = "&".join(f"{k}={urllib.request.quote(str(v))}" for k, v in q.items())
    s, b = call("GET", f"/api/admin/activity-logs?PageSize=100&{qs}", tok)
    return s, (b["items"] if s == 200 else b)


s, rows = find(admin, EntityId=tid)
by_action = {}
for r in rows:
    by_action.setdefault(r["action"], []).append(r)
created = by_action.get("MyTickets.Create", [])
check("submitting a ticket is logged (who, what, which ticket)", created and created[0]["userId"] == ids["ben"] and created[0]["isWrite"]
      and "تقديم بلاغ" in created[0]["description"] and created[0]["succeeded"], created or rows[:3])
take = by_action.get("Tickets.Take", [])
check("taking it is logged, with the ticket number in the description", take and take[0]["userId"] == ids["tt"]
      and "#" in take[0]["description"] and take[0]["fullName"], take)
check("the technician's update is logged", by_action.get("Tickets.AddUpdate"))
check("opening the ticket three times in a row is logged once", len(by_action.get("Tickets.Get", [])) == 1, by_action.get("Tickets.Get"))
ext = by_action.get("Tickets.Extend", [])
check("a refused operation is logged as failed with its reason", ext and not ext[0]["succeeded"] and ext[0]["statusCode"] == 400
      and ext[0]["errorCode"] == "validation", ext)

s, rows = find(admin, UserId=ids["tt"])
acts = [r["action"] for r in rows]
denied = [r for r in rows if r["action"] == "Users.Get"]
check("a call without permission is logged (403)", denied and denied[0]["statusCode"] == 403 and not denied[0]["succeeded"], denied)
check("polling (unread count) is not logged", "Notifications.UnreadCount" not in acts, acts)
check("each row has the IP and the role", rows and all(r["ipAddress"] for r in rows) and any(r["role"] for r in rows))
logins = [r for r in rows if r["action"] == "Auth.Login"]
check("sign-ins are logged against the account, failed ones too", any(r["succeeded"] for r in logins) and any(not r["succeeded"] for r in logins),
      [(r["succeeded"], r["errorCode"]) for r in logins])
pw = [r for r in rows if r["action"] == "Auth.ChangePassword"]
check("changing the password is logged", pw and pw[0]["succeeded"], pw)

# ---- Secrets never stored
s, d = call("GET", f"/api/admin/activity-logs/{pw[0]['id']}", admin) if pw else (0, {})
check("detail: path, browser and trace id", s == 200 and d["path"].endswith("/change-password") and d["userAgent"] == "activity-test/1.0" and d["traceId"], d)
check("…the password fields are redacted", d.get("requestBody") and "***" in d["requestBody"] and SECRET not in d["requestBody"] and PW not in d["requestBody"], d.get("requestBody"))
failed_login = next((r for r in logins if not r["succeeded"]), None)
s, d = call("GET", f"/api/admin/activity-logs/{failed_login['id']}", admin) if failed_login else (0, {})
check("a failed sign-in keeps the account name, never the password", s == 200 and f"tt_{sfx}" in (d.get("requestBody") or "")
      and SECRET not in (d.get("requestBody") or ""), d.get("requestBody"))

# ---- Who sees what
tt = login(f"tt_{sfx}", SECRET + "Aa1!")  # his old session ended when he changed the password
check("a technician can't open the activity log", call("GET", "/api/admin/activity-logs", tt)[0] == 403)
s, rows = find(cm, EntityId=tid)
check("the center manager sees ticket activity", s == 200 and any(r["action"] == "Tickets.Take" for r in rows), s)
s, rows = find(cm, Category="Auth")
check("…but not sign-ins / account operations (users & roles only)", s == 200 and rows == [], rows[:2])
s, gm_me = call("GET", "/api/auth/me", gm)
s, rows = find(admin, UserId=gm_me["id"])
check("the general manager's activity is hidden from the admin", s == 200 and rows == [], rows[:2])
s, rows = find(gm, UserId=gm_me["id"])
check("…and visible to himself", s == 200 and any(r["action"] == "Auth.Login" for r in rows), rows[:2])

# ---- Export
s, data, headers = call("GET", f"/api/admin/activity-logs/export.csv?EntityId={tid}", admin, raw=True)
text = data.decode("utf-8-sig") if s == 200 else ""
check("CSV export (Excel-ready UTF-8 with BOM)", s == 200 and data.startswith(b"\xef\xbb\xbf") and "text/csv" in headers.get("Content-Type", ""), headers)
check("…with the operations of the ticket", "استلام تذكرة" in text and "تقديم بلاغ" in text, text[:300])

print(f"\n{sum(res)}/{len(res)} passed")
