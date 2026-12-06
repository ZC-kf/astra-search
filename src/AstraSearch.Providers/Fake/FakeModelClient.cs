// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Runtime.CompilerServices;
using AstraSearch.Core.Model;

namespace AstraSearch.Providers.Fake;

/// <summary>Deterministic client for tests and offline demos.</summary>
public sealed class FakeModelClient : IModelClient
{
    public IReadOnlyList<string> Chunks { get; init; } = ["示例", "答案"];
    public ModelErrorKind? Error { get; init; }
    public TimeSpan ChunkDelay { get; init; } = TimeSpan.Zero;
    public bool EmitAfterCancellation { get; init; }

    public async IAsyncEnumerable<string> StreamAsync(
        ModelRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (Error is { } error)
        {
            throw new ModelException(error, "Fake provider error");
        }

        for (var i = 0; i < Chunks.Count; i++)
        {
            if (ChunkDelay > TimeSpan.Zero)
            {
                await Task.Delay(ChunkDelay, cancellationToken).ConfigureAwait(false);
            }

            if (cancellationToken.IsCancellationRequested && !EmitAfterCancellation)
            {
                yield break;
            }

            yield return Chunks[i];
        }
    }
}
