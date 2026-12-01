"""Every endpoint x every role (ServiceDesk_Tests, API on 5299). For each call the expected answer comes from the caller's
effective permissions (GET /api/auth/me): without the permission -> 403; with it -> anything but 401/403/5xx. Ids are random
GUIDs and bodies are empty or invalid, so nothing is changed. Any 5xx fails, whoever calls.
Usage: python tools/endpoint_matrix_test.py"""
import json, sys, uuid, urllib.request, urllib.error

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
res = []


def check(name, cond, info=""):
    res.append(bool(cond))
    if not cond:
        print("FAIL " + name + f"  -> {str(info)[:300]}")


def call(m, p, tok=None, body=None):
    r = urllib.request.Request(BASE + p, data=json.dumps(body).encode() if body is not None else None, method=m)
    r.add_header("Content-Type", "application/json")
    if tok:
        r.add_header("Authorization", "Bearer " + tok)
    try:
        with urllib.request.urlopen(r) as x:
            d = x.read()
            try:
                return x.status, (json.loads(d) if d else None)
            except Exception:
                return x.status, None
    except urllib.error.HTTPError as e:
        d = e.read()
        try:
            return e.code, json.loads(d)
        except Exception:
            return e.code, d.decode(errors="replace")[:200]


def login(u, pw):
    s, b = call("POST", "/api/auth/login", body={"login": u, "password": pw})
    assert s == 200, (u, s, b)
    return b["accessToken"]


Z = lambda: str(uuid.uuid4())
ANY = None          # signed in, checked inside the service
ANON = "anon"

