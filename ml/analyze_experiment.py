#!/usr/bin/env python3
"""Analysis of the human experiment: supports both 2-condition within-subject protocols
(Fixed vs Flow, Flow vs Items, Items vs Placebo) and the 4-condition Williams Latin square
protocol (Fixed, FlowBased, ItemsOnline/ItemsAgent, ItemsPlacebo).

Reads experiment_blocks.csv, questionnaire.csv, preference.csv and free_play.csv written by mode [3].

- 2 conditions: paired Wilcoxon signed-rank test, rank-biserial r, Cohen's dz, 95 % bootstrap CI,
  Holm correction across primary outcomes (tension, flow, balance, continue).
- 3+ conditions (e.g. 4 conditions): omnibus Friedman test (chi2, p, Kendall's W) with Holm
  correction across primary outcomes (tension, flow, balance, continue, control), followed by
  pairwise Wilcoxon post-hoc tests with Holm correction and Cohen's dz.

Participants named sim_* are simulated (their questionnaire answers are random): excluded unless
--include-sim is passed (only to test this script).

Usage: python analyze_experiment.py <telemetry_dir> [...] [--include-sim]
"""
import itertools
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd
from scipy import stats

import common as C

args = [a for a in sys.argv[1:] if not a.startswith("--")]
include_sim = "--include-sim" in sys.argv
if not args:
    raise SystemExit(__doc__)


def read(name):
    frames = []
    for root in args:
        for dirpath, _, files in os.walk(root):
            if name in files:
                frames.append(pd.read_csv(os.path.join(dirpath, name)))
    if not frames:
        raise SystemExit("no %s under %s" % (name, args))
    df = pd.concat(frames, ignore_index=True)
    if not include_sim:
        df = df[~df.participant.astype(str).str.startswith("sim_")]
    return df


def holm_adjust(pvals):
    """Holm-Bonferroni step-down adjusted p-values for a dict {key: p}."""
    valid = [(k, p) for k, p in pvals.items() if p is not None and not np.isnan(p)]
    valid.sort(key=lambda x: x[1])
    m = len(valid)
    out, running = {}, 0.0
    for i, (k, p) in enumerate(valid):
        running = max(running, min(1.0, (m - i) * p))
        out[k] = running
    return out


blocks, quest = read("experiment_blocks.csv"), read("questionnaire.csv")
try:
    pref = read("preference.csv")
except SystemExit:
    pref = pd.DataFrame(columns=["participant", "preferred_condition"])

BASE_PRIORITY = ["Fixed", "ItemsPlacebo", "FlowBased", "RuleBased", "ItemsOnline", "ItemsAgent", "ItemsML", "ItemsRules"]
conds = sorted(blocks.condition.dropna().unique().tolist(),
               key=lambda c: (BASE_PRIORITY.index(c) if c in BASE_PRIORITY else 99, c))
if len(conds) < 2:
    raise SystemExit("Expected >= 2 conditions in experiment_blocks.csv, found: %s" % conds)

n_part = blocks.participant.nunique()
print("conditions (%d): %s" % (len(conds), ", ".join(conds)))
print("participants: %d   (groups: %s)" % (n_part, blocks.drop_duplicates("participant").group.value_counts().to_dict()))

COMPONENTS = {
    "tension": ["tension_frustrated", "tension_irritable"],
    "flow": ["flow_forgot", "flow_absorbed"],
    "competence": ["competence_successful", "competence_skilful"],
    "challenge": ["challenge_challenged", "challenge_effort"],
    "negative_affect": ["negative_bored", "negative_tiresome"],
    "positive_affect": ["positive_content", "positive_good"],
}
for name, cols in COMPONENTS.items():
    quest[name] = quest[cols].mean(axis=1)
ITEMS = list(COMPONENTS) + ["balance", "continue", "noticed", "control"]
OBJ = {"runs": "restarts per block", "fail_rate": "failure rate per hazard",
       "mean_run_s": "mean run duration (s)", "best_score": "best score"}
PRIMARY = ["tension", "flow", "balance", "continue", "control"] if len(conds) >= 3 else ["tension", "flow", "balance", "continue"]

wide = {}
for col in ITEMS:
    wide[col] = quest.pivot_table(index="participant", columns="condition", values=col)
for col in OBJ:
    wide[col] = blocks.pivot_table(index="participant", columns="condition", values=col)


