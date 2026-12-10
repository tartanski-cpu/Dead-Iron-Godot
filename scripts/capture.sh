#!/usr/bin/env bash
# Named pictures of the stage 1 scene, taken on a desktop without a screen (Xvfb, Mesa's
# software Vulkan). Usage: scripts/capture.sh OUT_DIR [name...]   (default: all shots)
# Needs GODOT (the .NET editor binary) and the project imported once (godot --headless --import).
set -euo pipefail
OUT=${1:-/tmp/shots}; shift || true
mkdir -p "$OUT"
GODOT=${GODOT:-godot}
export VK_ICD_FILENAMES=${VK_ICD_FILENAMES:-/usr/share/vulkan/icd.d/lvp_icd.json}
# name = x,height,z,yawDeg,pitchDeg (metres from the chunk's centre; the first truck is at -129, 231)
declare -A SHOTS=(
  [start]=""
  [truck]="-122.0,1.8,233.9,74,-8"
  [trail]="-150,40,300,-20,-18"
  [overview]="-129,260,700,0,-28"
)
NAMES=("$@"); [ ${#NAMES[@]} -eq 0 ] && NAMES=(start truck trail overview)
for n in "${NAMES[@]}"; do
  args=(--shot="$OUT/$n.png"); [ -n "${SHOTS[$n]}" ] && args+=(--view="${SHOTS[$n]}")
  xvfb-run -a -s "-screen 0 1600x900x24" "$GODOT" --path "$(dirname "$0")/.." --xr-mode off --audio-driver Dummy --resolution 1600x900 -- "${args[@]}" 2>&1 | grep -E "saved|ERROR|SCRIPT ERROR|Exception" || true
done
