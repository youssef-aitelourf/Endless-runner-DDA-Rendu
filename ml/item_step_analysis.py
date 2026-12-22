#!/usr/bin/env python3
"""Why is the largest item of game mode B worth 0.20 of the difficulty range?

1. Fits logit p_k(L) = a_k + b_k L per simulated profile on the randomized-level runs (A_fixed).
2. Analytic bounds on the largest intensity: perceptibility, safety, reach, transition time.
3. Monte Carlo of the Online policy's equations against the fitted players, with intensities
   {d/4, d/2, d} for several values of d. This is a simplified model of the game, not the game.

Usage: python item_step_analysis.py [repetitions=300]
"""
import json
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd
import torch
from sklearn.linear_model import LogisticRegression
from torch import nn

import common as C

REPS = int(sys.argv[1]) if len(sys.argv) > 1 else 300
TAU, RAMP, MIN_GAP, FIRST = 0.12, 0.12, 10.0, 5.0
LMIN, LMAX, THRESH, MINUTES = 0.06, 0.95, 0.006, 10
PROFILES = ["novice", "intermediate", "expert"]
COMFORT = {"novice": 0.12, "intermediate": 0.35, "expert": 0.65}   # BotPlayer.cs
sig = lambda x: 1 / (1 + np.exp(-x))
logit = lambda p: np.log(p / (1 - p))
speed = lambda L: 3.0 + 4.5 * L
spacing = lambda L: 1.175 * (15.0 - 6.0 * L)                       # mean of U(1, 1.35) = 1.175

# ---- 1. per-profile risk curves
df = C.build_hazard_dataset([os.path.join(C.HERE, "data")])
df = df[df.source.str.contains("A_fixed")].copy()
df["profile"] = df.source.map(lambda s: os.path.basename(s).split("_")[0])
fit = {}
for k in PROFILES:
    d = df[df.profile == k]
    m = LogisticRegression(C=1e6, max_iter=1000).fit(d[["level"]].values, d.y.values)
    fit[k] = (float(m.intercept_[0]), float(m.coef_[0, 0]))
ideal = {k: (logit(TAU) - a) / b for k, (a, b) in fit.items()}
print("a, b:", {k: tuple(round(v, 2) for v in ab) for k, ab in fit.items()})
print("ideal level:", {k: round(v, 3) for k, v in ideal.items()})

# ---- 2. bounds
print("\nrisk after one (+) accepted at the ideal level, and relative speed change there")
for d in (0.05, 0.10, 0.20, 0.30, 0.40):
    print("  d=%.2f" % d, {k: (round(float(sig(logit(TAU) + fit[k][1] * d)), 3), round(4.5 * d / speed(ideal[k]), 3)) for k in PROFILES})
print("perceptible (dv/v >= 15 %): d >=", {k: round(0.15 * speed(ideal[k]) / 4.5, 3) for k in PROFILES})
print("safe (risk <= 2 tau):       d <=", {k: round((logit(2 * TAU) - logit(TAU)) / fit[k][1], 3) for k in PROFILES})
print("ramp done before next hazard: d <=", {k: round(RAMP * spacing(ideal[k]) / speed(ideal[k]), 3) for k in PROFILES})

# ---- 3. Monte Carlo
fm = json.load(open(os.path.join(C.ARTIFACTS, "failure_mlp_meta.json")))
net = nn.Sequential(nn.Linear(16, 32), nn.ReLU(), nn.Linear(32, 16), nn.ReLU(), nn.Linear(16, 1))
net.load_state_dict(torch.load(os.path.join(C.ARTIFACTS, "failure_mlp.pt")))
mu, sd = np.array(fm["scaler"]["mean"]), np.array(fm["scaler"]["std"])
GRID = 0.05 * np.arange(1, 20)


