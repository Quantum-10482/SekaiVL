#!/bin/sh
# build.sh <output path of cri_ware_unity.bundle> : builds ReSekai's own stand-in for CRI's "cri_ware_unity" library on macOS
# (arm64): the CRI Atom calls the players make, done with an open HCA decoder and CoreAudio. No CRI code or data is used.
# Needs the Xcode command line tools (clang, python3). ReSekaiMacBuild runs it after every macOS build.
set -e
here="$(cd "$(dirname "$0")" && pwd)"
out="$1"
[ -n "$out" ] || { echo "usage: build.sh <output cri_ware_unity.bundle>" >&2; exit 2; }
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
python3 "$here/gen_native.py" "$here/imports.tsv" "$tmp/entries.c" "$here/rs_audio.c"
clang -arch arm64 -mmacosx-version-min=11.0 -O2 -Wall -Wno-unused-parameter -fvisibility=hidden -bundle -o "$tmp/cri_ware_unity.bundle" \
	"$tmp/entries.c" "$here/rs_audio.c" "$here/rs_spatial.c" "$here/rs_voice.c" "$here/rs_acb.c" "$here/rs_utf.c" "$here/third_party/vgmstream/clhca.c" \
	-framework AudioToolbox -framework CoreAudio
mkdir -p "$(dirname "$out")"
cp "$tmp/cri_ware_unity.bundle" "$out"
echo "built $out"
