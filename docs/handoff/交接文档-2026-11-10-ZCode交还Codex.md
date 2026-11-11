# 85A 模拟端交接：教程第二房升级与教程后黑屏

日期：2026-11-10
工作区：`D:\Users\苏柒\Documents\Codex\DNF 85A`
交还方：ZCode（本会话）
接手方：Codex
接手目标：决定并实施「教程第二房升到 2 级」与「教程完成后黑屏」两项修复。

本文只记录已核实的事实、已部署的状态和两条候选路线。**具体实施哪条、怎么实施，由 Codex 决定。** ZCode 本轮未改任何 `src/` 代码，未构建、未部署、未删档。

---

## 0. 先读和必须遵守的边界

1. 先读工作区根目录 `AGENTS.md`。主线是 `src/Native85Server/`，数据是 `runtime85/`。
2. 只操作本任务明确 PID，**不要按进程名批量结束进程**。
3. 已接任务列表以游戏内 **F2** 或 CMD4 活动任务槽为准；Seria 的「委托」只展示候选任务。
4. 部署前备份运行 DLL/数据。不提交客户端、PVF、数据库、日志、抓包、构建目录或凭据。当前**不要自动提交或推送**。
5. 不能把「协议 case 存在」「离线自测通过」或「客户端构包函数执行」当成完整业务完成。必须核对字段、发送链路、服务端 owner、持久化、重放及客户端消费。
6. 改 `character_world_state` 里的 `byte[]` 字段**必须写 base64 字符串**（例如 `EscaladeTutorialFlags` 是 `"AAAAAAAAAAAAAAAAAAAAAA=="`）。写成 JSON 数组会让服务端抛 `JsonException` 并直接断连——本轮已因此让客户端断线两次。
7. 启动脚本必须用 `pwsh.exe`。用 `powershell.exe` 会按 ANSI 解析 UTF-8 脚本并报语法错。

---

## 1. 当前实机环境（最后一次核对值，接手必须先重核）

| 项 | 值 |
| --- | --- |
| 服务端 PID | **33764**（13:48:55 启动，`dotnet Native85Server.dll --serve ./Data/Pvf/Script.pvf`） |
| 客户端 | 上一轮 PID 32012，测试结束后**已退出**，当前无 `DNF.exe` |
| 兼容层 | 上一轮 PID 36656，随客户端退出 |
| 运行 DLL SHA-256 | `a4a7beb3b3cfc1128c643f5fc6c571a001078766761ad7f7e485e0c41f817e0c`（与构建产物一致） |
| 存档 | `runtime85/Data/native85.db`，13:48 删除重建后新建过 1 个角色 |

存档当前内容（只读核对）：

- `accounts=1`、`characters=1`、`character_items=3`、`character_world_state=1`、`character_tutorial_rewards=1`
- 角色 `id=1, slot=0, name=test, job=0`（男鬼剑），等级 1
- `TutorialFlags=0xC000001E`、`ActiveQuests=[]`、`Experience=0`

会话状态文件：`_tmp/native-session.json`。

IDA MCP（本轮配好并验证可用）：

- 服务端 `idalib-mcp.exe`，HTTP `127.0.0.1:13337`
- IDB 会话 `native85`，打开 `artifacts/ida-native85/DNF-unpacked-analysis.exe.i64`，`hexrays_ready=true`、`auto_analysis_ready=true`
- 用户级配置：`~/.zcode/cli/config.json` 的 `mcp.servers.idalib`（stdio，`--stdio --max-workers 2`，`timeoutMs` 180000）
- 查询脚本 `tools/ida_query.py`（支持 `--args-file` / `--output` / `--port` / `--timeout`，仅允许只读分析与 IDB 会话工具）

**接手第一条命令**（不要机械沿用上面的 PID）：

