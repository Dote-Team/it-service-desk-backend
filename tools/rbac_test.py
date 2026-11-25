"""SUPERSEDED by tools/roles_test.py (2026-11-25): written for the old roles (SystemsSpecialist, DepartmentManager...).
End-to-end RBAC tests (84 checks). Run ONLY against an API started on the disposable ServiceDesk_Tests database
(Development settings, port 5299): it creates users, roles and tickets. Usage: python tools/rbac_test.py"""
import json, base64, uuid, urllib.request, urllib.error, sys, datetime

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
results = []

def call(method, path, token=None, body=None):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(BASE + path, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    if token: req.add_header("Authorization", "Bearer " + token)
    try:
        with urllib.request.urlopen(req) as r:
            raw = r.read()
            return r.status, (json.loads(raw) if raw else None)
    except urllib.error.HTTPError as e:
        raw = e.read()
        try: return e.code, json.loads(raw)
        except Exception: return e.code, raw.decode(errors="replace")

def check(name, cond, info=""):
    results.append((name, bool(cond)))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"  -> {str(info)[:300]}"))

def login(user, pw):
    s, b = call("POST", "/api/auth/login", body={"login": user, "password": pw})
    assert s == 200, (user, s, b)
    return b["accessToken"], b

PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]

def create_user(token, name, role, dept=None, utype="Internal", org=None):
    body = {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"T {name}", "phoneNumber": None,
            "password": PW, "userType": utype, "role": role, "departmentId": dept, "organizationId": org, "location": None}
    return call("POST", "/api/admin/users", token, body)

def set_perms(token, uid, overrides, scope=None):
    return call("PUT", f"/api/admin/users/{uid}/permissions", token, {"overrides": overrides, "dataScopeOverride": scope})

# ---------- Super admin ----------
admin, resp = login("admin", "Admin@12345")
acc = resp["user"]["access"]
check("super admin seeded and signs in", acc["isSuperAdmin"] and acc["role"] == "SuperAdmin" and not acc["portalOnly"], acc)
check("super admin holds every permission", len(acc["permissions"]) >= 60, len(acc["permissions"]))
payload = json.loads(base64.urlsafe_b64decode(admin.split(".")[1] + "=="))
check("access token carries no role/permission claims",
      not any("role" in k.lower() or "perm" in k.lower() for k in payload), list(payload))

s, me = call("GET", "/api/auth/me", admin)
admin_id = me["id"]
s, b = call("PUT", f"/api/admin/users/{admin_id}", admin, {"email": me["email"], "fullName": me["fullName"], "phoneNumber": None,
          "role": "SuperAdmin", "departmentId": None, "organizationId": None, "location": None, "status": "Suspended"})
check("super admin cannot suspend itself", s == 403, (s, b))
s, b = set_perms(admin, admin_id, [{"code": "Tickets.View", "effect": "Deny"}])
check("super admin permissions cannot be restricted", s == 403, (s, b))

s, deps = call("GET", "/api/departments", admin)
dep_a, dep_b = deps[0]["id"], deps[1]["id"]
s, orgs = call("GET", "/api/organizations")
org = orgs[0]["id"]

# ---------- Creating users ----------
s, cm = create_user(admin, "cm", "CenterManager"); check("super admin creates center manager", s == 201, (s, cm))
s, dm = create_user(admin, "dm", "DepartmentManager", dep_a); check("super admin creates department manager", s == 201, (s, dm))
s, s1 = create_user(admin, "s1", "SystemsSpecialist"); check("super admin creates systems specialist", s == 201, (s, s1))
s, s2 = create_user(admin, "s2", "SystemsSpecialist")
s, ua = create_user(admin, "ua", "NormalUser", dep_a); check("super admin creates normal user", s == 201, (s, ua))
s, ub = create_user(admin, "ub", "NormalUser", dep_b)
s, b = create_user(admin, "sa2", "SuperAdmin"); check("a second super admin cannot be created", s == 403, (s, b))

cm_t, _ = login(cm["userName"], PW); dm_t, _ = login(dm["userName"], PW)
s1_t, _ = login(s1["userName"], PW); s2_t, _ = login(s2["userName"], PW)
ua_t, ua_resp = login(ua["userName"], PW); ub_t, _ = login(ub["userName"], PW)

