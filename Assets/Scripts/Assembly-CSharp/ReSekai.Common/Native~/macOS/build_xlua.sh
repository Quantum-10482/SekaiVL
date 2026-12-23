#!/bin/sh
# build_xlua.sh <output path of xlua.bundle> : builds the macOS (arm64) xLua library (Lua 5.3.5 + xLua's C side + luasocket)
# from third_party/xlua, the way xLua's own CMakeLists does for macOS. Needs the Xcode command line tools (clang).
# ReSekaiMacBuild runs it after a macOS build of an app that has the library for the other platforms.
set -e
here="$(cd "$(dirname "$0")" && pwd)"
src="$here/third_party/xlua"
out="$1"
[ -n "$out" ] || { echo "usage: build_xlua.sh <output xlua.bundle>" >&2; exit 2; }
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
flags="-arch arm64 -mmacosx-version-min=11.0 -O2 -w -DLUA_USE_MACOSX -I$src -I$src/lua-5.3.5/src"
# The socket files alone get these two, as in xLua's CMakeLists.
for f in "$src"/luasocket/*.c; do
  clang $flags -DLUA_COMPAT_APIINTCASTS -DLUA_LIB -c "$f" -o "$tmp/socket_$(basename "$f" .c).o"
done
clang $flags -bundle -o "$tmp/xlua.bundle" \
  "$src"/xlua.c "$src"/i64lib.c "$src"/memory_leak_checker.c "$src"/lua-5.3.5/src/*.c "$tmp"/socket_*.o
mkdir -p "$(dirname "$out")"
cp "$tmp/xlua.bundle" "$out"
echo "built $out"
