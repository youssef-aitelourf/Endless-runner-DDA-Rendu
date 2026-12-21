#!/bin/bash
# Automated 4-condition Williams Latin square pilot (simulated participants, random questionnaire answers).
# Verifies all 4 conditions (Fixed, FlowBased, ItemsOnline/ItemsAgent, ItemsPlacebo) and the analysis script.
# Usage: Tools/pilot_4conditions.sh [items-policy=agent] [game-minutes=30] [block-seconds=120] [out-dir=ml/runs/experiment_4cond_pilot]
cd "$(dirname "$0")/.."
POLICY="${1:-agent}"; MIN="${2:-30}"; BSEC="${3:-120}"; OUT="${4:-ml/runs/experiment_4cond_pilot}"
rm -rf "$OUT"
export RUNNER_EXPERIMENT=auto RUNNER_EXP_PROTOCOL=four_conditions RUNNER_EXP_ITEMS_POLICY="$POLICY" RUNNER_EXP_BLOCK_SECONDS="$BSEC"
for prof in novice intermediate expert; do
  echo "== $prof 4-condition pilot (items=$POLICY)"
  Tools/generate_bot_data.sh "$prof" EXP "$MIN" 41 "$OUT" | tail -1 | cut -c1-12
done
ml/.venv/bin/python ml/analyze_experiment.py "$OUT" --include-sim