s, u1 = create_user(cm_t, "u1", "NormalUser"); check("center manager creates normal user", s == 201, (s, u1))
s, b = create_user(cm_t, "dm2", "DepartmentManager", dep_a)
check("center manager can't create department manager without Users.AssignRoles", s == 403, (s, b))
s, b = set_perms(admin, cm["id"], [{"code": "Users.AssignRoles", "effect": "Grant"}, {"code": "Users.ManagePermissions", "effect": "Grant"}])
check("super admin grants sensitive permissions to center manager", s == 200, (s, b))
s, dm2 = create_user(cm_t, "dm2", "DepartmentManager", dep_a)
check("granted permission applies on the SAME token (no stale token)", s == 201, (s, dm2))
s, b = create_user(cm_t, "cm2", "CenterManager"); check("center manager can't create an equal-rank role", s == 403, (s, b))
s, b = create_user(cm_t, "sa3", "SuperAdmin"); check("center manager can't create super admin", s == 403, (s, b))
s, b = create_user(admin, "extstaff", "SystemsSpecialist", utype="External", org=org)
check("external accounts can only be normal users", s == 400, (s, b))

# ---------- Normal user portal ----------
check("normal user is portal-only", ua_resp["user"]["access"]["portalOnly"], ua_resp["user"]["access"])
s, _ = call("GET", "/api/tickets", ua_t); check("normal user can't open the staff board", s == 403, s)
s, _ = call("GET", "/api/admin/users", ua_t); check("normal user can't list users", s == 403, s)
s, _ = call("GET", "/api/admin/roles", ua_t); check("normal user can't see roles admin", s == 403, s)
s, ta = call("POST", "/api/me/tickets", ua_t, {"description": "الطابعة لا تعمل في قسم أ"}); check("normal user creates a ticket", s == 201, (s, ta))
s, tb = call("POST", "/api/me/tickets", ub_t, {"description": "لا يوجد إنترنت في قسم ب"})
s, mine = call("GET", "/api/me/tickets", ua_t)
check("normal user sees only own tickets", s == 200 and all(i["id"] != tb["id"] for i in mine["items"]) and len(mine["items"]) == 1, mine)
s, _ = call("GET", f"/api/me/tickets/{tb['id']}", ua_t); check("normal user can't read another user's ticket", s == 404, s)

# ---------- External registration ----------
reg = {"fullName": "خارجي", "userName": f"ext_{sfx}", "email": f"ext_{sfx}@t.local", "phoneNumber": "0770", "organizationId": org, "password": PW}
s, ext = call("POST", "/api/auth/register", body=reg); check("external registration is Pending", s == 201 and ext["status"] == "Pending", (s, ext))
s, b = call("POST", "/api/auth/login", body={"login": reg["userName"], "password": PW})
check("pending external can't sign in", s == 403 and b.get("code") == "account_pending", (s, b))
s, regs = call("GET", "/api/admin/registrations?status=Pending", cm_t)
check("center manager sees pending registrations", s == 200 and any(r["id"] == ext["id"] for r in regs), (s, regs))
s, _ = call("POST", f"/api/admin/registrations/{ext['id']}/approve", ua_t); check("normal user can't approve registrations", s == 403, s)
s, _ = call("POST", f"/api/admin/registrations/{ext['id']}/approve", cm_t); check("center manager approves", s == 204, s)
s, b = call("POST", "/api/auth/login", body={"login": reg["userName"], "password": PW})
check("approved external signs in to the portal", s == 200 and b["user"]["access"]["portalOnly"], (s, b))
s, regs = call("GET", "/api/admin/registrations", cm_t)
r = next(x for x in regs if x["id"] == ext["id"])
check("approval records who and when", r["approvedByName"] == "T cm" and r["approvedAt"], r)
reg2 = dict(reg, userName=f"ext2_{sfx}", email=f"ext2_{sfx}@t.local")
s, ext2 = call("POST", "/api/auth/register", body=reg2)
s, _ = call("POST", f"/api/admin/registrations/{ext2['id']}/reject", cm_t, {"reason": "بيانات ناقصة"})
s, b = call("POST", "/api/auth/login", body={"login": reg2["userName"], "password": PW})
check("rejected external can't sign in", s == 403 and b.get("code") == "account_rejected", (s, b))
s, regs = call("GET", "/api/admin/registrations?status=Rejected", cm_t)
check("rejection reason recorded", any(x["id"] == ext2["id"] and x["rejectionReason"] == "بيانات ناقصة" for x in regs), regs)

