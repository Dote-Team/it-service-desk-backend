"""المشاكل الشائعة end to end (14 checks). Run ONLY against an API on the disposable ServiceDesk_Tests database (port 5299).
Usage: python tools/common_issues_test.py"""
import json, sys, uuid, urllib.parse, urllib.request, urllib.error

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


q = lambda s: urllib.parse.quote(s)
PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
_, orgs = call("GET", "/api/organizations/all", admin)
_, units = call("GET", "/api/units", admin)
s, ben = call("POST", "/api/admin/users", admin, {"userName": f"ci_{sfx}", "email": f"ci_{sfx}@t.local", "fullName": "CI beneficiary",
                                                 "phoneNumber": None, "password": PW, "role": "NormalUser", "unitId": None,
                                                 "organizationId": orgs[0]["id"], "location": None})
bt = login(ben["userName"], PW)

s, all_ = call("GET", "/api/common-issues", bt)
switch = [i for i in all_ if i["group"] == "السويتش"]
check("the 14 switch issues are seeded", s == 200 and len(switch) == 14, (s, len(switch)))
check("a beneficiary sees titles, not solutions", all(i["solution"] is None for i in all_), all_[0])
_, a = call("GET", "/api/common-issues", admin)
check("staff see the solution and verification", a[0]["solution"] and a[0]["verification"], a[0])
_, r = call("GET", f"/api/common-issues?Search={q('PoE')}", bt)
check("search by English term (PoE)", len(r) == 1 and "PoE" in r[0]["title"], [i["title"] for i in r])
_, r = call("GET", f"/api/common-issues?Search={q('vlan')}", bt)
check("search is case-insensitive (vlan)", len(r) == 1, [i["title"] for i in r])
_, r = call("GET", f"/api/common-issues?Search={q('مراوح التبريد')}", bt)
check("search by Arabic words", len(r) >= 1 and "مراوح" in r[0]["title"], [i["title"] for i in r])

poe = next(i for i in a if "PoE" in i["title"])
s, t = call("POST", "/api/me/tickets", bt, {"description": "كاميرا الطابق الأول منطفئة", "title": None, "affectedItem": None,
                                           "location": None, "contactPhone": None, "categoryId": None, "errorCode": None,
                                           "firstSeenAt": None, "isRecurring": False, "whatChanged": None, "commonIssueId": poe["id"]})
check("beneficiary opens a ticket from a common issue", s in (200, 201), (s, t))
_, d = call("GET", f"/api/tickets/{t['id']}", admin)
check("ticket takes the issue's title", d["title"] == poe["title"], d["title"])
check("ticket takes the issue's category", d["category"] and d["category"]["id"] == poe["category"]["id"], d["category"])
check("technician sees solution and verification on the ticket", d["commonIssue"] and d["commonIssue"]["solution"] == poe["solution"], d.get("commonIssue"))

s, b = call("POST", "/api/common-issues", bt, {"title": "x", "solution": "y", "verification": None, "group": None, "categoryId": None, "sortOrder": 0, "isActive": True})
check("a beneficiary can't add issues", s == 403, s)
s, n = call("POST", "/api/common-issues", admin, {"title": f"مشكلة اختبار {sfx}", "solution": "حل", "verification": "تحقق",
                                                 "group": "اختبار", "categoryId": None, "sortOrder": 5, "isActive": True})
check("admin adds an issue", s == 201 and n["group"] == "اختبار", (s, n))
s, n2 = call("PUT", f"/api/common-issues/{n['id']}", admin, {"title": n["title"], "solution": "حل", "verification": None,
                                                             "group": "اختبار", "categoryId": None, "sortOrder": 5, "isActive": False})
_, r = call("GET", f"/api/common-issues?Search={q(sfx)}", bt)
check("a switched-off issue disappears from the picker", s == 200 and r == [], (s, r))
s, b = call("POST", "/api/me/tickets", bt, {"description": "x x x x", "title": None, "affectedItem": None, "location": None,
                                           "contactPhone": None, "categoryId": None, "errorCode": None, "firstSeenAt": None,
                                           "isRecurring": False, "whatChanged": None, "commonIssueId": n["id"]})
check("and can't be used for a ticket", s == 400, (s, b))

print(f"\n{sum(res)}/{len(res)} passed")