```powershell
Get-Content _tmp/.running -ErrorAction SilentlyContinue
Get-Content _tmp/native-session.json -ErrorAction SilentlyContinue
git status --short
Get-Process -Id 33764 -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime,Path
Get-NetTCPConnection -LocalPort 7001 -ErrorAction SilentlyContinue | Select-Object LocalPort,State,OwningProcess
```

---

## 2. 本轮已完成并部署的改动（5 次部署，均有备份与 SHA 核对）

部署链（运行 DLL SHA 前 8 位）：

| 次序 | 部署版本 | 备份目录（部署前状态） |
| --- | --- | --- |
| 起点 | `cb63df9d`（07:56 旧版，与源码不一致） | `_tmp/pre-initial-quest-deploy-20261110-111540` |
| 1 | `edea47d6` 首任务派生 | `_tmp/pre-tutorial-catalog-deploy-20261110-112410` |
| 2 | `36807127` 全职业教程目录化 | `_tmp/pre-tutorial-fix-deploy-20261110-112926` |
| 3 | `7b76024a` 教程选择按职业修复 | `_tmp/pre-wipe-save-20261110-112645`（存档备份，无 DLL） |
| 4 | `4cf3ccc0` 掉落生成器不再钉死 10003 | `_tmp/pre-wipe2-save-20261110-133902` |
| 5 | `a4a7beb3` 掉落失败不阻断击杀（**当前运行版**） | `_tmp/pre-drop-nonfatal-deploy-20261110-134849` |

改动内容：

1. **全职业教程对话表**：`NativeTutorialInfo` 去掉 `job != 11` 硬拒绝与单一 `[at swordman]` 常量，按 12 个段落读取，新增 `SectionNameFor`。
   - 核实到真实数据差异：`etc/tutorialinfo.etc` 用 **`[atgunner]`/`[atfighter]`/`[atmage]`（无空格）**，而 `n_quest` 的 `[target character]` 用 **`[at gunner]`/`[at fighter]`/`[at mage]`（有空格）**。两张表拼写不同，不可共用字面量。
   - 各段 `[say]` 条数实测：7/7/7/7/8/10/9/7/7/2/2/7。
2. **教程地下城按职业**：`NativeTutorial.DungeonIdFor(job)`，依据客户端 `sub_1377730` 汇编：默认 `2710h`=10000，`cmp eax,9→2711h`、`10→2712h`、`11→2713h`。即 9→10001、10→10002、11→10003，其余 9 个职业共用 10000。
3. **修复 `selectedTutorial = settings.Tutorial`**：该赋值让所有职业都被塞女鬼剑 10003，导致客户端自己选的 10000 被拒。实机已证实（见 3.1）。
4. **掉落生成器不再钉死 10003**：`NativeTutorialMonsterDropGenerator` 原 `_dungeon = Get(10003)`，改为按 `scene.DungeonId` 解析。
5. **掉落失败降级为「这只怪不掉东西」**：原逻辑在掉落校验抛错时整包拒绝，怪物等于复活，房间永远清不空、门永久锁死。现改为 `pendingDrops=[]` 但仍提交击杀，日志记 `TUTORIAL_DROP omitted`。
6. **新增 `NativeInitialQuestCatalog`**：按 PVF 字段派生 12 职业首任务（11 个职业→**1016**，女鬼剑→**4634**），不唯一或缺项直接抛错。配套显式命令 `--grant-initial-quest <PVF> <账号> <角色>`。
   - **曾尝试在选角流程自动补发，已撤回**：加密回环自测 `native initial quest accepts through actual encrypted dispatch` 立即失败，且会抢在原生 CMD31 之前占槽位。
7. 新增自测 `NativeTutorialCatalogSelfTest`、`NativeInitialQuestSelfTest`，接入 `--selftest` 与 `--selftest-quest`。

验证状态：Release 构建 0 警告 0 错误；完整 `--selftest` **218 PASS，退出码 0**。

---

## 3. 本轮已确认的根因（含实机证据）

