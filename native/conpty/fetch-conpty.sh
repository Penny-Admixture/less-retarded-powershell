#!/bin/bash
# fetch-conpty.sh - VERIFY ONLY for the WezTerm-exact ConPTY files.
# It downloads NOTHING. There is no NuGet package matching the version
# WezTerm ships: Microsoft.Windows.Console.ConPTY 1.22.x was never
# published (the package version list starts at 1.24.260303001), so the
# files can only come from Penny's own WezTerm install, copied read-only.
# This script checks the two files already in this folder against the
# hashes recorded from WezTerm 20250725-073938-dd6e5bd2 and prints the
# Windows copy command to re-fetch them if they are missing or wrong.
# ASCII only. Needs sha256sum + stat.
set -eu
DIR="$(cd "$(dirname "$0")" && pwd)"
EXPECT_DLL_SHA="375bfb0479b6c53836ab307e3f9fd17bedbd733f2e9690943d0f12e72fb80777"
EXPECT_DLL_BYTES="109104"
EXPECT_OC_SHA="55b18996761c88c351820e82508e05ab0ec2194aeead20724fdfaeedec076ef4"
EXPECT_OC_BYTES="1153064"
FAIL=0
check_one() {
  local name="$1" expect_sha="$2" expect_bytes="$3"
  local path="$DIR/$name"
  if [ ! -f "$path" ]; then
    echo "MISSING: $name"
    FAIL=1
    return
  fi
  local bytes sha
  bytes="$(stat -c '%s' "$path")"
  sha="$(sha256sum "$path" | cut -d' ' -f1)"
  if [ "$bytes" != "$expect_bytes" ]; then
    echo "BAD SIZE: $name is $bytes bytes, expected $expect_bytes"
    FAIL=1
  elif [ "$sha" != "$expect_sha" ]; then
    echo "BAD HASH: $name sha256 $sha, expected $expect_sha"
    FAIL=1
  else
    echo "OK: $name $bytes bytes sha256 $sha"
  fi
}
echo "Verifying WezTerm-exact ConPTY files in $DIR"
check_one "conpty.dll" "$EXPECT_DLL_SHA" "$EXPECT_DLL_BYTES"
check_one "OpenConsole.exe" "$EXPECT_OC_SHA" "$EXPECT_OC_BYTES"
if [ "$FAIL" -ne 0 ]; then
  echo ""
  echo "Files missing or wrong. Re-fetch from a WezTerm 20250725 install"
  echo "(read-only copy out of the install, nothing in it is modified):"
  echo ""
  echo '  copy "C:\Program Files\WezTerm\conpty.dll" native\conpty\conpty.dll'
  echo '  copy "C:\Program Files\WezTerm\OpenConsole.exe" native\conpty\OpenConsole.exe'
  echo ""
  echo "then run this script again to verify the hashes."
  exit 1
fi
echo "Both files verified against WezTerm 20250725-073938-dd6e5bd2."
