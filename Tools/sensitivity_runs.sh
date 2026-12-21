#!/bin/bash
# Sensitivity analyses grounded in the literature review (see docs/JUSTIFICATION_DES_CHOIX.md):
#  1. human-like perception delays (+0.07 s on every bot profile; human simple reaction time ~0.20-0.23 s)
#  2. target failure probability 8 % and 16 % for the Flow regulator (12 % = baseline in ml/runs/regulators)
# Usage: Tools/sensitivity_runs.sh [game-minutes=60] [seed=5]    (BATCH_PROJECT=<dir> if the editor is open)
cd "$(dirname "$0")/.."
MIN="${1:-60}"; SEED="${2:-5}"
for cfg in A_fixedmid A_rules A_ml A_flow A_agent; do
  for prof in novice intermediate expert; do
    echo "== delay+0.07 $prof $cfg"
    RUNNER_BOT_DELAY_ADD=0.07 Tools/generate_bot_data.sh "$prof" "$cfg" "$MIN" "$SEED" ml/runs/sens_delay | tail -1 | cut -c1-10
  done
done
for t in 0.08 0.16; do
  for prof in novice intermediate expert; do
    echo "== target $t $prof A_flow"
    RUNNER_TARGET_FAILURE=$t Tools/generate_bot_data.sh "$prof" A_flow "$MIN" "$SEED" "ml/runs/sens_target_$t" | tail -1 | cut -c1-10
  done
done
echo ALL DONE
