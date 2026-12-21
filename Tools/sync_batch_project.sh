#!/bin/bash
# Keeps a copy of the Unity project (with its Library cache) for batch runs while the editor is open on the
# original. Usage: Tools/sync_batch_project.sh <copy-dir>
cd "$(dirname "$0")/.."
DEST="$1"; [ -z "$DEST" ] && { echo "usage: $0 <copy-dir>"; exit 1; }
mkdir -p "$DEST"
rsync -a --delete Assets Packages ProjectSettings "$DEST/"
# first copy only: reuse the Library cache so the copy does not re-import everything
[ -d "$DEST/Library" ] || { [ -d Library ] && rsync -a Library "$DEST/"; }
echo "synced -> $DEST"