# (method, path, any-of permissions, body)
E = [
    # access admin
    ("GET", "/api/admin/roles", ["Roles.View"], None),
    ("GET", f"/api/admin/roles/{Z()}", ["Roles.View"], None),
    ("POST", "/api/admin/roles", ["Roles.Create"], {}),
    ("PUT", f"/api/admin/roles/{Z()}", ["Roles.Edit"], {}),
    ("DELETE", f"/api/admin/roles/{Z()}", ["Roles.Delete"], None),
    ("PUT", f"/api/admin/roles/{Z()}/permissions", ["Permissions.Manage"], {}),
    ("GET", "/api/admin/permissions", ["Permissions.View"], None),
    ("GET", "/api/admin/permissions/matrix", ["Permissions.View"], None),
    ("PUT", "/api/admin/permissions/No.Such", ["Permissions.Manage"], {}),
    # users
    ("GET", "/api/admin/registrations", ["Registrations.View"], None),
    ("POST", f"/api/admin/registrations/{Z()}/approve", ["Registrations.Approve"], None),
    ("POST", f"/api/admin/registrations/{Z()}/reject", ["Registrations.Approve"], {"reason": "x"}),
    ("GET", "/api/requesters", ["Users.View"], None),
    ("GET", "/api/admin/users", ["Users.View"], None),
    ("GET", f"/api/admin/users/{Z()}", ["Users.View"], None),
    ("POST", "/api/admin/users", ["Users.Create"], {}),
    ("PUT", f"/api/admin/users/{Z()}", ["Users.Edit"], {}),
    ("POST", f"/api/admin/users/{Z()}/reset-password", ["Users.ResetPassword"], {}),
    ("POST", f"/api/admin/users/{Z()}/unlock", ["Users.Unlock"], None),
    ("POST", f"/api/admin/users/{Z()}/enable", ["Users.Disable"], None),
    ("POST", f"/api/admin/users/{Z()}/disable", ["Users.Disable"], None),
    ("GET", f"/api/admin/users/{Z()}/permissions", ["Users.View"], None),
    ("PUT", f"/api/admin/users/{Z()}/permissions", ["Users.ManagePermissions"], {}),
    # auth (signed in)
    ("GET", "/api/auth/me", ANY, None),
    ("POST", "/api/auth/change-password", ANY, {}),
    # lookups
    ("GET", "/api/common-issues", ANY, None),
    ("GET", f"/api/common-issues/{Z()}", ANY, None),
    ("POST", "/api/common-issues", ["CommonIssues.Manage"], {}),
    ("PUT", f"/api/common-issues/{Z()}", ["CommonIssues.Manage"], {}),
    ("GET", "/api/priorities", ANY, None),
    ("PUT", f"/api/priorities/{Z()}", ["Priorities.Manage"], {}),
    ("GET", "/api/ticket-statuses", ANY, None),
    ("PUT", f"/api/ticket-statuses/{Z()}", ["TicketStatuses.Manage"], {}),
    ("GET", "/api/categories", ANY, None),
    ("POST", "/api/categories", ["Categories.Manage"], {}),
    ("PUT", f"/api/categories/{Z()}", ["Categories.Manage"], {}),
    ("GET", "/api/units", ANY, None),
    ("POST", "/api/units", ["Units.Manage"], {}),
    ("PUT", f"/api/units/{Z()}", ["Units.Manage"], {}),
    ("GET", "/api/organizations", ANON, None),
    ("GET", "/api/organizations/all", ["Organizations.Manage", "Registrations.View", "Users.View"], None),
    ("POST", "/api/organizations", ["Organizations.Manage"], {}),
    ("PUT", f"/api/organizations/{Z()}", ["Organizations.Manage"], {}),
    ("GET", "/api/escalation-reasons", ["Tickets.View", "EscalationReasons.Manage"], None),
    ("POST", "/api/escalation-reasons", ["EscalationReasons.Manage"], {}),
    ("PUT", f"/api/escalation-reasons/{Z()}", ["EscalationReasons.Manage"], {}),
    ("GET", "/api/roles", ["Users.View", "Roles.View", "Tickets.View"], None),
    ("GET", "/api/admin/settings", ["Settings.Manage"], None),
    ("PUT", "/api/admin/settings/No.Such", ["Settings.Manage"], {"value": "1"}),
    # directory
    ("GET", "/api/directory/requesters", ["Tickets.CreateOnBehalf", "Tickets.View"], None),
    ("GET", "/api/directory/agents", ["Tickets.View", "Shifts.View", "Handovers.Submit"], None),
    ("GET", "/api/directory/field-techs", ["FieldVisits.View", "FieldVisits.Schedule"], None),
    ("GET", "/api/directory/shift-staff", ["Shifts.ManageSchedule", "Shifts.AssignSupervisor"], None),
    ("GET", "/api/directory/users", ["Users.View", "AuditLogs.View"], None),
    # field visits & templates
    ("GET", "/api/field-visits", ["FieldVisits.View", "FieldVisits.Perform"], None),
    ("GET", f"/api/field-visits/{Z()}", ["FieldVisits.View", "FieldVisits.Perform"], None),
    ("POST", f"/api/field-visits/{Z()}/reschedule", ["FieldVisits.Perform", "FieldVisits.Schedule", "FieldVisits.Manage"], {}),
    ("POST", f"/api/field-visits/{Z()}/on-the-way", ["FieldVisits.Perform", "FieldVisits.Schedule", "FieldVisits.Manage"], None),
    ("POST", f"/api/field-visits/{Z()}/start", ["FieldVisits.Perform", "FieldVisits.Schedule", "FieldVisits.Manage"], None),
    ("POST", f"/api/field-visits/{Z()}/complete", ["FieldVisits.Perform", "FieldVisits.Schedule", "FieldVisits.Manage"], {}),
    ("POST", f"/api/field-visits/{Z()}/cancel", ["FieldVisits.Perform", "FieldVisits.Schedule", "FieldVisits.Manage"], {}),
    ("GET", "/api/templates", ["Tickets.Work", "Templates.Manage"], None),
    ("POST", "/api/templates", ["Templates.Manage"], {}),
    ("PUT", f"/api/templates/{Z()}", ["Templates.Manage"], {}),
    # knowledge base & ratings
    ("POST", "/api/kb/assistant", ["Kb.View"], {}),
    ("POST", f"/api/kb/assistant/{Z()}/resolved", ["Kb.View"], None),
    ("POST", f"/api/kb/assistant/{Z()}/not-helpful", ["Kb.View"], None),
    ("GET", "/api/kb", ["Kb.View"], None),
    ("GET", "/api/kb/popular", ["Kb.View"], None),
    ("GET", "/api/kb/categories", ["Kb.View"], None),
    ("POST", "/api/kb/suggest", ["Kb.View"], {}),
    ("GET", f"/api/kb/{Z()}", ["Kb.View"], None),
    ("POST", f"/api/kb/{Z()}/vote", ["Kb.View"], {}),
    ("GET", "/api/kb/manage", ["Kb.Author", "Kb.Approve"], None),
    ("POST", "/api/kb", ["Kb.Author"], {}),
    ("POST", f"/api/kb/from-ticket/{Z()}", ["Kb.Author"], None),
    ("PUT", f"/api/kb/{Z()}", ["Kb.Author", "Kb.Approve"], {}),
    ("POST", f"/api/kb/{Z()}/submit", ["Kb.Author"], None),
    ("POST", f"/api/kb/{Z()}/approve", ["Kb.Approve"], None),
    ("POST", f"/api/kb/{Z()}/send-back", ["Kb.Approve"], {}),
    ("POST", f"/api/kb/{Z()}/archive", ["Kb.Approve"], None),
    ("GET", "/api/ratings/summary", ["Ratings.View"], None),
    ("GET", "/api/ratings", ["Ratings.View"], None),
    # notifications (own)
    ("GET", "/api/notifications", ANY, None),
    ("GET", "/api/notifications/unread-count", ANY, None),
    ("POST", f"/api/notifications/{Z()}/read", ANY, None),
    ("GET", "/api/notifications/popups", ANY, None),
    ("POST", "/api/notifications/popups/shown", ANY, {"ids": []}),
    # reports
    ("GET", "/api/dashboard/live", ["Reports.Dashboard"], None),
    ("GET", "/api/reports/kpis", ["Reports.View"], None),
    ("GET", "/api/reports/monthly?year=2026&month=10", ["Reports.View"], None),
    ("GET", "/api/reports/monthly.pdf?year=2026&month=10", ["Reports.Export"], None),
    ("GET", "/api/admin/audit-logs", ["AuditLogs.View"], None),
    ("GET", "/api/admin/activity-logs", ["ActivityLogs.View"], None),
    ("GET", "/api/admin/activity-logs/999999999", ["ActivityLogs.View"], None),
    ("GET", "/api/admin/activity-logs/export.csv?From=2099-01-01", ["ActivityLogs.View"], None),
    # shifts & handovers
    ("GET", "/api/shifts", ["Shifts.View"], None),
    ("GET", "/api/shifts/current", ["Shifts.View"], None),
    ("GET", "/api/shifts/day", ["Shifts.View"], None),
    ("GET", "/api/shifts/schedule", ["Shifts.View"], None),
    ("GET", "/api/shifts/staff", ["Shifts.ManageSchedule", "Shifts.AssignSupervisor"], None),
    ("PUT", "/api/shifts/schedule", ["Shifts.ManageSchedule"], {}),
    ("PUT", "/api/shifts/schedule/supervisor", ["Shifts.AssignSupervisor"], {}),
    ("GET", "/api/shifts/supervisors/history", ["Shifts.View"], None),
    ("GET", "/api/handovers/draft", ["Handovers.Submit"], None),
    ("POST", "/api/handovers", ["Handovers.Submit"], {}),
    ("GET", "/api/handovers", ["Handovers.View"], None),
    ("GET", f"/api/handovers/{Z()}", ["Handovers.View"], None),
    ("POST", f"/api/handovers/{Z()}/receive", ["Handovers.Receive"], None),
    ("GET", f"/api/handovers/{Z()}/report", ["Handovers.View"], None),
    # tickets (staff)
    ("GET", "/api/tickets", ["Tickets.View"], None),
    ("GET", "/api/tickets/counts", ["Tickets.View"], None),
    ("GET", f"/api/tickets/{Z()}", ["Tickets.View"], None),
    ("POST", "/api/tickets", ["Tickets.CreateOnBehalf"], {}),
    ("GET", f"/api/tickets/{Z()}/suggestions", ["Tickets.View"], None),
    ("POST", f"/api/tickets/{Z()}/suggestions/{Z()}/accept", ["Tickets.Work"], None),
    ("POST", f"/api/tickets/{Z()}/suggestions/{Z()}/reject", ["Tickets.Work"], None),
    ("POST", f"/api/tickets/{Z()}/take", ["Tickets.Work"], None),
    ("POST", f"/api/tickets/{Z()}/assign", ["Tickets.Assign"], {}),
    ("POST", f"/api/tickets/{Z()}/updates", ["Tickets.Work"], {}),
    ("POST", f"/api/tickets/{Z()}/status", ["Tickets.Work"], {}),
    ("POST", f"/api/tickets/{Z()}/classify", ["Tickets.Work"], {}),
    ("POST", f"/api/tickets/{Z()}/resolve", ["Tickets.Work"], {}),
    ("POST", f"/api/tickets/{Z()}/escalate", ["Tickets.Escalate"], {}),
    ("POST", f"/api/tickets/{Z()}/extend", ["Tickets.Work"], {}),
    ("GET", f"/api/tickets/{Z()}/escalations", ["Tickets.View"], None),
    ("POST", f"/api/tickets/{Z()}/field-visits", ["FieldVisits.Schedule"], {}),
    ("POST", f"/api/tickets/{Z()}/duplicate", ["Tickets.MarkDuplicate"], {}),
    ("GET", f"/api/tickets/{Z()}/attachments/{Z()}", ["Tickets.View"], None),
    # my tickets (beneficiary)
    ("GET", "/api/me/tickets", ["MyTickets.View"], None),
    ("GET", "/api/me/tickets/summary", ["MyTickets.View"], None),
    ("GET", f"/api/me/tickets/{Z()}", ["MyTickets.View"], None),
    ("POST", "/api/me/tickets", ["MyTickets.Create"], {}),
    ("POST", f"/api/me/tickets/{Z()}/notes", ["MyTickets.View"], {}),
    ("POST", f"/api/me/tickets/{Z()}/confirm", ["MyTickets.View"], {}),
    ("POST", f"/api/me/tickets/{Z()}/reject", ["MyTickets.View"], {}),
    ("POST", f"/api/me/tickets/{Z()}/rating", ["MyTickets.View"], {}),
    ("GET", f"/api/me/tickets/{Z()}/attachments/{Z()}", ["MyTickets.View"], None),
    # violations
    ("GET", "/api/violations", ["Violations.View"], None),
    ("GET", "/api/violations/summary", ["Violations.View"], None),
    ("GET", "/api/sla-extensions", ["SlaExtensions.View"], None),
    ("GET", "/api/sla-extensions/summary", ["SlaExtensions.View"], None),
    # service-checked (no attribute): supervisor or permission inside the service
    ("POST", "/api/shifts/standby/call", ANY, {}),
    ("POST", f"/api/handovers/{Z()}/approve", ANY, None),
]

PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
admin = login("admin", "Admin@12345")
_, units = call("GET", "/api/units", admin)
U = {u["name"]: u["id"] for u in units if u["isActive"]}
_, orgs = call("GET", "/api/organizations/all", admin)


def mk(name, role, unit=None, org=None):
    s, b = call("POST", "/api/admin/users", admin, {"userName": f"{name}_{sfx}", "email": f"{name}_{sfx}@t.local", "fullName": f"M {name}",
                                                   "phoneNumber": None, "password": PW, "role": role, "unitId": U.get(unit) if unit else None,
                                                   "organizationId": org, "location": None})
    assert s in (200, 201), (name, s, b)
    return login(f"{name}_{sfx}", PW)


who = {
    "system admin": admin,
    "general manager": login("gm", "Gm@12345"),
    "center manager": mk("mcm", "CenterManager", "الكور"),
    "unit manager": mk("mum", "UnitManager", "التقني"),
    "technician (التقني)": mk("mtt", "TechnicalUser", "التقني"),
    "technician (الكور)": mk("mtk", "TechnicalUser", "الكور"),
    "beneficiary": mk("mbn", "NormalUser", org=orgs[0]["id"]),
}

total_calls = 0
for role, tok in who.items():
    _, me = call("GET", "/api/auth/me", tok)
    acc = me["access"]
    held = set(acc["permissions"])
    sa = acc["isSuperAdmin"]
    for m, p, perms, body in E:
        s, b = call(m, p, tok, body)
        total_calls += 1
        label = f"{role}: {m} {p.split('?')[0]}"
        check(label + " no server error", s < 500, (s, b))
        if perms is ANON or perms is ANY:
            check(label + " signed in passes the gate", s not in (401,), (s, b))
            continue
        allowed = sa or any(x in held for x in perms)
        if allowed:
            check(label + " allowed", s not in (401, 403), (s, b))
        else:
            check(label + " forbidden (403)", s == 403, (s, b))
    # Anonymous: everything but the public list answers 401
for m, p, perms, body in E:
    s, _ = call(m, p, None, body)
    total_calls += 1
    if perms is ANON:
        check(f"anonymous {p} public", s == 200, s)
    else:
        check(f"anonymous {m} {p} -> 401", s == 401, s)

# The general manager holds absolute, fixed authority over the whole system.
_, me = call("GET", "/api/auth/me", who["general manager"])
check("the general manager holds every permission", me["access"]["isSuperAdmin"] and me["access"]["dataScope"] == "All", me["access"])
_, me = call("GET", "/api/auth/me", who["center manager"])
cm = me["access"]["permissions"]
check("the center manager holds nothing on users / roles / permissions",
      not [x for x in cm if x.split(".")[0] in ("Users", "Roles", "Permissions")], [x for x in cm if x.split(".")[0] in ("Users", "Roles", "Permissions")])
_, me = call("GET", "/api/auth/me", who["beneficiary"])
check("the beneficiary holds only his own tickets", sorted(me["access"]["permissions"]) == ["MyTickets.Create", "MyTickets.View"], me["access"]["permissions"])

print(f"\n{total_calls} calls · {sum(res)}/{len(res)} checks passed")
