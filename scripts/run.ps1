# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 凛枫 (Linfeng)
# This file is part of Astra Search.
# Astra Search is free software: you can redistribute it and/or modify it
# under the terms of the GNU General Public License as published by the Free
# Software Foundation, either version 3 of the License, or (at your option)
# any later version.
# Distribution of this program or derivative works must retain this copyright
# and author attribution notice.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dotnet = if ($env:DOTNET_ROOT) { Join-Path $env:DOTNET_ROOT "dotnet.exe" } else { "dotnet" }
& $dotnet run --project (Join-Path $root "src\AstraSearch.Desktop")