def population_curve():
    """g(L) as computed in game (MLService.PredictFailureAtLevels, player without history)."""
    out, prev = [], 0.01
    for L in GRID:
        v, share, risk = speed(L), 0.15 + 0.25 * L, 0.0
        bw, bh = round(1 + 2 * L), 1 if L < 0.45 else 2
        for t in range(3):
            x = dict.fromkeys(fm["features"], 0.0)
            x[["is_hole", "is_block", "is_enemy"][t]] = 1.0
            x["size_w"] = [min(2 + 1.8 * L, 0.7 * v * 0.757), (1 + bw) / 2, 1.0][t]
            x["size_h"] = [0.0, (1 + bh) / 2, 1.0][t]
            x["enemy_speed"] = 1.5 + 2 * L if t == 2 else 0.0
            x.update(run_speed=v, level=L, visible_t=20.0, prev_reaction6=fm["fills"]["prev_reaction6"],
                     prev_lead_std10=fm["fills"]["prev_lead_std10"])
            z = ((np.array([x[f] for f in fm["features"]]) - mu) / sd).astype(np.float32)
            with torch.no_grad():
                p = float(torch.sigmoid(net(torch.tensor(z[None]))))
            risk += (share if t == 2 else (1 - share) / 2) * p
        prev = min(max(risk, prev), 0.99)
        out.append(logit(prev))
    return np.array(out)


G = population_curve()
g = lambda L: np.interp(L, GRID, G)


def play(profile, dmax, rng, minutes=MINUTES, start=0.2):
    """One session; returns (mean |risk - tau|, share of hazards above 2 tau, items taken per minute)."""
    a, b = fit[profile]
    D = np.array([dmax / 4, dmax / 2, dmax])
    s = np.repeat([1.0, -1.0], 3); dl = np.tile(D, 2); rank = np.tile([0, 1, 2], 2)
    L = target = start
    theta, var = 0.0, 1.0
    n, k = {1: 0, -1: 0}, {1: 0, -1: 0}
    ok_run = fail_run = evaluated = taken = 0
    window = []                                   # open post-item windows: [sign, hazards, failures]
    t = run_t = 0.0; last = -100.0
    err, over = [], []
    while t < minutes * 60:
        dt = spacing(L) / speed(L)
        t += dt; run_t += dt
        L += np.clip(target - L, -RAMP * dt, RAMP * dt)
        p_true = sig(a + b * L)
        err.append(abs(p_true - TAU)); over.append(p_true > 2 * TAU)
        y = float(rng.random() < p_true)
        p = sig(g(L) + theta); var += 0.01; var = 1 / (1 / var + max(p * (1 - p), 1e-4)); theta += var * (y - p)
        for w in window[:]:
            w[1] += 1; w[2] += y
            if y or w[1] >= 6:
                window.remove(w)
                if w[0] > 0:
                    evaluated += 1
                    if y: fail_run += 1; ok_run = 0
                    else: ok_run += 1; fail_run = 0
        if y:
            t += 1.0; run_t = 0.0; last = -100.0
            continue
        if run_t < FIRST or run_t - last < MIN_GAP: continue
        after = np.clip(target + s * dl, LMIN, LMAX)
        gain = abs(sig(g(target) + theta) - TAU) - np.abs(sig(g(after) + theta) - TAU)
        gain[(s > 0) & (target >= LMAX)] = 0; gain[(s < 0) & (target <= LMIN)] = 0
        w = min(1.0, (n[1] + n[-1]) / 8)
        P = np.array([(1 - w) * 0.547 + w * (k[int(x)] + 0.8) / (n[int(x)] + 2) for x in s])   # 0.547: mean acceptance
        om = np.ones(6)
        for i in range(6):
            if s[i] > 0:
                if fail_run and rank[i] > 0: om[i] = 0.35
                elif ok_run >= 2 and rank[i] > 0: om[i] = 1.25
                elif evaluated == 0 and rank[i] == 2: om[i] = 0.85
            elif fail_run: om[i] = 1.25
        U = np.where(gain > 0, P * gain * om, 0); i = int(np.argmax(U))
        if U[i] <= THRESH: continue
        last = run_t; sg = int(s[i]); n[sg] += 1
        c = COMFORT[profile]; new = np.clip(target + s[i] * dl[i], 0, 1)
        if rng.random() < 0.05 + 0.90 * sig((abs(target - c) - abs(new - c)) / 0.06):
            k[sg] += 1; target = new; taken += 1; window.append([sg, 0, 0])
    return np.mean(err), np.mean(over), taken / minutes


