#!/bin/bash
# Trains the ML-Agents difficulty agent (PPO) against the simulated players, then bundles the model.
# Usage: Tools/train_agent.sh [run-id=dda_ppo] [num-envs=4]
# Needs: the Python 3.10 environment ml/.venv-agents (see ml/README.md), a Unity license, and, if the editor
# is open, BATCH_PROJECT=<dir> (the build runs on a copy of the project).
cd "$(dirname "$0")/.."
RUN="${1:-dda_ppo}"; ENVS="${2:-4}"
VER=$(grep '^m_EditorVersion:' ProjectSettings/ProjectVersion.txt | head -1 | sed 's/m_EditorVersion: //')
UNITY="/Applications/Unity/Hub/Editor/$VER/Unity.app/Contents/MacOS/Unity"
PROJ="$PWD"
if [ -n "$BATCH_PROJECT" ]; then Tools/sync_batch_project.sh "$BATCH_PROJECT" >/dev/null || exit 1; PROJ="$BATCH_PROJECT"; fi
BUILD="$PWD/Build/RunnerDDA_train.app"
rm -rf "$BUILD"
echo "== building the training player"
BUILD_PATH="$BUILD" "$UNITY" -batchmode -nographics -projectPath "$PROJ" -executeMethod RunnerDDA.EditorTools.BuildTools.BuildStandalone \
  -logFile "ml/agents/build.log" || { echo "build failed, see ml/agents/build.log"; exit 1; }
echo "== training ($ENVS environments)"
export RUNNER_TRAIN=1 RUNNER_TELEMETRY_OFF=1 RUNNER_BOT=intermediate RUNNER_BOT_CONFIG=A_agent_train \
       RUNNER_BOT_MINUTES=100000000 RUNNER_BOT_SEED=3
ml/.venv-agents/bin/mlagents-learn ml/agents/dda_ppo.yaml --env="$BUILD" --run-id="$RUN" --num-envs="$ENVS" \
  --no-graphics --time-scale=1 --results-dir=ml/agents/results --force
STATUS=$?
MODEL="ml/agents/results/$RUN/DifficultyAgent.onnx"
if [ -f "$MODEL" ]; then cp "$MODEL" Assets/Resources/Models/difficulty_agent.onnx && echo "model bundled: Assets/Resources/Models/difficulty_agent.onnx"; fi
exit $STATUS
