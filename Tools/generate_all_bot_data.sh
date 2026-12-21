#!/bin/bash
# Generates the full synthetic dataset: 3 skill profiles x 3 configurations.
# Usage: Tools/generate_all_bot_data.sh [game-minutes-per-config=90] [out-dir=ml/data/bot] [seed=1]
cd "$(dirname "$0")/.."
MIN="${1:-90}"; OUT="${2:-ml/data/bot}"; SEED="${3:-1}"
for cfg in A_dda A_fixed B_items; do
  for prof in novice intermediate expert; do
    echo "== $prof $cfg"
    Tools/generate_bot_data.sh "$prof" "$cfg" "$MIN" "$SEED" "$OUT" | tail -1 | cut -c1-12
  done
done
echo ALL DONE
