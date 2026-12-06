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
    [string]$Version = "1.0.0",
    [string]$Runtime = "win-x64",
    [Parameter(Mandatory = $true)][string]$FfmpegSource,
    [string]$Dotnet = "dotnet"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dotnet = $Dotnet
$publish = Join-Path $root "publish"
$appDir = Join-Path $publish "$Runtime\app"
$mcpDir = Join-Path $publish "$Runtime\mcp"

Write-Host "== Astra Search $Version ($Runtime) =="
Write-Host "dotnet: $dotnet"

if (Test-Path $publish) {
    # Keep the folder itself; a File Explorer window or a tool may hold a
    # handle to the directory. Clearing its children is enough for a clean
    # publish and avoids a spurious "folder in use" failure.
    Get-ChildItem -LiteralPath $publish -Force | Remove-Item -Recurse -Force
}
New-Item -ItemType Directory -Path $appDir -Force | Out-Null
New-Item -ItemType Directory -Path $mcpDir -Force | Out-Null

& $dotnet publish (Join-Path $root "src\AstraSearch.Desktop") -c Release -r $Runtime --self-contained true `
    -p:Version=$Version -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o $appDir
if ($LASTEXITCODE -ne 0) { throw "Desktop publish failed" }

& $dotnet publish (Join-Path $root "src\AstraSearch.Mcp") -c Release -r $Runtime --self-contained true `
    -p:Version=$Version -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o $mcpDir
if ($LASTEXITCODE -ne 0) { throw "MCP publish failed" }

# onnxruntime.dll imports the VC++ 2015-2022 x64 runtime. A clean Windows
# install does not necessarily have the redistributable, so ship the app-local
# runtime next to onnxruntime. This also keeps OCR working offline.
$vcRuntimeNames = @(
    "msvcp140.dll", "msvcp140_1.dll", "msvcp140_2.dll",
    "msvcp140_atomic_wait.dll", "msvcp140_codecvt_ids.dll",
    "vcruntime140.dll", "vcruntime140_1.dll"
)
foreach ($name in $vcRuntimeNames) {
    $source = Join-Path $env:WINDIR "System32\$name"
    if (-not (Test-Path $source)) {
        throw "缺少 VC++ 运行库文件：$source。请在带 VC++ 2015-2022 x64 的发布环境构建，避免干净机 OCR 失败。"
    }
    Copy-Item $source (Join-Path $appDir $name) -Force
}

# Ship the helper inside the desktop ZIP as well as its own ZIP. The UI
# resolves app\mcp\AstraSearch.Mcp.exe, so a freshly downloaded desktop
# package is self-contained for Agent integration.
$appMcpDir = Join-Path $appDir "mcp"
Copy-Item $mcpDir $appMcpDir -Recurse -Force

# Screen recording is optional in the app, but the release package ships the
# official static FFmpeg build so a clean machine can record without a PATH
# dependency. Keep its license next to the binary.
$ffmpegSource = $FfmpegSource
$ffmpegLicense = Join-Path (Split-Path $ffmpegSource -Parent) "..\LICENSE.txt"
if (-not (Test-Path $ffmpegSource)) {
    throw "FFmpeg 发布依赖缺失：$ffmpegSource。请通过 -FfmpegSource 指定官方二进制；不能静默生成缺少录屏组件的安装包。"
}
if (-not (Test-Path $ffmpegLicense)) {
    $ffmpegLicense = Join-Path (Split-Path (Split-Path $ffmpegSource -Parent) -Parent) "LICENSE.txt"
}
if (-not (Test-Path $ffmpegLicense)) {
    throw "FFmpeg 许可证缺失：$ffmpegLicense。"
}
Copy-Item $ffmpegSource (Join-Path $appDir "ffmpeg.exe") -Force
$dependencyDir = Join-Path $appDir "dependencies"
New-Item -ItemType Directory -Path $dependencyDir -Force | Out-Null
Copy-Item $ffmpegLicense (Join-Path $dependencyDir "ffmpeg-LICENSE.txt") -Force

# Complete license texts for Apache-2.0 / BSL-1.0 / MIT. Copy
# these into both the app and MCP packages; the top-level notices point here.
$licensesSource = Join-Path $root "LICENSES"
if (Test-Path $licensesSource) {
    Copy-Item $licensesSource $appDir -Recurse -Force
    Copy-Item $licensesSource $mcpDir -Recurse -Force
}

Copy-Item (Join-Path $root "README.md") $appDir -Force
Copy-Item (Join-Path $root "LICENSE") $appDir -Force
Copy-Item (Join-Path $root "NOTICE.md") $appDir -Force
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.md") $appDir -Force
Copy-Item (Join-Path $root "SECURITY.md") $appDir -Force
Copy-Item (Join-Path $root "LICENSE") $mcpDir -Force
Copy-Item (Join-Path $root "NOTICE.md") $mcpDir -Force
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.md") $mcpDir -Force
$docsSource = Join-Path $root "docs"
$docsDir = Join-Path $appDir "docs"
New-Item -ItemType Directory -Path $docsDir -Force | Out-Null
foreach ($docName in @("DEPENDENCIES.md", "AGENT-ARCHITECTURE.md")) {
    $docPath = Join-Path $docsSource $docName
    if (Test-Path $docPath) {
        Copy-Item $docPath $docsDir -Force
    }
}

# Keep external-Agent templates next to the executable. They contain only
# placeholders and are safe to copy; API keys never enter this folder.
$agentsSource = Join-Path $root "agents"
$agentsDir = Join-Path $appDir "agents"
if (Test-Path $agentsSource) {
    New-Item -ItemType Directory -Path $agentsDir -Force | Out-Null
    Copy-Item (Join-Path $agentsSource "*") $agentsDir -Recurse -Force
}
# Internal design, evidence screenshots and AI process logs are not part of
# the user-facing application package.

$appZip = Join-Path $publish "AstraSearch-v$Version-$Runtime.zip"
$mcpZip = Join-Path $publish "AstraSearch-Mcp-v$Version-$Runtime.zip"
# A publish directory without the requested version is stale output, not a
# successful release. Check the actual files before compressing them.
$desktopExe = Join-Path $appDir "AstraSearch.exe"
$mcpExe = Join-Path $mcpDir "AstraSearch.Mcp.exe"
foreach ($exe in @($desktopExe, $mcpExe)) {
    if (-not (Test-Path $exe)) { throw "发布产物缺少：$exe" }
    $actualVersion = (Get-Item $exe).VersionInfo.ProductVersion
    if (-not $actualVersion -or -not $actualVersion.StartsWith($Version, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "发布产物版本不一致：$exe 实际为 $actualVersion，期望 $Version。"
    }
}
Compress-Archive -Path (Join-Path $appDir "*") -DestinationPath $appZip -CompressionLevel Optimal
Compress-Archive -Path (Join-Path $mcpDir "*") -DestinationPath $mcpZip -CompressionLevel Optimal

$sums = @()
foreach ($file in @($appZip, $mcpZip)) {
    $hash = (Get-FileHash -Algorithm SHA256 $file).Hash.ToLowerInvariant()
    $sums += "$hash  $(Split-Path -Leaf $file)"
}
# LF (not CRLF) so `sha256sum -c` works on Windows, Linux and macOS.
[System.IO.File]::WriteAllText(
    (Join-Path $publish "SHA256SUMS.txt"),
    (($sums -join "`n") + "`n"),
    (New-Object System.Text.UTF8Encoding($false)))

Write-Host "== Done =="
Get-ChildItem $publish | Select-Object Name, Length