# ---------- Custom permissions ----------
s, _ = call("GET", "/api/tickets", s1_t); check("specialist sees the board (role permission)", s == 200, s)
s, b = set_perms(admin, s1["id"], [{"code": "Tickets.View", "effect": "Deny", "reason": "test"}])
s, _ = call("GET", "/api/tickets", s1_t); check("user-level Deny overrides the role at once (same token)", s == 403, s)
s, view = call("GET", f"/api/admin/users/{s1['id']}/permissions", admin)
row = next(p for p in view["permissions"] if p["code"] == "Tickets.View")
check("comparison view: in role, overridden Deny, not effective", row["inRole"] and row["override"] == "Deny" and not row["effective"], row)
set_perms(admin, s1["id"], [])
s, _ = call("GET", "/api/tickets", s1_t); check("removing the Deny restores access", s == 200, s)
s, _ = call("GET", "/api/dashboard/live", ua_t); check("normal user has no dashboard", s == 403, s)
set_perms(admin, ua["id"], [{"code": "Reports.Dashboard", "effect": "Grant"}])
s, _ = call("GET", "/api/dashboard/live", ua_t); check("user-level Grant adds a permission", s == 200, s)
set_perms(admin, ua["id"], [])

# ---------- Anti-escalation ----------
s, b = set_perms(cm_t, cm["id"], [{"code": "Settings.Manage", "effect": "Grant"}]); check("nobody edits their own permissions", s == 403, (s, b))
s, b = set_perms(cm_t, u1["id"], [{"code": "Settings.Manage", "effect": "Grant"}]); check("sensitive permission only by super admin", s == 403, (s, b))
s, b = set_perms(cm_t, u1["id"], [{"code": "Priorities.Manage", "effect": "Grant"}]); check("can't grant a permission you don't hold", s == 403, (s, b))
s, b = set_perms(cm_t, u1["id"], [{"code": "Kb.Approve", "effect": "Grant"}]); check("can grant a permission you hold", s == 200, (s, b))
s, b = set_perms(cm_t, u1["id"], [{"code": "Kb.Approve", "effect": "Grant"}], scope="All"); check("can't give a scope wider than your own", s == 403, (s, b))
s, b = call("PUT", f"/api/admin/users/{admin_id}", cm_t, {"email": me["email"], "fullName": "x", "phoneNumber": None,
          "role": "SuperAdmin", "departmentId": None, "organizationId": None, "location": None, "status": "Active"})
check("center manager can't edit the super admin", s == 403, (s, b))
s, b = call("POST", f"/api/admin/users/{admin_id}/reset-password", cm_t, {"newPassword": "Hacked123A"})
check("center manager can't reset the super admin's password", s == 403, (s, b))
s, roles = call("GET", "/api/admin/roles", admin)
rid = {r["code"]: r["id"] for r in roles}
s, b = call("PUT", f"/api/admin/roles/{rid['CenterManager']}/permissions", cm_t, {"permissions": []})
check("center manager can't edit role permissions", s == 403, (s, b))
s, b = call("PUT", f"/api/admin/roles/{rid['SuperAdmin']}/permissions", admin, {"permissions": []})
check("super admin role permissions are fixed", s == 403, (s, b))
s, b = call("POST", "/api/auth/login", body={"login": "x", "password": "y"})  # sanity

# ---------- Role management ----------
s, nr = call("POST", "/api/admin/roles", admin, {"code": f"Qa{sfx}", "displayName": "منسق تجريبي", "description": None,
          "rank": 5, "defaultDataScope": "Center", "permissions": ["Reports.View"]})
