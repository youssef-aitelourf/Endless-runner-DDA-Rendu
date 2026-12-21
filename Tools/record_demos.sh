#!/bin/bash
# Records the demo videos (menu + mode A Flow / fixed, mode B items, experiment screens) played by a simulated
# player, into docs/demos/*.mp4. Needs ffmpeg. Usage: Tools/record_demos.sh [seconds per clip]
# Set BATCH_PROJECT=<dir> when the editor is open on the project.
cd "$(dirname "$0")/.."
SECS="${1:-60}"
VER=$(grep '^m_EditorVersion:' ProjectSettings/ProjectVersion.txt | head -1 | sed 's/m_EditorVersion: //')
UNITY="/Applications/Unity/Hub/Editor/$VER/Unity.app/Contents/MacOS/Unity"
PROJ="$PWD"
if [ -n "$BATCH_PROJECT" ]; then Tools/sync_batch_project.sh "$BATCH_PROJECT" >/dev/null || exit 1; PROJ="$BATCH_PROJECT"; fi
BUILD="$PWD/Build/RunnerDDA_demo.app"; OUT="$PWD/docs/demos"; FRAMES="${TMPDIR:-/tmp}/runner_demo_frames"
rm -rf "$BUILD"; mkdir -p "$OUT"
BUILD_PATH="$BUILD" "$UNITY" -batchmode -nographics -projectPath "$PROJ" -executeMethod RunnerDDA.EditorTools.BuildTools.BuildStandalone \
  -logFile "/tmp/runner_build_demo.log" || { echo "build failed (see /tmp/runner_build_demo.log)"; exit 1; }

record() {   # <clip name> <scene> <bot profile>
  rm -rf "$FRAMES"; mkdir -p "$FRAMES"
  RUNNER_RECORD_DIR="$FRAMES" RUNNER_RECORD_SCENE="$2" RUNNER_RECORD_SECONDS="$SECS" RUNNER_BOT="$3" \
  RUNNER_BOT_CONFIG=SHOT RUNNER_BOT_MINUTES=10000 RUNNER_BOT_SEED=7 RUNNER_BOT_FAST=0 RUNNER_TELEMETRY_OFF=1 \
    "$BUILD/Contents/MacOS/Endless Runner DDA" -screen-width 1280 -screen-height 720 -screen-fullscreen 0 \
    -logFile "/tmp/runner_demo_$1.log"
  ffmpeg -y -loglevel error -framerate 30 -i "$FRAMES/f%05d.png" -c:v libx264 -pix_fmt yuv420p -crf 20 \
    -movflags +faststart "$OUT/$1.mp4" && echo "$OUT/$1.mp4 ($(ls "$FRAMES" | wc -l | tr -d ' ') frames)"
}
record 01_modeA_flow_novice  modeA_flow  novice
record 02_modeA_flow_expert  modeA_flow  expert
record 03_modeA_fixe_novice  modeA_fixed novice
record 04_modeB_items        modeB_items intermediate
record 05_experience         experiment  intermediate
rm -rf "$FRAMES"
ls -la "$OUT"
