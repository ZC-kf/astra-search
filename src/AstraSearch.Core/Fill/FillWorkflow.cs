// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Contracts;
using AstraSearch.Core.Session;

namespace AstraSearch.Core.Fill;

public enum FillPhase
{
    Idle,
    WaitingForTarget,
    TargetLocked,
    Writing,
    Verified,
    Unverified,
    Failed
}

/// <summary>
/// The two-step fill confirmation. Times are measured from the moment the user
/// starts the fill flow (first hotkey window is 30s, confirm window is 15s).
/// </summary>
public sealed class FillWorkflow
{
    public const int MaxCodePoints = 500;
    public static readonly TimeSpan TargetWindow = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan ConfirmWindow = TimeSpan.FromSeconds(15);

    public FillPhase Phase { get; private set; } = FillPhase.Idle;
    public string Text { get; private set; } = string.Empty;
    public int AnswerVersion { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? LockedAt { get; private set; }
    public FillTarget? Target { get; private set; }
    public string? Error { get; private set; }

    public bool Begin(string text, int answerVersion, DateTimeOffset now, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "答案为空，无法填入。";
            return false;
        }

        if (text.Contains('\n') || text.Contains('\r'))
        {
            error = "答案包含换行，请编辑为单行或复制全文。";
            return false;
        }

        if (ContextBuilder.CountCodePoints(text) > MaxCodePoints)
        {
            error = $"答案超过 {MaxCodePoints} 个字符，请编辑为单行或复制全文。";
            return false;
        }

        Text = text.Trim();
        AnswerVersion = answerVersion;
        StartedAt = now;
        LockedAt = null;
        Target = null;
        Error = null;
        Phase = FillPhase.WaitingForTarget;
        return true;
    }

    public bool Lock(FillTarget target, DateTimeOffset now, out string? error)
    {
        error = null;
        if (Phase != FillPhase.WaitingForTarget)
        {
            error = "填入流程不在等待目标的状态。";
            return false;
        }

        if (now - StartedAt > TargetWindow)
        {
            error = "已超过 30 秒，请重新开始填入。";
            Phase = FillPhase.Failed;
            Error = error;
            return false;
        }

        if (!target.IsWritableEmptySingleLine)
        {
            error = "目标必须是可见、启用、可写、空白、非密码的单行文本字段。";
            return false;
        }

        Target = target;
        LockedAt = now;
        Phase = FillPhase.TargetLocked;
        return true;
    }

    public bool CanConfirm(DateTimeOffset now, out string? error)
    {
        error = null;
        if (Phase != FillPhase.TargetLocked || Target is null || LockedAt is null)
        {
            error = "尚未锁定目标。";
            return false;
        }

        if (now - LockedAt > ConfirmWindow)
        {
            error = "确认已过期，请重新锁定目标。";
            Phase = FillPhase.Failed;
            Error = error;
            return false;
        }

        return true;
    }

    public bool Revalidate(FillTarget fresh, out string? error)
    {
        error = null;
        if (Target is null)
        {
            error = "尚未锁定目标。";
            return false;
        }

        if (fresh.WindowHandle != Target.WindowHandle ||
            fresh.ProcessId != Target.ProcessId ||
            !fresh.RuntimeId.SequenceEqual(Target.RuntimeId) ||
            !fresh.IsWritableEmptySingleLine)
        {
            error = "目标窗口、控件或内容已变化，已取消写入。";
            Phase = FillPhase.Failed;
            Error = error;
            return false;
        }

        return true;
    }

    public void MarkWriting() => Phase = FillPhase.Writing;

    public void MarkResult(bool verified, bool possiblyWritten)
    {
        Phase = verified ? FillPhase.Verified : (possiblyWritten ? FillPhase.Unverified : FillPhase.Failed);
        Error = verified ? null : (possiblyWritten ? "写入结果待核实。" : "未能写入目标控件。");
    }

    public void Reset()
    {
        Phase = FillPhase.Idle;
        Target = null;
        LockedAt = null;
        Error = null;
    }
}
