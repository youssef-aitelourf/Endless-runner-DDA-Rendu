"""Shared helpers for the offline ML pipeline: telemetry loading, feature building, metrics, MLP.

The inputs are the CSV files written by the Unity game (schema 2): hazards.csv, items.csv,
sessions.csv. They can come from real players (Application.persistentDataPath/Telemetry) or from
the simulated players (ml/data/bot). Both use the same schema.
"""
import glob
import json
import os

import numpy as np
import pandas as pd

SCHEMAS = (2, 3)   # schema 3 adds the in-game model predictions (p_*_pred columns)
HERE = os.path.dirname(os.path.abspath(__file__))
ARTIFACTS = os.path.join(HERE, "artifacts")
os.makedirs(ARTIFACTS, exist_ok=True)


# ----------------------------------------------------------------------------- loading
def find_sources(roots):
    """Directories (searched recursively) that contain a hazards.csv."""
    found = []
    for root in roots:
        for path in glob.glob(os.path.join(root, "**", "hazards.csv"), recursive=True):
            found.append(os.path.dirname(path))
    return sorted(set(found))


def load_table(roots, name):
    frames = []
    for src in find_sources(roots):
        path = os.path.join(src, name + ".csv")
        if not os.path.exists(path):
            continue
        df = pd.read_csv(path)
        if len(df) == 0 or "schema" not in df or not df["schema"].isin(SCHEMAS).all():
            continue
        df["source"] = os.path.relpath(src, HERE)
        frames.append(df)
    if not frames:
        raise SystemExit("No schema-%s %s.csv found under %s" % (SCHEMAS, name, roots))
    return pd.concat(frames, ignore_index=True)


# ----------------------------------------------------------------------------- hazard model (mode A)
HAZARD_FEATURES = [
    "is_hole", "is_block", "is_enemy", "size_w", "size_h", "enemy_speed", "run_speed", "level",
    "visible_t", "prev_fail_rate8", "prev_fail_rate30", "prev_reaction6", "has_reaction", "prev_streak",
    "prev_smash_rate8", "prev_lead_std10",
]


def build_hazard_dataset(roots):
    """One row per resolved hazard; target y = the player failed it.

    Only information available BEFORE the hazard is used: its own geometry, the current
    difficulty, and the player's history on the previous hazards of the same session. The
    hazard's own reaction time / jump lead are excluded on purpose (they are consequences)."""
    df = load_table(roots, "hazards")
    df = df.sort_values(["source", "app_run", "run", "hazard_id"]).reset_index(drop=True)
    df["y"] = (df["outcome"] == "Failed").astype(int)
    df["smash"] = (df["outcome"] == "Smashed").astype(int)
    df["session"] = df["source"] + "|" + df["app_run"].astype(str)
    df["group"] = df["session"] + "|" + df["run"].astype(str)   # one group = one run (no leakage across splits)

    df["is_hole"] = (df["type"] == "Hole").astype(int)
    df["is_block"] = (df["type"] == "Block").astype(int)
    df["is_enemy"] = (df["type"] == "Enemy").astype(int)
    df["enemy_speed"] = df["enemy_speed"].fillna(0.0)

    g = df.groupby("session", sort=False)
    df["prev_fail_rate8"] = g["y"].transform(lambda s: s.shift(1).rolling(8, min_periods=1).mean())
    df["prev_smash_rate8"] = g["smash"].transform(lambda s: s.shift(1).rolling(8, min_periods=1).mean())
    df["prev_reaction6"] = g["reaction_s"].transform(lambda s: s.shift(1).rolling(6, min_periods=1).mean())
    last_fail = g["y"].transform(lambda s: s.shift(1).fillna(0).cumsum())
    df["prev_streak"] = df.groupby([df["session"], last_fail]).cumcount()

    df["prev_fail_rate30"] = g["y"].transform(lambda s: s.shift(1).rolling(30, min_periods=1).mean())
    # Consistency of the jump timing on previous hazards (skill proxy); the hazard's own lead is excluded.
    df["prev_lead_std10"] = g["jump_lead"].transform(lambda s: s.shift(1).rolling(10, min_periods=3).std())

    fills = {"prev_reaction6": float(df["prev_reaction6"].median()),
             "prev_lead_std10": float(df["prev_lead_std10"].median())}
    df["has_reaction"] = df["prev_reaction6"].notna().astype(int)
    df["prev_fail_rate30"] = df["prev_fail_rate30"].fillna(0.0)
    df["prev_lead_std10"] = df["prev_lead_std10"].fillna(fills["prev_lead_std10"])
    df["prev_reaction6"] = df["prev_reaction6"].fillna(fills["prev_reaction6"])
    df["prev_fail_rate8"] = df["prev_fail_rate8"].fillna(0.0)
    df["prev_smash_rate8"] = df["prev_smash_rate8"].fillna(0.0)
    df["visible_t"] = df["visible_t"].fillna(0.0)
    df.attrs["fills"] = fills   # values the game must use for missing features (exported with the model)
    return df


