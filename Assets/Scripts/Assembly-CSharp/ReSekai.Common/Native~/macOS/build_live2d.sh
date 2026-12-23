#!/bin/sh
# build_live2d.sh <output path of Live2DCubismCore.bundle> : builds the macOS (arm64) Live2D core library from Purism Core's
# source (rs_live2d.c). Needs the Xcode command line tools (clang). ReSekaiMacBuild runs it after a macOS build of an app
# that has the library for the other platforms.
set -e
here="$(cd "$(dirname "$0")" && pwd)"
out="$1"
[ -n "$out" ] || { echo "usage: build_live2d.sh <output Live2DCubismCore.bundle>" >&2; exit 2; }
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
clang -arch arm64 -mmacosx-version-min=11.0 -O2 -fvisibility=hidden -bundle -o "$tmp/Live2DCubismCore.bundle" "$here/rs_live2d.c"
mkdir -p "$(dirname "$out")"
cp "$tmp/Live2DCubismCore.bundle" "$out"
echo "built $out"
