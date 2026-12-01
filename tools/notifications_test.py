"""Notifications end to end on ServiceDesk_Tests (API on 5299): the beneficiary hears of every step of their ticket from
submission to closing and rating; the staff hear of what concerns them (routing, notes on untaken tickets, resolution by
someone else, status changes, ratings, shifts, accounts); the inbox filters by type and unread.
Usage: python tools/notifications_test.py"""
import json, sys, time, uuid, urllib.request, urllib.error
from datetime import date

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
res = []


def check(name, cond, info=""):
    res.append(bool(cond))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"  -> {str(info)[:500]}"))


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
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"إشعار {name} {sfx}",
                                                   "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                   "organizationId": org, "location": None})
    assert s in (200, 201), (name, s, b)
    ids[name] = b["id"]
    return login(f"{name}_{sfx}", PW)


def inbox(tok, ticket=None, **q):
    qs = "&".join(f"{k}={v}" for k, v in q.items())
    s, b = call("GET", f"/api/notifications?pageSize=100&{qs}", tok)
    assert s == 200, (s, b)
    return [n for n in b["items"] if ticket is None or n["ticketId"] == ticket]


def got(tok, ticket, text, type_=None):
    return [n for n in inbox(tok, ticket) if text in n["message"] and (type_ is None or n["type"] == type_)]


tt = mk("tt", "TechnicalUser", "التقني")     # intake technician
tt2 = mk("tt2", "TechnicalUser", "التقني")
tk = mk("tk", "TechnicalUser", "الكور")
ben = mk("ben", "NormalUser", org=orgs[0]["id"])

# ---- Accounts
check("a new account gets a welcome", any(n["type"] == "AccountUpdated" for n in inbox(ben)), inbox(ben))
call("POST", f"/api/admin/users/{ids['tt2']}/reset-password", admin, {"newPassword": PW + "2"})
tt2 = login(f"tt2_{sfx}", PW + "2")
check("a password reset by the admin is told to the account", any("كلمة مرور" in n["message"] for n in inbox(tt2, type="AccountUpdated")))

# ---- 1. Submission: the receipt
s, t = call("POST", "/api/me/tickets", ben, {"description": f"الماسح الضوئي لا يعمل نهائياً {sfx}"})
tid, num = t["id"], t["ticketNumber"]
r = got(ben, tid, "استُلم بلاغك", "TicketCreated")
check("1. submitting: the beneficiary gets a receipt with the number", r and f"#{num}" in r[0]["message"], inbox(ben, tid))

# ---- 2. A note before anyone takes it reaches the intake team
call("POST", f"/api/me/tickets/{tid}/notes", ben, {"body": "الجهاز في الغرفة 12"})
check("2. a note on an untaken ticket reaches the team", got(tt, tid, "أضاف المستفيد ملاحظة"), inbox(tt, tid))

# ---- 3. Taken
call("POST", f"/api/tickets/{tid}/take", tt)
check("3. taken: the beneficiary hears work started", got(ben, tid, "بدأت معالجة"))

# ---- 4. Routed to another unit
s, _ = call("POST", f"/api/tickets/{tid}/assign", tt, {"assigneeId": None, "unitId": U["الكور"], "note": "يحتاج الكور"})
check("4. routed: the beneficiary is told where it went", s in (200, 204) and got(ben, tid, "حُوّل التنفيذ إلى"), (s, inbox(ben, tid)))
check("…the receiving team is told", got(tk, tid, "حُوّلت إلى فريقكم"))
call("POST", f"/api/tickets/{tid}/take", tk)
check("…the owner hears who picked it up", got(tt, tid, "تنفيذ التذكرة"))

# ---- 5. Reply, resolve by the assignee (the owner is told)
call("POST", f"/api/tickets/{tid}/updates", tk, {"body": "تم استبدال الكابل", "visibleToRequester": True})
check("5. a reply reaches the beneficiary", got(ben, tid, "رد جديد"))
s, _ = call("POST", f"/api/tickets/{tid}/resolve", tk, {"resolutionSummary": "استُبدل كابل الماسح"})
check("…resolved: the beneficiary is asked to confirm", s in (200, 204) and got(ben, tid, "تم حل بلاغك", "AwaitingConfirmation"), s)
check("…the owner hears someone else resolved it", got(tt, tid, "وهي بانتظار تأكيد المستفيد"))

