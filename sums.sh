#!/bin/sh
# Writes SHA256SUMS.txt next to PatchVice.msi, PatchVice.exe, PatchViceSvc.exe and PatchVice-ADMX-<version>.zip, as sha256sum writes it: "<hash>  <file>" lines.
# It lists the files of a release. PatchVice checks an update against it.
set -e
cd "$(dirname "$0")"
for f in PatchVice.msi PatchVice.exe PatchViceSvc.exe; do
  [ -f "$f" ] || { echo "$f was not found." >&2; exit 1; }
done
ver=$(sed -n 's/.*AssemblyInformationalVersion("\([^"]*\)").*/\1/p' src/AssemblyInfo.cs | head -n 1)
zip=PatchVice-ADMX-$ver.zip
[ -f "$zip" ] || { echo "$zip was not found. Run ./admx-pack.sh." >&2; exit 1; }
sha256sum PatchVice.msi PatchVice.exe PatchViceSvc.exe "$zip" > SHA256SUMS.txt.tmp
mv SHA256SUMS.txt.tmp SHA256SUMS.txt
cat SHA256SUMS.txt
