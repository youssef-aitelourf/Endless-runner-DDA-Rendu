#!/usr/bin/env python3
"""End-to-end check of the ONNX models running INSIDE the game.

hazards.csv (schema 3) stores p_fail_pred, the probability the game's ONNX model gave when the
hazard became visible. Comparing it with what really happened validates the whole chain
(feature construction in C#, ONNX export, Unity inference). Compare with the AUC of the same
model on the offline test set (failure_model_metrics.json).

Usage: python check_ingame_predictions.py <telemetry_root> [...]
"""
import json
import os
import sys

import numpy as np
import pandas as pd
from sklearn.metrics import roc_auc_score

import common as C

roots = sys.argv[1:]
if not roots:
    raise SystemExit(__doc__)
h = C.load_table(roots, "hazards")
h = h[h["game_mode"] == "AutoDDA"] if "game_mode" in h and (h["game_mode"] == "AutoDDA").any() else h
h = h.dropna(subset=["p_fail_pred"])
h["y"] = (h["outcome"] == "Failed").astype(int)
ref = json.load(open(os.path.join(C.ARTIFACTS, "failure_model_metrics.json")))["test"]["mlp"]["roc_auc"]
print("hazards with an in-game prediction: %d (%d failures)" % (len(h), h.y.sum()))
print("in-game AUC: %.3f   (offline test AUC of the same MLP: %.3f)" % (roc_auc_score(h.y, h.p_fail_pred), ref))
print("mean predicted P(fail) %.3f   observed failure rate %.3f" % (h.p_fail_pred.mean(), h.y.mean()))
h["bin"] = pd.qcut(h.p_fail_pred, 5, duplicates="drop")
print(h.groupby("bin", observed=True).agg(predicted=("p_fail_pred", "mean"), observed=("y", "mean"), n=("y", "size")).round(3))

s = C.load_table(roots, "sessions")
if "ml_avg_ms" in s:
    print("\ninference: %d calls over %d runs, mean per-run avg %.3f ms, worst max %.2f ms" % (
        s.ml_calls.sum(), len(s), s.ml_avg_ms.mean(), s.ml_max_ms.max()))

try:
    it = C.load_table(roots, "items")
    if "p_accept_pred" in it:
        print("\nitems offered: %s" % it.groupby("policy").size().to_dict())
        d = it[it.decision.isin(["Accepted", "Ignored"]) & it.p_accept_pred.notna()].copy()
        d["acc"] = (d.decision == "Accepted").astype(int)
        print("accept rate by policy:", d.groupby("policy").acc.mean().round(3).to_dict())
        if d.acc.nunique() == 2:
            print("in-game acceptance AUC: %.3f" % roc_auc_score(d.acc, d.p_accept_pred))
except SystemExit:
    pass
