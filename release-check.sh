#!/bin/sh
# Checks a release before it is built, signed or published, and stops at the first problem:
#   1. one version in src/AssemblyInfo.cs, PatchVice.wxs (Version and DefaultVersion) and the version badge of README.md,
#      and the uninstall command and product code of that version in docs/DEPLOY.md;
#   2. a top section in CHANGELOG.md for that version, with its date and at least one item;
#   3. every relative link, #anchor and picture in the documents leads somewhere, every picture is used and every policy is in
#      docs/REFERENCE.md (check-docs.py), and no picture has a Linux path (/tmp/, /root/, /home/) in its bytes, or in its text
#      when tesseract is installed (PV_NO_OCR=1 skips it);
#   4. no tracked file with a word from the list of words that must not be in the repository (see below);
#   5. the policy templates PatchVice-ADMX-<version>.zip are made from policy/ and pass their checks (admx-pack.sh).
# Then it builds and runs the tests, unless --no-tests is given.
# Usage: ./release-check.sh [--no-tests]
set -e
cd "$(dirname "$0")"

fail() {
  echo "release-check: $*" >&2
  exit 1
}

# 1. Versions.
asm=$(sed -n 's/.*AssemblyInformationalVersion("\([^"]*\)").*/\1/p' src/AssemblyInfo.cs | head -n 1)
[ -n "$asm" ] || fail "no AssemblyInformationalVersion in src/AssemblyInfo.cs."
wxs=$(sed -n 's/^ *Version="\([^"]*\)".*/\1/p' PatchVice.wxs | head -n 1)
[ "$wxs" = "$asm" ] || fail "PatchVice.wxs has $wxs, src/AssemblyInfo.cs has $asm. Run ./bump.sh."
for file in $(sed -n 's/.*DefaultVersion="\([^"]*\)".*/\1/p' PatchVice.wxs); do
  [ "$file" = "$asm.0" ] || fail "a File in PatchVice.wxs has DefaultVersion $file, not $asm.0."
done
badge=$(sed -n 's/.*alt="Version \([^"]*\)".*/\1/p' README.md | head -n 1)
[ "$badge" = "$asm" ] || fail "the version badge in README.md says $badge, the version is $asm."
code=$(sed -n 's/.*<Product Id="\([^"]*\)".*/\1/p' PatchVice.wxs | head -n 1)
grep -q "msiexec /x {$code} /qn" docs/DEPLOY.md || fail "docs/DEPLOY.md does not have the uninstall command for the product code {$code}."
grep -qF "MSI product code \`{$code}\` (version $asm)" docs/DEPLOY.md || fail "docs/DEPLOY.md does not have the product code {$code} of version $asm for detection."
echo "Version $asm in AssemblyInfo, PatchVice.wxs, README.md and docs/DEPLOY.md."

# 2. The changelog.
top=$(sed -n 's/^## \(PatchVice \)\{0,1\}\([0-9][0-9.]*\)$/\2/p' CHANGELOG.md | head -n 1)
[ -n "$top" ] || fail "CHANGELOG.md has no '## PatchVice <version>' (or '## <version>') section."
[ "$top" = "$asm" ] || fail "the top section of CHANGELOG.md is $top, the version is $asm."
awk '
  /^## / { n++; if (n == 2) exit; next }
  n == 1 && /^[0-9]+ [A-Z][a-z]+ [0-9]{4}\.$/ { dated = 1 }
  n == 1 && /^- / { items++ }
  END { exit (dated && items > 0) ? 0 : 1 }
' CHANGELOG.md || fail "the section PatchVice $top in CHANGELOG.md has no date line or no items. Write it first."
echo "CHANGELOG.md starts with PatchVice $top, dated, with items."

# 3. The links and the pictures.
python3 -I ./check-docs.py || fail "the documents have links that lead nowhere, pictures nobody uses or policies that are not explained (see above). For pictures see docs/dev/RELEASE.md."
bad=""
for f in docs/images/*.png; do
  [ -f "$f" ] || continue
  if grep -a -q -e '/tmp/' -e '/root/' -e '/home/' "$f"; then bad="$bad $f"; fi
done
[ -z "$bad" ] || fail "Linux paths in the bytes of:$bad"
if [ "${PV_NO_OCR:-0}" != 1 ] && command -v tesseract >/dev/null 2>&1 && command -v convert >/dev/null 2>&1 && ls docs/images/*.png >/dev/null 2>&1; then
  work=$(mktemp -d)
  trap 'rm -rf "$work"' EXIT
  # Small text reads well only enlarged; one picture per process, four at a time.
  ls docs/images/*.png | xargs -P 4 -I {} sh -c 'b=$(basename "{}" .png)
    convert "{}" -resize 300% -colorspace Gray "$1/$b.png" 2>"$1/$b.err" || { echo "release-check: convert could not read {}: $(head -c 400 "$1/$b.err")" >&2; exit 1; }
    tesseract "$1/$b.png" "$1/$b" >/dev/null 2>"$1/$b.err" || { echo "release-check: tesseract could not read {}: $(head -c 400 "$1/$b.err")" >&2; exit 1; }' _ "$work" \
    || fail "the pictures in docs/images could not all be read (see above). Fix them, or set PV_NO_OCR=1 to skip reading their text."
  hits=$(grep -l -e '/tmp/' -e '/root/' -e '/home/' "$work"/*.txt 2>/dev/null | sed 's#.*/##; s#\.txt$#.png#' | tr '\n' ' ')
  [ -z "$hits" ] || fail "the text of these pictures in docs/images shows a Linux path: $hits Retake them, see Pictures in docs/dev/RELEASE.md."
  echo "No picture is missing, and none shows a Linux path (read with tesseract)."
else
  echo "No picture is missing, and none has a Linux path in its bytes. Their text was not read (PV_NO_OCR=1, or no tesseract)."
fi

# 4. Words that must not be in any tracked file. The list is kept encoded, so this file does not hold them either:
# names of writing tools and their makers, matched in any case, and one short upper-case word as a whole word.
words=$(printf '%s' 'Y2xhdWRlfGFudGhyb3BpYw==' | base64 -d)
short=$(printf '%s' 'QUk=' | base64 -d)
allow=$(printf '%s' 'Y2xhdWRlXC5haQ==' | base64 -d)
found=$( (git grep -n -I -i -E "$words" -- . ':!release-check.sh' || true; git grep -n -I -w -e "$short" -- . ':!release-check.sh' || true) \
  | grep -v -i -E "^[^:]*(NOTICE|THIRD)[^:]*:[0-9]+:.*$allow" || true)
[ -z "$found" ] || fail "tracked files have words that must not be in the repository:
$found"
echo "No tracked file has a word from the list."

# 5. The policy templates: the GPO and the Intune file are made from policy/ and checked (see admx-pack.sh).
./admx-pack.sh || fail "the policy templates could not be made or did not pass their checks."
# Making the zip again changes its bytes, so the checksums are written again and checked: SHA256SUMS.txt must match the files that ship.
if [ -f PatchVice.msi ] && [ -f PatchVice.exe ] && [ -f PatchViceSvc.exe ]; then
  ./sums.sh >/dev/null || fail "SHA256SUMS.txt could not be written."
  sha256sum -c SHA256SUMS.txt >/dev/null 2>&1 || fail "SHA256SUMS.txt does not match the files."
fi

if [ "$1" != "--no-tests" ]; then
  ./build.sh
  ./tests/run.sh
fi
echo "release-check: all checks passed for PatchVice $asm."