rows = []
for d in (0.05, 0.10, 0.15, 0.20, 0.25, 0.30, 0.40, 0.50):
    for prof in PROFILES:
        r = np.array([play(prof, d, np.random.default_rng(1000 + i)) for i in range(REPS)])
        se = r[:, 0].std(ddof=1) / np.sqrt(REPS)
        rows.append(dict(dmax=d, profile=prof, err=r[:, 0].mean(), se=se, over=r[:, 1].mean(), items_min=r[:, 2].mean()))
res = pd.DataFrame(rows)
print("\n", res.pivot(index="dmax", columns="profile", values="err")[PROFILES].assign(mean=res.groupby("dmax").err.mean()).round(4))
print("max se:", res.se.max().round(5))
print(res.pivot(index="dmax", columns="profile", values="over")[PROFILES].round(3))
print(res.pivot(index="dmax", columns="profile", values="items_min")[PROFILES].round(2))
# Start-up phase: the first two minutes, when the level is still far from the player's.
early = pd.DataFrame([dict(dmax=d, profile=k, err=np.mean([play(k, d, np.random.default_rng(5000 + i), minutes=2)[0]
                                                           for i in range(3 * REPS)]))
                      for d in sorted(res.dmax.unique()) for k in PROFILES])
print("\nfirst 2 minutes, mean |risk - target|\n", early.pivot(index="dmax", columns="profile", values="err")[PROFILES]
      .assign(mean=early.groupby("dmax").err.mean()).round(4))
res["err_first2min"] = early.err.values

# ---- figure
fr = lambda x, n=2: (("%." + str(n) + "f") % x).replace(".", ",")
NAMES = dict(zip(PROFILES, ["novice", "intermédiaire", "expert"]))
COL = dict(zip(PROFILES, ["#C0504D", "#4F81BD", "#4E9A57"]))
fig, ax = plt.subplots(1, 2, figsize=(12, 4.3))
x = np.linspace(0, 0.45, 200)
for k in PROFILES:
    ax[0].plot(x, 100 * sig(logit(TAU) + fit[k][1] * x), color=COL[k], lw=2, label=NAMES[k])
    q = res[res.profile == k]
    ax[1].plot(q.dmax, 100 * q.err, marker="o", color=COL[k], lw=2, label=NAMES[k] + " (10 min)")
    ax[1].plot(q.dmax, 100 * q.err_first2min, marker="o", mfc="w", color=COL[k], ls="--", lw=1.2, label=NAMES[k] + " (2 premières min)")
lo12, lo15 = (c * speed(ideal["expert"]) / 4.5 for c in (0.12, 0.15))
hi = (logit(2 * TAU) - logit(TAU)) / fit["novice"][1]
ax[0].axhline(24, color="k", ls=":", lw=1); ax[0].text(0.005, 24.4, "risque double (24 %)", fontsize=9)
ax[0].axvspan(lo12, hi, color="0.88", zorder=0)
ax[0].text((lo12 + hi) / 2, 10.4, "zone admissible", ha="center", fontsize=9, bbox=dict(fc="0.88", ec="none", pad=1))
ax[0].set(xlabel="intensité de l'item (+)", ylabel="risque après l'item (%)", ylim=(10, 34), xlim=(0, 0.45),
          title="Risque après un (+) pris au niveau idéal")
ax[1].set(xlabel="intensité maximale proposée", ylabel="écart moyen à la cible (points)", ylim=(0, 9),
          title="Suivi de la cible (simulation des équations)")
for a in ax:
    a.axvline(0.20, color="k", ls="--", lw=1); a.grid(alpha=0.3); a.legend(fontsize=8, loc="upper left" if a is ax[0] else "upper center", ncol=1 if a is ax[0] else 2)
    a.xaxis.set_major_formatter(lambda v, _: fr(v)); a.spines[["top", "right"]].set_visible(False)
fig.tight_layout(); fig.savefig(os.path.join(C.ARTIFACTS, "item_step_analysis.png"), dpi=170)
print("bounds: %.3f / %.3f / %.3f" % (lo12, lo15, hi))
res.to_csv(os.path.join(C.ARTIFACTS, "item_step_analysis.csv"), index=False)
