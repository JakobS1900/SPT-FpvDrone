param(
    [string]$SptRoot = "E:\SPT",
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$projPath = Join-Path $PSScriptRoot "FpvDrone.csproj"
[xml]$projXml = Get-Content $projPath
$version = $projXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

Write-Host "Building FpvDrone v$version ($Configuration) against SptRoot=$SptRoot..."
dotnet build $projPath -c $Configuration "-p:SptRoot=$SptRoot"

$dllPath = Join-Path $PSScriptRoot "bin\$Configuration\netstandard2.1\FpvDrone.dll"
if (-not (Test-Path $dllPath)) {
    throw "Build output not found at $dllPath"
}

$distDir = Join-Path $PSScriptRoot "dist"
$stageRoot = Join-Path $distDir "stage"
$pluginDir = Join-Path $stageRoot "BepInEx\plugins\FpvDrone"
if (Test-Path $stageRoot) { Remove-Item $stageRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null

Copy-Item $dllPath (Join-Path $pluginDir "FpvDrone.dll") -Force
Copy-Item (Join-Path $PSScriptRoot "LICENSE") (Join-Path $pluginDir "LICENSE.txt") -Force
Copy-Item (Join-Path $PSScriptRoot "README.md") (Join-Path $pluginDir "README.md") -Force

$zipName = "SPT-FpvDrone-v$version.zip"
$zipPath = Join-Path $distDir $zipName
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $stageRoot "BepInEx") -DestinationPath $zipPath -CompressionLevel Optimal

$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash
Write-Host "Packaged: $zipPath"
Write-Host "SHA-256:  $hash"
