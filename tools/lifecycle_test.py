"""The ticket lifecycle end to end (ServiceDesk_Tests, API on 5299), as the people involved live it:
the beneficiary submits -> التقني receives (intake) -> takes -> asks the requester -> routes to الفني -> الفني takes and
resolves -> the requester rejects -> resolved again -> confirmed + rated -> closed. Plus escalation, field visit, duplicate,
cancel, on-behalf, attachments and the transitions that must be refused. Usage: python tools/lifecycle_test.py"""
import json, sys, time, uuid, urllib.request, urllib.error
from datetime import datetime, timedelta, timezone

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
res = []


def check(name, cond, info=""):
    res.append(bool(cond))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"  -> {str(info)[:400]}"))


def call(m, p, tok=None, body=None, raw=None, ctype="application/json"):
    data = raw if raw is not None else (json.dumps(body).encode() if body is not None else None)
    r = urllib.request.Request(BASE + p, data=data, method=m)
    r.add_header("Content-Type", ctype)
    if tok:
        r.add_header("Authorization", "Bearer " + tok)
    try:
        with urllib.request.urlopen(r) as x:
            d = x.read()
            try:
                return x.status, (json.loads(d) if d else None)
            except Exception:
                return x.status, d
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


PNG = bytes.fromhex("89504E470D0A1A0A0000000D49484452000000010000000108060000001F15C4890000000D4944415478DA63F8FFFF3F0005FE02FEA7D6A4C50000000049454E44AE426082")


def upload(path, tok, name="screen.png", content=PNG, note="لقطة الشاشة"):
    bnd = "----x" + uuid.uuid4().hex
    body = (f"--{bnd}\r\nContent-Disposition: form-data; name=\"note\"\r\n\r\n{note}\r\n"
            f"--{bnd}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: image/png\r\n\r\n").encode() \
        + content + f"\r\n--{bnd}--\r\n".encode()
    return call("POST", path, tok, raw=body, ctype=f"multipart/form-data; boundary={bnd}")


PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
_, units = call("GET", "/api/units", admin)
U = {u["name"]: u["id"] for u in units if u["isActive"]}
_, orgs = call("GET", "/api/organizations/all", admin)
ids, names = {}, {}


def mk(name, role, unit=None, org=None):
    full = f"اختبار {name} {sfx}"
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": full,
                                                   "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                   "organizationId": org, "location": None})
    assert s in (200, 201), (name, s, b)
    ids[name], names[name] = b["id"], full
    return login(f"{name}_{sfx}", PW)


tt = mk("tt", "TechnicalUser", "التقني")      # receives at intake
tf = mk("tf", "TechnicalUser", "الفني")       # technical support
tk = mk("tk", "TechnicalUser", "الكور")       # core
umt = mk("umt", "UnitManager", "التقني")
cm = mk("cm", "CenterManager", "الكور")
ben = mk("ben", "NormalUser", org=orgs[0]["id"])
oth = mk("oth", "NormalUser", org=orgs[0]["id"])


def detail(tid, tok=admin):
    return call("GET", f"/api/tickets/{tid}", tok)[1]


def mine(tid, tok=ben):
    return call("GET", f"/api/me/tickets/{tid}", tok)[1]


def notes_of(tok):
    _, n = call("GET", "/api/notifications?pageSize=50", tok)
    return [x for x in n["items"]]


def notified(tok, tid, text=None):
    return any(x.get("ticketId") == tid and (text is None or text in x["message"]) for x in notes_of(tok))


# ============ 1. The main scenario ============
print("\n— السيناريو الرئيسي —")
_, issues = call("GET", "/api/common-issues", ben)
issue = issues[0] if isinstance(issues, list) else issues["items"][0]
_, before = call("GET", "/api/me/tickets/summary", ben)
s, created = call("POST", "/api/me/tickets", ben, {"description": f"الإنترنت مقطوع والنظام متوقف في القسم بالكامل منذ الصباح {sfx}", "location": "الطابق الثاني",
                                                   "contactPhone": "07700000000", "commonIssueId": issue["id"]})
