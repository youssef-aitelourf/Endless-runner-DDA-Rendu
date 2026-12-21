#!/usr/bin/env python3
"""Does the failure model say that a higher difficulty level raises the risk of failing?

A closed-loop regulator is only sound if P(fail) increases with the level. This script shows the
model's partial dependence on the level (typical player, one curve per hazard type) and the raw
failure rate by level, overall and in the runs where the level was drawn at random (A_fixed).

Usage: python level_effect.py [model_prefix]   (default: failure_mlp, the model used in the game)
"""
import json
import os
import sys

import numpy as np
import pandas as pd
import torch
from torch import nn

import common as C

prefix = sys.argv[1] if len(sys.argv) > 1 else "failure_mlp"
meta = json.load(open(os.path.join(C.ARTIFACTS, prefix + "_meta.json")))
feats = meta["features"]


class Net(nn.Module):
    def __init__(self, hidden, n, mean, std):
        super().__init__()
        layers, d = [], n
        for h in hidden:
            layers += [nn.Linear(d, h), nn.ReLU()]
            d = h
        layers += [nn.Linear(d, 1)]
        self.net = nn.Sequential(*layers)
        self.m = torch.tensor(mean, dtype=torch.float32)
        self.s = torch.tensor(std, dtype=torch.float32)

    def forward(self, x):
        return torch.sigmoid(self.net((x - self.m) / self.s))


net = Net(meta["hidden"], len(feats), meta["scaler"]["mean"], meta["scaler"]["std"])
net.net.load_state_dict(torch.load(os.path.join(C.ARTIFACTS, prefix + ".pt")))
net.eval()


def level_params(t):
    lerp = lambda a, b: a + (b - a) * t
    return dict(speed=lerp(5.0, 10.5), hole=lerp(2.0, 3.8), enemy_speed=lerp(1.5, 3.5),
                bw=int(round(min(3, max(1, lerp(1, 3))))), bh=1 if t < 0.45 else 2)


df = C.build_hazard_dataset([os.path.join(C.HERE, "data")])
med = df[feats].astype(float).median()
levels = [0.05, 0.2, 0.35, 0.5, 0.65, 0.8, 0.95]
print("level            ", levels)
for typ in ("hole", "block", "enemy"):
    out = []
    for L in levels:
        p = level_params(L)
        x = med.copy()
        x["is_hole"], x["is_block"], x["is_enemy"] = float(typ == "hole"), float(typ == "block"), float(typ == "enemy")
        x["level"], x["run_speed"] = L, p["speed"]
        x["size_w"] = min(p["hole"], 0.7 * p["speed"] * 0.757) if typ == "hole" else ((1 + p["bw"]) / 2 if typ == "block" else 1.0)
        x["size_h"] = 0.0 if typ == "hole" else ((1 + p["bh"]) / 2 if typ == "block" else 1.0)
        x["enemy_speed"] = p["enemy_speed"] if typ == "enemy" else 0.0
        with torch.no_grad():
            out.append(round(float(net(torch.tensor(x[feats].values.astype(np.float32)[None, :]))), 3))
    print("P(fail) %-6s    " % typ, out)

df["lb"] = pd.cut(df.level, [0, .2, .4, .6, .8, 1.0])
print("\nobserved failure rate by level bin")
print("  all runs   :", df.groupby("lb", observed=True).y.mean().round(3).to_dict())
fx = df[df.source.str.contains("A_fixed")]
print("  A_fixed    :", fx.groupby("lb", observed=True).y.mean().round(3).to_dict(), "(%d hazards, %d failures)" % (len(fx), fx.y.sum()))