### 3.1 第二房不升级

实机日志（13:51，角色 job 0）：

```text
TUTORIAL_SELECT ready uid=1 dungeon=10000
TUTORIAL_DUNGEON started uid=1 dungeon=10000 map=61000 monsters=2
TUTORIAL_MOVE accepted uid=1 from=0,1 to=1,1 map=61001 monsters=0 enemyCount=0
TUTORIAL_LEVEL_UP rejected uid=1 map=61001      ← 重复数百次
```

根因是**两层代码都写死女鬼剑**：

- `src/Native85Server/Data/NativeTutorial.cs`：`internal const int LevelUpMapId = 61023;`（全局单值）
- `src/Native85Server/Data/TutorialProgress.cs`：`TutorialLevelUp` 又独立判 `mapId != 61023` 就抛错，并且第 46 行要求 `template.Job != 11` 也抛错
- `src/Native85Server/Runtime/ServerHost.cs`（CMD481 分支）：`tutorialRun.Current.MapId != NativeTutorial.LevelUpMapId` 作为门槛

客户端 `sub_1377A60` 实际比较四个地图 ID：`0xEE49/0xEE51/0xEE58/0xEE5F` = **61001/61009/61016/61023**，与 10000/10001/10002/10003 一一对应（证据：`_tmp/ida-tutorial-command-readers-20261107.c`、`_tmp/tutorial-widget-update.c`）。

因此正确映射是：

| 职业 | 教程地下城 | CMD481 升级房 |
| --- | --- | --- |
| job 0–8 | 10000 通用 | **61001** |
| job 9 | 10001 `Tutorial_timegate.dgn` | 61009 |
| job 10 | 10002 `Tutorial_timegate2.dgn` | 61016 |
| job 11 | 10003 `Tutorial_atslayer.dgn` | 61023 |

本次 job 0 实机走到 61001 并持续被拒，正是这条映射的直接反证。

注意：**不要把四个地图做成全局白名单**。授权必须同时核对当前 `TutorialRun.Current.MapId`、当前房已 `Loaded`、角色 job 与场景 job 一致，否则会跨教程副本接受升级请求。

### 3.2 教程完成后黑屏

实机日志（13:51:59–13:52:00）：

```text
TUTORIAL_FLAG persisted uid=1 char=1 flag=4
TUTORIAL_FLAG persisted uid=1 char=1 flag=31
TUTORIAL_RETURN town uid=1 character=1 reason=flag31      ← 符合原生 giveup_game
...
WORLD_REQUEST id=15 body=                                 ← 客户端发 CMD15
TUTORIAL_SELECT ready uid=1 dungeon=10000                 ← 服务端又开新手教程选择
WORLD_REQUEST id=16 body=B20D000000000000                 ← 即 dungeon=3506
TUTORIAL_DUNGEON rejected uid=1 dungeon=3506 ...          ← 回 [0,21] 后什么都没做
```

链路解释：教程完成 → `flag31` 触发回城（这一步正确）→ 客户端继续发 CMD15 并请求 3506 → 服务端把 CMD15 当新手教程重新打开 10000 选择 → CMD16 因 3506 不等于 10000 被拒 → **拒绝分支只回错误包，不恢复城镇可见状态**，客户端已离开城镇上下文却拿不到可加载场景，于是黑屏。

原生与 PVF 证据：

- `GlobalScriptTutorial::IsGlobalTutorialDungeon` 只认 `3506`（`reference/85A-native-source/.../global_script_tutorial.cpp:400`）
- `Dispatcher_EPLPCommand::isReTurnToVillage` 对 3506 走特殊回城分支（`packet_dispatcher_eplp_command.cpp:97`）
- PVF `GlobalTutorialInfo/[swordman]` 确实登记 `[dungeonindex] 3506` 与对话资源（`_tmp/global_sword.json`）

