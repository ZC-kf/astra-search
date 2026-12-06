// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using AstraSearch.Core.Fill;
using AstraSearch.Desktop.Dialogs;

namespace AstraSearch.Desktop.Controllers;

public sealed class FillController
{
    private readonly AppHost _host;
    private readonly FillWorkflow _workflow = new();
    private FillConfirmWindow? _confirm;
    private bool _armed;

    public FillController(AppHost host) => _host = host;

    public FillPhase Phase => _workflow.Phase;
    public bool IsArmed => _armed;

    public void Begin(string text, int answerVersion)
    {
        if (_armed)
        {
            return;
        }

        if (!_workflow.Begin(text, answerVersion, DateTimeOffset.UtcNow, out var error))
        {
            _host.ShowMessage("无法填入", error ?? "答案不可填入。");
            return;
        }

        if (!_host.Confirm(
                "填入预览",
                $"确认后切到目标应用，点击空白输入框，按 {_host.Settings.FillHotkey} 锁定。\n再按一次确认写入；目标须可见、可写、空白、非密码。",
                _workflow.Text,
                "开始填入"))
        {
            _workflow.Reset();
            return;
        }

        var id = _host.Hotkeys.Register(_host.Settings.FillHotkey, out var hotkeyError);
        if (id == 0)
        {
            _workflow.Reset();
            _host.ShowMessage("快捷键不可用", hotkeyError ?? "填入快捷键注册失败。");
            return;
        }

        _host.FillHotkeyId = id;
        _armed = true;
        _host.SetStatus($"等待目标：切到空白输入框，按 {_host.Settings.FillHotkey} 锁定");
        _host.HideMain();
        _host.Floating?.Hide();
    }

    public async Task OnFillHotkeyAsync()
    {
        if (!_armed)
        {
            return;
        }

        var target = await _host.FillService.GetFocusedTargetAsync();
        if (target is null)
        {
            _host.SetStatus("没有可识别的焦点控件。", true);
            return;
        }

        if (_workflow.Phase == FillPhase.WaitingForTarget)
        {
            if (!_workflow.Lock(target, DateTimeOffset.UtcNow, out var error))
            {
                _host.SetStatus(error ?? "目标不可写入。", true);
                return;
            }

            _confirm?.Close();
            _confirm = new FillConfirmWindow(this, target, _workflow.Text);
            _confirm.ShowConfirmation();
            _host.SetStatus($"已锁定 {target.DisplayName}，再按一次 {_host.Settings.FillHotkey} 确认");
            return;
        }

        if (_workflow.Phase != FillPhase.TargetLocked)
        {
            return;
        }

        if (!_workflow.CanConfirm(DateTimeOffset.UtcNow, out var confirmError))
        {
            End(showError: true, confirmError);
            return;
        }

        if (!_workflow.Revalidate(target, out var revalidateError))
        {
            End(showError: true, revalidateError);
            return;
        }

        _workflow.MarkWriting();
        var result = await _host.FillService.WriteAsync(_workflow.Target!, _workflow.Text);
        _workflow.MarkResult(result.Verified, result.PossiblyWritten);
        End(showError: !result.Verified, result.Error);
    }

    private void End(bool showError, string? message)
    {
        _armed = false;
        _host.Hotkeys.Unregister(_host.FillHotkeyId);
        _host.FillHotkeyId = 0;
        _confirm?.Close();
        _confirm = null;

        if (showError)
        {
            _host.SetStatus(message ?? "填入失败。", true);
            _host.ShowMessage("填入结果", (message ?? "填入失败。") + "\n\n可回到结果页复制答案手动粘贴。");
        }
        else
        {
            _host.SetStatus("已填入并回读一致。");
        }

        _workflow.Reset();
        _host.RequestRefresh();
    }

    public void Cancel()
    {
        if (!_armed)
        {
            return;
        }

        End(showError: false, null);
        _host.SetStatus("已取消填入。");
    }

    internal void Expired()
    {
        if (_armed)
        {
            End(showError: true, "确认已过期，请重新开始填入。");
        }
    }
}
