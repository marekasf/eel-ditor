# Builds the macOS package of Eel-ditor on Windows (or anywhere with PowerShell 7 and the .NET SDK):
# Eel-ditor.app, self-contained, for Apple silicon (osx-arm64, or -Runtime osx-x64 for Intel), in
# artifacts\macos\EelDitor-<version>-<runtime>.tar.gz. Written with .NET's TarWriter, which keeps the execute
# permission. Not signed with a Developer ID and not notarized (that needs an Apple account and a Mac): see
# installer\macos\README.txt.
param(
    [ValidateSet('osx-arm64', 'osx-x64')]
    [string]$Runtime = 'osx-arm64'
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = (dotnet msbuild src/EelDitor.App -getProperty:Version).Trim()
if (-not $version) { throw "Could not read the version (Directory.Build.props)." }

$publish = "publish/$Runtime"
dotnet publish src/EelDitor.App -c Release -r $Runtime --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
    -p:OutputPath="$PSScriptRoot/bin/EelDitor.App/PublishBuild-$Runtime/" -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
$exe = Join-Path $publish 'EelDitor'
if (-not (Test-Path $exe)) { throw "The macOS executable is missing: $exe" }

# The icon: an .icns file holding the 256 px PNG.
$png = [System.IO.File]::ReadAllBytes("$PSScriptRoot/src/EelDitor.App/Assets/app-256.png")
function BigEndian([int]$n) { $b = [BitConverter]::GetBytes($n); [Array]::Reverse($b); , $b }
$icns = [System.IO.MemoryStream]::new()
foreach ($part in [Text.Encoding]::ASCII.GetBytes('icns'), (BigEndian ($png.Length + 16)),
        [Text.Encoding]::ASCII.GetBytes('ic08'), (BigEndian ($png.Length + 8)), $png) { $icns.Write([byte[]]$part) }

function Lf([string]$path) {
    $text = [System.IO.File]::ReadAllText((Resolve-Path $path)).Replace("`r`n", "`n").Replace('@VERSION@', $version)
    , [System.Text.UTF8Encoding]::new($false).GetBytes($text)
}

New-Item -ItemType Directory -Force artifacts/macos | Out-Null
$archive = Join-Path $PSScriptRoot "artifacts/macos/EelDitor-$version-$Runtime.tar.gz"
$app = 'Eel-ditor.app/Contents'
# (path in the archive, content, executable)
$files = @(
    @("$app/Info.plist", (Lf 'installer/macos/Info.plist'), $false),
    @("$app/MacOS/EelDitor", [System.IO.File]::ReadAllBytes((Resolve-Path $exe)), $true),
    @("$app/Resources/app.icns", $icns.ToArray(), $false),
    @("README.txt", (Lf 'installer/macos/README.txt'), $false),
    @("LICENSE", (Lf 'LICENSE'), $false)
)

$executable = [System.IO.UnixFileMode]493   # rwxr-xr-x
$regular = [System.IO.UnixFileMode]420      # rw-r--r--
$stream = [System.IO.File]::Create($archive)
try {
    $gzip = [System.IO.Compression.GZipStream]::new($stream, [System.IO.Compression.CompressionLevel]::Optimal)
    $tar = [System.Formats.Tar.TarWriter]::new($gzip, [System.Formats.Tar.TarEntryFormat]::Pax, $false)
    try {
        foreach ($d in 'Eel-ditor.app/', "$app/", "$app/MacOS/", "$app/Resources/") {
            $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::Directory, $d)
            $entry.Mode = $executable
            $tar.WriteEntry($entry)
        }
        foreach ($f in $files) {
            $entry = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $f[0])
            $entry.Mode = $f[2] ? $executable : $regular
            $entry.ModificationTime = [DateTimeOffset]::Now
            $entry.DataStream = [System.IO.MemoryStream]::new([byte[]]$f[1])
            $tar.WriteEntry($entry)
        }
    }
    finally { $tar.Dispose(); $gzip.Dispose() }
}
finally { $stream.Dispose() }

"macOS package: $archive ($([math]::Round((Get-Item $archive).Length / 1MB, 1)) MB)"
