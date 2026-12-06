// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
namespace AstraSearch.Core.Requests;

/// <summary>
/// One global model request. Starting a new one invalidates the old generation
/// before the old transport is cancelled, so late deltas are dropped.
/// </summary>
public sealed class RequestGate
{
    private readonly object _lock = new();
    private long _generation;
    private CancellationTokenSource _current = new();

    public RequestLease Begin()
    {
        CancellationTokenSource next;
        CancellationTokenSource? previous;
        long generation;
        lock (_lock)
        {
            generation = ++_generation;
            previous = _current;
            next = new CancellationTokenSource();
            _current = next;
        }

        try
        {
            previous.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A completed request may already have disposed its own source.
        }

        return new RequestLease(this, generation, next, next.Token);
    }

    public void Invalidate()
    {
        CancellationTokenSource? current;
        lock (_lock)
        {
            _generation++;
            current = _current;
        }

        try
        {
            current.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // A completed request may already have disposed its own source.
        }
    }

    public bool IsCurrent(long generation) => Interlocked.Read(ref _generation) == generation;

    public sealed class RequestLease : IDisposable
    {
        private readonly RequestGate _gate;
        private readonly CancellationTokenSource _source;

        internal RequestLease(RequestGate gate, long generation, CancellationTokenSource source, CancellationToken token)
        {
            _gate = gate;
            _source = source;
            Generation = generation;
            Token = token;
        }

        public long Generation { get; }
        public CancellationToken Token { get; }
        public bool IsCurrent => _gate.IsCurrent(Generation);
        public void Dispose() => _source.Dispose();
    }
}