但：**当前模拟端没有 GlobalTutorial 的会话状态、进退场与场景装载实现**，现有证据也不足以证明 3506 的房间/脚本资源能被现有 `NativeDungeonSceneLoader` 完整解析（该 loader 要求迷宫有完整坐标结构、`pathgate object` 恰好 10 个等）。所以**本轮不伪造 3506 场景**。

---

## 4. 两条候选修复路线（供 Codex 决定）

### 路线 A：最小改动（不实现 GlobalTutorial，只消除黑屏）

1. `NativeTutorial`：把 `LevelUpMapId` 换成按教程地下城索引的表（10000→61001、10001→61009、10002→61016、10003→61023），新增 `LevelUpMapIdFor(byte job)`。
2. `TutorialProgress.TutorialLevelUp`：校验改为 `mapId == LevelUpMapIdFor(character.Job)`；删除 `template.Job != 11` 这层与职业无关的硬限制；保留事务与「已 2 级拒绝」保护。
3. `ServerHost` CMD481：门槛改用 `LevelUpMapIdFor(activeCharacter.Character.Job)`；保留「教程已启动 / 当前房已 Loaded / 职业一致 / 等级 1 或 2」约束；2 级重放只 ACK 不重复发奖（协议重放与存储层防重复入账保持分层）。
4. `ServerHost` CMD15：当 `LocalStore.HasLeftIntroduction(state)`（最高教程位 ≥31）为真时，不再打开新手教程选择。
5. `ServerHost` CMD16 拒绝分支：回错误包后调用**已有的** `ReturnToTown("unsupported-dungeon")`。该 helper 会发送 `WorldPackets.ReturnFromTutorial`、重置 `selectedAuthority`、清空 `tutorialRun/selectedTutorial/dungeonSelectionOpen/tutorialDungeonStarted` 并 `sessionResources.LeaveDungeon()`，正是黑屏缺失的那一步。

优点：改动小、可验证、不伪造数据。缺点：3506 的 GlobalTutorial 内容仍然缺失，客户端那条引导流程会退化成回城。

### 路线 B：完整支持 GlobalTutorial

补齐 3506 的会话状态、进退场流程与场景装载，工作量明显更大。**前置条件**：先确认 3506 的 DGN 能否被现有 loader 解析（坐标结构、`pathgate object` 数量、地图索引、passive object 脚本），以及原生 GlobalTutorialInfo 的职业配置在 85A 运行 PVF 中的完整度。在当前证据下不建议作为第一优先。

### 已准备好的回归点（两条路线都适用）

- `NativeTutorialCatalogSelfTest`：四职业升级房映射；每个升级房确实出现在该职业教程场景的候选地图中。
- `Program.cs`：现有 job11 断言 `NativeTutorial.LevelUpMapId == 61023` 需改为对新 API 断言；新增 job0 专项（61001 成功升 2 级、61023 对 job0 拒绝且不改状态）。
- `NativeProtocolSelfTest`：保留 job11 加密回环；新增「flag31 后 CMD15 → CMD16(3506) 恢复到城镇」与「非法 CMD16 拒绝后不停留在选择已打开状态」。

---

## 5. 本轮未修的三个独立缺陷（已定位，未动）

| 问题 | 现象 | 已定位原因 |
| --- | --- | --- |
| 装备无法卸下 | `MOVE_ITEM source=0/11 destination=3/11 error=21`，多次尝试全失败 | 库存不同步：角色只有 3 件装备，主物品栏为空，客户端按主栏格子发请求，服务端找不到物品直接 Reject |
| 技能拖动一次后失效 | 日志仅一次 `SKILL_MOVE ... error=0` 成功，之后客户端不再发该包 | 需挂只读探针看客户端是否停止构包 |
| 对话任务无法完成 | 点击赛丽亚、NPC 菜单正常弹出、任务列表显示「与赛莉亚对话」，但**服务端全日志 `CMD33` 计数为 0** | 客户端未把包送到服务端；`sub_B1D410` 之后的真实发送链路在代码虚拟化混淆区，静态追不下去，必须实机挂 Frida 探针 |

