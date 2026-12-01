"""المدير العام on ServiceDesk_Tests (API on 5299): absolute, fixed permissions; the account and the role shown to nobody
else; his name reads «الإدارة» wherever something he did has to show.
Usage: python tools/gm_hidden_test.py"""
import json, sys, time, uuid, urllib.request, urllib.error

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
LABEL = "الإدارة"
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


PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
gm = login("gm", "Gm@12345")
_, me = call("GET", "/api/auth/me", gm)
GM_ID, GM_NAME = me["id"], me["fullName"]
_, units = call("GET", "/api/units", admin)
U = {u["name"]: u["id"] for u in units if u["isActive"]}
_, orgs = call("GET", "/api/organizations/all", admin)
ids = {}


def mk(name, role, unit=None, org=None, tok=admin):
    s, b = call("POST", "/api/admin/users", tok, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"مخفي {name} {sfx}",
                                                 "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                 "organizationId": org, "location": None})
    assert s in (200, 201), (name, s, b)
    ids[name] = b["id"]
    return login(f"{name}_{sfx}", PW)


def dump(x):
    return json.dumps(x, ensure_ascii=False)


# ---- Absolute and fixed
acc = me.get("access") or {}
check("the general manager holds every permission (full system authority)", acc.get("isSuperAdmin") is True, acc)
s, perms = call("GET", "/api/admin/permissions", gm)
all_codes = {p["code"] for m in perms for p in m["permissions"]}
check("…every permission of the catalog is effective", all_codes <= set(acc.get("permissions") or []), all_codes - set(acc.get("permissions") or []))
tt = mk("tt", "TechnicalUser", "التقني", tok=gm)
check("he can act: creates a user", ids.get("tt"))
s, _ = call("POST", f"/api/admin/users/{ids['tt']}/disable", gm)
s2, _ = call("POST", f"/api/admin/users/{ids['tt']}/enable", gm)
check("…disables and enables an account", s in (200, 204) and s2 in (200, 204), (s, s2))
tt = login(f"tt_{sfx}", PW)
cm = mk("cm", "CenterManager", "الكور")
ben = mk("ben", "NormalUser", org=orgs[0]["id"])

# ---- His role: shown to nobody, can't be changed
s, roles = call("GET", "/api/admin/roles", admin)
check("the role list never shows his role", s == 200 and all(r["code"] != "GeneralManager" for r in roles), [r["code"] for r in roles])
s, roles = call("GET", "/api/roles", admin)
check("…nor the roles lookup", s == 200 and all(r["code"] != "GeneralManager" for r in roles), dump(roles)[:200])
s, mx = call("GET", "/api/admin/permissions/matrix", admin)
check("…nor the permission matrix", s == 200 and all(r["code"] != "GeneralManager" for r in mx["roles"]))
s, b = call("PUT", f"/api/admin/users/{ids['cm']}", admin, {"userName": f"cm_{sfx}", "email": f"cm_{sfx}@t.local", "fullName": "x",
                                                         "phoneNumber": None, "role": "GeneralManager", "unitId": None,
                                                         "organizationId": None, "location": None, "status": "Active"})
check("nobody can give his role", s in (400, 403, 404, 409), (s, b))

# ---- His account: shown to nobody
s, users = call("GET", f"/api/admin/users?PageSize=100&Search={urllib.request.quote(GM_NAME)}", admin)
check("the users list never shows him (search by name)", s == 200 and all(u["id"] != GM_ID for u in users["items"]), users)
s, users = call("GET", "/api/admin/users?PageSize=100&Search=gm", admin)
check("…(search by account)", s == 200 and all(u["id"] != GM_ID for u in users["items"]))
s, users = call("GET", "/api/admin/users?PageSize=100", gm)
check("…not even in his own list", s == 200 and all(u["id"] != GM_ID for u in users["items"]))
for path, label in [(f"/api/admin/users/{GM_ID}", "profile"), (f"/api/admin/users/{GM_ID}/permissions", "permissions")]:
    check(f"the admin can't open his {label} (404)", call("GET", path, admin)[0] == 404)
check("…can't reset his password", call("POST", f"/api/admin/users/{GM_ID}/reset-password", admin, {"newPassword": "Xx12345678!a"})[0] == 404)
check("…can't disable him", call("POST", f"/api/admin/users/{GM_ID}/disable", admin)[0] == 404)
check("…can't restrict him", call("PUT", f"/api/admin/users/{GM_ID}/permissions", admin,
                                  {"overrides": [{"code": "Tickets.View", "effect": "Deny"}], "dataScopeOverride": None})[0] == 404)
for path in ["/api/directory/agents?PageSize=100", "/api/directory/requesters?PageSize=100", "/api/requesters?PageSize=100",
             f"/api/directory/agents?PageSize=100&Search={urllib.request.quote(GM_NAME)}"]:
    s, b = call("GET", path, admin)
    check(f"not in {path.split('?')[0]}", s == 200 and GM_ID not in dump(b), s)

# ---- What he does shows as «الإدارة»
s, t = call("POST", "/api/me/tickets", ben, {"description": f"الطابعة لا تطبع إطلاقاً {sfx}"})
tid = t["id"]
call("POST", f"/api/tickets/{tid}/take", tt)
s, _ = call("POST", f"/api/tickets/{tid}/updates", gm, {"body": "متابعة من الإدارة العليا", "visibleToRequester": True})
check("he works a ticket (adds an update)", s in (200, 201, 204), s)
s, _ = call("POST", f"/api/tickets/{tid}/extend", gm, {"minutes": 30, "reason": "يحتاج قطعة غيار من المخزن"})
check("…extends its time", s in (200, 204), s)
time.sleep(1)

for who, tok in [("admin", admin), ("center manager", cm), ("technician", tt)]:
    s, d = call("GET", f"/api/tickets/{tid}", tok)
    text = dump(d)
    check(f"{who}: the ticket never shows his name or role", s == 200 and GM_NAME not in text and "المدير العام" not in text, s)
    mine = [u for u in d["updates"] if u["author"] and u["author"]["id"] == GM_ID]
    check(f"{who}: …his update reads «الإدارة»", mine and all(u["author"]["fullName"] == LABEL for u in mine), [u["author"] for u in d["updates"]])
check("…the extension reads «الإدارة»", d.get("extension") and d["extension"]["technician"]["fullName"] == LABEL, d.get("extension"))
s, d = call("GET", f"/api/me/tickets/{tid}", ben)
check("the requester sees «الإدارة», never his name", s == 200 and GM_NAME not in dump(d) and any(u["authorLabel"] == LABEL for u in d["updates"]),
      [u["authorLabel"] for u in d.get("updates", [])])
s, d = call("GET", f"/api/tickets/{tid}", gm)
check("he sees his own name", s == 200 and any(u["author"] and u["author"]["fullName"] == GM_NAME for u in d["updates"]))
s, lst = call("GET", "/api/sla-extensions", cm)
check("extensions list: «الإدارة»", s == 200 and GM_NAME not in dump(lst) and any(e["technician"]["fullName"] == LABEL for e in lst))
s, sm = call("GET", "/api/sla-extensions/summary", cm)
check("extensions summary: «الإدارة»", s == 200 and GM_NAME not in dump(sm))
s, n = call("GET", "/api/notifications?PageSize=50", cm)
check("notifications about him read «الإدارة»", s == 200 and GM_NAME not in dump(n) and LABEL in dump(n), dump(n)[:300])

# He takes a ticket himself.
s, t2 = call("POST", "/api/me/tickets", ben, {"description": f"الشبكة مقطوعة في الطابق الثاني {sfx}"})
s, _ = call("POST", f"/api/tickets/{t2['id']}/take", gm)
check("he takes a ticket", s in (200, 204), s)
s, board = call("GET", f"/api/tickets?PageSize=100&Search={sfx}", admin)
row = next((r for r in board["items"] if r["id"] == t2["id"]), None)
check("board: the owner reads «الإدارة»", row and row["owner"]["fullName"] == LABEL and GM_NAME not in dump(board), row)
s, board = call("GET", f"/api/tickets?PageSize=100&Search={urllib.request.quote(GM_NAME)}", admin)
check("board: searching his name finds nothing of his", s == 200 and all(r["id"] != t2["id"] for r in board["items"]))
s, d = call("GET", f"/api/me/tickets/{t2['id']}", ben)
check("requester: «الإدارة» handles it", s == 200 and GM_NAME not in dump(d) and "المدير العام" not in dump(d), dump(d)[:300])
s, live = call("GET", "/api/dashboard/live", admin)
check("dashboard: never his name", s == 200 and GM_NAME not in dump(live), s)

# ---- Logs
time.sleep(3)
s, rows = call("GET", f"/api/admin/activity-logs?PageSize=100&EntityId={tid}", admin)
check("activity log: none of his operations shows to the admin", s == 200 and all(r["userId"] != GM_ID for r in rows["items"]))
s, rows = call("GET", f"/api/admin/activity-logs?PageSize=100&EntityId={tid}", gm)
check("…he sees his own", s == 200 and any(r["userId"] == GM_ID for r in rows["items"]))
s, a = call("GET", f"/api/audit?PageSize=100&EntityId={tid}", admin)
check("audit: none of his rows to the admin", s in (200, 404) and GM_ID not in dump(a) or s != 200, s)

# ---- Above the system admins: he manages the protected admin
s, admins = call("GET", "/api/admin/users?PageSize=100&Role=SuperAdmin", gm)
prot = next((u for u in admins["items"] if u.get("isProtected")), None)
check("he can open the protected system admin", prot and call("GET", f"/api/admin/users/{prot['id']}/permissions", gm)[0] == 200, prot)

print(f"\n{sum(res)}/{len(res)} passed")
