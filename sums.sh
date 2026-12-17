#!/bin/sh
# Writes SHA256SUMS.txt next to PatchVice.msi, PatchVice.exe and PatchViceSvc.exe, as sha256sum writes it: "<hash>  <file>" lines.
# It lists the files of a release. PatchVice checks an update against it.
set -e
cd "$(dirname "$0")"
for f in PatchVice.msi PatchVice.exe PatchViceSvc.exe; do
  [ -f "$f" ] || { echo "$f was not found." >&2; exit 1; }
done
sha256sum PatchVice.msi PatchVice.exe PatchViceSvc.exe > SHA256SUMS.txt.tmp
mv SHA256SUMS.txt.tmp SHA256SUMS.txt
cat SHA256SUMS.txt