# ----------------------------------------------------------------------------- item models (mode B)
ITEM_STATE = ["level_at_offer", "pre_streak", "pre_success_rate", "pre_avg_reaction",
              "pre_short_runs_last3", "pre_last_run_s", "has_last_run",
              # personalisation: how this player reacted to the previous offers of the session
              "hist_n", "hist_accept", "hist_accept_plus", "hist_accept_minus"]
ITEM_ACTION = ["sign", "intensity"]


def build_item_dataset(roots):
    """One row per (+)/(-) item that the player decided on (accepted or ignored)."""
    df = load_table(roots, "items")
    df = df[df["decision"].isin(["Accepted", "Ignored"])].copy()
    df["session"] = df["source"] + "|" + df["app_run"].astype(str)
    df["group"] = df["session"] + "|" + df["run"].astype(str)
    df["sign"] = np.where(df["kind"] == "Plus", 1.0, -1.0)
    df["accepted"] = (df["decision"] == "Accepted").astype(int)
    df["has_last_run"] = (df["pre_last_run_s"] >= 0).astype(int)
    fills = {"pre_last_run_s": float(df.loc[df["pre_last_run_s"] >= 0, "pre_last_run_s"].median()),
             "pre_success_rate": float(df["pre_success_rate"].median()),
             "pre_avg_reaction": float(df["pre_avg_reaction"].median())}
    df["pre_last_run_s"] = df["pre_last_run_s"].where(df["pre_last_run_s"] >= 0, fills["pre_last_run_s"])
    df["pre_success_rate"] = df["pre_success_rate"].fillna(fills["pre_success_rate"])
    df["pre_avg_reaction"] = df["pre_avg_reaction"].fillna(fills["pre_avg_reaction"])
    df["has_post"] = (df["post_hazards"] > 0).astype(int)

    # Personalisation features: smoothed acceptance rate on PREVIOUS items of the same session
    # (overall, and separately for (+) and (-) items). Prior 0.4 with weight 2 for the first offers.
    df = df.sort_values(["source", "app_run", "run", "offer_t"]).reset_index(drop=True)
    g = df.groupby("session", sort=False)

    def smoothed(sub_acc, sub_cnt):
        return (sub_acc + 0.8) / (sub_cnt + 2.0)

    df["hist_n"] = g.cumcount()
    acc_before = g["accepted"].cumsum() - df["accepted"]
    df["hist_accept"] = smoothed(acc_before, df["hist_n"])
    for name, mask in (("plus", df["sign"] > 0), ("minus", df["sign"] < 0)):
        cnt = mask.astype(int).groupby(df["session"]).cumsum() - mask.astype(int)
        acc = (df["accepted"] * mask.astype(int)).groupby(df["session"]).cumsum() - df["accepted"] * mask.astype(int)
        df["hist_accept_" + name] = smoothed(acc, cnt)
    df.attrs["fills"] = fills
    return df


# ----------------------------------------------------------------------------- splitting & metrics
def group_split(df, seed=0, fractions=(0.6, 0.2, 0.2)):
    """Train / validation / test split where every group (run) stays on one side."""
    rng = np.random.RandomState(seed)
    groups = np.array(list(df["group"].unique()))
    rng.shuffle(groups)
    n = len(groups)
    a = int(fractions[0] * n)
    b = int((fractions[0] + fractions[1]) * n)
    parts = [set(groups[:a]), set(groups[a:b]), set(groups[b:])]
    return [df["group"].isin(p).values for p in parts]


