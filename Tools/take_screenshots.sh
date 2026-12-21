#!/bin/bash
# Builds a standalone player and lets a simulated player take the report screenshots (menu, both modes,
# game over, experiment screens) into docs/screenshots. Usage: Tools/take_screenshots.sh
# Set BATCH_PROJECT=<dir> when the editor is open on the project.
cd "$(dirname "$0")/.."
VER=$(grep '^m_EditorVersion:' ProjectSettings/ProjectVersion.txt | head -1 | sed 's/m_EditorVersion: //')
UNITY="/Applications/Unity/Hub/Editor/$VER/Unity.app/Contents/MacOS/Unity"
PROJ="$PWD"
if [ -n "$BATCH_PROJECT" ]; then Tools/sync_batch_project.sh "$BATCH_PROJECT" >/dev/null || exit 1; PROJ="$BATCH_PROJECT"; fi
BUILD="$PWD/Build/RunnerDDA_shots.app"; OUT="$PWD/docs/screenshots"
rm -rf "$BUILD"; mkdir -p "$OUT"
BUILD_PATH="$BUILD" "$UNITY" -batchmode -nographics -projectPath "$PROJ" -executeMethod RunnerDDA.EditorTools.BuildTools.BuildStandalone \
  -logFile "/tmp/runner_build_shots.log" || { echo "build failed (see /tmp/runner_build_shots.log)"; exit 1; }
export RUNNER_SCREENSHOT_DIR="$OUT" RUNNER_BOT=intermediate RUNNER_BOT_CONFIG=SHOT RUNNER_BOT_MINUTES=10000 RUNNER_BOT_SEED=7 \
       RUNNER_TELEMETRY_OFF=1 RUNNER_BOT_FAST=0
"$BUILD/Contents/MacOS/Endless Runner DDA" -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -logFile /tmp/runner_shots.log
ls -la "$OUT"
