#!/bin/bash
# Mode-B data with random offers and random starting levels (unconfounded training set for item models).
# Usage: Tools/generate_item_data.sh [game-minutes=360] [out-dir=ml/data/bot_items] [explore=1.0] [seed=2]
cd "$(dirname "$0")/.."
MIN="${1:-360}"; OUT="${2:-ml/data/bot_items}"; export RUNNER_ITEM_EXPLORE="${3:-1.0}"; SEED="${4:-2}"
for prof in novice intermediate expert; do
  echo "== $prof B_explore"
  Tools/generate_bot_data.sh "$prof" B_explore "$MIN" "$SEED" "$OUT" | tail -1 | cut -c1-12
done
echo ALL DONE
