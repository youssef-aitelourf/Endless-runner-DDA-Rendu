#!/bin/bash
# Trains the ML-Agents mode-B item proposal agent (PPO) against simulated players, then bundles the model.
# Usage: Tools/train_item_agent.sh [run-id=item_ppo] [num-envs=4]
cd "$(dirname "$0")/.."
RUN="${1:-item_ppo}"; ENVS="${2:-4}"
VER=$(grep '^m_EditorVersion:' ProjectSettings/ProjectVersion.txt | head -1 | sed 's/m_EditorVersion: //')
UNITY="/Applications/Unity/Hub/Editor/$VER/Unity.app/Contents/MacOS/Unity"
PROJ="$PWD"
if [ -n "$BATCH_PROJECT" ]; then Tools/sync_batch_project.sh "$BATCH_PROJECT" >/dev/null || exit 1; PROJ="$BATCH_PROJECT"; fi
BUILD="$PWD/Build/RunnerDDA_train.app"
rm -rf "$BUILD"
echo "== building the training player"
BUILD_PATH="$BUILD" "$UNITY" -batchmode -nographics -projectPath "$PROJ" -executeMethod RunnerDDA.EditorTools.BuildTools.BuildStandalone \
  -logFile "ml/agents/item_build.log" || { echo "build failed, see ml/agents/item_build.log"; exit 1; }
echo "== training item agent ($ENVS environments)"
export RUNNER_ITEM_TRAIN=1 RUNNER_TELEMETRY_OFF=1 RUNNER_BOT=intermediate RUNNER_BOT_CONFIG=B_agent_train \
       RUNNER_BOT_MINUTES=100000000 RUNNER_BOT_SEED=7 RUNNER_ITEM_EXPLORE=0 RUNNER_ITEM_POLICY=agent
ml/.venv-agents/bin/mlagents-learn ml/agents/item_ppo.yaml --env="$BUILD" --run-id="$RUN" --num-envs="$ENVS" \
  --no-graphics --time-scale=1 --results-dir=ml/agents/results --force
STATUS=$?
MODEL="ml/agents/results/$RUN/ItemAgent.onnx"
if [ -f "$MODEL" ]; then cp "$MODEL" Assets/Resources/Models/item_agent.onnx && echo "model bundled: Assets/Resources/Models/item_agent.onnx"; fi
exit $STATUS
