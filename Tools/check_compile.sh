#!/bin/bash
# Compiles Assets/Scripts and Assets/Editor with Unity's bundled Roslyn, without opening the
# editor (no license needed). Usage: Tools/check_compile.sh [unity-version]
set -e
cd "$(dirname "$0")/.."
VER="${1:-$(grep '^m_EditorVersion:' ProjectSettings/ProjectVersion.txt | head -1 | sed 's/m_EditorVersion: //')}"
U="/Applications/Unity/Hub/Editor/$VER/Unity.app/Contents/Resources/Scripting"
OUT="$(mktemp -d)"
DOT="$U/NetCoreRuntime/dotnet"
CSC="$U/DotNetSdkRoslyn/csc.dll"
NS="$U/NetStandard/ref/2.1.0/netstandard.dll"
RT=(); for d in "$U"/Managed/UnityEngine/UnityEngine*.dll; do RT+=("-r:$d"); done
ED=(); for d in "$U"/Managed/UnityEngine/UnityEditor*.dll; do ED+=("-r:$d"); done
# Package assemblies (e.g. Unity.InferenceEngine) exist once Unity has opened the project.
LIBDIR="${BATCH_PROJECT:-$PWD}/Library/ScriptAssemblies"
for d in "$LIBDIR"/Unity.*.dll; do
  case "$d" in *Editor*|*Tests*|*BLAS*|*Msagl*|*Tokenization*) ;; *) [ -f "$d" ] && RT+=("-r:$d") ;; esac
done
echo "== runtime scripts"
"$DOT" "$CSC" -nologo -target:library -out:"$OUT/rt.dll" -nowarn:1701,1702 -r:"$NS" "${RT[@]}" \
  -define:ENABLE_LEGACY_INPUT_MANAGER $(find Assets/Scripts -name '*.cs')
echo "== editor scripts"
"$DOT" "$CSC" -nologo -target:library -out:"$OUT/ed.dll" -nowarn:1701,1702 -r:"$NS" "${RT[@]}" "${ED[@]}" \
  -r:"$OUT/rt.dll" -define:UNITY_EDITOR $(find Assets/Editor -name '*.cs')
echo "OK: compiles"