关于第三项：赛丽亚 `[click mark]` 同时包含 `1016` 与 `4634`（已从 `npc/seria.npc` 核实），NPC 映射没问题。

---

## 6. 容易误判的点（重要）

1. **旧交接文档「`sub_B1D410` 返回 1 → 客户端已执行构包提交」不成立。** 该返回值来自代码虚拟化混淆 stub：`0x2CA02B7` → `0x2C91DDB` → `0x2C9D24B` → …，全为 `call/pop/lea/jmp` 接力跳转并夹杂 `dd` 垃圾字节，静态无法可靠跟进。返回 1 与包是否写入 socket 无关。**这条结论应从上一份交接文档的证据链中剔除。**
2. **`TUTORIAL_FLAG rejected` 不是 bug。** 原生 `CUserCharacInfo::setCurCharacTutorialFlag` 对已置位 flag 返回 0 不写库；`Dispatcher_ChangeTutorialFlag::dispatch_sig` 先查 `get_state() <= 1`。模拟端用 `activeCharacter == null` 等价判断，语义一致。
3. **「教程位满 + 任务栏空」不是数据层死档。** 角色 `ClearedQuests[4634] == 0`，4634 仍在 NPC 候选列表内，任务本就还接得上。所以不需要（也不应该）在选角时自动补发首任务。
4. **服务端自测收到 CMD481/CMD33 不代表真实客户端走了正确链路**；反过来，**客户端日志里有构包函数执行也不代表包到达服务端**。
5. 运行 DLL 必须与源码一致。本轮起点就发现运行的是 07:56 旧版、源码是 09:42 新版，SHA 不同，那之前的日志不能代表当前源码行为。

---

## 7. 备份目录（可回滚）

```text
_tmp/pre-initial-quest-deploy-20261110-111540     cb63df9d 旧运行版 + db + 日志 + 会话
_tmp/pre-tutorial-catalog-deploy-20261110-112410  edea47d6 + db + 日志
_tmp/pre-wipe-save-20261110-112645                删档前存档（无 DLL）
_tmp/pre-tutorial-fix-deploy-20261110-112926      36807127 + db + 日志
_tmp/pre-wipe2-save-20261110-133902               7b76024a + db + 日志
_tmp/pre-drop-nonfatal-deploy-20261110-134849     4cf3ccc0 + db + 日志
```

---

## 8. 工作树状态

`git status --short`：`docs/progress.md` 等 17 个已跟踪文件被修改，另有若干未跟踪新增文件（`NativeInitialQuestCatalog.cs`、`NativeNpcShopCatalog.cs`、`NativeTownEconomy*`、`NativeTutorialCatalogSelfTest.cs` 等）。

这些包含本轮之前的库存、NPC 商店、城镇经济、技能、任务与协议改动，**不要 reset / checkout / 覆盖**。`git diff --check` 无空白错误。当前不要自动提交或推送。

---

## 9. 建议的接手顺序

1. 重核环境（第 1 节命令），确认 PID、DLL SHA、存档行数、7001 连接。
2. 决定走路线 A 还是 B（第 4 节）。若选 A，按 A 的 5 步实施并补齐回归。
3. 构建 → `--selftest` 全绿 → 备份 → 部署 → 核对 SHA → 删档 → 重启空库。
4. 实机验收（需用户操作游戏窗口）：
   - 建男鬼剑 → 进教程 10000 → 首房 61000
   - 清怪进第二房 61001，确认**升到 2 级**（日志 `TUTORIAL_LEVEL_UP committed ... level=2`）
   - 走完教程，`flag31` 回城后**不应黑屏**
5. 三个独立缺陷（第 5 节）另行排期，不要混进同一次部署。
