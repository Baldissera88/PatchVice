#!/bin/sh
# Builds PatchVice.exe with Mono. "./build.sh msi" also builds PatchVice.msi with wixl (msitools).
set -e
cd "$(dirname "$0")"
API=/usr/lib/mono/4.5-api
mcs -langversion:5 -target:winexe -platform:anycpu -optimize+ -warn:4 -warnaserror+ -noconfig -nostdlib \
  -r:$API/mscorlib.dll -r:$API/System.dll -r:$API/System.Core.dll -r:$API/System.Xml.dll -r:$API/System.Data.dll -r:$API/System.Drawing.dll \
  -r:$API/System.Windows.Forms.dll -r:$API/Accessibility.dll -r:$API/System.Management.dll -r:$API/System.Security.dll \
  -r:$API/System.IO.Compression.dll -r:$API/System.IO.Compression.FileSystem.dll \
  -win32icon:PatchVice.ico -resource:PatchVice.ico,PatchVice.ico -resource:CHANGELOG.md,CHANGELOG.md \
  -resource:policy/PatchVice.admx,PatchVice.admx -resource:policy/en-US/PatchVice.adml,PatchVice.adml \
  -out:PatchVice.exe src/*.cs
if [ "$1" = "msi" ]; then
    wixl -a x64 -o PatchVice.msi PatchVice.wxs
    echo "Built PatchVice.msi"
fi
echo EXE_OK
