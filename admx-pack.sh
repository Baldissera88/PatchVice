#!/bin/sh
# Makes the policy templates of this version from policy/ and zips them as PatchVice-ADMX-<version>.zip:
#   GPO/PatchVice.admx, GPO/en-US/PatchVice.adml              the stable name (Baldissera88.Policies.PatchVice), replaces the old file in the Central Store
#   Intune/PatchVice-<major>.<minor>.admx, Intune/en-US/PatchVice-<major>.<minor>.adml
#                                                              its own name (...PatchVice.v<major>_<minor>, prefix patchvice<major><minor>), imported next to the old one
#   README.txt                                                 how to use them
# Then it checks the result. Usage: ./admx-pack.sh            make and check
#                                   ./admx-pack.sh --check [zip]   check an existing zip (default: the zip of this version)
set -e
cd "$(dirname "$0")"

ver=$(sed -n 's/.*AssemblyInformationalVersion("\([^"]*\)").*/\1/p' src/AssemblyInfo.cs | head -n 1)
[ -n "$ver" ] || { echo "admx-pack: no version in src/AssemblyInfo.cs." >&2; exit 1; }
mm=${ver%.*}
major=${mm%%.*}
minor=${mm#*.}
mm_=${major}_${minor}
nums=${major}${minor}
zip=PatchVice-ADMX-$ver.zip
NS=Baldissera88.Policies.PatchVice

fail() { echo "admx-pack: $*" >&2; exit 1; }

# The sorted list of the ids that a file uses as $(kind.id).
refs() { grep -o "\$($2\.[A-Za-z0-9_]*)" "$1" | sed "s/^\$($2\.//; s/)\$//" | sort -u; }
# The ids that an ADML defines.
defs() { grep -o "<$2 id=\"[A-Za-z0-9_]*\"" "$1" | sed 's/.* id="//; s/"$//' | sort -u; }

check_pair() { # admx adml label
  a=$1; l=$2; n=$3
  [ -f "$a" ] || fail "$n: $a is missing."
  [ -f "$l" ] || fail "$n: $l is missing."
  if command -v xmllint >/dev/null 2>&1; then
    xmllint --noout "$a" || fail "$n: $a is not well formed."
    xmllint --noout "$l" || fail "$n: $l is not well formed."
  fi
  grep -q 'Microsoft.Policies.Windows' "$a" && fail "$n: $a uses Microsoft.Policies.Windows, so Intune could not import it alone."
  for kind in string presentation; do
    used=$(refs "$a" $kind)
    have=$(defs "$l" $kind)
    bad=$(printf '%s\n' "$used" | while read -r id; do
      [ -n "$id" ] || continue
      printf '%s\n' "$have" | grep -qx "$id" || echo "$id"
    done)
    [ -z "$bad" ] || fail "$n: the ADML has no $kind for: $(echo $bad)"
  done
}

check_dir() { # folder of the package
  d=$1
  check_pair "$d/GPO/PatchVice.admx" "$d/GPO/en-US/PatchVice.adml" GPO
  check_pair "$d/Intune/PatchVice-$mm.admx" "$d/Intune/en-US/PatchVice-$mm.adml" Intune
  [ -f "$d/README.txt" ] || fail "README.txt is missing in the package."
  g=$(sed -n 's/.*<target prefix="[^"]*" namespace="\([^"]*\)".*/\1/p' "$d/GPO/PatchVice.admx")
  i=$(sed -n 's/.*<target prefix="[^"]*" namespace="\([^"]*\)".*/\1/p' "$d/Intune/PatchVice-$mm.admx")
  [ "$g" = "$NS" ] || fail "the GPO namespace is '$g', not $NS."
  [ "$i" = "$NS.v$mm_" ] || fail "the Intune namespace is '$i', not $NS.v$mm_."
  [ "$g" != "$i" ] || fail "the two namespaces are the same."
  # Everything but the name lines is the same: the same policies, keys, value names and values.
  grep -v -e '<target prefix=' "$d/GPO/PatchVice.admx" > "$d/.g.tmp"
  grep -v -e '<target prefix=' "$d/Intune/PatchVice-$mm.admx" > "$d/.i.tmp"
  cmp -s "$d/.g.tmp" "$d/.i.tmp" || { rm -f "$d/.g.tmp" "$d/.i.tmp"; fail "the two ADMX files differ in more than their names."; }
  rm -f "$d/.g.tmp" "$d/.i.tmp"
  pg=$(grep -c '<policy name=' "$d/GPO/PatchVice.admx")
  [ "$pg" -gt 0 ] || fail "the ADMX has no policy."
  echo "ADMX package: $pg policies; GPO $g, Intune $i."
}

if [ "$1" = "--check" ]; then
  z=${2:-$zip}
  [ -f "$z" ] || fail "$z was not found. Run ./admx-pack.sh first."
  tmp=$(mktemp -d)
  trap 'rm -rf "$tmp"' EXIT
  unzip -q "$z" -d "$tmp"
  check_dir "$tmp"
  exit 0
fi

out=dist/admx
rm -rf "$out"
mkdir -p "$out/GPO/en-US" "$out/Intune/en-US"
cp policy/PatchVice.admx "$out/GPO/PatchVice.admx"
cp policy/en-US/PatchVice.adml "$out/GPO/en-US/PatchVice.adml"
# Intune: its own namespace, prefix and file names; the ADML file has the name of the ADMX file; the root category says the version.
sed -e "s/namespace=\"$NS\"/namespace=\"$NS.v$mm_\"/" -e "s/<target prefix=\"patchvice\"/<target prefix=\"patchvice$nums\"/" \
  policy/PatchVice.admx > "$out/Intune/PatchVice-$mm.admx"
sed -e "s#<string id=\"PatchVice\">PatchVice</string>#<string id=\"PatchVice\">PatchVice $mm</string>#" \
  policy/en-US/PatchVice.adml > "$out/Intune/en-US/PatchVice-$mm.adml"
sed -e "s/@VERSION@/$ver/g" -e "s/@MM_@/$mm_/g" -e "s/@MM@/$mm/g" policy/ADMX-README.txt > "$out/README.txt"
check_dir "$out"
rm -f "$zip"
(cd "$out" && zip -q -X -r "../../$zip" GPO Intune README.txt)
echo "Wrote $zip"
