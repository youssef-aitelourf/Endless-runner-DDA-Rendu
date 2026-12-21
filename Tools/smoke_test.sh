#!/bin/bash
# Headless smoke test (needs an activated Unity license and the editor closed on this project).
# Plays both game modes for ~25 s each and fails on any logged error. Telemetry written during the
# test is redirected to a temporary folder: your real telemetry is backed up and restored.
cd "$(dirname "$0")/.."
VER=$(grep '^m_EditorVersion:' ProjectSettings/ProjectVersion.txt | head -1 | sed 's/m_EditorVersion: //')
UNITY="/Applications/Unity/Hub/Editor/$VER/Unity.app/Contents/MacOS/Unity"
PROJ="$PWD"
if [ -n "$BATCH_PROJECT" ]; then Tools/sync_batch_project.sh "$BATCH_PROJECT" >/dev/null || exit 1; PROJ="$BATCH_PROJECT"; fi
LOG="${1:-/tmp/runner_smoke.log}"
TEL="$HOME/Library/Application Support/UQAR/Endless Runner DDA/Telemetry"
BAK="$TEL.backup-smoketest"
[ -d "$TEL" ] && mv "$TEL" "$BAK"
"$UNITY" -batchmode -nographics -projectPath "$PROJ" -executeMethod RunnerDDA.EditorTools.SmokeTest.Run -logFile "$LOG" &
PID=$!
# Watchdog: kill the editor if the test does not finish (e.g. a domain reload dropped its callback).
( sleep "${SMOKE_TIMEOUT:-300}"; kill "$PID" 2>/dev/null ) &
WATCH=$!
wait "$PID"; CODE=$?
kill "$WATCH" 2>/dev/null
mkdir -p "${2:-/tmp/runner_smoke_telemetry}"; [ -d "$TEL" ] && cp -R "$TEL/." "${2:-/tmp/runner_smoke_telemetry}/" && rm -rf "$TEL"
[ -d "$BAK" ] && mv "$BAK" "$TEL"
grep -E "\[SmokeTest\]" "$LOG"
echo "exit code: $CODE"
exit $CODE
