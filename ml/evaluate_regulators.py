#!/usr/bin/env python3
"""Closed-loop evaluation (A- level): fixed difficulty vs rule-based DDA vs ML DDA, per skill profile.

Reads the telemetry of the comparison runs (configurations A_fixedmid, A_rules, A_ml, see
Tools/compare_regulators.sh) and reports, for each (profile, regulator):
  - per-hazard failure rate (the quantity the ML regulator tries to hold at its target),
  - mean difficulty level reached, mean run duration,
  - smoothness of the level (99th percentile of |d level / dt|, no abrupt transition).
A good adaptive regulator keeps the failure rate close to the target for EVERY skill level,
by giving each player a different level, whereas a fixed level is too hard for beginners and too
easy for experts.

Usage: python evaluate_regulators.py <telemetry_root> [target_failure=0.06]
"""
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd

import common as C

root = sys.argv[1] if len(sys.argv) > 1 else os.path.join(C.HERE, "runs", "regulators")
target = float(sys.argv[2]) if len(sys.argv) > 2 else 0.12
# Outputs are tagged with the run folder so that a sensitivity analysis never overwrites the main comparison.
tag = os.path.basename(os.path.normpath(root))
tag = "" if tag == "regulators" else "_" + tag
REG = {"A_fixedmid": "fixed (0.5)", "A_rules": "rules (B-)", "A_ml": "ML (A-)", "A_flow": "Flow (A+)", "A_agent": "PPO agent (A+)"}
ORDER = ["novice", "intermediate", "expert"]

hz = C.load_table([root], "hazards")
ss = C.load_table([root], "sessions")
try:
    ev = C.load_table([root], "events")
except SystemExit:
    ev = None


def label(source):
    name = os.path.basename(source)              # e.g. novice_A_ml_s5
    prof, rest = name.split("_", 1)
    cfg = rest.rsplit("_s", 1)[0]
    return prof, cfg


for df in (hz, ss) + ((ev,) if ev is not None else ()):
    parts = df["source"].map(label)
    df["profile"] = parts.map(lambda x: x[0])
    df["config"] = parts.map(lambda x: x[1])

hz["fail"] = (hz["outcome"] == "Failed").astype(int)
rows = []
for (prof, cfg), g in hz.groupby(["profile", "config"]):
    s = ss[(ss.profile == prof) & (ss.config == cfg)]
    row = {"profile": prof, "regulator": REG.get(cfg, cfg), "hazards": len(g), "failures": int(g.fail.sum()),
           "fail_rate": g.fail.mean(), "mean_level": g.level.mean(), "runs": len(s),
           "mean_run_s": s.duration_s.mean()}
    if ev is not None:
        e = ev[(ev.profile == prof) & (ev.config == cfg)].sort_values(["source", "run", "t"])
        d = e.groupby(["source", "run"])[["t", "level"]].diff().dropna()
        d = d[d.t > 0.05]
        row["p99_dlevel_per_s"] = float((d.level.abs() / d.t).quantile(0.99)) if len(d) else float("nan")
    rows.append(row)

res = pd.DataFrame(rows)
res["profile"] = pd.Categorical(res["profile"], ORDER, ordered=True)
res = res.sort_values(["profile", "regulator"]).reset_index(drop=True)
pd.set_option("display.width", 200)
print(res.round(3).to_string(index=False))

spread = res.groupby("regulator").fail_rate.agg(lambda x: x.max() - x.min())
dev = res.groupby("regulator").fail_rate.agg(lambda x: float(np.abs(x - target).mean()))
print("\nfailure-rate spread across skill profiles (smaller = fairer):", spread.round(3).to_dict())
print("mean |failure rate - target %.2f|:" % target, dev.round(3).to_dict())
res.to_csv(os.path.join(C.ARTIFACTS, "regulator_comparison%s.csv" % tag), index=False)

# ---- figure
fig, ax = plt.subplots(1, 3, figsize=(17, 4.6))
regs = [r for r in REG.values() if r in set(res.regulator)]
w = 0.17
for k, r in enumerate(regs):
    sub = res[res.regulator == r].set_index("profile").reindex(ORDER)
    x = np.arange(len(ORDER)) + (k - (len(regs) - 1) / 2) * w
    ax[0].bar(x, sub.fail_rate * 100, w, label=r)
    ax[1].bar(x, sub.mean_level, w, label=r)
    ax[2].bar(x, sub.mean_run_s, w, label=r)
ax[0].axhline(target * 100, color="k", ls="--", lw=1, label="target")
for a, t, yl in zip(ax, ["Failure rate per hazard", "Mean difficulty level", "Mean run duration"],
                    ["% of hazards failed", "level (0-1)", "seconds"]):
    a.set(title=t, ylabel=yl, xticks=range(len(ORDER)), xticklabels=ORDER)
    a.grid(alpha=0.3, axis="y")
ax[0].legend(fontsize=8)
fig.tight_layout()
fig.savefig(os.path.join(C.ARTIFACTS, "regulator_comparison%s.png" % tag), dpi=130)
print("saved", os.path.join(C.ARTIFACTS, "regulator_comparison%s.png" % tag))