check("1. the beneficiary submits a ticket (common issue chosen)", s == 201, (s, created))
tid = created["id"]
d = detail(tid)
check("   status New, number given", d["status"]["code"] == "New" and d["ticketNumber"], d["status"])
check("   lands in التقني (intake), nobody owns it yet", d["assignedUnit"]["id"] == U["التقني"] and d["owner"] is None and d["assignee"] is None)
check("   the common issue travels with it (solution for the technician)", d.get("commonIssue") and d["commonIssue"]["id"] == issue["id"])
check("   location and phone kept", d["location"] == "الطابق الثاني" and d["contactPhone"] == "07700000000")
check("   SLA deadlines set", d["sla"] is not None, d.get("sla"))
for _ in range(15):
    lv = detail(tid)
    if any(u["type"] == "PriorityChange" for u in lv["updates"]) or lv["priority"]["code"] != d["priority"]["code"]:
        break
    time.sleep(1)
check("   the AI model sets the level from an urgent description (recorded in the log)", any(u["type"] == "PriorityChange" for u in lv["updates"]), [u["type"] for u in lv["updates"]])
m = mine(tid)
check("   the requester sees it in his tickets", m["status"]["isClosed"] is False and m["ticketNumber"] == d["ticketNumber"])
_, after = call("GET", "/api/me/tickets/summary", ben)
check("   his summary counts it as open", after["open"] == before["open"] + 1 and after["all"] == before["all"] + 1, (before, after))
check("   الفني doesn't see it yet", call("GET", f"/api/tickets/{tid}", tf)[0] == 404)

s, _ = call("POST", f"/api/tickets/{tid}/take", tt)
check("2. التقني technician takes it", s == 204, s)
d = detail(tid)
check("   InProgress, owner = assignee = him, response time recorded",
      d["status"]["code"] == "InProgress" and d["owner"]["id"] == ids["tt"] and d["assignee"]["id"] == ids["tt"] and d["firstRespondedAt"])
check("   a second technician can't take it again", call("POST", f"/api/tickets/{tid}/take", umt)[0] in (409,), call("POST", f"/api/tickets/{tid}/take", umt))
check("   the requester is told processing started", notified(ben, tid, "بدأت معالجة"))

check("3. public update", call("POST", f"/api/tickets/{tid}/updates", tt, {"body": "نفحص الراوتر الخاص بمكتبك.", "visibleToRequester": True})[0] == 204)
check("   internal note", call("POST", f"/api/tickets/{tid}/updates", tt, {"body": "ملاحظة داخلية سرية", "visibleToRequester": False})[0] == 204)
m = mine(tid)
bodies = [u["body"] or "" for u in m["updates"]]
check("   the requester sees the public update", any("نفحص الراوتر" in b for b in bodies))
check("   …but not the internal note", not any("داخلية سرية" in b for b in bodies))
check("   …and never the technician's name", not any(names["tt"] in (u["authorLabel"] or "") for u in m["updates"]) and names["tt"] not in (m["ownerTitle"] or ""),
      [u["authorLabel"] for u in m["updates"]])

s, _ = call("POST", f"/api/tickets/{tid}/status", tt, {"statusCode": "PendingRequester", "note": "هل الضوء الأحمر يظهر على الجهاز؟"})
check("4. waiting on the requester", s == 204 and detail(tid)["status"]["code"] == "PendingRequester", s)
check("   requester replies", call("POST", f"/api/me/tickets/{tid}/notes", ben, {"body": "نعم الضوء أحمر"})[0] == 204)
check("   the reply puts it back InProgress and tells the technician",
      detail(tid)["status"]["code"] == "InProgress" and notified(tt, tid, "ملاحظة"))
