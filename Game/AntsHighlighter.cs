using System;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace MitTimelineCN;

/// <summary>
/// Hook ActionManager.IsActionHighlighted，在时间轴窗口内返回 true，
/// 让游戏原生“蚂蚁线”高亮对应热键栏技能图标。
/// </summary>
public sealed unsafe class AntsHighlighter : IDisposable
{
    private readonly IPluginLog log;
    private readonly PlaybackService playback;
    private Hook<ActionManager.Delegates.IsActionHighlighted>? hook;

    public AntsHighlighter(IGameInteropProvider gameInterop, PlaybackService playback, IPluginLog log)
    {
        this.playback = playback;
        this.log = log;

        try
        {
            hook = gameInterop.HookFromAddress<ActionManager.Delegates.IsActionHighlighted>(
                ActionManager.MemberFunctionPointers.IsActionHighlighted,
                OnIsActionHighlighted);
            hook.Enable();
            log.Information("原生高亮 hook 已启用。");
        }
        catch (Exception ex)
        {
            log.Error(ex, "启用原生高亮 hook 失败。");
            hook?.Dispose();
            hook = null;
        }
    }

    public bool IsHookActive => hook is not null;

    private bool OnIsActionHighlighted(ActionManager* actionManager, ActionType actionType, uint actionId)
    {
        var currentHook = hook;
        if (currentHook is null)
            return false;

        var original = currentHook.Original(actionManager, actionType, actionId);
        if (original)
            return true; // 保留游戏原有的连击/触发高亮

        if (actionType != ActionType.Action)
            return false;

        return playback.IsActionHighlighted(actionId);
    }

    public void Dispose()
    {
        var currentHook = hook;
        hook = null;

        if (currentHook is null)
            return;

        try
        {
            currentHook.Disable();
            currentHook.Dispose();
            log.Information("原生高亮 hook 已释放。");
        }
        catch (Exception ex)
        {
            log.Error(ex, "释放原生高亮 hook 时出错。");
        }
    }
}
