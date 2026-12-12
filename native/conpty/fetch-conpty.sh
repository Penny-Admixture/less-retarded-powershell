#!/bin/bash
# fetch-conpty.sh — re-download the pinned Microsoft.Windows.Console.ConPTY
# NuGet package and extract conpty.dll + OpenConsole.exe into this folder.
# ASCII only. Needs curl + unzip.
set -eu
VERSION="1.25.261109001"
PKG="microsoft.windows.console.conpty.${VERSION}.nupkg"
URL="https://api.nuget.org/v3-flatcontainer/microsoft.windows.console.conpty/${VERSION}/${PKG}"
DIR="$(cd "$(dirname "$0")" && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
echo "Downloading $URL"
curl -sL -m 120 -o "$TMP/$PKG" "$URL"
echo "Package sha256:"
sha256sum "$TMP/$PKG"
cd "$TMP" && unzip -o -q "$PKG" "runtimes/win-x64/native/conpty.dll" "build/native/runtimes/x64/OpenConsole.exe"
cp "$TMP/runtimes/win-x64/native/conpty.dll" "$DIR/conpty.dll"
cp "$TMP/build/native/runtimes/x64/OpenConsole.exe" "$DIR/OpenConsole.exe"
echo "Extracted:"
ls -la "$DIR/conpty.dll" "$DIR/OpenConsole.exe"
sha256sum "$DIR/conpty.dll" "$DIR/OpenConsole.exe"
