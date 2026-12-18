#!/bin/sh
# Builds PatchVice.exe, PatchViceSvc.exe and PatchVice.msi (the service is inside the MSI), the policy templates
# (PatchVice-ADMX-<version>.zip, see admx-pack.sh) and writes SHA256SUMS.txt.
set -e
cd "$(dirname "$0")"
./build.sh
wixl -a x64 -o PatchVice.msi PatchVice.wxs
./patch_msi.sh "$PWD/PatchVice.msi"
./admx-pack.sh
./sums.sh >/dev/null
echo PACKAGE_OK
