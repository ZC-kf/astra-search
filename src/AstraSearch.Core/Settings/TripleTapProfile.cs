// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
namespace AstraSearch.Core.Settings;

/// <summary>
/// A hold-one-key, tap-another-key-three-times shortcut profile. Kept separate
/// from <see cref="Experience.HotkeyProfile"/> because the gesture is captured
/// by a passive keyboard hook instead of RegisterHotKey.
/// </summary>
public sealed class TripleTapProfile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = "组合触发";
    public string HoldKey { get; set; } = "Ctrl";
    public string TapKey { get; set; } = "Space";
    public bool Enabled { get; set; }

    public TripleTapProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        HoldKey = HoldKey,
        TapKey = TapKey,
        Enabled = Enabled
    };
}
