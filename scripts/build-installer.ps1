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
    [string]$Dotnet = "dotnet",
    [switch]$SkipAppPublish
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dotnet = $Dotnet
$publish = Join-Path $root "publish"
$distName = "AstraSearch-Setup-v$Version-$Runtime"
$dist = Join-Path $publish $distName
$setupOut = Join-Path $publish "setup-publish"

Write-Host "== Build installer $Version =="
if (-not $SkipAppPublish) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "publish.ps1") -Version $Version -Runtime $Runtime
    if ($LASTEXITCODE -ne 0) { throw "Application publish failed" }
}

if (Test-Path $dist) {
    Get-ChildItem -LiteralPath $dist -Force | Remove-Item -Recurse -Force
}
New-Item -ItemType Directory -Path $dist -Force | Out-Null
if (Test-Path $setupOut) {
    Get-ChildItem -LiteralPath $setupOut -Force | Remove-Item -Recurse -Force
}

& $dotnet publish (Join-Path $root "installer\AstraSearch.Setup") -c Release -r $Runtime --self-contained true `
    -p:Version=$Version -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -p:DebugSymbols=false -o $setupOut
if ($LASTEXITCODE -ne 0) { throw "Setup publish failed" }

Copy-Item (Join-Path $setupOut "AstraSearch.Setup.exe") (Join-Path $dist "AstraSearch.Setup.exe") -Force
$packageApp = Join-Path $dist "app"
New-Item -ItemType Directory -Path $packageApp -Force | Out-Null
Copy-Item (Join-Path $publish "$Runtime\app\*") $packageApp -Recurse -Force
Copy-Item (Join-Path $root "LICENSE") $packageApp -Force
Copy-Item (Join-Path $root "NOTICE.md") $packageApp -Force
Copy-Item (Join-Path $root "THIRD-PARTY-NOTICES.md") $packageApp -Force
$licensesSource = Join-Path $root "LICENSES"
if (Test-Path $licensesSource) {
    Copy-Item $licensesSource $packageApp -Recurse -Force
}
$dependencyDoc = Join-Path $root "docs\DEPENDENCIES.md"
if (Test-Path $dependencyDoc) {
    Copy-Item $dependencyDoc (Join-Path $dist "DEPENDENCIES.md") -Force
}

$readmeText = @(
    "Astra Search $Version 安装说明",
    "",
    "1. 双击 AstraSearch-Setup-v$Version-$Runtime.exe 开始安装。",
    "2. 选择安装目录（默认当前用户目录，无需管理员权限），点击「安装」。",
    "3. 安装完成后，在完成页选择是否现在打开软件和是否开机自启，然后点击「完成」。",
    "4. 卸载：Windows 设置 → 应用 → 已安装的应用 → Astra Search；也可运行安装目录中的 Uninstall.exe。",
    "   卸载只删除安装清单中的 Astra Search 文件；你自己放进该目录的其他文件会保留。",
    "5. 安装包未做代码签名，首次运行可能出现 SmartScreen 提示；请先核对随包 SHA-256。",
    "",
    "运行时、VC++ 运行库和依赖已随安装包提供，不需要另外下载环境。"
) -join "`r`n"
$readmeText | Set-Content (Join-Path $dist "README-INSTALL.txt") -Encoding UTF8

$zip = Join-Path $publish "$distName.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
$setupVersion = (Get-Item (Join-Path $setupOut "AstraSearch.Setup.exe")).VersionInfo.FileVersion
if (-not $setupVersion -or -not $setupVersion.StartsWith($Version, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "安装器版本不一致：实际为 $setupVersion，期望 $Version。"
}
$packageExe = Join-Path $packageApp "AstraSearch.exe"
if (-not (Test-Path $packageExe)) { throw "安装包缺少 AstraSearch.exe。" }
$packageVersion = (Get-Item $packageExe).VersionInfo.ProductVersion
if (-not $packageVersion -or -not $packageVersion.StartsWith($Version, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "安装包版本不一致：实际为 $packageVersion，期望 $Version。"
}
Compress-Archive -Path (Join-Path $dist "*") -DestinationPath $zip -CompressionLevel Optimal
$packageArchive = Join-Path $dist "AstraSearch.package.zip"
if (Test-Path $packageArchive) { Remove-Item $packageArchive -Force }
Compress-Archive -Path (Join-Path $dist "app") -DestinationPath $packageArchive -CompressionLevel Optimal
$singleExe = Join-Path $publish "$distName.exe"
if (Test-Path $singleExe) { Remove-Item $singleExe -Force }
$sed = Join-Path $publish "$distName.sed"
$sedLines = @(
    "[Version]",
    "Class=IEXPRESS",
    "SEDVersion=3",
    "[Options]",
    "PackagePurpose=InstallApp",
    "HideExtractAnimation=1",
    "ShowInstallProgramWindow=0",
    "UseLongFileName=1",
    "InsideCompressed=1",
    "CAB_FixedSize=0",
    "CAB_ResvCodeSigning=0",
    "RebootMode=N",
    "InstallPrompt=",
    "DisplayLicense=",
    "FinishMessage=",
    "TargetName=$singleExe",
    "FriendlyName=Astra Search $Version",
    "AppLaunched=AstraSearch.Setup.exe",
    "PostInstallCmd=<None>",
    "AdminQuietInstCmd=",
    "UserQuietInstCmd=",
    "SourceFiles=SourceFiles",
    "[Strings]",
    'FILE0="AstraSearch.Setup.exe"',
    'FILE1="AstraSearch.package.zip"',
    'FILE2="README-INSTALL.txt"',
    "[SourceFiles]",
    "SourceFiles0=$dist",
    "[SourceFiles0]",
    "%FILE0%=",
    "%FILE1%=",
    "%FILE2%="
)
[System.IO.File]::WriteAllText($sed, (($sedLines -join "`r`n") + "`r`n"), [System.Text.Encoding]::ASCII)
& "$env:WINDIR\System32\iexpress.exe" /N /Q $sed
$deadline = (Get-Date).AddMinutes(10)
while ((Get-Process -Name iexpress -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
}
$lastSize = -1
$stable = 0
while ((Get-Date) -lt $deadline) {
    if (Test-Path $singleExe) {
        $size = (Get-Item $singleExe).Length
        if ($size -gt 100MB -and $size -eq $lastSize) {
            $stable++
            if ($stable -ge 3) { break }
        }
        else {
            $stable = 0
        }
        $lastSize = $size
    }
    Start-Sleep -Seconds 2
}
if (-not (Test-Path $singleExe) -or (Get-Item $singleExe).Length -lt 100MB) {
    throw "单文件安装器封装失败：IExpress 未生成完整输出文件。"
}
if ($LASTEXITCODE -ne 0) {
    throw "单文件安装器封装失败（IExpress 退出码 $LASTEXITCODE）。"
}
$hash = (Get-FileHash -Algorithm SHA256 $singleExe).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText(
    (Join-Path $publish "SHA256SUMS-installer.txt"),
    ("$hash  $(Split-Path -Leaf $singleExe)`n"),
    (New-Object System.Text.UTF8Encoding($false)))
Remove-Item $sed -Force
Remove-Item $packageArchive -Force

Write-Host "== Done =="
Get-Item $singleExe | Select-Object Name, Length
Write-Host "SHA256: $hash"
