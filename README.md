# 药丸减伤（MitTimelineCN）

FF14 国服 Dalamud 插件（v0.3.0，**测试用名**，正式上线前会改名）。

导入国服 [FFLogs](https://cn.fflogs.com/) 战斗报告，提取某个坦克玩家在什么时间开了什么减伤，做成该场战斗的时间轴；进游戏打同一个副本时，到对应时间点用游戏原生“蚂蚁线”高亮热键栏上的技能图标。

> 非目标：不自动施放技能、不调用 `UseAction`、不做循环/脚本。

## 当前状态

- 已在实机跑通：国服 FFLogs 报告导入、时间轴、原生热键栏高亮。
- 已新增并测试通过核心逻辑：按当前副本 + 职业自动切换方案、绑定副本、FFLogs 团伤/死刑机制点提取、本地自动推荐减伤（冷却/充能/等级/目标感知），以及分 P 伤害锚点自动选择（0.3.0，伤害监听 hook 已编译，待实机验证）。
- 当前环境：.NET SDK 10.0.101；橙月内置 Dalamud 15.0.5.0（API 15）；游戏位于 `D:\FF14\最终幻想XIV`。

## v1 功能

- **输入**：国服 FFLogs 报告链接或报告代码 + 战斗编号；API 域名可配置（默认 `https://cn.fflogs.com`）。
- **解析**：OAuth `client_credentials` 换 token；GraphQL 拉取战斗列表、玩家列表、技能施放事件；按 `timestamp - fight.startTime` 换算成相对秒数。
- **四坦减伤技能库**：骑士 / 战士 / 暗黑骑士 / 绝枪战士，含职能技能（铁壁、雪仇、亲疏自行）与职业减伤、护盾、治疗、无敌技能；超过 92 级的升级技能也已覆盖。
- **多方案**：可同时保存多个时间轴方案（不同副本、不同职业），方案列表点击切换当前方案。
- **副本绑定与自动切换**：每个方案可绑定一个副本；进入副本/切换职业时按“当前副本 + 当前职业”自动切换当前方案。开启自动切换时，副本内只允许绑定了当前副本且职业匹配的方案触发，未绑定/不匹配不会自动高亮。
- **机制点**：导入时从 FFLogs `DamageTaken` 事件按时间窗口合并提取。命中 4 人及以上记为**团伤**（包括“坦克受到大伤害但全团也掉血”的挡枪机制）；只命中坦克 1~2 人且达到大伤害阈值的记为**死刑**；记录每次机制的受击目标，供目标判断使用。
- **点击机制加减伤**：机制列表中每个机制行可以直接选择技能，以该机制的伤害落点时间添加一条手动减伤；也可以手动添加/删除机制点，旧方案可点“刷新机制”补拉。当前方案时间点附近处于冷却中的技能会标为不可选。
- **自动推荐（第一版）**：时间轴页新增“自动推荐”视图，使用本地确定性规则（不联网、不使用模型）根据当前方案职业/机制自动生成推荐：
  - 团伤使用团减（雪仇、圣光幕帘、武装戍卫、摆脱、暗黑布道、光之心等）；
  - 死刑命中自己时使用自身减伤；
  - 死刑只命中搭档时使用可对队友使用的支援减（干预、至黑之夜、献奉、原初的勇猛、石之心/刚玉之心），团减不会当支援减；
  - 按冷却、充能、升级技能等级同步过滤；可使用“整场新建”（不改当前方案）或“基于当前方案”（保留导入/手动条目，只替换旧自动条目）；
  - 结果先预览，可手动修改；未覆盖的机制和缺少目标信息的旧机制会列出原因。
- **时间轴**：可增删改条目（时间、技能、备注）；手动添加/编辑条目时同样检查冷却和目标时间冲突；支持测试播放。
- **分 P 阶段锚点**：导入/刷新 FFLogs 方案时读取 `phaseTransitions`，把每个 P 拆出来；自动为该 P 选择**第一个玩家受伤事件**的技能 ID 作为锚点，同时保留该 P 的全部伤害技能供手动改选。
  - P1 从战斗开始计时，不使用锚点；P2 起监听游戏收到的 ActionEffect 包，命中当前等待的锚点技能时自动把时间轴对齐到该技能在参考日志中的时间，避免某一 P 打快/打慢影响后续。
  - 每个 P 的锚点伤害可在“阶段锚点”视图下拉修改，可单独/全部恢复自动；锚点 ID 在更早阶段出现过时会给出提前触发警告。
  - 关闭“启用阶段锚点自动校准”后不自动触发；播放中也可用 `/mits p` 手动对齐下一 P。
  - 当前版本还没有单独的“下一 P 倒计时/悬浮窗”视觉，只实现了锚点选择、自动校准和状态提示。
- **战斗计时**：进入战斗自动开始；副本内掉出战斗不重置；团灭、通关、换区重置；副本外脱战 60 秒后重置（可配置）。
- **原生高亮**：hook `ActionManager.IsActionHighlighted`，窗口内对目标 `actionId` 返回 `true`；先调用原函数，保留游戏原有的连击/触发高亮。只处理 `ActionType.Action`。
- **命令**：`/mits`、`/mits start|stop|reset|preview|p|toggle|status|window`。
- **只做国服**。奶位/治疗职业支持放到后续版本。

## 环境要求

- Windows
- FF14 国服 + 橙月（XIVLauncherCN），内置 Dalamud API 15
- .NET SDK 10（当前机器已安装 10.0.101）

## 构建

```powershell
dotnet build -c Release
```

首次构建会从 NuGet 还原 `Dalamud.CN.NET.Sdk 15.0.0` 和 `DalamudPackager 15.0.0`。CN SDK 默认从 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev` 读取 Dalamud / FFXIVClientStructs 等引用。

构建产物：

- DLL：`bin\Release\MitTimelineCN.dll`
- 插件清单：`bin\Release\MitTimelineCN.json`
- 发布用压缩包：`bin\Release\MitTimelineCN\latest.zip`

> 仓库不包含 `NuGet.config`（已在 `.gitignore` 中忽略），本机如需离线缓存源可自行创建，不要提交。

## 开发环境加载

1. 构建 Debug 或 Release。
2. 游戏内执行 `/xlsettings` → Experimental → Dev Plugin Locations。
3. 填入 `MitTimelineCN.dll` 的完整路径（例如 `...\MitTimelineCN\bin\Release\MitTimelineCN.dll`），添加并保存。
4. `/xlplugins` → Dev Tools（或“开发插件”）中启用“药丸减伤”。
5. 游戏内输入 `/mits` 打开窗口。

## 使用流程

1. 在 `https://cn.fflogs.com/api/clients/` 创建自己的 API Client，得到 Client ID / Client Secret。
2. 游戏内 `/mits` 打开窗口 → “设置”页填写 API 域名、Client ID、Client Secret，保存。
3. “导入 FFLogs”页粘贴报告链接并点“解析报告”。
4. 选择一场战斗 → 选择参考玩家 → 点“导入为时间轴”。
5. 到“时间轴”页：
   - 顶部用“方案”下拉框切换方案，“名称 / 职业 / 副本 / 偏移”在紧凑的设置格里修改。点“选择副本...”搜索并绑定该方案对应的副本；也可以进入副本后点“绑定当前副本”。
   - 下方分 **减伤时间轴**、**机制点**、**自动推荐** 和 **阶段锚点** 四个视图。
   - 导入新方案会自动带出团伤/死刑机制点和阶段锚点；旧方案可在“机制点”或“阶段锚点”视图点刷新（会带上目标数据、阶段锚点，并清除旧的自动推荐条目）。
   - 在机制视图里可按关键字搜索/按类型筛选；点机制行的“＋减伤”选择技能即可在该机制时间点添加减伤（条目在“减伤时间轴”视图里查看/编辑）。
   - 在“自动推荐”视图点“生成推荐”，预览后选择“整场新建”或“基于当前方案”应用。推荐使用当前方案绑定的副本等级选择升级技能（例如绝龙诗 90 级用预警/复仇/暗影墙/星云，满级用极致防御/戮罪/暗影卫/大星云），未绑定副本时按 100 级处理。
   - 在“阶段锚点”视图查看每个 P 的第一个伤害锚点；点自动可换回第一伤害，或从下拉列表手动选择该 P 的其他伤害技能。播放时命中锚点会自动校准，也可以用 `/mits p` 手动对齐下一 P。
6. 给不同副本/职业分别导入方案并绑定副本后，进入匹配的副本并切到对应职业时会自动切换到对应方案。
7. 进本后进入战斗自动开始计时；到时间轴窗口内，对应技能会被游戏原生高亮。需要把技能放在热键栏上。

> 自动切换开启时，进入副本后只使用“绑定了该副本 + 职业匹配”的方案；未绑定方案不会在副本中自动触发。`测试播放` 不受此限制。
>
> 从旧版本升级：已有方案不会自动带副本绑定和机制点。请到“时间轴”页点“选择副本...”绑定该方案对应的副本，再点“刷新机制”补拉机制；新导入的方案会自动带机制点，但仍需要绑定副本。
>
> 旧版机制数据没有受击目标信息，自动推荐会把相关死刑标记为“目标未知”；必须先在“机制点”视图点一次“刷新机制”（需要该方案有 FFLogs 报告和战斗编号）才能启用目标感知的推荐。
>
> 阶段锚点数据也是 0.3.0 新增的；旧方案需要点一次“刷新机制”或“刷新阶段与机制”才会生成锚点。刷新会用参考日志的自动结果覆盖当前方案的手动锚点选择。

### FFLogs 报告示例

支持：

- `https://cn.fflogs.com/reports/<code>#fight=<id>`
- `https://cn.fflogs.com/reports/<code>?fight=<id>`
- `https://cn.fflogs.com/reports/<code>#fight=last`
- 直接填报告代码（`<code>`），解析后从列表选择战斗

只读取公开报告。遇到 401/403/404/429 会给出中文错误提示；token 会缓存到过期，429 会退避重试，但不会无限重试。

## 原生高亮说明

- 高亮判定：高亮开关打开、播放活跃、在时间轴窗口内（默认提前 5 秒、到点后保留 3 秒）、当前方案包含该技能。
- `测试播放` 不受“仅在战斗中高亮”和副本/职业匹配限制；正常战斗播放会按这些条件过滤。
- 自动切换只考虑绑定了副本的方案；同一副本/职业有多个方案时，当前已选方案若匹配则保留，否则选最近激活/导入的方案。
- 只有放在热键栏上的技能才会显示游戏原生高亮；这是游戏自身行为，不是插件 bug。
- 与 VanillaPlus 的 AbilityAnts 等也 hook 该函数的插件共存时，始终先调用原函数，再附加我们的判定。
- 全局/方案都有时间偏移设置，可用于校准 FFLogs 的 t=0 与游戏检测到 `InCombat` 的 t=0 差异；正数表示时间轴整体提前。

## 安全与配置

- Client ID / Client Secret 只保存在本机 Dalamud 插件配置中（`%APPDATA%\XIVLauncherCN\pluginConfigs\MitTimelineCN.json`），不会写入源码或上传。
- 不要把 `%APPDATA%` 下的插件配置、`bin/`、`obj/` 或任何密钥提交到 GitHub。
- 请使用公开报告测试；需要权限的报告/私密日志暂不支持。
- 插件日志不会打印 token / secret。

## 命令

| 命令 | 作用 |
|---|---|
| `/mits` | 打开/关闭窗口 |
| `/mits start` | 手动开始计时（不会自动重置） |
| `/mits stop` | 停止计时与高亮 |
| `/mits reset` | 重置计时 |
| `/mits preview` | 测试播放当前方案 |
| `/mits p` | 手动对齐下一阶段锚点（别名 `/mits phase`） |
| `/mits toggle` | 开关高亮 |
| `/mits status` | 查看状态 |
| `/mits window` | 开关窗口 |

## 项目结构

```
MitTimelineCN/
  MitTimelineCN.csproj
  Plugin.cs
  Configuration.cs
  Fflogs/
    FflogsModels.cs
    FflogsClient.cs
    FflogsImporter.cs
    FflogsMechanicsExtractor.cs
    FflogsPhaseAnchorExtractor.cs
  Timeline/
    MitigationTag.cs
    MitigationSkill.cs
    MitigationLibrary.cs
    TimelineEntry.cs
    MitigationPlan.cs
    MechanicMarker.cs
    PhaseAnchor.cs
    PlanMatcher.cs
    TimelineRules.cs
    AutoPlanner.cs
    PlaybackService.cs
  Game/
    CombatTimer.cs
    AntsHighlighter.cs
    PhaseAnchorTracker.cs
    PlanAutoSelector.cs
    GameDutyData.cs
  Windows/
    MainWindow.cs
    MainWindow.Import.cs
    MainWindow.Timeline.cs
    MainWindow.Settings.cs
    MainWindow.Duty.cs
    MainWindow.Mechanics.cs
    MainWindow.Auto.cs
    MainWindow.PhaseAnchors.cs
  repo.json
  repo.json.example
  GITHUB.md
  README.md
```

## 上传 GitHub

不会用 Git 的话，直接看 [GITHUB.md](GITHUB.md)，按里面的 GitHub Desktop 步骤一步步点就行。

## 后续计划

- v2：自动推荐后续迭代（按伤害量叠加减伤、策略权重/更精细的机制数据）、减伤条目绑定机制并随机制整体移动；阶段锚点后续加上下 P 倒计时/悬浮窗显示。
- 奶位减伤/治疗技能支持（白魔、学者、占星、贤者）。
- 完善技能库的数据来源（运行时 Lumina Action 表 / 国服版本差异兜底）。
- 可选：ImGui 悬浮提醒作为原生高亮不可用时的回退；GitHub 预设库共享（仅托管生成的方案 JSON）。

## 许可证

暂未指定；由作者后续决定。