# ---- 6. Reopened by the beneficiary
call("POST", f"/api/me/tickets/{tid}/reject", ben, {"reason": "ما زال لا يعمل"})
check("6. reopened: the beneficiary gets a receipt", got(ben, tid, "أُعيد فتح بلاغك"))
check("…the workers are told", got(tk, tid, "أعاد المستفيد فتح"))

# ---- 7. Resolved again, confirmed, rated
call("POST", f"/api/tickets/{tid}/resolve", tk, {"resolutionSummary": "استُبدل الماسح بجهاز جديد"})
s, _ = call("POST", f"/api/me/tickets/{tid}/confirm", ben, {})
check("7. confirmed: the beneficiary is thanked and invited to rate", s in (200, 204) and got(ben, tid, "قيّم الخدمة", "TicketClosed"), s)
s, _ = call("POST", f"/api/me/tickets/{tid}/rating", ben, {"score": 5, "comment": "ممتاز"})
check("…rated: the beneficiary is thanked", s in (200, 204) and got(ben, tid, "شكراً لتقييمك", "TicketRated"), s)
check("…the technicians see the rating", got(tk, tid, "5/5", "TicketRated") and got(tt, tid, "5/5", "TicketRated"))

# ---- 8. The beneficiary's full story, in order
story = [n["message"] for n in reversed(inbox(ben, tid))]
check("8. the beneficiary's ticket story has every step",
      len(story) >= 8 and story[0].startswith("استُلم بلاغك"), "\n".join(story))
print("   " + "\n   ".join(story))

# ---- 9. Status change and level change by an overseer reach the workers
s, t2 = call("POST", "/api/me/tickets", ben, {"description": f"البريد لا يستقبل الرسائل {sfx}"})
call("POST", f"/api/tickets/{t2['id']}/take", tt)
call("POST", f"/api/tickets/{t2['id']}/status", admin, {"statusCode": "PendingRequester", "note": "ننتظر رقم الهاتف"})
check("9. a status change by someone else reaches the technician", got(tt, t2["id"], "غيّر"), inbox(tt, t2["id"]))
_, prios = call("GET", "/api/priorities", admin)
for _ in range(3):  # the background AI may set the level meanwhile: read it again and pick another one
    _, d = call("GET", f"/api/tickets/{t2['id']}", admin)
    other = next(p for p in prios if p["id"] != d["priority"]["id"])
    call("POST", f"/api/tickets/{t2['id']}/classify", admin, {"priorityId": other["id"], "categoryId": None})
    if got(tt, t2["id"], "تغيّر مستوى التذكرة"):
        break
    time.sleep(1)
check("…a level change reaches the technician", got(tt, t2["id"], "تغيّر مستوى التذكرة"))
call("POST", f"/api/tickets/{t2['id']}/status", admin, {"statusCode": "Cancelled", "note": "مكرر"})
check("…cancelled: the beneficiary is told (closing type)", any(n["type"] == "TicketClosed" for n in inbox(ben, t2["id"])), inbox(ben, t2["id"]))

# ---- 10. Shifts
_, shifts = call("GET", "/api/shifts", admin)
day = date.today().isoformat()
s, _ = call("PUT", "/api/shifts/schedule", admin, {"workDate": day, "shiftId": shifts[0]["id"], "members": [{"userId": ids["tt2"], "isStandby": True}]})
check("10. added to a shift: told", s == 200 and any("أُضفت إلى الوردية" in n["message"] for n in inbox(tt2, type="ShiftAssigned")), s)
s, _ = call("PUT", "/api/shifts/schedule", admin, {"workDate": day, "shiftId": shifts[0]["id"], "members": []})
check("…removed: told", any("أُزلت من الوردية" in n["message"] for n in inbox(tt2, type="ShiftAssigned")))

# ---- 11. Inbox filters
only = inbox(ben, type="TicketClosed")
check("11. the inbox filters by type", only and all(n["type"] == "TicketClosed" for n in only), only[:2])
call("POST", "/api/notifications/read-all", ben)
check("…and by unread", inbox(ben, unreadOnly="true") == [])

print(f"\n{sum(res)}/{len(res)} passed")
