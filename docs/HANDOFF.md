# 药丸减伤 · 给 DeepSeek 的开发交接

交接基线为 **v0.3.4**，程序集版本为 **0.3.4.0**。这份文档描述这一版的实际实现。开始下一轮工作前，先核对当前分支、项目版本和用户的新需求。

## 先确认工作目录和版本

- 本轮修改目录为 `C:\Users\12860\Documents\deepseek-harness\default-workspace\MitTimelineCN-upload`。旁边还有一个同名但不带 `-upload` 的目录。按文件内容核对工作副本，避免改到旧版。
- 交接时该目录没有 `.git`。线上仓库为 [YaoWan-ART/mit-timeline-cn](https://github.com/YaoWan-ART/mit-timeline-cn)。本地改动是否已经上传，需要单独核对。
- 交接时本机卫月安装目录仍为 `0.3.3.0`（`Disabled=false`）；本地 Release 最新构建为 `0.3.4.0`，尚未替换到安装目录。旧版目录仍存在，不能单凭目录数量判断更新失败。
- 项目面向 FF14 国服橙月，使用 .NET 10、Dalamud CN API 15、C# 和 Dalamud 自带的 ImGui。当前支持骑士、战士、暗黑骑士、绝枪战士。插件提供规划、计时和热键栏提示，不自动施放技能，也不调用 `UseAction`。

先读 [README](../README.md) 了解用户操作，再看 [时间轴预览](timeline.png) 和 [导入预览](import.png)。预览使用模拟数据和离线 ImGui 绘制，菱形为贴图未加载时的占位符。

## 从哪里改起

| 要做的事 | 先读这些文件 | 要留意的行为 |
|---|---|---|
| 调整窗口、导航和主题 | [MainWindow.cs](../Windows/MainWindow.cs)、[Theme](../Windows/MainWindow.Theme.cs) | 同一个 `partial class MainWindow`。主题只在窗口绘制期间生效，尺寸用 `Scaled()`，样式栈保持平衡。 |
| 修改时间轴或编辑器 | [Timeline](../Windows/MainWindow.Timeline.cs)、[Overview](../Windows/MainWindow.Overview.cs) | 上轨减伤、下轨机制、黄线游标。搜索只影响列表，顶部提示取全方案下一条，跟随滚动取筛选后的下一条。 |
| 修改导入或认证 | [Import](../Windows/MainWindow.Import.cs)、[Settings](../Windows/MainWindow.Settings.cs)、[Fflogs](../Fflogs/) | 保存 API 设置后重新配置客户端。战斗列表与玩家列表并排，玩家按战斗缓存。后台任务由窗口 `PollAsync()` 收取结果。 |
| 修改副本匹配 | [Duty](../Windows/MainWindow.Duty.cs)、[PlanAutoSelector](../Game/PlanAutoSelector.cs)、[PlanMatcher](../Timeline/PlanMatcher.cs) | 副本绑定使用 TerritoryTypeId。开启自动切换时，副本内未绑定方案不参与自动高亮。 |
| 修改机制与推荐 | [Mechanics](../Windows/MainWindow.Mechanics.cs)、[Auto](../Windows/MainWindow.Auto.cs)、[AutoPlanner](../Timeline/AutoPlanner.cs) | 推荐由本地规则生成。整场新建保留原方案，基于当前方案只替换旧自动条目。 |
| 新增技能或调整冷却 | [MitigationLibrary](../Timeline/MitigationLibrary.cs)、[TimelineRules](../Timeline/TimelineRules.cs)、[MitigationTarget](../Timeline/MitigationTarget.cs) | 同时检查升级替换、同步等级、共享冷却、充能、可用目标。编辑时排除当前条目自身。 |
| 修改分 P 校准 | [PhaseAnchors](../Windows/MainWindow.PhaseAnchors.cs)、[PhaseAnchorTracker](../Game/PhaseAnchorTracker.cs)、[PhaseAnchor](../Timeline/PhaseAnchor.cs) | P1 从开战计时，P2 起每阶段只启用一种触发方式，支持伤害、读条、技能 ID；阶段可单独开关并显示 Boss 名（取该阶段事件最多的敌方 actor）。旧版 Boss可选中模式已移除，TargetableCandidates 仅保留作 Boss 名迁移来源。 |
| 修改计时或原生高亮 | [CombatTimer](../Game/CombatTimer.cs)、[PlaybackService](../Timeline/PlaybackService.cs)、[AntsHighlighter](../Game/AntsHighlighter.cs) | 保留游戏原有连击和触发高亮。高亮集合整体替换，避免在回调里修改共享集合。 |

## 一帧内发生什么

[Plugin.cs](../Plugin.cs) 注册 `/mits`、窗口和框架回调。`OnFrameworkUpdate()` 依次执行：

1. `PlanAutoSelector.Update()` 根据当前副本和职业选择方案。
2. `Playback.Update()` 更新战斗计时，检查匹配与高亮开关，计算高亮技能集合。
3. `AnchorTracker.Update()` 处理阶段事件。若本帧命中锚点，下一次播放更新会按新偏移重算高亮。

窗口关闭后上述逻辑仍运行。导入任务的结果由窗口绘制时处理，关闭窗口后可能要重新打开才能看到结果。

**时间基准**：顶部显示已播放时长。播放期间 `Playback.TimelineTime(plan)` 等于已播放时长加全局偏移、方案偏移和本次阶段偏移。游标、下一条提醒和高亮共用它。正偏移让提示提前。不要在 UI 里再加一次偏移。

例如，技能落点为 60 秒，全局偏移 +2 秒，方案偏移 −1 秒，无阶段偏移。若提前量为 5 秒、保留为 3 秒，实际计时在 54 至 62 秒内应高亮，含两端。拖到轴上 60 秒时，预览计时应为 59 秒。

| 模式 | 限制与测试方法 |
|---|---|
| 自动战斗 | 要满足副本与职业匹配规则。副本内短暂脱战不重置，团灭、通关和换区需验证重置。 |
| 手动计时 | `/mits start` 跳过自动匹配检查，仍受“仅战斗内高亮”限制。用 `/mits stop` 停止。 |
| 测试播放 | `/mits preview` 要求有减伤条目。跳过副本匹配和仅战斗内限制，仍受高亮总开关控制。只有此模式允许拖动跳转。 |

## 容易破坏已有方案的操作

- [Configuration.cs](../Configuration.cs) 保存全部方案和当前方案 ID。新增持久化字段时考虑旧配置缺字段的默认值，保留方案 ID、来源、目标和时间。不要提交用户的插件配置、Client Secret、令牌或带凭据的日志。
- 修改条目后排序并保存。修改机制、技能、职业或副本后，让受影响的推荐预览失效。切换方案时检查 `ClearTimelineTransientState()`，避免编辑、删除确认或预览指向上一个方案。
- 刷新 FFLogs 机制会保留手动机制，重建导入机制和阶段锚点，覆盖手动锚点选择，保留每段启用开关和旧 Boss 名兜底，清除旧自动减伤。两个刷新入口共用确认逻辑。若请求期间用户切换方案，按请求发起时的方案 ID 回写。
- 旧方案可能缺少受击目标。死刑目标未知时保留提示，不要默认当成自己。另一名坦克的职业会影响支援减目标。

## 验证清单

本轮（v0.3.4）核心逻辑测试通过，Release 构建 0 警告、0 错误。v0.3.3 曾用临时测试程序离线绘制 800×540 和 1000×760 两种尺寸并验证空方案、轴长、预览启动、跳转与高亮、停止、阶段校准、手动模式禁止跳转、重新播放；v0.3.4 新增的阶段开关列和 Boss 名显示尚未离线截图或实机验证。临时程序未随仓库提交，以下是可重复的手工验收步骤。

1. 输入 `/mits`，新建空白方案。空方案不能播放。选职业、绑定副本、添加两条减伤，检查重复冷却、目标、备注、排序和重新打开后的保存结果。
2. 导入一份有多场战斗的国服报告，试用编号搜索、仅击杀、切换玩家。确认选中战斗、参考坦克和最终方案一致。测试时不要把真实凭据写进仓库。
3. 开始测试播放，拖动到技能前后，核对黄线、下一条、表格跟随和热键栏。缩小窗口后检查按钮和文字。停止再开始应从头计时。
4. 在复制的测试方案上，分别试两种推荐模式。取消刷新应无变化，确认刷新后核对手动条目、自动条目和阶段锚点。
5. **仍需游戏内验证**：进本换职自动匹配、实际技能贴图、热键栏原生高亮、团灭重置、三类锚点触发（伤害/读条/技能ID）、每个 P 的开关与 `/mits p` 手动校准。离线测试无法证明这些行为。用 `/mits status` 和 `/xllog` 定位异常。

## 构建与卫月发布

在项目根目录使用 PowerShell。依赖来自本机橙月的 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev`。以下检查会对比实际 DLL、包内清单、仓库清单和 ZIP 内 DLL 内容。

```powershell
$ErrorActionPreference = 'Stop'
dotnet build -c Release --no-incremental
if ($LASTEXITCODE -ne 0) { throw '构建失败' }
$root = (Resolve-Path 'bin/Release').Path
$dll = Join-Path $root 'MitTimelineCN.dll'
$version = [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString()
$repo = (Get-Content repo.json -Raw -Encoding UTF8 | ConvertFrom-Json)[0]
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $root 'MitTimelineCN/latest.zip'))
try {
    $reader = [IO.StreamReader]::new($zip.GetEntry('MitTimelineCN.json').Open())
    try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    if ($manifest.AssemblyVersion -ne $version -or $repo.AssemblyVersion -ne $version -or
        $manifest.InternalName -ne $repo.InternalName -or $manifest.DalamudApiLevel -ne $repo.DalamudApiLevel) {
        throw '清单与构建不一致'
    }
    $stream = $zip.GetEntry('MitTimelineCN.dll').Open()
    try { $hash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
    if ($hash -ne (Get-FileHash $dll).Hash) { throw '包内 DLL 与构建不一致' }
    "验证通过 $version"
} finally { $zip.Dispose() }
```

**版本历史**：v0.3.3 时 GitHub 标签和仓库清单曾写成 v0.3.3，而项目仍编译出 0.3.2.0；后来按作者要求统一到 0.3.3.0。当前交接基线为 0.3.4.0。

下次发布时，先明确目标版本。若要向已装 0.3.3.0 的用户推送更新，应使用更高版本。同版本替换附件不能让已装同版本的客户端识别出升级。

1. 同步更新 [项目文件](../MitTimelineCN.csproj) 的 `Version`、[repo.json](../repo.json) 与 [示例清单](../repo.json.example) 的 `AssemblyVersion`、README 当前版本。将 `LastUpdate` 更新为 Unix 秒时间戳，保留字符串格式。运行上面的检查。
2. 提交完整源码及文档，包含新增的 `Windows/MainWindow.Theme.cs`、`Windows/MainWindow.Overview.cs` 与 `docs/`。不要把 `bin/`、`obj/` 或本机 NuGet 配置提交进源码仓库。
3. 获得作者发布授权后，在 [GitHub Releases](https://github.com/YaoWan-ART/mit-timeline-cn/releases) 发布对应标签，上传 **`bin/Release/MitTimelineCN/latest.zip`**，文件名保持 `latest.zip`，确认该版本为 Latest。GitHub 自动生成的源码压缩包不能供卫月安装。
4. 确认 [下载地址](https://github.com/YaoWan-ART/mit-timeline-cn/releases/latest/download/latest.zip) 返回新包，再让主分支的 [仓库清单](https://raw.githubusercontent.com/YaoWan-ART/mit-timeline-cn/main/repo.json) 对外提供新版本。核对三条下载链接，避免清单指向旧包。
5. 从旧版刷新卫月插件仓库，检查更新、安装、重新加载，再核对安装目录里的清单与 DLL。若未发现更新，依次检查安装来源、线上清单、版本大小、附件名、网络和日志。不要删除用户配置来排查版本问题。

## 后续开发建议

先完成实机回归，再按作者指定的优先级开发。README 中的机制与减伤联动移动、阶段倒计时悬浮窗、按伤害量优化推荐、治疗职业支持仍是计划。若先做机制联动，建议先设计稳定的机制标识和刷新后的重匹配策略，避免把列表下标当作持久关联。
