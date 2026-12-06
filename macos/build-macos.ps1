# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 凛枫 (Linfeng)
# This file is part of Astra Search.
# Astra Search is free software: you can redistribute it and/or modify it
# under the terms of the GNU General Public License as published by the Free
# Software Foundation, either version 3 of the License, or (at your option)
# any later version.
# Distribution of this program or derivative works must retain this copyright
# and author attribution notice.
param(
    [string]$Runtime = "osx-arm64",
    [string]$Version = "1.0.0",
    [string]$Dotnet = "dotnet"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $PSScriptRoot "AstraSearchMac\AstraSearchMac.csproj"
$out = Join-Path $root "publish\macos"
$publish = Join-Path $out "package-$Runtime"
$app = Join-Path $out "Astra Search Mac.app"
$zip = Join-Path $out "AstraSearch-Mac-v$Version-$Runtime.zip"

$dotnet = $Dotnet
if ($dotnet -eq "dotnet" -and $env:DOTNET_ROOT) {
    $dotnet = Join-Path $env:DOTNET_ROOT "dotnet.exe"
}

Remove-Item $publish, $app, $zip -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $publish, (Join-Path $app "Contents\MacOS"), (Join-Path $app "Contents\Resources") -Force | Out-Null

& $dotnet publish $project `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:Version=$Version `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "macOS publish failed: $LASTEXITCODE" }

Copy-Item (Join-Path $publish "*") (Join-Path $app "Contents\MacOS") -Recurse -Force
$macExe = Join-Path $app "Contents\MacOS\AstraSearchMac"
if (-not (Test-Path $macExe)) {
    throw "macOS publish did not produce AstraSearchMac."
}
Remove-Item (Join-Path $app "Contents\MacOS\*.pdb") -Force -ErrorAction SilentlyContinue
Copy-Item (Join-Path $PSScriptRoot "Info.plist") (Join-Path $app "Contents\Info.plist") -Force

foreach ($notice in @("LICENSE", "NOTICE.md", "THIRD-PARTY-NOTICES.md")) {
    $source = Join-Path $root $notice
    if (Test-Path $source) {
        Copy-Item $source (Join-Path $app "Contents\Resources\$notice") -Force
    }
}
$licensesSource = Join-Path $root "LICENSES"
if (Test-Path $licensesSource) {
    Copy-Item $licensesSource (Join-Path $app "Contents\Resources\LICENSES") -Recurse -Force
}

# The executable is built for macOS, but this script can run on Windows or
# macOS. Zip the .app directory as a separate artifact; never write into the
# Windows publish directory.
$python = Get-Command python -ErrorAction SilentlyContinue
if ($python) {
    & $python.Source (Join-Path $PSScriptRoot "zip_app.py") $app $zip
} else {
    Compress-Archive -Path $app -DestinationPath $zip -CompressionLevel Optimal
}
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ""
Write-Host "Mac package: $zip"
Write-Host "SHA-256: $hash"
Write-Host "Size: $((Get-Item $zip).Length) bytes"
Write-Host "Code signing/notarization is not performed by this script."
