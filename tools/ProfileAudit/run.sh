#!/bin/bash
# Offline check of the AI's ability readers on blueprint dumps (docs/COVERAGE_AUDIT.md, "Verification with the real readers").
#   tools/ProfileAudit/run.sh <ManagedDir> <ModDll> <outDir> <out.txt> <blueprint dump folders...>
# --mod-content <mod.dll>: name the libraries the mod needs (TabletopTweaks-Core.dll ...) in MOD_LIBRARIES, separated by colons; they and
# the mod get runnable copies in outDir, and the copy of the mod is the one to pass.
# ManagedDir: the game's Wrath_Data/Managed (plus UnityModManager/UnityModManager.dll); ModDll: a Release build of the mod.
set -euo pipefail
if [ "$#" -lt 5 ]; then
    echo "Usage: $0 <ManagedDir> <ModDll> <outDir> <report.txt> [--allow-failures N] <dump folders...>" >&2
    exit 2
fi
M="$1"; MOD="$2"; OUT="$3"; REPORT="$4"; shift 4
HERE="$(cd "$(dirname "$0")" && pwd)"
dotnet build "$HERE/ProfileAudit.csproj" -c Release -p:ManagedPath="$M" -p:ModDll="$MOD" -o "$OUT" | grep -E " error |Build succeeded" | sort -u
dotnet build "$HERE/../RunnableStubs/RunnableStubs.csproj" -c Release -o "$OUT/stubs" > /dev/null
stub() { dotnet "$OUT/stubs/RunnableStubs.dll" "$@"; }
# reference stubs and engine-bound methods: runnable copies next to the harness only
stub "$M/Assembly-CSharp.dll" "$OUT/Assembly-CSharp.dll" Kingmaker.Localization.LocalizedString::op_Implicit Kingmaker.Localization.LocalizedString::ToString \
   Kingmaker.Utility.ProfileScope::New > /dev/null
stub "$M/UnityEngine.CoreModule.dll" "$OUT/UnityEngine.CoreModule.dll" UnityEngine.ScriptableObject::.ctor UnityEngine.Object::Finalize \
   UnityEngine.AnimationCurve::.ctor UnityEngine.AnimationCurve::Finalize UnityEngine.Gradient::.ctor UnityEngine.Gradient::Finalize \
   UnityEngine.Time::get_frameCount > /dev/null
# ★ v1.0.6 (audit T3): what is left of the engine does nothing instead of throwing: a mod's setup code asks for paths and icons.
ENGINE="$OUT/stubs/engine"; mkdir -p "$ENGINE"
mv "$OUT/UnityEngine.CoreModule.dll" "$ENGINE/"
for f in "$M"/UnityEngine.*Module.dll; do n=$(basename "$f"); [ "$n" = "UnityEngine.CoreModule.dll" ] || stub "$f" "$ENGINE/$n" > /dev/null; done
for f in "$ENGINE"/*.dll; do stub --externals "$f" "$OUT/$(basename "$f")" > /dev/null; done
IFS=: read -r -a LIBRARIES <<< "${MOD_LIBRARIES:-}"
for f in "${LIBRARIES[@]}"; do [ -n "$f" ] && stub --private-access "$f" "$OUT/$(basename "$f")" "$M" Assembly-CSharp > /dev/null; done
[ -d "$M/UnityModManager" ] && cp "$M"/UnityModManager/*.dll "$OUT/"
(cd "$OUT" && dotnet ProfileAudit.dll "$@" "$REPORT")