# ===================================================================== 2-CONDITION ANALYSIS
if len(conds) == 2:
    COND_A, COND_B = conds[0], conds[1]

    def paired(col):
        p = wide[col].reindex(columns=[COND_A, COND_B]).dropna()
        if len(p) < 2:
            return None
        d = (p[COND_B] - p[COND_A]).values
        out = {"outcome": col, "n": len(d), "mean_a": p[COND_A].mean(), "mean_b": p[COND_B].mean(),
               "mean_diff": d.mean(), "dz": d.mean() / d.std(ddof=1) if d.std(ddof=1) > 0 else float("nan")}
        rng = np.random.RandomState(0)
        boot = [rng.choice(d, len(d)).mean() for _ in range(10000)]
        out["ci_low"], out["ci_high"] = np.percentile(boot, [2.5, 97.5])
        nz = d[d != 0]
        if len(nz) >= 1:
            try:
                w = stats.wilcoxon(nz)
                out["p"] = float(w.pvalue)
                ranks = stats.rankdata(np.abs(nz))
                out["r_rank_biserial"] = float((ranks[nz > 0].sum() - ranks[nz < 0].sum()) / ranks.sum())
            except ValueError:
                out["p"] = float("nan")
        else:
            out["p"] = 1.0
            out["r_rank_biserial"] = 0.0
        return out

    res = [r for r in (paired(c) for c in ITEMS + list(OBJ)) if r]
    df = pd.DataFrame(res)
    adj = holm_adjust({r["outcome"]: r["p"] for r in res if r["outcome"] in PRIMARY})
    df["p_holm_primary"] = df["outcome"].map(adj)
    df["primary"] = df["outcome"].isin(PRIMARY)
    pd.set_option("display.width", 220)
    print("\nPaired comparison (%s - %s):" % (COND_B, COND_A))
    print(df[["outcome", "primary", "n", "mean_a", "mean_b", "mean_diff", "ci_low", "ci_high", "dz",
              "r_rank_biserial", "p", "p_holm_primary"]].round(3).to_string(index=False))
    df.to_csv(os.path.join(C.ARTIFACTS, "experiment_results.csv"), index=False)

    if len(pref):
        v = pref.preferred_condition.value_counts().to_dict()
        ad, fx = v.get(COND_B, 0), v.get(COND_A, 0)
        print("\npreference: %s %d, %s %d, no difference %d" % (COND_B, ad, COND_A, fx, v.get("none", 0)))
        if ad + fx > 0:
            print("  binomial test (H0: 50/50): p = %.3f" % stats.binomtest(ad, ad + fx, 0.5).pvalue)

    try:
        free = read("free_play.csv")
        ad, fx = free[free.chosen_condition == COND_B], free[free.chosen_condition == COND_A]
        print("\nfree play: %d chose to play more; %s %d (mean %.0f s), %s %d (mean %.0f s)" % (
            len(free), COND_B, len(ad), ad.seconds.mean() if len(ad) else float("nan"),
            COND_A, len(fx), fx.seconds.mean() if len(fx) else float("nan")))
    except SystemExit:
        print("\nfree play: no data")

    fig, axes = plt.subplots(1, len(ITEMS) + len(OBJ), figsize=(2.4 * (len(ITEMS) + len(OBJ)), 4))
    for ax, col in zip(axes, ITEMS + list(OBJ)):
        p = wide[col].reindex(columns=[COND_A, COND_B]).dropna()
        if len(p):
            for _, r in p.iterrows():
                ax.plot([0, 1], [r[COND_A], r[COND_B]], color="gray", alpha=0.5, lw=1)
            ax.plot([0, 1], [p[COND_A].mean(), p[COND_B].mean()], color="C3", lw=3)
        ax.set(title=col, xticks=[0, 1], xticklabels=[COND_A, COND_B])
        ax.grid(alpha=0.3)
    fig.suptitle("Within-participant comparison" + ("  [INCLUDES SIMULATED]" if include_sim else ""))
    fig.tight_layout()
    fig.savefig(os.path.join(C.ARTIFACTS, "experiment_results.png"), dpi=130)
    print("\nsaved artifacts/experiment_results.csv and .png")


