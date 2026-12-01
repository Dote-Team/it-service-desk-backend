"""On ServiceDesk_Tests (API on 5299): التقني takes a ticket it can't solve and routes it to الكور / الفني; the receiving unit
opens it, takes the execution (the owner stays), replies and resolves. Usage: python tools/routing_test.py"""
import json, sys, uuid, urllib.request, urllib.error

sys.stdout.reconfigure(encoding="utf-8")
B = "http://localhost:5299"
res = []


def check(name, cond, info=""):
    res.append(bool(cond))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"  -> {str(info)[:400]}"))


def call(m, p, tok=None, body=None):
    r = urllib.request.Request(B + p, data=json.dumps(body).encode() if body is not None else None, method=m)
    r.add_header("Content-Type", "application/json")
    if tok: r.add_header("Authorization", "Bearer " + tok)
    try:
        with urllib.request.urlopen(r) as x:
            d = x.read(); return x.status, (json.loads(d) if d else None)
    except urllib.error.HTTPError as e:
        d = e.read()
        try: return e.code, json.loads(d)
        except Exception: return e.code, d[:300]


def login(u, p): return call("POST", "/api/auth/login", body={"login": u, "password": p})[1]["accessToken"]


admin = login("admin", "Admin@12345")
sfx = uuid.uuid4().hex[:6]
_, units = call("GET", "/api/units", admin); U = {u["name"]: u["id"] for u in units if u["isActive"]}
_, orgs = call("GET", "/api/organizations/all", admin)
ids, tok = {}, {}
for n, role, unit, org in [("tq", "TechnicalUser", "التقني", None), ("kr", "TechnicalUser", "الكور", None),
                           ("kr2", "TechnicalUser", "الكور", None), ("fn", "TechnicalUser", "الفني", None),
                           ("km", "UnitManager", "الكور", None), ("bn", "NormalUser", None, orgs[0]["id"])]:
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{n}_{sfx}", "email": f"{n}_{sfx}@t.local", "fullName": f"تحويل {n}",
        "phoneNumber": None, "password": "Passw0rd!x", "role": role, "unitId": U.get(unit) if unit else None, "organizationId": org, "location": None})
    ids[n] = b["id"]; tok[n] = login(f"{n}_{sfx}", "Passw0rd!x")


def scenario(title, route_body, worker):
    print(f"\n== {title}")
    _, t = call("POST", "/api/me/tickets", tok["bn"], {"description": f"مشكلة تحتاج وحدة أخرى {uuid.uuid4().hex[:5]}"})
    tid = t["id"]
    check("التقني takes it", call("POST", f"/api/tickets/{tid}/take", tok["tq"])[0] in (200, 204))
    s, b = call("POST", f"/api/tickets/{tid}/assign", tok["tq"], route_body)
    check("التقني routes it", s in (200, 204), (s, b))
    s, d = call("GET", f"/api/tickets/{tid}", tok[worker])
    check(f"the receiving technician opens it (owner stays التقني)", s == 200 and d["owner"]["id"] == ids["tq"], (s, d if s != 200 else d["owner"]))
    _, board = call("GET", "/api/tickets?PageSize=100&View=all", tok[worker])
    check("…it is on his board", any(x["id"] == tid for x in board["items"]))
    s, b = call("POST", f"/api/tickets/{tid}/take", tok[worker])
    check("…he takes the execution", s in (200, 204), (s, b))
    s, b = call("POST", f"/api/tickets/{tid}/updates", tok[worker], {"body": "أعمل عليها", "visibleToRequester": True})
    check("…replies to the requester", s in (200, 204), (s, b))
    s, b = call("POST", f"/api/tickets/{tid}/resolve", tok[worker], {"resolutionSummary": "حُلّت في الوحدة المختصة"})
    check("…resolves it", s in (200, 204), (s, b))
    _, d = call("GET", f"/api/tickets/{tid}", tok["tq"])
    check("the owner (التقني) still follows it", d["status"]["code"] == "AwaitingConfirmation", d.get("status"))
    return tid


scenario("routed to the الكور team", {"assigneeId": None, "unitId": U["الكور"], "note": "خارج اختصاص التقني"}, "kr")
scenario("routed to a الفني technician by name", {"assigneeId": ids["fn"], "unitId": U["الفني"], "note": "يحتاج الفني"}, "fn")

print("\n== another member of the receiving team, and its manager")
_, t = call("POST", "/api/me/tickets", tok["bn"], {"description": f"مشكلة ثالثة {sfx}"})
call("POST", f"/api/tickets/{t['id']}/take", tok["tq"])
call("POST", f"/api/tickets/{t['id']}/assign", tok["tq"], {"assigneeId": None, "unitId": U["الكور"]})
check("every الكور technician sees it", call("GET", f"/api/tickets/{t['id']}", tok["kr2"])[0] == 200)
check("الكور unit manager sees it", call("GET", f"/api/tickets/{t['id']}", tok["km"])[0] == 200)
call("POST", f"/api/tickets/{t['id']}/take", tok["kr"])
s, b = call("POST", f"/api/tickets/{t['id']}/take", tok["kr2"])
check("once one takes it, a second can't (409)", s == 409, (s, b))

print(f"\n{sum(res)}/{len(res)} passed")