check("   the requester attaches a screenshot", upload(f"/api/me/tickets/{tid}/attachments", ben)[0] in (200, 201))
att = detail(tid)["attachments"]
check("   the technician downloads it", att and call("GET", f"/api/tickets/{tid}/attachments/{att[0]['id']}", tt)[0] == 200, att)
check("   a fake image is refused", upload(f"/api/me/tickets/{tid}/attachments", ben, content=b"MZ not an image")[0] == 400)
check("   another beneficiary can't download it", call("GET", f"/api/me/tickets/{tid}/attachments/{att[0]['id']}", oth)[0] == 404)

s, b = call("POST", f"/api/tickets/{tid}/assign", tt, {"assigneeId": None, "unitId": U["الفني"], "note": "يحتاج دعم فني"})
check("5. التقني routes it to الفني", s == 204, (s, b))
d = detail(tid)
check("   Transferred to الفني, التقني keeps ownership, no executor yet",
      d["status"]["code"] == "Transferred" and d["assignedUnit"]["id"] == U["الفني"] and d["owner"]["id"] == ids["tt"] and d["assignee"] is None, d["status"])
check("   الفني technician is notified", notified(tf, tid, "فريقكم"))
check("   الكور technician still can't take it", call("POST", f"/api/tickets/{tid}/take", tk)[0] == 404)
s, _ = call("POST", f"/api/tickets/{tid}/take", tf)
check("   الفني technician takes the execution", s == 204, s)
d = detail(tid)
check("   InProgress, executor الفني, owner still التقني", d["status"]["code"] == "InProgress" and d["assignee"]["id"] == ids["tf"] and d["owner"]["id"] == ids["tt"])
check("   the owner is told who picked it up", notified(tt, tid, "استلم"))

check("6. the requester can't confirm before a solution", call("POST", f"/api/me/tickets/{tid}/confirm", ben, {})[0] == 409)
check("   nor close it by status", call("POST", f"/api/tickets/{tid}/status", tf, {"statusCode": "Closed"})[0] in (400, 422))
s, _ = call("POST", f"/api/tickets/{tid}/resolve", tf, {"resolutionSummary": "أعيد تشغيل الراوتر وتغيير الكابل."})
check("   الفني resolves it", s == 204, s)
d = detail(tid)
check("   AwaitingConfirmation, resolution kept, not closed", d["status"]["code"] == "AwaitingConfirmation" and d["resolvedAt"] and not d["closedAt"])
m = mine(tid)
check("   the requester is asked to confirm", m["canConfirm"] and notified(ben, tid, "هل حُلّت"))

s, _ = call("POST", f"/api/me/tickets/{tid}/reject", ben, {"reason": "ما زال الإنترنت مقطوعاً"})
check("7. the requester rejects: the problem is still there", s == 204, s)
d = detail(tid)
check("   reopened InProgress, reopen counted, resolution cleared", d["status"]["code"] == "InProgress" and d["reopenCount"] == 1 and d["resolutionSummary"] is None)
check("   the workers are told", notified(tf, tid, "أعاد المستفيد فتح") and notified(tt, tid, "أعاد المستفيد فتح"))

call("POST", f"/api/tickets/{tid}/resolve", tf, {"resolutionSummary": "استُبدل الراوتر بجهاز جديد."})
s, _ = call("POST", f"/api/me/tickets/{tid}/confirm", ben, {"score": 5, "comment": "شكراً"})
check("8. resolved again, the requester confirms with a rating", s == 204, s)
d = detail(tid)
check("   Closed, confirmation and closing time recorded", d["status"]["code"] == "Closed" and d["confirmedAt"] and d["closedAt"])
check("   the workers are told", notified(tf, tid, "أكّد المستفيد"))
m = mine(tid)
check("   the requester sees it closed with his rating", m["status"]["isClosed"] and m["myRating"] == 5, (m["status"], m["myRating"]))
check("   he can't rate twice", call("POST", f"/api/me/tickets/{tid}/rating", ben, {"score": 1})[0] == 409)
check("   nor add notes to a closed ticket", call("POST", f"/api/me/tickets/{tid}/notes", ben, {"body": "x"})[0] == 409)
check("   technicians can't update it", call("POST", f"/api/tickets/{tid}/updates", tf, {"body": "x", "visibleToRequester": True})[0] == 409)
check("   nor resolve or reopen it", call("POST", f"/api/tickets/{tid}/resolve", tf, {"resolutionSummary": "x"})[0] in (409, 422, 400)
      and call("POST", f"/api/tickets/{tid}/status", tf, {"statusCode": "InProgress"})[0] in (409, 422, 400))
