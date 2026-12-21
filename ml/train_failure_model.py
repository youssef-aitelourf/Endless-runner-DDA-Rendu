#!/usr/bin/env python3
"""Mode A model: probability that the player fails the next hazard.

Target: the hazard ends in a failure (death). Inputs: hazard geometry, current difficulty and
the player's recent history (previous hazards of the same session). The prediction is what a
DDA regulator needs: "how likely is this player to fail what I am about to spawn?".

Usage: python train_failure_model.py [telemetry_root ...]   (default: ml/data)
"""
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
from sklearn.calibration import calibration_curve
from sklearn.ensemble import HistGradientBoostingClassifier
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import precision_recall_curve, roc_auc_score, roc_curve

import common as C

args = [a for a in sys.argv[1:] if not a.startswith("--")]
roots = args or [os.path.join(C.HERE, "data")]
df = C.build_hazard_dataset(roots)
# CAUSAL training set: only runs whose difficulty level was drawn at random (A_fixed). With a regulator that
# adapts the level to the player, level and skill are correlated and a model trained on everything gets the
# sign of the level effect wrong (confounding), which would break a model-driven regulator. Use --all to train
# on every run instead (observational, kept for comparison).
if "--all" not in sys.argv:
    df = df[df["source"].str.contains("A_fixed")].reset_index(drop=True)
    print("training on randomized-level runs only (A_fixed); pass --all for every run")
print("hazards: %d   failures: %d (%.2f%%)   runs: %d   sources: %d" % (
    len(df), df.y.sum(), 100 * df.y.mean(), df.group.nunique(), df.source.nunique()))

X_all = df[C.HAZARD_FEATURES].values.astype(np.float32)
y_all = df["y"].values
tr, va, te = C.group_split(df, seed=0)
print("split  train %d (%d fail)  val %d (%d fail)  test %d (%d fail)" % (
    tr.sum(), y_all[tr].sum(), va.sum(), y_all[va].sum(), te.sum(), y_all[te].sum()))

scaler = C.Standardizer().fit(X_all[tr])
Xtr, Xva, Xte = (scaler.transform(X_all[m]) for m in (tr, va, te))
ytr, yva, yte = y_all[tr], y_all[va], y_all[te]

# ---- models
lr = LogisticRegression(max_iter=2000, C=1.0).fit(Xtr, ytr)
hgb = HistGradientBoostingClassifier(max_depth=4, learning_rate=0.05, max_iter=300, random_state=0).fit(Xtr, ytr)
mlp, hist = C.train_mlp(Xtr, ytr, Xva, yva, hidden=(32, 16), seed=0)

preds = {
    "logistic_regression": (lr.predict_proba(Xva)[:, 1], lr.predict_proba(Xte)[:, 1]),
    "gradient_boosting": (hgb.predict_proba(Xva)[:, 1], hgb.predict_proba(Xte)[:, 1]),
    "mlp": (C.predict_mlp(mlp, Xva), C.predict_mlp(mlp, Xte)),
}
base = float(ytr.mean())
preds["base_rate_only"] = (np.full(len(yva), base), np.full(len(yte), base))

metrics = {"data": {"hazards": int(len(df)), "failures": int(y_all.sum()), "runs": int(df.group.nunique()),
                    "sources": int(df.source.nunique())},
           "features": C.HAZARD_FEATURES, "test": {}, "val_threshold": {}}
for name, (pv, pt) in preds.items():
    thr = C.best_threshold(yva, pv) if name != "base_rate_only" else 0.5
    metrics["val_threshold"][name] = thr
    metrics["test"][name] = C.binary_metrics(yte, pt, thr)
    m = metrics["test"][name]
    print("%-20s test  AUC %.3f  PR-AUC %.3f  logloss %.4f  F1 %.3f (thr %.3f)  CM %s" % (
        name, m.get("roc_auc", float("nan")), m.get("pr_auc", float("nan")), m["log_loss"], m["f1"], thr,
        m["confusion_matrix"]))

