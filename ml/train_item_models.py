#!/usr/bin/env python3
"""Mode B models: learn WHEN and HOW to propose a (+)/(-) item.

Two models are trained on items.csv (one row per item the player accepted or ignored):

  acceptance  P(player takes the item | player state, kind, intensity)
  risk        P(player dies within the next 6 hazards | player state, kind, intensity, accepted)

The state is what the game knows when it proposes: current level, streak, recent success rate and
reaction time, short runs lately, previous run duration. Together they answer the three questions
of the project: when to propose (state), which intensity (5/10/20 %), and how to personalise
(acceptance depends on the player's past behaviour through the state features).
A decision table of predicted acceptance / risk per action for three archetypal players is saved.

Usage: python train_item_models.py [telemetry_root ...]   (default: ml/data)
"""
import itertools
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd
from sklearn.ensemble import HistGradientBoostingClassifier
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import roc_auc_score, roc_curve

import common as C

roots = [a for a in sys.argv[1:] if not a.startswith("--")] or [os.path.join(C.HERE, "data")]
use_all = "--all" in sys.argv
df = C.build_item_dataset(roots)
if not use_all and (df["policy"] == "explore").sum() >= 500:
    df = df[df["policy"] == "explore"].reset_index(drop=True)
    print("using unconfounded explore offers only (--all to include all policies)")
print("items decided: %d   accepted: %.1f%%   runs: %d   sources: %d" % (
    len(df), 100 * df.accepted.mean(), df.group.nunique(), df.source.nunique()))
print(df.groupby(["kind", "intensity"]).accepted.agg(["count", "mean"]).round(3).to_string())

ACC_FEATURES = C.ITEM_STATE + C.ITEM_ACTION
RISK_FEATURES = ACC_FEATURES + ["accepted"]
tr, va, te = C.group_split(df, seed=0)
metrics = {"data": {"items": int(len(df)), "accepted_rate": float(df.accepted.mean()),
                    "runs": int(df.group.nunique())}, "acceptance": {}, "risk": {}}


def fit_and_eval(name, features, target, rows, key):
    """Train LR / gradient boosting / MLP on `rows`, evaluate on the test split."""
    d = df[rows]
    X = d[features].values.astype(np.float32)
    y = d[target].values
    tr_, va_, te_ = (m[rows.values] if hasattr(rows, "values") else m[rows] for m in (tr, va, te))
    scaler = C.Standardizer().fit(X[tr_])
    Xtr, Xva, Xte = (scaler.transform(X[m]) for m in (tr_, va_, te_))
    ytr, yva, yte = y[tr_], y[va_], y[te_]
    models = {
        "logistic_regression": LogisticRegression(max_iter=2000).fit(Xtr, ytr),
        "gradient_boosting": HistGradientBoostingClassifier(max_depth=3, learning_rate=0.05, max_iter=150,
                                                            random_state=0).fit(Xtr, ytr),
    }
    mlp, hist = C.train_mlp(Xtr, ytr, Xva, yva, hidden=(16, 8), seed=0, batch_size=64, patience=40)
    out = {}
    probs = {k: m.predict_proba(Xte)[:, 1] for k, m in models.items()}
    probs["mlp"] = C.predict_mlp(mlp, Xte)
    base = float(ytr.mean())
    probs["base_rate_only"] = np.full(len(yte), base)
    for k, p in probs.items():
        thr = 0.5 if k == "base_rate_only" else C.best_threshold(yva, (models[k].predict_proba(Xva)[:, 1]
                                                                       if k in models else C.predict_mlp(mlp, Xva)))
        out[k] = C.binary_metrics(yte, p, thr)
        m = out[k]
        print("%-10s %-20s n=%d pos=%d  AUC %.3f  logloss %.4f  F1 %.3f" % (
            key, k, m["n"], m["positives"], m.get("roc_auc", float("nan")), m["log_loss"], m["f1"]))
    return out, models, mlp, scaler, hist, (Xte, yte, probs)


# ---------------------------------------------------------------- acceptance model
all_rows = pd.Series(np.ones(len(df), dtype=bool))
metrics["acceptance"], acc_models, acc_mlp, acc_scaler, acc_hist, acc_test = fit_and_eval(
    "acceptance", ACC_FEATURES, "accepted", all_rows, "acceptance")

# ---------------------------------------------------------------- risk model (death within the post window)
risk_rows = pd.Series((df.has_post == 1).values)
metrics["risk"], risk_models, risk_mlp, risk_scaler, risk_hist, risk_test = fit_and_eval(
    "risk", RISK_FEATURES, "post_died", risk_rows, "risk")