def best_threshold(y, p):
    """Threshold maximising F1 on (y, p)."""
    from sklearn.metrics import precision_recall_curve
    prec, rec, thr = precision_recall_curve(y, p)
    f1 = 2 * prec * rec / np.maximum(prec + rec, 1e-9)
    i = int(np.nanargmax(f1[:-1])) if len(thr) else 0
    return float(thr[i]) if len(thr) else 0.5


def binary_metrics(y, p, thr):
    from sklearn.metrics import (average_precision_score, brier_score_loss, confusion_matrix, f1_score,
                                 log_loss, precision_score, recall_score, roc_auc_score)
    y = np.asarray(y)
    p = np.clip(np.asarray(p), 1e-6, 1 - 1e-6)
    pred = (p >= thr).astype(int)
    out = {
        "n": int(len(y)), "positives": int(y.sum()), "base_rate": float(y.mean()),
        "log_loss": float(log_loss(y, p, labels=[0, 1])),
        "brier": float(brier_score_loss(y, p)),
        "threshold": float(thr),
        "precision": float(precision_score(y, pred, zero_division=0)),
        "recall": float(recall_score(y, pred, zero_division=0)),
        "f1": float(f1_score(y, pred, zero_division=0)),
        "confusion_matrix": confusion_matrix(y, pred, labels=[0, 1]).tolist(),
    }
    if len(np.unique(y)) == 2:
        out["roc_auc"] = float(roc_auc_score(y, p))
        out["pr_auc"] = float(average_precision_score(y, p))
    return out


# ----------------------------------------------------------------------------- MLP (PyTorch)
class Standardizer:
    def __init__(self):
        self.mean = None
        self.std = None

    def fit(self, X):
        self.mean = X.mean(axis=0)
        self.std = np.where(X.std(axis=0) < 1e-8, 1.0, X.std(axis=0))
        return self

    def transform(self, X):
        return ((X - self.mean) / self.std).astype(np.float32)

    def to_json(self):
        return {"mean": self.mean.tolist(), "std": self.std.tolist()}


def train_mlp(Xtr, ytr, Xva, yva, hidden=(32, 16), epochs=300, lr=2e-3, weight_decay=1e-4, patience=30,
              seed=0, batch_size=256):
    """Small MLP for binary classification; early stopping on validation loss.
    Returns (model, history) with history = {"train_loss": [...], "val_loss": [...]}."""
    import torch
    from torch import nn

    torch.manual_seed(seed)
    np.random.seed(seed)
    layers, d = [], Xtr.shape[1]
    for h in hidden:
        layers += [nn.Linear(d, h), nn.ReLU()]
        d = h
    layers += [nn.Linear(d, 1)]
    model = nn.Sequential(*layers)
    opt = torch.optim.Adam(model.parameters(), lr=lr, weight_decay=weight_decay)
    loss_fn = nn.BCEWithLogitsLoss()

    xt, yt = torch.tensor(Xtr), torch.tensor(ytr, dtype=torch.float32).unsqueeze(1)
    xv, yv = torch.tensor(Xva), torch.tensor(yva, dtype=torch.float32).unsqueeze(1)
    hist = {"train_loss": [], "val_loss": []}
    best, best_state, bad = float("inf"), None, 0

    for _ in range(epochs):
        model.train()
        perm = torch.randperm(len(xt))
        total = 0.0
        for i in range(0, len(xt), batch_size):
            idx = perm[i:i + batch_size]
            opt.zero_grad()
            loss = loss_fn(model(xt[idx]), yt[idx])
            loss.backward()
            opt.step()
            total += loss.item() * len(idx)
        model.eval()
        with torch.no_grad():
            vloss = loss_fn(model(xv), yv).item()
        hist["train_loss"].append(total / len(xt))
        hist["val_loss"].append(vloss)
        if vloss < best - 1e-5:
            best, bad = vloss, 0
            best_state = {k: v.clone() for k, v in model.state_dict().items()}
        else:
            bad += 1
            if bad >= patience:
                break
    model.load_state_dict(best_state)
    return model, hist


def predict_mlp(model, X):
    import torch
    model.eval()
    with torch.no_grad():
        return torch.sigmoid(model(torch.tensor(X))).numpy().ravel()


def save_json(obj, name):
    path = os.path.join(ARTIFACTS, name)
    with open(path, "w") as f:
        json.dump(obj, f, indent=2)
    return path
