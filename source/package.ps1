# Builds the plugin and packs ..\dist\LiveryStudio-<version>.zip.
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$KSP)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$build = "$root\build"
$stage = "$build\mod-$([guid]::NewGuid().ToString('N'))\LiveryStudio"
dotnet build "$PSScriptRoot\Plugin\LiveryStudio.csproj" -c Release --nologo "-p:KSP=$KSP" "-p:OutputPath=$build\bin\"
if ($LASTEXITCODE) { throw 'The build failed.' }
robocopy "$root\GameData\LiveryStudio" $stage /E /XF *.dll /NFL /NDL /NJH /NJS | Out-Null
if ($LASTEXITCODE -ge 8) { throw 'Could not stage the mod.' }
New-Item -ItemType Directory -Force "$stage\Plugins" | Out-Null
Copy-Item -LiteralPath "$build\bin\LiveryStudio.dll" "$stage\Plugins\LiveryStudio.dll"
& "$PSScriptRoot\make-release.ps1" -ModRoot $stage -Version $Version -OutputDirectory "$root\dist" -DocsRoot $root
