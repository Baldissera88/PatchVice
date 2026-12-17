#!/bin/sh
# Builds every src file (Program.cs too: the test runner is the entry point, -main) with tests/*.cs and runs the tests under Mono.
# A test file is picked up by its name alone, see the comment in tests/Harness.cs.
# Usage: tests/run.sh [part of a test class name]   for example: tests/run.sh Policy
set -e
cd "$(dirname "$0")/.."
API=/usr/lib/mono/4.5-api
for f in tests/fixtures/*/make-*.py; do
  [ -f "$f" ] && python3 -I "$f"
done
SRC=$(ls src/*.cs src-svc/*.cs | sort)
mcs -langversion:5 -target:exe -warn:4 -warnaserror+ -noconfig -nostdlib \
  -r:$API/mscorlib.dll -r:$API/System.dll -r:$API/System.Core.dll -r:$API/System.Xml.dll -r:$API/System.Data.dll -r:$API/System.Drawing.dll \
  -r:$API/System.Windows.Forms.dll -r:$API/Accessibility.dll -r:$API/System.Management.dll -r:$API/System.Security.dll \
  -r:$API/System.IO.Compression.dll -r:$API/System.IO.Compression.FileSystem.dll -r:$API/System.ServiceProcess.dll \
  -resource:PatchVice.ico,PatchVice.ico -resource:CHANGELOG.md,CHANGELOG.md \
  -resource:policy/PatchVice.admx,PatchVice.admx -resource:policy/en-US/PatchVice.adml,PatchVice.adml \
  -main:PatchVice.Tests.Harness -out:tests/PatchViceTests.exe $SRC tests/*.cs
mono tests/PatchViceTests.exe "$@"
