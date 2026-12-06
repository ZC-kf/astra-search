#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 凛枫 (Linfeng)
# This file is part of Astra Search.
# Astra Search is free software: you can redistribute it and/or modify it
# under the terms of the GNU General Public License as published by the Free
# Software Foundation, either version 3 of the License, or (at your option)
# any later version.
# Distribution of this program or derivative works must retain this copyright
# and author attribution notice.
set -euo pipefail

RUNTIME="${1:-osx-arm64}"
VERSION="${2:-1.0.0}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/publish/macos"
APP="$OUT/Astra Search Mac.app"
PAYLOAD="$OUT/payload-$RUNTIME"

rm -rf "$PAYLOAD" "$APP"
mkdir -p "$PAYLOAD" "$APP/Contents/MacOS" "$APP/Contents/Resources"

dotnet publish "$ROOT/macos/AstraSearchMac/AstraSearchMac.csproj" \
  -c Release \
  -r "$RUNTIME" \
  --self-contained true \
  -p:Version="$VERSION" \
  -p:DebugType=None \
  -p:DebugSymbols=false \
  -o "$PAYLOAD"

cp -a "$PAYLOAD/." "$APP/Contents/MacOS/"
find "$APP/Contents/MacOS" -name '*.pdb' -delete
cp "$ROOT/macos/Info.plist" "$APP/Contents/Info.plist"
for notice in LICENSE NOTICE.md THIRD-PARTY-NOTICES.md; do
  if [ -f "$ROOT/$notice" ]; then
    cp "$ROOT/$notice" "$APP/Contents/Resources/$notice"
  fi
done

# A .app is a directory. Keep the zip as the transfer artifact.
ditto -c -k --sequesterRsrc --keepParent "$APP" "$OUT/AstraSearch-Mac-v$VERSION-$RUNTIME.zip"
shasum -a 256 "$OUT/AstraSearch-Mac-v$VERSION-$RUNTIME.zip"
