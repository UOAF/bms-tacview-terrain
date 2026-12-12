[CmdletBinding()]
param(
    [string] $AssetDirectory = (Join-Path $PSScriptRoot 'assets')
)

$ErrorActionPreference = 'Stop'
$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VERSION') -Raw).Trim()
$assetManifest = Join-Path $PSScriptRoot 'assets.json'
$assets = Get-Content -LiteralPath $assetManifest -Raw | ConvertFrom-Json
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The 64-bit .NET Framework C# compiler was not found. Build on x64 Windows 10 or 11 with .NET Framework 4.x.'
}

New-Item -ItemType Directory -Path $AssetDirectory -Force | Out-Null
$assetRoot = (Resolve-Path -LiteralPath $AssetDirectory).Path
foreach ($asset in $assets) {
    $path = Join-Path $assetRoot $asset.name
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        Write-Host "Downloading $($asset.name)"
        $partial = "$path.partial"
        $url = "https://drive.usercontent.google.com/download?id=$($asset.id)&export=download&confirm=t"
        & curl.exe --fail --location --silent --show-error --retry 3 --output $partial $url
        if ($LASTEXITCODE -ne 0) { throw "Download failed for $($asset.name). See the README for manual downloads." }
        if ((Get-Item -LiteralPath $partial).Length -ne $asset.size -or
            (Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -ne $asset.sha256) {
            throw "Download did not match the pinned size and SHA-256 for $($asset.name)."
        }
        Move-Item -LiteralPath $partial -Destination $path
    }
    if ((Get-Item -LiteralPath $path).Length -ne $asset.size -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $asset.sha256) {
        throw "Asset does not match the pinned size and SHA-256: $path"
    }
}

$output = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$bootstrap = Join-Path $output 'bootstrap.exe'
$sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName)
$appManifest = Join-Path $PSScriptRoot 'src\app.manifest'
& $compiler /nologo /target:exe /platform:x64 /optimize+ /reference:System.Runtime.Serialization.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/win32manifest:$appManifest" "/resource:$assetManifest,assets.json" "/out:$bootstrap" @sourceFiles
if ($LASTEXITCODE -ne 0) { throw 'The installer failed to compile.' }

$name = "BMS-Tacview-Terrain-$version-x64.exe"
$installer = Join-Path $output $name
$pending = "$installer.partial"
$handle = [IO.File]::Create($pending)
try {
    foreach ($path in @($bootstrap) + @($assets | ForEach-Object { Join-Path $assetRoot $_.name })) {
        $inputFile = [IO.File]::OpenRead($path)
        try { $inputFile.CopyTo($handle, 1048576) } finally { $inputFile.Dispose() }
    }
    $marker = [Text.Encoding]::ASCII.GetBytes('UOAFBMS1')
    $handle.Write($marker, 0, $marker.Length)
    if ($handle.Length -ge 2GB) { throw 'The installer exceeds the GitHub Releases per-file limit.' }
} finally {
    $handle.Dispose()
}
Move-Item -LiteralPath $pending -Destination $installer -Force
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Value "$hash  $name" -Encoding ASCII
Write-Host "Built $installer"
