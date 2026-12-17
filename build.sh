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
# PatchViceSvc.exe: the Windows service image. It is built from the same sources (the logic is in src/Svc*.cs and src/Pipe*.cs, so the
# service needs no list of files that could fall behind) plus src-svc/ for the ServiceBase class, with its own entry point.
# PatchVice.exe is not touched by the service, so an update can replace it while the service runs.
mcs -langversion:5 -target:winexe -platform:anycpu -optimize+ -warn:4 -warnaserror+ -noconfig -nostdlib \
  -r:$API/mscorlib.dll -r:$API/System.dll -r:$API/System.Core.dll -r:$API/System.Xml.dll -r:$API/System.Data.dll -r:$API/System.Drawing.dll \
  -r:$API/System.Windows.Forms.dll -r:$API/Accessibility.dll -r:$API/System.Management.dll -r:$API/System.Security.dll \
  -r:$API/System.IO.Compression.dll -r:$API/System.IO.Compression.FileSystem.dll -r:$API/System.ServiceProcess.dll \
  -win32icon:PatchVice.ico -resource:PatchVice.ico,PatchVice.ico -resource:CHANGELOG.md,CHANGELOG.md \
  -resource:policy/PatchVice.admx,PatchVice.admx -resource:policy/en-US/PatchVice.adml,PatchVice.adml \
  -main:PatchVice.SvcProgram -out:PatchViceSvc.exe src/*.cs src-svc/*.cs
echo SVC_OK
if [ "$1" = "msi" ]; then
    wixl -a x64 -o PatchVice.msi PatchVice.wxs
    echo "Built PatchVice.msi"
fi
echo EXE_OK
