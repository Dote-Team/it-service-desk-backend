"""لوحة المشاكل الشائعة (Stack Overflow style knowledge base) end to end. Run ONLY against an API on the disposable
ServiceDesk_Tests database (port 5299, tools\\test-api.cmd).
Usage: python tools/kb_board_test.py"""
import json, sys, uuid, urllib.parse, urllib.request, urllib.error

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
    return b["accessToken"] if s == 200 else None


q = lambda s: urllib.parse.quote(s)
PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
_, orgs = call("GET", "/api/organizations/all", admin)
_, units = call("GET", "/api/units", admin)


def user(name, role, unit=None):
    s, u = call("POST", "/api/admin/users", admin, {
        "userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"KB {name}", "phoneNumber": None,
        "password": PW, "role": role, "unitId": unit, "organizationId": None if unit else orgs[0]["id"], "location": None})
    assert s in (200, 201), (s, u)
    return login(u["userName"], PW)


ben = user("ben", "NormalUser")
ben2 = user("ben2", "NormalUser")
tech = user("tech", "TechnicalUser", units[0]["id"])

def article(aid, tok=ben):
    return call("GET", f"/api/kb/{aid}", tok)[1]

s, _ = call("GET", "/api/kb/popular", ben)
check("a beneficiary can browse the problem board (Kb.View)", s == 200, s)

_, issues = call("GET", "/api/common-issues", admin)
issue = issues[0]
s, a = call("POST", "/api/kb", admin, {"title": f"مشكلة اللوحة {sfx}", "body": f"الحل المعتمد {sfx}: أعد تشغيل الجهاز.",
                                        "categoryId": None, "sourceTicketId": None, "commonIssueId": issue["id"]})
check("an article is linked to a common issue", s == 201 and a["commonIssue"] and a["commonIssue"]["id"] == issue["id"], (s, a))
s, draft = call("POST", "/api/me/tickets", ben, {"description": "تجربة على مسودة", "kbArticleId": a["id"]})
check("a ticket can't be opened from an unpublished article", s == 400, (s, draft))
call("POST", f"/api/kb/{a['id']}/approve", admin)
before = article(a["id"])["occurrenceCount"]

s, t = call("POST", "/api/me/tickets", ben, {"description": "جربت الحل وما زبط", "kbArticleId": a["id"]})
check("a beneficiary opens a ticket from the article", s in (200, 201), (s, t))
_, d = call("GET", f"/api/tickets/{t['id']}", admin)
check("the ticket takes the article's common issue (title)", d["title"] == issue["title"], d["title"])
check("the ticket is counted as an occurrence", article(a["id"])["occurrenceCount"] == before + 1, article(a["id"])["occurrenceCount"])
call("POST", "/api/me/tickets", ben2, {"description": "نفس المشكلة من المشاكل الشائعة", "commonIssueId": issue["id"]})
check("a ticket with the article's common issue counts too", article(a["id"])["occurrenceCount"] == before + 2, article(a["id"])["occurrenceCount"])
s, v = call("POST", f"/api/kb/{a['id']}/vote", ben, {"helpful": True})
check("'حلّ مشكلتي' counts as an occurrence and a helpful vote",
      s == 200 and v["helpfulCount"] == 1 and v["occurrenceCount"] == before + 3, (s, v))

s, _ = call("POST", f"/api/kb/{a['id']}/solutions", ben, {"body": "حل من مستفيد"})
check("a beneficiary can't add solutions", s == 403, s)
s, sol = call("POST", f"/api/kb/{a['id']}/solutions", tech, {"body": f"حل آخر {sfx}: افصل الكيبل وأعده."})
check("the support team adds another solution", s == 201 and sol["authorIsStaff"] and sol["score"] == 0, (s, sol))
s, _ = call("POST", f"/api/kb/solutions/{sol['id']}/vote", tech, {"up": True})
check("a writer can't vote on their own solution", s in (400, 409, 422), s)
_, sv = call("POST", f"/api/kb/solutions/{sol['id']}/vote", ben, {"up": True})
check("upvote", sv["score"] == 1 and sv["myVote"] is True, sv)
_, sv = call("POST", f"/api/kb/solutions/{sol['id']}/vote", ben, {"up": False})
check("changing the vote moves it (no double count)", sv["score"] == -1 and sv["upCount"] == 0 and sv["downCount"] == 1, sv)
_, sv = call("POST", f"/api/kb/solutions/{sol['id']}/vote", ben, {"up": None})
check("withdrawing the vote", sv["score"] == 0 and sv["myVote"] is None, sv)
call("POST", f"/api/kb/solutions/{sol['id']}/vote", ben2, {"up": True})

