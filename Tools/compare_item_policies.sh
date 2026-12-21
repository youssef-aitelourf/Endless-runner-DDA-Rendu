#!/bin/bash
# Closed-loop comparison for mode B (items): random vs rules vs offline ML vs online Flow+perso (and PPO if bundled).
# Usage: Tools/compare_item_policies.sh [game-minutes=60] [out-dir=ml/runs/items] [seed=5]
cd "$(dirname "$0")/.."
MIN="${1:-60}"; OUT="${2:-ml/runs/items}"; SEED="${3:-5}"
CFGS="B_random B_rules B_ml B_online"
if [ -f "Assets/Resources/Models/item_agent.onnx" ]; then CFGS="$CFGS B_agent"; fi
for cfg in $CFGS; do
  for prof in novice intermediate expert; do
    echo "== $prof $cfg"
    Tools/generate_bot_data.sh "$prof" "$cfg" "$MIN" "$SEED" "$OUT" | tail -1 | cut -c1-12
  done
done
echo ALL DONE
