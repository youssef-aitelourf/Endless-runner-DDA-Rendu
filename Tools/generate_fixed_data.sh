#!/bin/bash
# Runs where the difficulty level is drawn AT RANDOM for each run (A_fixed): the level is independent of the
# player's skill, so a model trained on them learns the CAUSAL effect of the level on failures. Models trained on
# data where a regulator adapts the level confuse "good player" with "high level" and get the sign wrong.
# Usage: Tools/generate_fixed_data.sh [game-minutes=360] [out-dir=ml/data/bot_fixed] [seed=11]
cd "$(dirname "$0")/.."
MIN="${1:-360}"; OUT="${2:-ml/data/bot_fixed}"; SEED="${3:-11}"
for prof in novice intermediate expert; do
  echo "== $prof A_fixed"
  Tools/generate_bot_data.sh "$prof" A_fixed "$MIN" "$SEED" "$OUT" | tail -1 | cut -c1-12
done
echo ALL DONE
