#!/bin/sh
# Builds PatchVice.exe and PatchVice.msi and writes SHA256SUMS.txt.
set -e
cd "$(dirname "$0")"
./build.sh
wixl -a x64 -o PatchVice.msi PatchVice.wxs
./patch_msi.sh "$PWD/PatchVice.msi"
./sums.sh >/dev/null
echo PACKAGE_OK