# ===================================================================== MULTI-CONDITION (e.g. 4 CONDITIONS)
else:
    k = len(conds)
    omni_rows, post_rows = [], []
    for col in ITEMS + list(OBJ):
        p = wide[col].reindex(columns=conds).dropna()
        if len(p) < 2:
            continue
        arrays = [p[c].values for c in conds]
        try:
            stat, pval = stats.friedmanchisquare(*arrays)
            kendall_w = float(stat / (len(p) * (k - 1)))
        except ValueError:
            stat, pval, kendall_w = float("nan"), 1.0, 0.0
        row = {"outcome": col, "primary": col in PRIMARY, "n": len(p),
               "friedman_chi2": float(stat), "kendall_w": kendall_w, "p_friedman": float(pval)}
        for c in conds:
            row["mean_" + c] = float(p[c].mean())
        omni_rows.append(row)

        # Pairwise Wilcoxon post-hoc with Holm correction across the k*(k-1)/2 pairs
        pair_p = {}
        pair_tmp = []
        for ca, cb in itertools.combinations(conds, 2):
            d = (p[cb] - p[ca]).values
            nz = d[d != 0]
            if len(nz) >= 1:
                try:
                    wp = float(stats.wilcoxon(nz).pvalue)
                except ValueError:
                    wp = float("nan")
            else:
                wp = 1.0
            dz = float(d.mean() / d.std(ddof=1)) if d.std(ddof=1) > 0 else float("nan")
            pair_p[(ca, cb)] = wp
            pair_tmp.append({"outcome": col, "cond_a": ca, "cond_b": cb, "n": len(d),
                             "mean_diff": float(d.mean()), "dz": dz, "p_raw": wp})
        adj_pairs = holm_adjust(pair_p)
        for pr in pair_tmp:
            pr["p_holm"] = adj_pairs.get((pr["cond_a"], pr["cond_b"]), float("nan"))
            post_rows.append(pr)

    df = pd.DataFrame(omni_rows)
    adj_prim = holm_adjust({r["outcome"]: r["p_friedman"] for r in omni_rows if r["outcome"] in PRIMARY})
    df["p_holm_primary"] = df["outcome"].map(adj_prim)
    pd.set_option("display.width", 240)
    cols_show = ["outcome", "primary", "n"] + ["mean_" + c for c in conds] + ["friedman_chi2", "kendall_w", "p_friedman", "p_holm_primary"]
    print("\nOmnibus Friedman test across %d conditions:" % k)
    print(df[cols_show].round(3).to_string(index=False))
    df.to_csv(os.path.join(C.ARTIFACTS, "experiment_results.csv"), index=False)

    post_df = pd.DataFrame(post_rows)
    post_df.to_csv(os.path.join(C.ARTIFACTS, "experiment_posthoc.csv"), index=False)
    print("\nKey objective post-hoc pairs (fail_rate & mean_run_s):")
    sub = post_df[post_df.outcome.isin(["fail_rate", "mean_run_s", "control", "flow", "balance"])]
    print(sub.round(3).to_string(index=False))

    if len(pref):
        counts = pref.preferred_condition.value_counts().to_dict()
        print("\npreference counts:", counts)
        obs = [counts.get(c, 0) for c in conds]
        if sum(obs) > 0:
            chi2, p_chi = stats.chisquare(obs)
            print("  chi-square goodness-of-fit across %s: chi2=%.2f, p=%.3f" % (conds, chi2, p_chi))

    try:
        free = read("free_play.csv")
        print("\nfree play by condition:\n", free.groupby("chosen_condition").seconds.agg(["count", "mean"]).round(1).to_string())
    except SystemExit:
        print("\nfree play: no data")

    plot_cols = ["fail_rate", "mean_run_s", "flow", "tension", "balance", "control"]
    plot_cols = [c for c in plot_cols if c in wide]
    fig, axes = plt.subplots(1, len(plot_cols), figsize=(3.2 * len(plot_cols), 4.2))
    for ax, col in zip(axes, plot_cols):
        p = wide[col].reindex(columns=conds).dropna()
        means = [p[c].mean() if len(p) else float("nan") for c in conds]
        ax.bar(range(k), means, color=["C0", "C1", "C2", "C3"][:k])
        ax.set(title=col, xticks=range(k), xticklabels=conds)
        ax.tick_params(axis="x", rotation=25, labelsize=8)
        ax.grid(axis="y", alpha=0.3)
    fig.suptitle("%d-condition Latin square comparison" % k + ("  [INCLUDES SIMULATED]" if include_sim else ""))
    fig.tight_layout()
    fig.savefig(os.path.join(C.ARTIFACTS, "experiment_results.png"), dpi=130)
    print("\nsaved artifacts/experiment_results.csv, experiment_posthoc.csv and experiment_results.png")
