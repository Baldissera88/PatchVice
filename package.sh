#!/bin/sh
# Builds PatchVice.exe, PatchViceSvc.exe and PatchVice.msi (the service is inside the MSI) and writes SHA256SUMS.txt.
set -e
cd "$(dirname "$0")"
./build.sh
wixl -a x64 -o PatchVice.msi PatchVice.wxs
./patch_msi.sh "$PWD/PatchVice.msi"
./sums.sh >/dev/null
echo PACKAGE_OK
