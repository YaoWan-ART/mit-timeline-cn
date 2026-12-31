using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    private void DrawNextEntry(MitigationPlan plan)
    {
        var now = Playback.TimelineTime(plan);
        foreach (var entry in plan.Entries)
        {
            if (entry.TimeSeconds < now)
                continue;

            var when = Playback.IsPlaying
                ? $"{entry.TimeSeconds - now:0.0} 秒后"
                : PlaybackService.FormatTime(entry.TimeSeconds);
            ImGui.TextColored(OkColor, $"下一次    {when}    {entry.Name}    {entry.Target.ToChinese()}");
            return;
        }

        ImGui.TextColored(MutedColor, plan.Entries.Count == 0 ? "等待添加减伤" : "已到达最后一次减伤");
    }

    private void DrawOverview(MitigationPlan plan)
    {
        var duration = PlaybackService.TimelineDuration(plan);
        if (duration <= 0)
            return;

        var origin = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = Scaled(76);
        ImGui.InvisibleButton("##overview", new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var left = origin.X + Scaled(64);
        var length = Math.Max(1, width - Scaled(82));
        var mouse = ImGui.GetMousePos();
        var cursor = Math.Clamp((mouse.X - left) / length, 0, 1) * duration;
        if (Playback.IsPreviewActive && ImGui.IsItemActive())
            Playback.SeekPreview(cursor);

        float X(double time) => left + length * (float)Math.Clamp(time / duration, 0, 1);
        Vector2 At(float x, float y) => new(x, origin.Y + Scaled(y));
        var draw = ImGui.GetWindowDrawList();
        var muted = ImGui.GetColorU32(MutedColor);
        var accent = ImGui.GetColorU32(OkColor);
        var line = ImGui.GetColorU32(ImGuiCol.Separator);
        draw.AddRectFilled(origin, origin + new Vector2(width, height), ImGui.GetColorU32(Surface), Scaled(6));
        draw.AddText(At(origin.X + Scaled(12), 5), accent, "减伤");
        draw.AddText(At(origin.X + Scaled(12), 28), muted, "机制");
        draw.AddLine(At(left, 14), At(left + length, 14), line, Scaled(2));
        draw.AddLine(At(left, 37), At(left + length, 37), line, Scaled(2));

        var ticks = Math.Clamp((int)(length / Scaled(84)), 2, 12);
        var interval = duration / ticks;
        var step = interval switch
        {
            <= 5 => 5, <= 10 => 10, <= 15 => 15, <= 30 => 30, <= 60 => 60,
            _ => Math.Ceiling(interval / 60) * 60,
        };
        ticks = (int)Math.Ceiling(duration / step);
        for (var i = 0; i <= ticks; i++)
        {
            var seconds = i == ticks ? duration : i * step;
            if (i > 0 && i < ticks && length * (duration - seconds) / duration < Scaled(65))
                continue;
            var x = X(seconds);
            draw.AddLine(At(x, 7), At(x, 46), line);
            var label = $"{(int)seconds / 60}:{(int)seconds % 60:00}";
            draw.AddText(At(x - ImGui.CalcTextSize(label).X * (float)(seconds / duration), 51), muted, label);
        }

        string? detail = null;
        var distance = Scaled(8);
        var onSkills = mouse.Y < origin.Y + Scaled(26);
        foreach (var entry in plan.Entries)
        {
            var x = X(entry.TimeSeconds);
            draw.AddLine(At(x, 8), At(x, 20), accent, Scaled(3));
            if (hovered && onSkills && Math.Abs(x - mouse.X) <= distance)
            {
                distance = Math.Abs(x - mouse.X);
                detail = $"{PlaybackService.FormatTime(entry.TimeSeconds)}    {entry.Name}    {entry.Target.ToChinese()}";
            }
        }

        foreach (var mechanic in plan.Mechanics)
        {
            var x = X(mechanic.TimeSeconds);
            var color = mechanic.Kind switch
            {
                MechanicKind.Tankbuster => ErrorColor,
                MechanicKind.Raidwide => Blue,
                _ => MutedColor,
            };
            draw.AddCircleFilled(At(x, 37), Scaled(4), ImGui.GetColorU32(color));
            if (hovered && !onSkills && Math.Abs(x - mouse.X) <= distance)
            {
                distance = Math.Abs(x - mouse.X);
                detail = $"{PlaybackService.FormatTime(mechanic.TimeSeconds)}    {mechanic.Kind.ToChinese()}    {mechanic.Name}";
            }
        }

        if (Playback.IsPlaying)
        {
            var x = X(Playback.TimelineTime(plan));
            draw.AddLine(At(x, 2), At(x, 48), ImGui.GetColorU32(WarningColor), Scaled(2));
        }
        if (hovered)
        {
            draw.AddLine(At(X(cursor), 4), At(X(cursor), 47), muted);
            var hint = Playback.IsPreviewActive ? "拖动定位测试播放" : "测试播放时可拖动定位";
            ImGui.SetTooltip($"{detail ?? PlaybackService.FormatTime(cursor)}\n蓝色 团伤    红色 死刑    灰色 其他\n{hint}");
        }
    }
}
