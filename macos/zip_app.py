# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 凛枫 (Linfeng)
# This file is part of Astra Search.
# Astra Search is free software: you can redistribute it and/or modify it
# under the terms of the GNU General Public License as published by the Free
# Software Foundation, either version 3 of the License, or (at your option)
# any later version.
# Distribution of this program or derivative works must retain this copyright
# and author attribution notice.
"""Create a macOS-friendly .app zip with forward-slash paths and modes."""
from __future__ import annotations

import os
import stat
import sys
import zipfile
from pathlib import Path


def main() -> int:
    if len(sys.argv) != 3:
        print("usage: zip_app.py <Astra Search Mac.app> <output.zip>", file=sys.stderr)
        return 2

    source = Path(sys.argv[1]).resolve()
    target = Path(sys.argv[2]).resolve()
    if not source.is_dir():
        print(f"not a directory: {source}", file=sys.stderr)
        return 2

    target.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(target, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for path in sorted(source.rglob("*")):
            relative = path.relative_to(source).as_posix()
            arcname = f"{source.name}/{relative}"
            if path.is_dir():
                info = zipfile.ZipInfo(arcname.rstrip("/") + "/")
                info.create_system = 3
                info.external_attr = (stat.S_IFDIR | 0o755) << 16
                archive.writestr(info, b"")
                continue

            mode = stat.S_IMODE(path.stat().st_mode)
            if relative == "Contents/MacOS/AstraSearchMac":
                mode = 0o755
            info = zipfile.ZipInfo.from_file(path, arcname)
            info.create_system = 3
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = (stat.S_IFREG | mode) << 16
            with path.open("rb") as handle:
                archive.writestr(info, handle.read())

    print(target)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
