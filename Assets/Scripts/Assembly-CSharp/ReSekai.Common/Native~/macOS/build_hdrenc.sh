#!/bin/sh
# build_hdrenc.sh <output path of resekai-hdrenc> : builds the small encoder the recorder uses for Dolby Vision videos
# (resekai-hdrenc.swift: raw 10-bit HLG frames in, H.265 MP4 with Dolby Vision 8.4 metadata out, through Apple's own
# encoder). Needs the Xcode command line tools (swiftc). ReSekaiMacBuild runs it after a macOS build of an app that has
# the player's recorder; without the tool the app only loses the Dolby Vision choice.
set -e
here="$(cd "$(dirname "$0")" && pwd)"
out="$1"
[ -n "$out" ] || { echo "usage: build_hdrenc.sh <output resekai-hdrenc>" >&2; exit 2; }
mkdir -p "$(dirname "$out")"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
swiftc -O -suppress-warnings -target arm64-apple-macos11.0 -module-cache-path "$tmp/cache" -o "$out" "$here/resekai-hdrenc.swift"
chmod 755 "$out"
echo "resekai-hdrenc: $(wc -c < "$out" | tr -d ' ') bytes"
