#!/bin/bash
# Closed-loop comparison (A- level): fixed level 0.5 vs rule-based DDA vs ML DDA, 3 skill profiles.
# Usage: Tools/compare_regulators.sh [game-minutes=60] [out-dir=ml/runs/regulators] [seed=5]
# Set BATCH_PROJECT=<dir> to run on a copy of the project while the editor is open.
cd "$(dirname "$0")/.."
MIN="${1:-60}"; OUT="${2:-ml/runs/regulators}"; SEED="${3:-5}"
for cfg in A_fixedmid A_rules A_ml A_flow A_agent; do
  for prof in novice intermediate expert; do
    echo "== $prof $cfg"
    Tools/generate_bot_data.sh "$prof" "$cfg" "$MIN" "$SEED" "$OUT" | tail -1 | cut -c1-12
  done
done
echo ALL DONE