s, c1 = call("POST", f"/api/kb/{a['id']}/comments", ben, {"body": "نفعني بعد إعادة التشغيل مرتين"})
check("a beneficiary comments on the article", s == 201 and c1["solutionId"] is None and not c1["authorIsStaff"] and c1["canDelete"], (s, c1))
s, c2 = call("POST", f"/api/kb/{a['id']}/comments", ben2, {"body": "الكيبل كان السبب", "solutionId": sol["id"]})
check("a comment on a solution", s == 201 and c2["solutionId"] == sol["id"], (s, c2))
s, _ = call("POST", f"/api/kb/{a['id']}/comments", ben2, {"body": "  "})
check("an empty comment is rejected", s == 400, s)

_, disc = call("GET", f"/api/kb/{a['id']}/discussion", ben2)
check("the discussion lists the solution and both comments", len(disc["solutions"]) == 1 and len(disc["comments"]) == 2, disc)
check("a beneficiary may not add solutions (flag)", disc["canAddSolution"] is False, disc["canAddSolution"])
check("only the writer (or a moderator) may delete", [c["canDelete"] for c in disc["comments"]] == [False, True], disc["comments"])
d2 = article(a["id"])
check("list counters follow (1 solution, 2 comments)", d2["solutionCount"] == 1 and d2["commentCount"] == 2, d2)

s, _ = call("DELETE", f"/api/kb/comments/{c1['id']}", ben2)
check("someone else can't delete a comment", s == 403, s)
s, _ = call("DELETE", f"/api/kb/comments/{c1['id']}", ben)
check("the writer deletes their comment", s == 204 and article(a["id"])["commentCount"] == 1, s)
_, notes = call("GET", "/api/notifications?PageSize=50", admin)
items = notes["items"] if isinstance(notes, dict) else notes
check("the article's author is told about the new solution", any("حل جديد" in n["message"] and sfx in n["message"] or "حل جديد" in n["message"] for n in items), items[:3])
s, _ = call("DELETE", f"/api/kb/solutions/{sol['id']}", ben)
check("a beneficiary can't delete a solution", s == 403, s)
s, _ = call("DELETE", f"/api/kb/solutions/{sol['id']}", admin)
_, disc = call("GET", f"/api/kb/{a['id']}/discussion", ben)
check("the moderator deletes a solution with its comments", s == 204 and disc["solutions"] == [] and disc["comments"] == [], (s, disc))

# A fresh article with nothing on it ranks below the one people met and voted on.
_, fresh = call("POST", "/api/kb", admin, {"title": f"مقالة جديدة بلا تفاعل {sfx}", "body": "نص", "categoryId": None, "sourceTicketId": None})
call("POST", f"/api/kb/{fresh['id']}/approve", admin)
for sort in ("Popular", "Frequent", "TopRated"):
    _, page = call("GET", f"/api/kb?Sort={sort}&PageSize=100", ben)
    ids = [i["id"] for i in page["items"]]
    check(f"sort={sort}: the common problem comes before the new one", a["id"] in ids and fresh["id"] in ids and ids.index(a["id"]) < ids.index(fresh["id"]), sort)
_, page = call("GET", "/api/kb?Sort=Newest&PageSize=100", ben)
ids = [i["id"] for i in page["items"]]
check("sort=Newest: the newest first", ids.index(fresh["id"]) < ids.index(a["id"]))
item = next(i for i in page["items"] if i["id"] == a["id"])
check("list items carry the board counters", all(k in item for k in ("occurrenceCount", "solutionCount", "commentCount", "notHelpfulCount", "commonIssue")), item)

# Anti-flood.
# (ben2's earlier comment went with the deleted solution: 10 allowed, the 11th refused.)
codes = [call("POST", f"/api/kb/{a['id']}/comments", ben2, {"body": f"تعليق {i}"})[0] for i in range(11)]
check("the comment flood limit refuses the 11th comment in 10 minutes", codes.count(201) == 10 and codes[-1] != 201, codes)

print(f"\n{sum(res)}/{len(res)} passed")
sys.exit(0 if all(res) else 1)