_, rt = call("GET", "/api/ratings?pageSize=50", admin)
check("   the rating appears in the ratings report", any(r.get("ticketNumber") == d["ticketNumber"] or r.get("ticket", {}).get("id") == tid for r in rt["items"]), rt["items"][:1])
_, after2 = call("GET", "/api/me/tickets/summary", ben)
check("   his summary counts it closed", after2["closed"] == after["closed"] + 1)
types = [u["type"] for u in d["updates"]]
check("   the full trail is recorded", all(t in types for t in ("Assignment", "Comment", "Resolution", "Reopen", "Confirmation")), types)

# ============ 2. Escalation ============
print("\n— التصعيد —")
_, e1 = call("POST", "/api/me/tickets", ben, {"description": f"السيرفر الرئيسي لا يستجيب {sfx}"})
call("POST", f"/api/tickets/{e1['id']}/take", tt)
_, reasons = call("GET", "/api/escalation-reasons", tt)
s, esc = call("POST", f"/api/tickets/{e1['id']}/escalate", tt, {"reasonId": reasons[0]["id"], "stepsTried": "أعدت التشغيل وفحصت الكابلات", "toUnitId": U["الكور"]})
check("escalated to الكور with the steps tried", s in (200, 201), (s, esc))
check("الكور technician sees it and is notified", call("GET", f"/api/tickets/{e1['id']}", tk)[0] == 200 and notified(tk, e1["id"]))
check("taking it accepts the escalation", call("POST", f"/api/tickets/{e1['id']}/take", tk)[0] == 204)
d = detail(e1["id"])
check("escalation counted and accepted", d["escalationCount"] == 1 and d["escalations"][0]["acceptedAt"], (d["escalationCount"], d["escalations"]))

# ============ 3. Field visit ============
print("\n— الزيارة الميدانية —")
_, f1 = call("POST", "/api/me/tickets", ben, {"description": f"الطابعة الشبكية لا تعمل في القاعة {sfx}"})
call("POST", f"/api/tickets/{f1['id']}/take", tt)
_, techs = call("GET", "/api/directory/field-techs?pageSize=50", tt)
fv_tech = next((u for u in techs["items"] if u["id"] == ids["cm"]), techs["items"][0] if techs["items"] else None)
check("someone can perform field visits", fv_tech is not None, techs)
when = (datetime.now(timezone(timedelta(hours=3))) + timedelta(hours=2)).isoformat()  # with an offset, as a client may send it
s, fv = call("POST", f"/api/tickets/{f1['id']}/field-visits", tt, {"technicianId": fv_tech["id"], "scheduledAt": when, "location": "القاعة 3"})
check("a field visit is scheduled", s in (200, 201), (s, fv))
sched = datetime.fromisoformat(fv["scheduledAt"].replace("Z", "+00:00"))
check("the time with an offset is stored as the same instant (UTC)", abs((sched - datetime.fromisoformat(when)).total_seconds()) < 2, (fv["scheduledAt"], when))
check("ticket in FieldVisit, the requester sees the visit", detail(f1["id"])["status"]["code"] == "FieldVisit" and mine(f1["id"])["visit"] is not None)
vtok = cm if fv_tech["id"] == ids["cm"] else admin
for step in ("on-the-way", "start"):
    check(f"visit {step}", call("POST", f"/api/field-visits/{fv['id']}/{step}", vtok)[0] == 200)