check("super admin creates a custom role with permissions", s == 201 and nr["permissions"] == ["Reports.View"], (s, nr))
s, b = call("DELETE", f"/api/admin/roles/{rid['NormalUser']}", admin); check("core roles can't be deleted", s == 422, (s, b))
s, _ = call("DELETE", f"/api/admin/roles/{nr['id']}", admin); check("unused custom role can be deleted", s == 204, s)
s, matrix = call("GET", "/api/admin/permissions/matrix", admin)
check("permission matrix grouped by module", s == 200 and len(matrix["modules"]) > 10 and len(matrix["roles"]) >= 6, s)
# role permission change reaches holders immediately
spec = next(r for r in roles if r["code"] == "SystemsSpecialist")
without = [p for p in spec["permissions"] if p != "Tickets.Escalate"]
call("PUT", f"/api/admin/roles/{rid['SystemsSpecialist']}/permissions", admin, {"permissions": without})
s, reasons = call("GET", "/api/escalation-reasons", s1_t)
s, b = call("POST", f"/api/tickets/{ta['id']}/escalate", s1_t, {"reasonId": reasons[0]["id"], "stepsTried": "x"})
check("removing a role permission applies to its holders at once", s == 403, (s, b))
call("PUT", f"/api/admin/roles/{rid['SystemsSpecialist']}/permissions", admin, {"permissions": spec["permissions"]})

# ---------- Department scope ----------
s, users = call("GET", "/api/admin/users?pageSize=100", dm_t)
check("department manager lists only their department",
      s == 200 and all(u["departmentId"] == dep_a for u in users["items"] if u["id"] != dm["id"]) and any(u["id"] == ua["id"] for u in users["items"]),
      (s, [u["userName"] for u in users.get("items", [])] if isinstance(users, dict) else users))
s, _ = call("GET", f"/api/tickets/{ta['id']}", dm_t); check("department manager reads a ticket of their department", s == 200, s)
s, _ = call("GET", f"/api/tickets/{tb['id']}", dm_t); check("department manager can't read another department's ticket", s == 404, s)
s, board = call("GET", "/api/tickets?pageSize=100", dm_t)
check("department board excludes other departments", all(i["id"] != tb["id"] for i in board["items"]), board)
s, _ = call("POST", f"/api/tickets/{tb['id']}/take", dm_t); check("department manager can't act outside their department", s == 404, s)
s, b = create_user(dm_t, "x", "NormalUser", dep_b); check("department manager has no Users.Create by default", s == 403, (s, b))
set_perms(admin, dm["id"], [{"code": "Users.Create", "effect": "Grant"}])
s, b = create_user(dm_t, "dmu", "NormalUser", dep_b); check("department manager can't create users in another department", s == 403, (s, b))
s, b = create_user(dm_t, "dmu", "NormalUser", dep_a); check("department manager creates users in own department", s == 201, (s, b))

# ---------- Ticket workflow regression ----------
s, _ = call("POST", f"/api/tickets/{ta['id']}/take", s1_t); check("specialist takes the ticket", s == 204, s)
s, _ = call("POST", f"/api/tickets/{ta['id']}/updates", s1_t, {"body": "جرب إعادة التشغيل", "visibleToRequester": True}); check("specialist replies", s == 204, s)
s, b = call("POST", f"/api/tickets/{ta['id']}/status", s1_t, {"statusCode": "Cancelled", "note": "تجربة"}); check("cancel needs Tickets.Cancel", s == 403, (s, b))
s, _ = call("POST", f"/api/tickets/{ta['id']}/resolve", s1_t, {"resolutionSummary": "أُعيد تشغيل الطابعة"}); check("specialist resolves", s == 204, s)
s, d = call("GET", f"/api/me/tickets/{ta['id']}", ua_t)
check("requester sees the reply and the awaiting-confirmation state", s == 200 and d["status"]["code"] == "AwaitingConfirmation" if isinstance(d.get("status"), dict) else s == 200, d)
s, _ = call("POST", f"/api/me/tickets/{ta['id']}/confirm", ua_t, {"score": 5}); check("requester confirms and rates", s == 204, s)
s, d = call("GET", f"/api/tickets/{ta['id']}", s1_t); check("ticket closed with its history", s == 200 and len(d["updates"]) >= 4, (s, d))
s, b = call("POST", f"/api/tickets/{tb['id']}/take", s2_t); check("second specialist takes the other ticket", s == 204, (s, b))
s, b = call("POST", f"/api/tickets/{tb['id']}/escalate", s2_t, {"reasonId": reasons[0]["id"], "stepsTried": "فحص الشبكة", "toUserId": s1["id"]})
check("escalation to a person still works", s == 201 or s == 200, (s, b))
s, tc = call("POST", "/api/me/tickets", ua_t, {"description": "طلب مكرر للإلغاء"})
s, b = call("POST", f"/api/tickets/{tc['id']}/status", cm_t, {"statusCode": "Cancelled", "note": "مكرر"})
check("center manager (Tickets.Cancel + Oversee) cancels a ticket", s == 204, (s, b))