# ---- learning curve: test AUC as a function of the share of training runs used
groups = np.array(list(df.loc[tr, "group"].unique()))
rng = np.random.RandomState(1)
rng.shuffle(groups)
curve = {"fractions": [0.1, 0.25, 0.5, 0.75, 1.0], "logistic_regression": [], "mlp": []}
for f in curve["fractions"]:
    keep = set(groups[:max(2, int(f * len(groups)))])
    m = df["group"].isin(keep).values & tr
    Xs, ys = scaler.transform(X_all[m]), y_all[m]
    if ys.sum() < 2:
        curve["logistic_regression"].append(float("nan")); curve["mlp"].append(float("nan")); continue
    l = LogisticRegression(max_iter=2000).fit(Xs, ys)
    curve["logistic_regression"].append(float(roc_auc_score(yte, l.predict_proba(Xte)[:, 1])))
    mm, _ = C.train_mlp(Xs, ys, Xva, yva, hidden=(32, 16), seed=0)
    curve["mlp"].append(float(roc_auc_score(yte, C.predict_mlp(mm, Xte))))
metrics["learning_curve"] = curve

# ---- logistic coefficients (interpretable)
metrics["logistic_coefficients"] = dict(zip(C.HAZARD_FEATURES, [float(c) for c in lr.coef_[0]]))

# ---- figures
fig, ax = plt.subplots(1, 3, figsize=(16, 4.5))
for name in ["logistic_regression", "gradient_boosting", "mlp"]:
    pt = preds[name][1]
    fpr, tpr, _ = roc_curve(yte, pt)
    ax[0].plot(fpr, tpr, label="%s (AUC %.2f)" % (name, metrics["test"][name]["roc_auc"]))
    p, r, _ = precision_recall_curve(yte, pt)
    ax[1].plot(r, p, label="%s (AP %.2f)" % (name, metrics["test"][name]["pr_auc"]))
    fo, mp = calibration_curve(yte, pt, n_bins=8, strategy="quantile")
    ax[2].plot(mp, fo, marker="o", label=name)
ax[0].plot([0, 1], [0, 1], "k--", lw=0.8); ax[0].set(title="ROC (test)", xlabel="false positive rate", ylabel="true positive rate")
ax[1].axhline(yte.mean(), color="k", ls="--", lw=0.8); ax[1].set(title="Precision-recall (test)", xlabel="recall", ylabel="precision")
ax[2].plot([0, 1], [0, 1], "k--", lw=0.8); ax[2].set(title="Calibration (test)", xlabel="predicted probability", ylabel="observed failure rate")
for a in ax: a.legend(fontsize=8); a.grid(alpha=0.3)
fig.tight_layout(); fig.savefig(os.path.join(C.ARTIFACTS, "failure_model_curves.png"), dpi=130); plt.close(fig)

fig, ax = plt.subplots(1, 3, figsize=(16, 4.5))
ax[0].plot(hist["train_loss"], label="train"); ax[0].plot(hist["val_loss"], label="validation")
ax[0].set(title="MLP training curve", xlabel="epoch", ylabel="BCE loss"); ax[0].legend(); ax[0].grid(alpha=0.3)
ax[1].plot([100 * f for f in curve["fractions"]], curve["logistic_regression"], marker="o", label="logistic regression")
ax[1].plot([100 * f for f in curve["fractions"]], curve["mlp"], marker="o", label="MLP")
ax[1].set(title="Learning curve (test AUC)", xlabel="% of training runs", ylabel="ROC AUC"); ax[1].legend(); ax[1].grid(alpha=0.3)
cm = np.array(metrics["test"]["mlp"]["confusion_matrix"])
ax[2].imshow(cm, cmap="Blues")
for (i, j), v in np.ndenumerate(cm): ax[2].text(j, i, str(v), ha="center", va="center", fontsize=14)
ax[2].set(title="MLP confusion matrix (test, thr %.3f)" % metrics["test"]["mlp"]["threshold"],
          xticks=[0, 1], yticks=[0, 1], xticklabels=["pred ok", "pred fail"], yticklabels=["ok", "fail"])
fig.tight_layout(); fig.savefig(os.path.join(C.ARTIFACTS, "failure_model_training.png"), dpi=130); plt.close(fig)

# ---- save model (PyTorch weights + preprocessing) for the later ONNX export / Unity integration
import torch
torch.save(mlp.state_dict(), os.path.join(C.ARTIFACTS, "failure_mlp.pt"))
C.save_json({"features": C.HAZARD_FEATURES, "scaler": scaler.to_json(), "hidden": [32, 16],
             "threshold": metrics["val_threshold"]["mlp"], "fills": df.attrs["fills"]}, "failure_mlp_meta.json")
C.save_json(metrics, "failure_model_metrics.json")
print("saved artifacts in", C.ARTIFACTS)
