[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $ModRoot,

    [Parameter(Mandatory)]
    [ValidatePattern('\A[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z')]
    [string] $Version,

    [Parameter(Mandatory)]
    [string] $OutputDirectory,

    [string] $DocsRoot = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$root = Get-Item -LiteralPath $ModRoot
if ($root -isnot [IO.DirectoryInfo] -or $root.Name -ne 'LiveryStudio') {
    throw 'ModRoot must point to the staged LiveryStudio directory.'
}

$required = @('Plugins/LiveryStudio.dll', 'Shaders/liverystudio', 'Shaders/liverystudio-linux', 'Shaders/liverystudio-osx', 'Parts/livery-master.cfg')
$archiveRoot = 'GameData/LiveryStudio'
$stamps = Get-Item -LiteralPath (Join-Path $root.FullName 'PluginData/Stamps')
if ($stamps -isnot [IO.DirectoryInfo]) { throw 'The staging copy needs a PluginData/Stamps directory.' }

$files = [ordered]@{}
foreach ($relative in $required) {
    $file = Get-Item -LiteralPath (Join-Path $root.FullName $relative)
    if ($file -isnot [IO.FileInfo] -or $file.Length -eq 0) { throw "Missing or empty release file $relative" }
    $files.Add("$archiveRoot/$relative", $file.FullName)
}

$pending = New-Object 'System.Collections.Generic.Stack[System.IO.DirectoryInfo]'
$pending.Push($stamps)
while ($pending.Count -gt 0) {
    $folder = $pending.Pop()
    if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked stamp folder $($folder.FullName)" }
    foreach ($item in (Get-ChildItem -LiteralPath $folder.FullName | Sort-Object -Property Name)) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked stamp item $($item.FullName)" }
        if ($item.PSIsContainer) { $pending.Push($item); continue }
        $relative = $item.FullName.Substring($root.FullName.Length + 1).Replace('\', '/')
        $files.Add("$archiveRoot/$relative", $item.FullName)
    }
}

$fontFolder = Join-Path $root.FullName 'Fonts'
$fontNames = @('BlackOpsOne-Regular.ttf', 'BlackOpsOne-OFL.txt')
$fontItems = @($fontNames | ForEach-Object { Get-Item -LiteralPath (Join-Path $fontFolder $_) -ErrorAction SilentlyContinue })
if ($fontItems.Count -gt 0) {
    $folder = Get-Item -LiteralPath $fontFolder
    if (($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $fontItems.Count -ne $fontNames.Count) {
        throw 'Stage both Black Ops One font files in an ordinary Fonts directory.'
    }
    foreach ($font in $fontItems) {
        if ($font -isnot [IO.FileInfo] -or $font.Length -eq 0 -or ($font.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Invalid bundled font file $($font.Name)"
        }
        $files.Add("$archiveRoot/Fonts/$($font.Name)", $font.FullName)
    }
}

foreach ($name in @('README.md', 'CHANGELOG.md', 'MODDING.md', 'license.md', 'LICENSE-NOTES.md')) {
    $file = Get-Item -LiteralPath (Join-Path $DocsRoot $name)
    $files.Add($name, $file.FullName)
    # Mod managers may keep only the mod folder.
    if ($name -in @('license.md', 'LICENSE-NOTES.md')) { $files.Add("$archiveRoot/$name", $file.FullName) }
}

$images = Join-Path $DocsRoot 'docs/images'
if (!(Test-Path -LiteralPath $images -PathType Container)) { $images = Join-Path $DocsRoot 'images' }
foreach ($name in @('banner.jpg', 'studio.jpg', 'camouflage.jpg')) {
    $file = Get-Item -LiteralPath (Join-Path $images $name)
    $files.Add("docs/images/$name", $file.FullName)
}

$destination = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory))
$final = Join-Path $destination.FullName "LiveryStudio-$Version.zip"
if (Test-Path -LiteralPath $final) { throw "Release archive already exists at $final" }
$stagingZip = Join-Path $destination.FullName ([guid]::NewGuid().ToString('N') + '.tmp')
try {
    $zip = [IO.Compression.ZipFile]::Open($stagingZip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [void]$zip.CreateEntry("$archiveRoot/PluginData/Stamps/")
        foreach ($name in $files.Keys) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, $files[$name], $name, [IO.Compression.CompressionLevel]::Optimal)
        }
        $stream = $zip.CreateEntry('VERSION.txt').Open()
        try {
            $stamp = [Text.Encoding]::UTF8.GetBytes("Livery Studio $Version" + [Environment]::NewLine)
            $stream.Write($stamp, 0, $stamp.Length)
        }
        finally { $stream.Dispose() }
    }
    finally { $zip.Dispose() }
    [IO.File]::Move($stagingZip, $final)
}
finally {
    if (Test-Path -LiteralPath $stagingZip) { Remove-Item -LiteralPath $stagingZip }
}
Write-Output $final
