#!/usr/bin/env bash
# Fetches the Godot OpenXR Vendors plugin (the Quest's OpenXR loader and Meta features), pinned
# by version and checksum, into addons/. It is not kept in the repo (about 80 MB of binaries
# for every platform); CI and a fresh checkout run this once.
set -euo pipefail
VERSION=5.2.0-stable
SHA256=2a3958fff0de2dbdc4f1a036b5e4cfcea12ae7e45f8deebf4b45e5e9718c4e35
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
[ -f "$ROOT/addons/godotopenxrvendors/.version" ] && [ "$(cat "$ROOT/addons/godotopenxrvendors/.version")" = "$VERSION" ] && exit 0
TMP="$(mktemp -d)"
curl -sSL -o "$TMP/v.zip" "https://github.com/GodotVR/godot_openxr_vendors/releases/download/$VERSION/godotopenxrvendorsaddon.zip"
echo "$SHA256  $TMP/v.zip" | sha256sum -c -
unzip -q "$TMP/v.zip" -d "$TMP/x"
rm -rf "$ROOT/addons/godotopenxrvendors"
mkdir -p "$ROOT/addons"
mv "$TMP/x/asset/addons/godotopenxrvendors" "$ROOT/addons/"
echo "$VERSION" > "$ROOT/addons/godotopenxrvendors/.version"
rm -rf "$TMP"
echo "OpenXR vendors plugin $VERSION in addons/"