s, b = call("POST", f"/api/field-visits/{fv['id']}/complete", vtok, {"report": "بُدّل الحبر وأُعيد ضبط الشبكة", "resolved": True, "resolutionSummary": "تم إصلاح الطابعة ميدانياً"})
check("visit completed and resolved", s == 200, (s, b))
check("the ticket awaits the requester's confirmation", detail(f1["id"])["status"]["code"] == "AwaitingConfirmation")
check("confirm without rating, then rate", call("POST", f"/api/me/tickets/{f1['id']}/confirm", ben, {})[0] == 204
      and call("POST", f"/api/me/tickets/{f1['id']}/rating", ben, {"score": 4})[0] == 204)

# ============ 4. Duplicate & cancel ============
print("\n— التكرار والإلغاء —")
_, x1 = call("POST", "/api/me/tickets", ben, {"description": f"البريد لا يرسل {sfx} أ"})
_, x2 = call("POST", "/api/me/tickets", oth, {"description": f"البريد لا يرسل {sfx} ب"})
call("POST", f"/api/tickets/{x2['id']}/take", tt)
s, _ = call("POST", f"/api/tickets/{x2['id']}/duplicate", tt, {"duplicateOfId": x1["id"], "note": "نفس المشكلة"})
check("marked duplicate of the original", s == 204, s)
d = detail(x2["id"])
check("duplicate cancelled and linked", d["status"]["code"] == "Cancelled" and d["duplicateOf"]["id"] == x1["id"])
check("its requester is told to follow the original", notified(oth, x2["id"], "دُمجت"))
check("linking to itself is refused", call("POST", f"/api/tickets/{x1['id']}/take", tt)[0] == 204
      and call("POST", f"/api/tickets/{x1['id']}/duplicate", tt, {"duplicateOfId": x1["id"]})[0] == 400)
s, b = call("POST", f"/api/tickets/{x1['id']}/status", tt, {"statusCode": "Cancelled", "note": "x"})
check("a technician can't cancel", s == 403, (s, b))
s, b = call("POST", f"/api/tickets/{x1['id']}/status", cm, {"statusCode": "Cancelled", "note": "طلب مكرر خارج النظام"})
check("the center manager cancels", s == 204, (s, b))
check("a cancelled ticket accepts nothing more", call("POST", f"/api/tickets/{x1['id']}/resolve", tt, {"resolutionSummary": "x"})[0] in (409, 422))

# ============ 5. On behalf (phone call) ============
print("\n— التسجيل نيابة عن المستفيد —")
s, ob = call("POST", "/api/tickets", tt, {"requesterId": ids["ben"], "description": f"اتصل المستفيد: الحاسوب لا يقلع {sfx}", "channel": "Phone", "location": "غرفة 12"})
check("a technician opens a ticket for a caller", s in (200, 201), (s, ob))
d = detail(ob["id"])
check("he owns it, InProgress, opened by him, intake unit", d["status"]["code"] == "InProgress" and d["owner"]["id"] == ids["tt"]
      and d["openedBy"]["id"] == ids["tt"] and d["assignedUnit"]["id"] == U["التقني"] and d["channel"] == "Phone", (d["status"], d["channel"]))
check("the beneficiary sees it in his tickets", call("GET", f"/api/me/tickets/{ob['id']}", ben)[0] == 200)

# ============ 6. Level (priority) ============
print("\n— المستوى —")
_, pr = call("GET", "/api/priorities", admin)
# The AI analysis may still be setting the level in the background: wait until it is stable before reading it.
cur, stable = None, 0
for _ in range(20):
    now_level = detail(ob["id"])["priority"]["id"]
    stable = stable + 1 if now_level == cur else 0
    cur = now_level
    if stable >= 3:
        break
    time.sleep(1)
other = next(p for p in pr if p["id"] != cur)
check("the technician can't change the level", call("POST", f"/api/tickets/{ob['id']}/classify", tt, {"priorityId": other["id"]})[0] == 403)
s, _ = call("POST", f"/api/tickets/{ob['id']}/classify", umt, {"priorityId": other["id"], "note": "رفع المستوى"})
check("the unit manager changes it", s == 204 and detail(ob["id"])["priority"]["id"] == other["id"], s)

print(f"\n{sum(res)}/{len(res)} passed")
