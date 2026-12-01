"""Data scope inside the endpoints (ServiceDesk_Tests, API on 5299): who sees and acts on which tickets, users and
handovers, and requesters for tickets opened on someone's behalf. Usage: python tools/scope_test.py"""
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
    assert s == 200, (u, s, b)
    return b["accessToken"]


PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
_, units = call("GET", "/api/units", admin)
U = {u["name"]: u["id"] for u in units if u["isActive"]}
_, orgs = call("GET", "/api/organizations/all", admin)
ids = {}


def mk(name, role, unit=None, org=None):
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"S {name} {sfx}",
                                                   "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                   "organizationId": org, "location": None})
    assert s in (200, 201), (name, s, b)
    ids[name] = b["id"]
    return login(f"{name}_{sfx}", PW)


tt = mk("tt", "TechnicalUser", "التقني")
tt2 = mk("tt2", "TechnicalUser", "التقني")
tk = mk("tk", "TechnicalUser", "الكور")
tf = mk("tf", "TechnicalUser", "الفني")
umt = mk("umt", "UnitManager", "التقني")
umk = mk("umk", "UnitManager", "الكور")
cm = mk("cm", "CenterManager", "الكور")
b1 = mk("b1", "NormalUser", org=orgs[0]["id"])
b2 = mk("b2", "NormalUser", org=orgs[0]["id"])
gm = login("gm", "Gm@12345")
_, gm_me = call("GET", "/api/auth/me", gm)

# ---- Requesters for tickets opened on someone's behalf
for path in ("/api/directory/requesters",):
    s, b = call("GET", f"{path}?Search={sfx}&PageSize=50", tt)
    found = {u["id"] for u in b["items"]} if s == 200 else set()
    check(f"a technician finds beneficiaries in {path}", ids["b1"] in found and ids["b2"] in found, (s, b))
s, b = call("GET", f"/api/directory/requesters?Search={sfx}&PageSize=50", tt)
check("…but not staff of another unit", ids["tk"] not in {u["id"] for u in b["items"]}, [u["fullName"] for u in b["items"]])
s, t = call("POST", "/api/tickets", tt, {"requesterId": ids["b1"], "description": f"المستفيد اتصل: الطابعة متوقفة {sfx}", "channel": "Phone"})
check("a technician opens a ticket for a beneficiary", s in (200, 201), (s, t))
s, b = call("POST", "/api/tickets", tt, {"requesterId": gm_me["id"], "description": f"نيابة عن حساب مخفي {sfx}", "channel": "Phone"})
check("…never for the hidden general manager account", s == 400, (s, b))
s, b = call("POST", "/api/tickets", tt, {"requesterId": ids["tk"], "description": f"نيابة عن موظف وحدة أخرى {sfx}", "channel": "Phone"})
check("…nor for staff outside the caller's scope", s == 400, (s, b))

# ---- Tickets by unit
s, nt = call("POST", "/api/me/tickets", b1, {"description": f"لا يعمل البريد الإلكتروني عندي {sfx}"})
tid = nt["id"]
check("a new ticket lands in التقني (intake)", call("GET", f"/api/tickets/{tid}", admin)[1]["assignedUnit"]["id"] == U["التقني"])
check("التقني technician sees it", call("GET", f"/api/tickets/{tid}", tt)[0] == 200)
check("الكور technician doesn't (404)", call("GET", f"/api/tickets/{tid}", tk)[0] == 404)
check("الكور technician can't take it (404)", call("POST", f"/api/tickets/{tid}/take", tk)[0] == 404)
s, board = call("GET", "/api/tickets?PageSize=100", tk)
check("…nor find it on his board", tid not in {x["id"] for x in board["items"]})
check("الكور unit manager doesn't see it", call("GET", f"/api/tickets/{tid}", umk)[0] == 404)
check("the center manager sees it", call("GET", f"/api/tickets/{tid}", cm)[0] == 200)
check("the general manager sees it", call("GET", f"/api/tickets/{tid}", gm)[0] == 200)
check("another beneficiary can't open it (404)", call("GET", f"/api/me/tickets/{tid}", b2)[0] == 404)
check("…nor add a note", call("POST", f"/api/me/tickets/{tid}/notes", b2, {"body": "x"})[0] == 404)
check("the requester sees his own", call("GET", f"/api/me/tickets/{tid}", b1)[0] == 200)
check("a beneficiary can't reach the staff ticket view", call("GET", f"/api/tickets/{tid}", b1)[0] == 403)

