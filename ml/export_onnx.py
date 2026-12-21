#!/usr/bin/env python3
"""Exports the trained MLPs to ONNX for Unity (Inference Engine / Sentis).

Each ONNX graph takes the RAW feature vector (the standardisation is baked into the graph) and
returns a probability, so the game only has to build the features in the order given in
model_meta.json. The export is verified against PyTorch with onnxruntime, and a few
(features -> expected probability) pairs are written into model_meta.json so Unity can check
its own predictions (parity test).

Usage: python export_onnx.py [unity_models_dir]
       default: ../Assets/Resources/Models
"""
import json
import os
import sys

import numpy as np
import onnxruntime as ort
import torch
from torch import nn

import common as C

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(C.HERE, "..", "Assets", "Resources", "Models")
os.makedirs(OUT, exist_ok=True)


class Wrapped(nn.Module):
    """standardise -> MLP -> sigmoid, in one graph."""

    def __init__(self, hidden, n_in, mean, std):
        super().__init__()
        layers, d = [], n_in
        for h in hidden:
            layers += [nn.Linear(d, h), nn.ReLU()]
            d = h
        layers += [nn.Linear(d, 1)]
        self.net = nn.Sequential(*layers)
        self.register_buffer("mean", torch.tensor(mean, dtype=torch.float32))
        self.register_buffer("std", torch.tensor(std, dtype=torch.float32))

    def forward(self, x):
        return torch.sigmoid(self.net((x - self.mean) / self.std))


def load_wrapped(weights_path, hidden, n_in, scaler):
    m = Wrapped(hidden, n_in, scaler["mean"], scaler["std"])
    state = torch.load(weights_path, map_location="cpu")
    m.net.load_state_dict({k: v for k, v in state.items()})   # keys are "0.weight", "2.weight", ...
    m.eval()
    return m


def export(model, n_in, name, sample):
    path = os.path.join(OUT, name + ".onnx")
    dummy = torch.zeros(1, n_in)
    kwargs = dict(input_names=["features"], output_names=["probability"],
                  dynamic_axes={"features": {0: "batch"}, "probability": {0: "batch"}}, opset_version=13)
    try:
        torch.onnx.export(model, dummy, path, dynamo=False, **kwargs)
    except TypeError:
        torch.onnx.export(model, dummy, path, **kwargs)

    # verification: onnxruntime vs PyTorch on the sample rows
    sess = ort.InferenceSession(path, providers=["CPUExecutionProvider"])
    got = sess.run(None, {"features": sample.astype(np.float32)})[0].ravel()
    with torch.no_grad():
        ref = model(torch.tensor(sample, dtype=torch.float32)).numpy().ravel()
    diff = float(np.abs(got - ref).max())
    print("%-18s opset %d  rows %d  max |onnx - torch| = %.2e  (%d bytes)" % (
        name, 13, len(sample), diff, os.path.getsize(path)))
    assert diff < 1e-5, "ONNX export does not match PyTorch"
    return got


meta = {"models": {}}

# ---- failure model (mode A)
fm = json.load(open(os.path.join(C.ARTIFACTS, "failure_mlp_meta.json")))
feats = fm["features"]
net = load_wrapped(os.path.join(C.ARTIFACTS, "failure_mlp.pt"), fm["hidden"], len(feats), fm["scaler"])
df = C.build_hazard_dataset([os.path.join(C.HERE, "data")])
rows = df[feats].values[np.linspace(0, len(df) - 1, 6).astype(int)]
exp = export(net, len(feats), "failure_model", rows)
meta["models"]["failure"] = {
    "file": "failure_model", "features": feats, "threshold": fm["threshold"], "fills": fm["fills"],
    "parity": [{"features": r.tolist(), "expected": float(e)} for r, e in zip(rows, exp)]}

# ---- item models (mode B)
im = json.load(open(os.path.join(C.ARTIFACTS, "item_models_meta.json")))
items = C.build_item_dataset([os.path.join(C.HERE, "data")])
for key, fname in (("acceptance", "item_acceptance"), ("risk", "item_risk")):
    info = im[key]
    feats = info["features"]
    weights = os.path.join(C.ARTIFACTS, "item_acceptance_mlp.pt" if key == "acceptance" else "item_risk_mlp.pt")
    net = load_wrapped(weights, info["hidden"], len(feats), info["scaler"])
    rows = items[feats].values[np.linspace(0, len(items) - 1, 6).astype(int)]
    exp = export(net, len(feats), fname, rows)
    meta["models"][key] = {
        "file": fname, "features": feats,
        "parity": [{"features": r.tolist(), "expected": float(e)} for r, e in zip(rows, exp)]}
meta["item_fills"] = im["fills"]
meta["target_risk"] = im["target_risk"]

with open(os.path.join(OUT, "model_meta.json"), "w") as f:
    json.dump(meta, f, indent=2)
print("exported to", os.path.abspath(OUT))
