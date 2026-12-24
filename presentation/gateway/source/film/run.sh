#!/bin/bash
# Blender 5.2 on Windows, started from WSL. Needs ../logo/flow.json and rings.json (node flow.mjs, node rings.mjs).
#   bash run.sh film     the 210 frames of the opening film, then ../assets/film.mp4 (about 10 minutes on an RTX 3070)
#   bash run.sh stones   the stones of both marks seen from above, to out/, for ../logo/icons.mjs
# Further options go to scene.py, for example: bash run.sh film w=640 h=360 spp=16
cd "$(dirname "$0")" || exit 1
what=$1; shift
win() { wslpath -w "$PWD/$1"; }
blender() { "${BLENDER:-/mnt/c/Program Files/Blender Foundation/Blender 5.2/blender.exe}" -b --factory-startup -P "$(win "$1")" -- "${@:2}" 2>&1 | grep -E "Error|ENCODED|stones-.*png"; }
mkdir -p out/film
case $what in
  film) blender scene.py data="$(win ../logo)" out="$(win out/film)" w=1920 h=1080 spp=96 mb=1 "$@"; blender encode.py src="$(win out/film)" dst="$(win ../assets)\\film.mp4" q=HIGH "$@" ;;
  stones) for s in fors:blue kalla:teal; do blender scene.py data="$(win ../logo)" out="$(win out)" stones=1120 tag="stones-${s%:*}" mark="${s%:*}" tint="${s#*:}" "$@"; done ;;
  *) sed -n 2,5p run.sh ;;
esac