# ---------------------------------------------------------------- decision table for 3 archetypal players
state_med = df[C.ITEM_STATE].median()
archetypes = {
    "struggling": dict(level_at_offer=0.5, pre_streak=0, pre_success_rate=0.75, pre_avg_reaction=1.6,
                       pre_short_runs_last3=2, pre_last_run_s=12, has_last_run=1,
                       hist_n=10, hist_accept=0.45, hist_accept_plus=0.3, hist_accept_minus=0.6),
    "average": dict(level_at_offer=0.5, pre_streak=3, pre_success_rate=0.9, pre_avg_reaction=1.3,
                    pre_short_runs_last3=0, pre_last_run_s=45, has_last_run=1,
                    hist_n=10, hist_accept=0.45, hist_accept_plus=0.45, hist_accept_minus=0.45),
    "strong": dict(level_at_offer=0.5, pre_streak=12, pre_success_rate=1.0, pre_avg_reaction=1.0,
                   pre_short_runs_last3=0, pre_last_run_s=120, has_last_run=1,
                   hist_n=10, hist_accept=0.45, hist_accept_plus=0.6, hist_accept_minus=0.3),
}
rows = []
for who, st in archetypes.items():
    for sign, inten in itertools.product([1.0, -1.0], [0.05, 0.10, 0.20]):
        rec = dict(st, sign=sign, intensity=inten)
        xa = acc_scaler.transform(np.array([[rec[f] for f in ACC_FEATURES]], dtype=np.float32))
        p_acc = float(acc_models["gradient_boosting"].predict_proba(xa)[0, 1])
        p_acc_mlp = float(C.predict_mlp(acc_mlp, xa)[0])
        xr = risk_scaler.transform(np.array([[rec[f] for f in RISK_FEATURES[:-1]] + [1.0]], dtype=np.float32))
        p_risk = float(risk_models["gradient_boosting"].predict_proba(xr)[0, 1])
        rows.append(dict(player=who, kind="+" if sign > 0 else "-", intensity=inten,
                         p_accept_gb=round(p_acc, 3), p_accept_mlp=round(p_acc_mlp, 3),
                         p_death_if_accepted_gb=round(p_risk, 3)))
table = pd.DataFrame(rows)
table.to_csv(os.path.join(C.ARTIFACTS, "item_decision_table.csv"), index=False)
print(table.to_string(index=False))

# ---------------------------------------------------------------- figures
fig, ax = plt.subplots(1, 3, figsize=(16, 4.5))
for model_name in ["logistic_regression", "gradient_boosting", "mlp"]:
    Xte, yte, probs = acc_test
    fpr, tpr, _ = roc_curve(yte, probs[model_name])
    ax[0].plot(fpr, tpr, label="%s (AUC %.2f)" % (model_name, metrics["acceptance"][model_name]["roc_auc"]))
    Xte, yte, probs = risk_test
    if len(np.unique(yte)) == 2:
        fpr, tpr, _ = roc_curve(yte, probs[model_name])
        ax[1].plot(fpr, tpr, label="%s (AUC %.2f)" % (model_name, metrics["risk"][model_name]["roc_auc"]))
for a, t in zip(ax[:2], ["Acceptance model: ROC (test)", "Risk model: ROC (test)"]):
    a.plot([0, 1], [0, 1], "k--", lw=0.8); a.set(title=t, xlabel="false positive rate", ylabel="true positive rate")
    a.legend(fontsize=8); a.grid(alpha=0.3)
ax[2].plot(acc_hist["train_loss"], label="acceptance train"); ax[2].plot(acc_hist["val_loss"], label="acceptance val")
ax[2].plot(risk_hist["train_loss"], "--", label="risk train"); ax[2].plot(risk_hist["val_loss"], "--", label="risk val")
ax[2].set(title="MLP training curves", xlabel="epoch", ylabel="BCE loss"); ax[2].legend(fontsize=8); ax[2].grid(alpha=0.3)
fig.tight_layout(); fig.savefig(os.path.join(C.ARTIFACTS, "item_models_curves.png"), dpi=130); plt.close(fig)

fig, axes = plt.subplots(1, 2, figsize=(13, 4))
for a, col, title in zip(axes, ["p_accept_gb", "p_death_if_accepted_gb"],
                         ["P(accept) by player type and action", "P(death in next 6 hazards | accepted)"]):
    pv = table.assign(action=table.kind + (table.intensity * 100).astype(int).astype(str) + "%").pivot(
        index="player", columns="action", values=col).reindex(["struggling", "average", "strong"])
    pv = pv[["-20%", "-10%", "-5%", "+5%", "+10%", "+20%"]] if all(c in pv for c in ["-20%", "+20%"]) else pv
    im = a.imshow(pv.values, cmap="viridis", vmin=0, vmax=1, aspect="auto")
    a.set(title=title, xticks=range(len(pv.columns)), xticklabels=pv.columns, yticks=range(len(pv.index)),
          yticklabels=pv.index)
    for (i, j), v in np.ndenumerate(pv.values): a.text(j, i, "%.2f" % v, ha="center", va="center", color="w")
fig.tight_layout(); fig.savefig(os.path.join(C.ARTIFACTS, "item_decision_table.png"), dpi=130); plt.close(fig)

import torch
torch.save(acc_mlp.state_dict(), os.path.join(C.ARTIFACTS, "item_acceptance_mlp.pt"))
torch.save(risk_mlp.state_dict(), os.path.join(C.ARTIFACTS, "item_risk_mlp.pt"))
C.save_json({"acceptance": {"features": ACC_FEATURES, "scaler": acc_scaler.to_json(), "hidden": [16, 8]},
             "risk": {"features": RISK_FEATURES, "scaler": risk_scaler.to_json(), "hidden": [16, 8]},
             "fills": df.attrs["fills"],
             # Flow target over PostWindow=6 hazards: 1 - (1 - 0.12)^6 = 0.5356
             "target_risk": float(1.0 - (1.0 - 0.12) ** 6)},
            "item_models_meta.json")
C.save_json(metrics, "item_models_metrics.json")
print("saved artifacts in", C.ARTIFACTS)
