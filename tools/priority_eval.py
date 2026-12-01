"""قياس تحديد الأولوية تلقائياً على مجموعة ثابتة (tools/priority_eval_set.json): الدقة لكل مستوى ومصفوفة الخلط.

Run ONLY against an API on the disposable ServiceDesk_Tests database (port 5299): it opens one ticket per case as a
beneficiary, waits for the background analysis to set the level, then compares it with the expected level.
Usage: python tools/priority_eval.py --label rules-v2 [--out results.json]
"""
import argparse, json, sys, time, uuid, urllib.request, urllib.error
from collections import Counter
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")
ap = argparse.ArgumentParser()
ap.add_argument("--base", default="http://localhost:5299")
ap.add_argument("--label", required=True)
ap.add_argument("--out")
ap.add_argument("--set", default="priority_eval_set.json")
args = ap.parse_args()


def call(m, p, tok=None, body=None):
    r = urllib.request.Request(args.base + p, data=json.dumps(body).encode() if body is not None else None, method=m)
    r.add_header("Content-Type", "application/json")
    if tok:
        r.add_header("Authorization", "Bearer " + tok)
    try:
        with urllib.request.urlopen(r) as x:
            d = x.read()
            return x.status, (json.loads(d) if d else None)
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode(errors="replace")


def login(u, pw):
    return call("POST", "/api/auth/login", body={"login": u, "password": pw})[1]["accessToken"]


admin = login("admin", "Admin@12345")
sfx = uuid.uuid4().hex[:6]
_, orgs = call("GET", "/api/organizations/all", admin)
s, u = call("POST", "/api/admin/users", admin, {"userName": f"prio_{sfx}", "email": f"prio_{sfx}@t.local", "fullName": "Priority eval",
                                               "phoneNumber": None, "password": "Passw0rd!x", "role": "NormalUser", "unitId": None,
                                               "organizationId": orgs[0]["id"], "location": None})
ben = login(u["userName"], "Passw0rd!x")
cases = json.loads((Path(__file__).parent / args.set).read_text(encoding="utf-8"))["cases"]

created = []
for c in cases:
    s, t = call("POST", "/api/me/tickets", ben, {"description": c["q"]})
    assert s in (200, 201), (s, t)
    created.append((c, t["id"]))

# The level is set by the background analysis right after creation; give it time to finish them all.
deadline = time.time() + 60
results = {}
while time.time() < deadline and len(results) < len(created):
    time.sleep(2)
    for c, tid in created:
        if tid in results:
            continue
        _, d = call("GET", f"/api/tickets/{tid}", admin)
        trail = [x for x in d["updates"] if x["type"] == "PriorityChange"]
        # Done when the model changed the level, or the analysis has run (its suggestions exist) and left it.
        if trail or time.time() > deadline - 30:
            results[tid] = (d["priority"]["code"], trail[-1]["body"] if trail else "")
for c, tid in created:
    results.setdefault(tid, (call("GET", f"/api/tickets/{tid}", admin)[1]["priority"]["code"], ""))

levels = ["P1", "P2", "P3", "P4"]
confusion = Counter((c["expect"], results[tid][0]) for c, tid in created)
right = sum(confusion[(l, l)] for l in levels)
print(f"== {args.label}: {len(created)} tickets")
print(f"exact level: {right / len(created):.0%}   within one level: "
      f"{sum(n for (e, g), n in confusion.items() if abs(int(e[1]) - int(g[1])) <= 1) / len(created):.0%}")
print(f"P1 (critical) caught: {confusion[('P1', 'P1')]}/{sum(1 for c, _ in created if c['expect'] == 'P1')}   "
      f"non-P1 raised to P1: {sum(n for (e, g), n in confusion.items() if g == 'P1' and e != 'P1')}")
print("expected \\ got   " + "  ".join(levels))
for e in levels:
    print(f"   {e}          " + "  ".join(f"{confusion[(e, g)]:>2}" for g in levels))
for c, tid in created:
    got, why = results[tid]
    if got != c["expect"]:
        print(f"  MISS want {c['expect']} got {got}: {c['q']}  {('— ' + why[:90]) if why else ''}")
if args.out:
    Path(args.out).write_text(json.dumps({"label": args.label, "rows": [{"q": c["q"], "expect": c["expect"], "got": results[t][0],
                                          "why": results[t][1]} for c, t in created]}, ensure_ascii=False, indent=1), encoding="utf-8")
