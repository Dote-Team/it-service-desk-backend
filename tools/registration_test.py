"""Self-registration with a typed organization name, and the organization set on approval.
Run ONLY against an API started on the disposable ServiceDesk_Tests database (Development settings, port 5299).
Usage: python tools/registration_test.py [admin password]"""
import json, sys, urllib.error, urllib.request, uuid

sys.stdout.reconfigure(encoding="utf-8")
BASE = "http://localhost:5299"
ADMIN_PW = sys.argv[1] if len(sys.argv) > 1 else "Admin@12345"
PW = "Passw0rd!x"
sfx = uuid.uuid4().hex[:6]
results = []


def call(method, path, token=None, body=None):
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(BASE + path, data=data, method=method)
    if data is not None: req.add_header("Content-Type", "application/json")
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
    results.append(bool(cond))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"  -> {str(info)[:400]}"))


def register(tag, **org):
    return call("POST", "/api/auth/register", body={"fullName": f"T {tag}", "userName": f"{tag}_{sfx}", "email": f"{tag}_{sfx}@t.local",
                                                    "phoneNumber": "0770", "password": PW, **org})


def item(uid):
    return next((r for r in call("GET", "/api/admin/registrations", admin)[1] if r["id"] == uid), None)


approve = lambda uid, body=None: call("POST", f"/api/admin/registrations/{uid}/approve", admin, body)
bad_org = lambda s, b: s == 400 and any(k.lower() == "organizationid" for k in b.get("errors", {}))

s, b = call("POST", "/api/auth/login", body={"login": "admin", "password": ADMIN_PW})
assert s == 200, (s, b)
admin = b["accessToken"]
s, org = call("POST", "/api/organizations", admin, {"name": f"جهة {sfx}", "contactPhone": None, "isActive": True})
s, off = call("POST", "/api/organizations", admin, {"name": f"جهة موقوفة {sfx}", "contactPhone": None, "isActive": False})

# ---------- Typed organization ----------
s, typed = register("typed", organizationName=f"  دائرة {sfx} ")
check("typed organization registers as Pending", s == 201 and typed["status"] == "Pending" and typed["organization"] is None, (s, typed))
r = item(typed["id"])
check("the request shows the typed name", r and r["requestedOrganization"] == f"دائرة {sfx}" and r["organizationId"] is None, r)
s, b = approve(typed["id"]); check("approving without an organization is refused", bad_org(s, b), (s, b))
s, b = approve(typed["id"], {"organizationId": None}); check("... and with a null one", bad_org(s, b), (s, b))
s, b = approve(typed["id"], {"organizationId": str(uuid.uuid4())}); check("an unknown organization is refused", bad_org(s, b), (s, b))
s, b = approve(typed["id"], {"organizationId": off["id"]}); check("an inactive organization is refused", bad_org(s, b), (s, b))
check("refused approvals leave it Pending", item(typed["id"])["status"] == "Pending")
s, b = approve(typed["id"], {"organizationId": org["id"]}); check("approves with an organization", s == 204, (s, b))
r = item(typed["id"])
check("the organization is set and the typed name cleared", r["status"] == "Active" and r["organizationId"] == org["id"]
      and r["organizationName"] == org["name"] and r["requestedOrganization"] is None, r)
s, b = call("POST", "/api/auth/login", body={"login": f"typed_{sfx}", "password": PW})
check("approved beneficiary signs in with that organization", s == 200 and b["user"]["organization"]["id"] == org["id"]
      and b["user"]["access"]["portalOnly"], (s, b))
s, b = approve(typed["id"], {"organizationId": org["id"]}); check("a second approval is a conflict", s == 409, (s, b))

s, b = register("none"); check("an organization name is required", s == 400, (s, b))
s, b = register("blank", organizationName="   "); check("a blank name is refused", s == 400, (s, b))
s, b = register("long", organizationName="ج" * 151); check("a name over 150 characters is refused", s == 400, (s, b))

s, rej = register("rej", organizationName="جهة ما")
s, b = call("POST", f"/api/admin/registrations/{rej['id']}/reject", admin, {"reason": "بيانات ناقصة"})
r = item(rej["id"])
check("a typed request can be rejected and keeps its name", s == 204 and r["status"] == "Rejected" and r["requestedOrganization"] == "جهة ما", (s, r))

# ---------- Older clients still send an id and no approval body ----------
s, old = register("old", organizationId=org["id"])
check("registering with an organization id still works", s == 201 and old["organization"]["id"] == org["id"], (s, old))
s, b = approve(old["id"]); check("... and is approved without a body", s == 204, (s, b))
s, b = register("oldbad", organizationId=str(uuid.uuid4())); check("an unknown organization id is refused", s == 400, (s, b))

# ---------- Beneficiary added from the users screen ----------
new = {"userName": f"ben_{sfx}", "email": f"ben_{sfx}@t.local", "fullName": "T ben", "phoneNumber": None, "password": PW,
       "role": "NormalUser", "unitId": None, "organizationId": None, "location": None}
s, b = call("POST", "/api/admin/users", admin, new); check("a beneficiary without an organization is refused", bad_org(s, b), (s, b))
s, b = call("POST", "/api/admin/users", admin, dict(new, organizationId=org["id"]))
check("a beneficiary with an organization is created", s in (200, 201) and b["organization"]["id"] == org["id"], (s, b))

print(f"\n{sum(results)}/{len(results)} passed")
sys.exit(0 if all(results) else 1)
