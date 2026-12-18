<#
.SYNOPSIS
    Makes the policy templates of this version from policy\ and zips them as PatchVice-ADMX-<version>.zip.

.DESCRIPTION
    The same as admx-pack.sh:
      GPO\PatchVice.admx and GPO\en-US\PatchVice.adml           the stable name Baldissera88.Policies.PatchVice
      Intune\PatchVice-<major>.<minor>.admx and en-US\...adml    namespace ...PatchVice.v<major>_<minor>, prefix patchvice<major><minor>
      README.txt                                                 how to use them
    Then it checks the result: both ADMX files are XML, the names differ, everything else is the same,
    and every text and presentation the ADMX uses is in the ADML.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$asm = Get-Content -Path (Join-Path $root 'src\AssemblyInfo.cs') -Raw
if ($asm -notmatch 'AssemblyInformationalVersion\("([^"]+)"\)') { throw 'No version in src\AssemblyInfo.cs.' }
$ver = $Matches[1]
$mm = ($ver -split '\.')[0] + '.' + ($ver -split '\.')[1]
$mmu = $mm.Replace('.', '_')
$nums = $mm.Replace('.', '')
$ns = 'Baldissera88.Policies.PatchVice'
$utf8 = New-Object System.Text.UTF8Encoding -ArgumentList $false

$out = Join-Path $root 'dist\admx'
if (Test-Path $out) { Remove-Item -Path $out -Recurse -Force }
foreach ($d in 'GPO\en-US', 'Intune\en-US') { New-Item -Path (Join-Path $out $d) -ItemType Directory -Force | Out-Null }

$admx = [System.IO.File]::ReadAllText((Join-Path $root 'policy\PatchVice.admx'))
$adml = [System.IO.File]::ReadAllText((Join-Path $root 'policy\en-US\PatchVice.adml'))
$readme = [System.IO.File]::ReadAllText((Join-Path $root 'policy\ADMX-README.txt'))
$intuneAdmx = $admx.Replace('namespace="' + $ns + '"', 'namespace="' + $ns + '.v' + $mmu + '"').Replace('<target prefix="patchvice"', '<target prefix="patchvice' + $nums + '"')
$intuneAdml = $adml.Replace('<string id="PatchVice">PatchVice</string>', '<string id="PatchVice">PatchVice ' + $mm + '</string>')
$readme = $readme.Replace('@VERSION@', $ver).Replace('@MM_@', $mmu).Replace('@MM@', $mm)
[System.IO.File]::WriteAllText((Join-Path $out 'GPO\PatchVice.admx'), $admx, $utf8)
[System.IO.File]::WriteAllText((Join-Path $out 'GPO\en-US\PatchVice.adml'), $adml, $utf8)
[System.IO.File]::WriteAllText((Join-Path $out "Intune\PatchVice-$mm.admx"), $intuneAdmx, $utf8)
[System.IO.File]::WriteAllText((Join-Path $out "Intune\en-US\PatchVice-$mm.adml"), $intuneAdml, $utf8)
[System.IO.File]::WriteAllText((Join-Path $out 'README.txt'), $readme, $utf8)

function Test-Pair {
    param([string]$AdmxPath, [string]$AdmlPath, [string]$Name)
    $a = New-Object System.Xml.XmlDocument
    $a.Load($AdmxPath)
    $l = New-Object System.Xml.XmlDocument
    $l.Load($AdmlPath)
    $text = [System.IO.File]::ReadAllText($AdmxPath)
    if ($text.Contains('Microsoft.Policies.Windows')) { throw "${Name}: the ADMX uses Microsoft.Policies.Windows." }
    $adm = [System.IO.File]::ReadAllText($AdmlPath)
    foreach ($kind in 'string', 'presentation') {
        foreach ($m in [regex]::Matches($text, '\$\(' + $kind + '\.([A-Za-z0-9_]+)\)')) {
            $id = $m.Groups[1].Value
            if (-not $adm.Contains('<' + $kind + ' id="' + $id + '"')) { throw "${Name}: the ADML has no $kind $id." }
        }
    }
}

Test-Pair (Join-Path $out 'GPO\PatchVice.admx') (Join-Path $out 'GPO\en-US\PatchVice.adml') 'GPO'
Test-Pair (Join-Path $out "Intune\PatchVice-$mm.admx") (Join-Path $out "Intune\en-US\PatchVice-$mm.adml") 'Intune'
$strip = { param($t) (($t -split "`r?`n") | Where-Object { $_ -notmatch '<target prefix=' }) -join "`n" }
if ((& $strip $admx) -ne (& $strip $intuneAdmx)) { throw 'The two ADMX files differ in more than their names.' }
if ($admx -eq $intuneAdmx) { throw 'The two namespaces are the same.' }

$zip = Join-Path $root "PatchVice-ADMX-$ver.zip"
if (Test-Path $zip) { Remove-Item -Path $zip -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($file in Get-ChildItem -Path $out -Recurse -File | Sort-Object FullName) {
        $name = $file.FullName.Substring($out.Length + 1).Replace('\', '/')
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name)
    }
}
finally { $archive.Dispose() }
Write-Output "Wrote $zip"
