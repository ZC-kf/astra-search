// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Text;

namespace AstraSearch.Core.Watch;

/// <summary>
/// Small, composable watch capabilities. They are prompt-level skills rather
/// than executable plugins so a task can enable several without giving the
/// Agent new host permissions.
/// </summary>
public sealed record WatchSkill(
    string Id,
    string Name,
    string Description,
    string Instruction);

public static class WatchSkillCatalog
{
    public static IReadOnlyList<WatchSkill> All { get; } =
    [
        new(
            "locate",
            "控件定位",
            "优先读取可访问性控件树，用按钮、输入框和文本控件定位，而不是猜测像素。",
            "先看【UI 控件树】，用元素的角色、名称和坐标确定目标；截图和 OCR 只用于补充，不要凭空猜测没有出现在控件树或 OCR 中的目标。"),
        new(
            "click",
            "准确点击",
            "点击前确认目标仍在当前区域，优先点击控件中心，避免点到文字边缘或空白。",
            "点击必须落在目标的中心区域；点击后检查画面或文本是否变化。同一轮动作不超过 3 个，不要把多个不同目标混在一次点击里。"),
        new(
            "type",
            "输入校验",
            "输入前先聚焦输入框，输入后回读画面确认文字完整，避免覆盖或漏字。",
            "输入文字前先点击对应的 Edit/输入框；输入后等待画面稳定并检查值是否完整。需要替换已有内容时，先确认焦点和选区，不要盲目追加。"),
        new(
            "verify",
            "结果验证",
            "每次操作后先观察再判断是否完成，不把“已发出动作”当成“任务已完成”。",
            "每次点击、输入或按键后，必须根据最新画面或控件值验证结果。只有目标状态确认达成时才返回 done=true；没有变化时换一种可验证的下一步。"),
        new(
            "web",
            "网页阅读",
            "适合浏览器和长页面：先读控件树或可见文本，再按需滚动，必要时生成长图。",
            "网页内容优先读取可见控件树和 OCR 文本；需要更多内容时使用滚动或长图，不要一次跳到底部。滚动后重新观察，避免重复点击同一链接。"),
        new(
            "form",
            "表单填写",
            "按字段顺序填写，先聚焦后输入，提交前逐项回读，不擅自提交未知表单。",
            "按字段标签逐项填写；每填一项都确认焦点在该字段且值正确。提交前检查所有必填项；任务没有明确要求时不要点击提交、确认或购买按钮。"),
        new(
            "capture",
            "截图与录屏",
            "需要留证时使用截图、长图或录屏，画面必须干净且只包含目标区域。",
            "需要留证时再调用截图或录屏，动作要说明目的；不要用截图代替对当前状态的判断，也不要连续截取相同画面。"),
        new(
            "reflex",
            "快速连点",
            "对重复出现的同名按钮使用本地控件树连点，减少每一次都等待模型；只用于安全、可逆的重复按钮。",
            "当画面出现名称稳定的重复按钮（例如“点击目标”）时，优先返回 repeat_click，text 填按钮名称中稳定的部分，count 填目标次数（最多 50）；不要对提交、确认、购买、删除等不可逆按钮使用 repeat_click。连点前确认按钮属于当前任务目标。"),
    ];

    public static IReadOnlyList<WatchSkill> Resolve(IEnumerable<string>? ids)
    {
        if (ids is null)
        {
            return [];
        }

        var wanted = ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return All.Where(skill => wanted.Contains(skill.Id)).ToArray();
    }

    public static string BuildPrompt(IEnumerable<string>? ids)
    {
        var skills = Resolve(ids);
        if (skills.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        builder.AppendLine("【启用的监看技能（可组合）】");
        foreach (var skill in skills)
        {
            builder.AppendLine($"- {skill.Name}：{skill.Instruction}");
        }

        return builder.ToString().TrimEnd();
    }

    public static string DisplayNames(IEnumerable<string>? ids)
    {
        var skills = Resolve(ids);
        return skills.Count == 0 ? "未启用技能" : string.Join(" · ", skills.Select(skill => skill.Name));
    }
}
