#!/bin/bash
# Generates telemetry with a simulated player (synthetic data for the offline ML pipeline).
# Usage: Tools/generate_bot_data.sh <novice|intermediate|expert> <A_dda|A_fixed|B_items> <game-minutes> <seed> <out-dir>
# Needs an activated Unity license and the editor closed on this project.
cd "$(dirname "$0")/.."
# Unity cannot open a project that is already open in the editor: with BATCH_PROJECT set, the run happens
# on a synced copy of the project (see Tools/sync_batch_project.sh) so the editor can stay open.
PROJ="$PWD"
if [ -n "$BATCH_PROJECT" ]; then Tools/sync_batch_project.sh "$BATCH_PROJECT" >/dev/null || exit 1; PROJ="$BATCH_PROJECT"; fi
PROFILE="${1:-intermediate}"; CONFIG="${2:-A_dda}"; MIN="${3:-30}"; SEED="${4:-1}"; OUT="${5:-ml/data/bot}"
VER=$(grep '^m_EditorVersion:' ProjectSettings/ProjectVersion.txt | head -1 | sed 's/m_EditorVersion: //')
UNITY="/Applications/Unity/Hub/Editor/$VER/Unity.app/Contents/MacOS/Unity"
case "$OUT" in /*) ;; *) OUT="$(pwd)/$OUT" ;; esac
mkdir -p "$OUT"
export RUNNER_ITEM_POLICY="${RUNNER_ITEM_POLICY:-rules}" RUNNER_BOT="$PROFILE" RUNNER_BOT_CONFIG="$CONFIG" RUNNER_BOT_MINUTES="$MIN" RUNNER_BOT_SEED="$SEED"
export RUNNER_TELEMETRY_DIR="$OUT/${PROFILE}_${CONFIG}_s${SEED}" RUNNER_PARTICIPANT="bot_${PROFILE}"
"$UNITY" -batchmode -nographics -projectPath "$PROJ" -executeMethod RunnerDDA.EditorTools.BotBatch.Run \
  -logFile "${OUT}/${PROFILE}_${CONFIG}_s${SEED}.log"
echo "exit $? -> $RUNNER_TELEMETRY_DIR"
