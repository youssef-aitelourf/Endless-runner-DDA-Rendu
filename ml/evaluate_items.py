#!/usr/bin/env python3
"""Closed-loop evaluation for game mode B (voluntary (+)/(-) items), per skill profile.

Reads telemetry produced by Tools/compare_item_policies.sh (B_random, B_rules, B_ml, B_online,
B_agent) and reports for each (profile, policy):
  - per-hazard failure rate vs target (12 %),
  - mean difficulty level reached, mean run duration,
  - items offered, acceptance rate, and post-item survival rate (1 - post_died on accepted items).

Usage: python evaluate_items.py [telemetry_root=ml/runs/items] [target_failure=0.12]
"""
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd

import common as C

root = sys.argv[1] if len(sys.argv) > 1 else os.path.join(C.HERE, "runs", "items")
target = float(sys.argv[2]) if len(sys.argv) > 2 else 0.12
tag = os.path.basename(os.path.normpath(root))
tag = "" if tag == "items" else "_" + tag
POL = {
    "B_random": "random (explore)",
    "B_rules": "rules (B-)",
    "B_ml": "ML offline",
    "B_online": "Online (Flow+perso)",
    "B_agent": "PPO agent",
}
ORDER = ["novice", "intermediate", "expert"]

hz = C.load_table([root], "hazards")
ss = C.load_table([root], "sessions")
it = C.load_table([root], "items")


def label(source):
    name = os.path.basename(source)
    prof, rest = name.split("_", 1)
    cfg = rest.rsplit("_s", 1)[0]
    return prof, cfg


for df in (hz, ss, it):
    parts = df["source"].map(label)
    df["profile"] = parts.map(lambda x: x[0])
    df["config"] = parts.map(lambda x: x[1])

hz["fail"] = (hz["outcome"] == "Failed").astype(int)
it_dec = it[it["decision"].isin(["Accepted", "Ignored"])].copy()
it_dec["accepted"] = (it_dec["decision"] == "Accepted").astype(int)

rows = []
for (prof, cfg), g in hz.groupby(["profile", "config"]):
    s = ss[(ss.profile == prof) & (ss.config == cfg)]
    im = it_dec[(it_dec.profile == prof) & (it_dec.config == cfg)]
    acc = im[im.accepted == 1]
    acc_post = acc[acc.post_hazards > 0]
    rows.append({
        "profile": prof,
        "policy": POL.get(cfg, cfg),
        "hazards": len(g),
        "fail_rate": g.fail.mean(),
        "mean_level": g.level.mean(),
        "runs": len(s),
        "mean_run_s": s.duration_s.mean(),
        "items_decided": len(im),
        "accept_rate": float(im.accepted.mean()) if len(im) else float("nan"),
        "post_survival": float(1.0 - acc_post.post_died.mean()) if len(acc_post) else float("nan"),
    })

res = pd.DataFrame(rows)
res["profile"] = pd.Categorical(res["profile"], ORDER, ordered=True)
res = res.sort_values(["profile", "policy"]).reset_index(drop=True)
pd.set_option("display.width", 220)
print(res.round(3).to_string(index=False))

spread = res.groupby("policy").fail_rate.agg(lambda x: x.max() - x.min())
dev = res.groupby("policy").fail_rate.agg(lambda x: float(np.abs(x - target).mean()))
acc_mean = res.groupby("policy").accept_rate.mean()
print("\nfailure-rate spread across skill profiles (smaller = fairer):", spread.round(3).to_dict())
print("mean |failure rate - target %.2f|:" % target, dev.round(3).to_dict())
print("mean acceptance rate:", acc_mean.round(3).to_dict())
res.to_csv(os.path.join(C.ARTIFACTS, "item_policy_comparison%s.csv" % tag), index=False)

fig, ax = plt.subplots(1, 3, figsize=(17, 4.6))
pols = [p for p in POL.values() if p in set(res.policy)]
w = 0.17
for k, p in enumerate(pols):
    sub = res[res.policy == p].set_index("profile").reindex(ORDER)
    x = np.arange(len(ORDER)) + (k - (len(pols) - 1) / 2) * w
    ax[0].bar(x, sub.fail_rate * 100, w, label=p)
    ax[1].bar(x, sub.mean_level, w, label=p)
    ax[2].bar(x, sub.accept_rate * 100, w, label=p)
ax[0].axhline(target * 100, color="k", ls="--", lw=1, label="target")
for a, title, ylab in zip(
    ax,
    ["Failure rate per hazard (target %.0f%%)" % (target * 100), "Mean difficulty level", "Item acceptance rate"],
    ["failure rate (%)", "level (0-1)", "accepted (%)"],
):
    a.set(title=title, xticks=range(len(ORDER)), xticklabels=ORDER, ylabel=ylab)
    a.legend(fontsize=8)
    a.grid(axis="y", alpha=0.3)
fig.tight_layout()
fig.savefig(os.path.join(C.ARTIFACTS, "item_policy_comparison%s.png" % tag), dpi=130)
plt.close(fig)
print("saved", os.path.join(C.ARTIFACTS, "item_policy_comparison%s.png" % tag))