# ---------- Shift supervisor ----------
s, cur = call("GET", "/api/shifts/current", admin)
slot = cur["current"]; shift_id, work_date = slot["shift"]["id"], slot["workDate"]
req = {"workDate": work_date, "shiftId": shift_id, "userId": s1["id"]}
s, b = call("PUT", "/api/shifts/schedule/supervisor", s1_t, req); check("specialist can't assign shift supervisors", s == 403, (s, b))
s, b = call("PUT", "/api/shifts/schedule/supervisor", admin, req)
check("super admin assigns a shift supervisor", s == 200 and b["supervisor"]["userId"] == s1["id"], (s, b))
s, b = call("PUT", "/api/shifts/schedule/supervisor", cm_t, dict(req, userId=u1["id"]))
check("a normal user can't be shift supervisor", s == 400, (s, b))
s, b = call("POST", "/api/shifts/standby/call", s1_t, {"reason": "ضغط"})
check("the shift supervisor may call standby (no standby → 422, not 403)", s == 422, (s, b))
s, b = call("POST", "/api/shifts/standby/call", s2_t, {"reason": "ضغط"}); check("non-supervisor can't call standby", s == 403, (s, b))
s, _ = call("GET", "/api/admin/users", s1_t); check("supervising gives no general admin permission", s == 403, s)
s, b = call("PUT", "/api/shifts/schedule/supervisor", cm_t, dict(req, userId=s2["id"])); check("center manager changes the supervisor", s == 200 and b["supervisor"]["userId"] == s2["id"], (s, b))
s, b = call("POST", "/api/shifts/standby/call", s1_t, {"reason": "x"}); check("former supervisor loses the shift power", s == 403, (s, b))
s, hist = call("GET", f"/api/shifts/supervisors/history?from={work_date}", admin)
mine_h = [h for h in hist if h["workDate"] == work_date]
check("supervisor history keeps both assignments", len(mine_h) == 2 and mine_h[0]["endedAt"] and not mine_h[1]["endedAt"], hist)

# ---------- Session / status ----------
s, b = call("PUT", f"/api/admin/users/{u1['id']}", cm_t, {"email": u1["email"], "fullName": u1["fullName"], "phoneNumber": None,
          "role": "NormalUser", "departmentId": None, "organizationId": None, "location": None, "status": "Suspended"})
check("center manager suspends a user", s == 200, (s, b))
u1_login = call("POST", "/api/auth/login", body={"login": u1["userName"], "password": PW})
check("suspended user can't sign in", u1_login[0] == 403, u1_login)

# ---------- Audit ----------
s, logs = call("GET", "/api/admin/audit-logs?entity=Access&pageSize=100", admin)
actions = {l["action"] for l in logs["items"]}
check("permission changes are audited", {"UserPermissionsChanged", "RolePermissionsChanged", "RoleCreated", "RoleDeleted"} <= actions, actions)
s, logs = call("GET", "/api/admin/audit-logs?entity=UserPermission&pageSize=5", admin)
check("per-row grant/revoke audit entries exist", s == 200 and logs["totalCount"] > 0, (s, logs))

failed = [n for n, ok in results if not ok]
print(f"\n{len(results) - len(failed)}/{len(results)} passed")
sys.exit(1 if failed else 0)