s, _ = call("POST", f"/api/tickets/{tid}/take", tt)
check("التقني takes it", s == 204, s)
check("a colleague can't change its status (not his)", call("POST", f"/api/tickets/{tid}/status", tt2, {"statusCode": "Pending", "note": "x"})[0] == 403)
s, b = call("POST", f"/api/tickets/{tid}/classify", tt, {"priorityId": None, "categoryId": None, "note": "تصنيف"})
check("the technician classifies without touching the level", s == 204, (s, b))
check("التقني unit manager (overseer) may act on it", call("POST", f"/api/tickets/{tid}/updates", umt, {"body": "متابعة المسؤول", "visibleToRequester": False})[0] == 204)
s, b = call("POST", f"/api/tickets/{tid}/assign", tt, {"assigneeId": None, "unitId": U["الكور"], "note": "للكور"})
check("التقني routes it to الكور", s == 204, (s, b))
check("now الكور technician sees it", call("GET", f"/api/tickets/{tid}", tk)[0] == 200)
check("and takes the execution", call("POST", f"/api/tickets/{tid}/take", tk)[0] == 204)
check("الفني technician still doesn't see it", call("GET", f"/api/tickets/{tid}", tf)[0] == 404)

# ---- Users by unit
check("التقني unit manager sees his technician", call("GET", f"/api/admin/users/{ids['tt']}", umt)[0] == 200)
check("…not a الكور technician (404)", call("GET", f"/api/admin/users/{ids['tk']}", umt)[0] == 404)
s, b = call("GET", f"/api/admin/users?Search={sfx}&PageSize=100", umt)
check("his user list holds only his unit", s == 200 and {u["id"] for u in b["items"]} <= {ids["tt"], ids["tt2"], ids["umt"]}, [u["fullName"] for u in b.get("items", [])])
check("the admin-shaped requester list is for user managers only", call("GET", "/api/requesters", tt)[0] == 403)
check("a unit manager can't edit users", call("PUT", f"/api/admin/users/{ids['tt']}", umt, {})[0] == 403)
check("the center manager can't list users", call("GET", "/api/admin/users", cm)[0] == 403)

# ---- Handovers by unit (no next shift scheduled: any support staff may receive)
s, h = call("POST", "/api/handovers", tf, {"toUserId": ids["tk"], "items": [], "summary": f"تسليم {sfx}"})
if s in (200, 201):
    hid = h["id"]
    check("the receiver (الكور) sees the handover", call("GET", f"/api/handovers/{hid}", tk)[0] == 200)
    check("الفني's own unit… the sender sees it", call("GET", f"/api/handovers/{hid}", tf)[0] == 200)
    check("an التقني technician doesn't (404)", call("GET", f"/api/handovers/{hid}", tt)[0] == 404)
    _, lst = call("GET", "/api/handovers", tt)
    check("…nor in his list", hid not in {x["id"] for x in lst})
    check("the center manager sees it", call("GET", f"/api/handovers/{hid}", cm)[0] == 200)
    check("الكور receiver receives it", call("POST", f"/api/handovers/{hid}/receive", tk)[0] == 200)
    check("التقني unit manager can't approve another unit's handover", call("POST", f"/api/handovers/{hid}/approve", umt)[0] == 404)
    s, b = call("POST", f"/api/handovers/{hid}/approve", umk)
    check("الكور unit manager (receiver's unit) approves it", s == 200, (s, b))
else:
    check("handover submitted for the scope checks", False, (s, h))

print(f"\n{sum(res)}/{len(res)} passed")
