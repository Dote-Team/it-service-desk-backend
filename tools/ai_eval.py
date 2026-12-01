"""قياس البحث الذكي على مجموعة ثابتة (tools/ai_eval_set.json): دقة أول جواب، الاسترجاع ضمن أول 3، رفض الأسئلة الغريبة، والسرعة.

Run ONLY against an API on the disposable ServiceDesk_Tests database (port 5299). Start it with the answer thresholds at 0
(Ai__AnswerThreshold=0, Ai__RerankThreshold=0) so every question returns its top 3 with their confidence; the script then
tries every threshold offline and reports the best trade-off. Results are saved for comparing models.

Usage: python tools/ai_eval.py --label e5-only [--out results.json]
"""
import argparse, json, statistics, sys, time, urllib.request, urllib.error
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")
ap = argparse.ArgumentParser()
ap.add_argument("--base", default="http://localhost:5299")
ap.add_argument("--label", required=True)
ap.add_argument("--out")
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


s, b = call("POST", "/api/auth/login", body={"login": "admin", "password": "Admin@12345"})
tok = b["accessToken"]
cases = json.loads((Path(__file__).parent / "ai_eval_set.json").read_text(encoding="utf-8"))["cases"]

# Warm up (model load, queries compiled) before timing.
for _ in range(3):
    call("POST", "/api/kb/assistant", tok, {"question": "الطابعة لا تطبع"})
    call("POST", "/api/kb/suggest", tok, {"text": "الطابعة لا تطبع", "take": 3})

rows, ask_ms, suggest_ms = [], [], []
for c in cases:
    t0 = time.perf_counter()
    s, r = call("POST", "/api/kb/assistant", tok, {"question": c["q"]})
    ask_ms.append((time.perf_counter() - t0) * 1000)
    assert s == 200, (s, r)
    answers = [(a["title"], a["confidence"]) for a in r["answers"]]
    t0 = time.perf_counter()
    call("POST", "/api/kb/suggest", tok, {"text": c["q"], "take": 3})
    suggest_ms.append((time.perf_counter() - t0) * 1000)
    rows.append({"q": c["q"], "expect": c["expect"], "answers": answers})

related = [r for r in rows if r["expect"]]
unrelated = [r for r in rows if not r["expect"]]
hit = lambda r, k: any(r["expect"] in t for t, _ in r["answers"][:k])


def at(threshold):
    """Metrics if only answers with confidence >= threshold were shown."""
    shown = lambda r: [(t, c) for t, c in r["answers"] if c >= threshold]
    top1 = sum(1 for r in related if shown(r) and r["expect"] in shown(r)[0][0]) / len(related)
    in3 = sum(1 for r in related if any(r["expect"] in t for t, _ in shown(r)[:3])) / len(related)
    wrong_first = sum(1 for r in related if shown(r) and r["expect"] not in shown(r)[0][0]) / len(related)
    false_ans = sum(1 for r in unrelated if shown(r)) / len(unrelated)
    return top1, in3, wrong_first, false_ans


# Best threshold: most right first answers while answering at most 1 unrelated question in 15 (≈7%).
candidates = sorted({c for r in rows for _, c in r["answers"]} | {0.0})
best = max(((t, *at(t)) for t in candidates if at(t)[3] <= 1 / len(unrelated) + 1e-9), key=lambda x: (x[1], x[2], -x[3]))

p = lambda xs, q: statistics.quantiles(xs, n=100)[q - 1]
print(f"== {args.label}: {len(related)} questions + {len(unrelated)} unrelated")
print(f"ranking (no threshold): top-1 {sum(hit(r, 1) for r in related) / len(related):.0%}, in top-3 {sum(hit(r, 3) for r in related) / len(related):.0%}")
print(f"best threshold {best[0]:.3f}: right first answer {best[1]:.0%}, right one shown in top-3 {best[2]:.0%}, "
      f"wrong first answer {best[3]:.0%}, unrelated answered {best[4]:.0%}")
print(f"latency ms: assistant p50 {p(ask_ms, 50):.0f} p95 {p(ask_ms, 95):.0f} | suggest (typing) p50 {p(suggest_ms, 50):.0f} p95 {p(suggest_ms, 95):.0f}")
served = at(0.0)
print(f"as served (the API's own thresholds): right first answer {served[0]:.0%}, right one in top-3 {served[1]:.0%}, "
      f"wrong first answer {served[2]:.0%}, unrelated answered {served[3]:.0%}")
misses = [r for r in related if not hit(r, 1)]
for r in misses:
    print(f"  MISS {r['q']}  -> {r['answers'][0][0] if r['answers'] else '(nothing)'}  (want: {r['expect']})")
if args.out:
    Path(args.out).write_text(json.dumps({"label": args.label, "best": best, "rows": rows,
                                          "ask_ms": ask_ms, "suggest_ms": suggest_ms}, ensure_ascii=False, indent=1), encoding="utf-8")
