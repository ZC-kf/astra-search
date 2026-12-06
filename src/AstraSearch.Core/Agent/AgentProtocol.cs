// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
namespace AstraSearch.Core.Agent;

public static class AgentProtocol
{
    public const string PipeName = "AstraSearch.Agent.v1";
    public const int MaxTextCodePoints = 8000;
    public const int ApprovalTimeoutSeconds = 45;
    public const int PairCodeMinutes = 5;
    public const int PairMaxAttempts = 3;
    public const int RequestsPerMinute = 3;
}

public sealed record AgentMessage(
    string Type,
    string? Token = null,
    string? Reason = null,
    string? Code = null,
    string? Profile = null,
    string? Text = null,
    string? Status = null,
    string? TaskId = null,
    string? Error = null);
