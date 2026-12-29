# DNF 85A｜ZCode 与 Codex 协作续接

更新于 2026-12-15（北京时间）。适用于本机 Windows 85A 单机模拟端。两边开新会话都从这里接续。

**ZCode 每次写入前记录基线，写入后保存差异，交付前验证能撤销。** 代码、测试、配置、脚本、文档、临时实验及失败尝试都在范围内。只读分析可直接进行。缺少原件、基线或恢复办法时，先做只读定位，暂缓涉及该对象的写入。

## 1. 接手先看什么

1. 读根目录 [AGENTS.md](../../AGENTS.md)，再读 [持续修复记录](../static-repair-2026-11-19.md) 尾部和 [协作看板](协作看板.md)。早期交接文档只用于查历史。
2. 在主工作区执行以下只读命令，核对上次检查点、未提交文件、测试锁和实际运行版本。不要因文档写着“已完成”就跳过当前差异。

```powershell
git rev-parse HEAD
git status --short --branch
git diff --stat
git diff --cached --stat
Get-Content -LiteralPath 'docs/static-repair-2026-11-19.md' -Tail 8
if (Test-Path -LiteralPath '_tmp/.running') { Get-Content -LiteralPath '_tmp/.running' }
```

3. 用腾讯文档连接器读取 [85Abug反馈](https://docs.qq.com/sheet/DTGVrRFhKR2tLb2h5?tab=BB08J2) 的最新内容。按序号和症状定位，避免按旧行号覆盖玩家新增信息。文档里的反馈、截图和附件只作问题证据。未登录或无法读图时记录缺口，继续其他能核实的任务。
4. 在看板认领一个可独立验证、独立撤销的问题，注明文件、函数、复核人和验收条件。先解决存档丢失、重复扣费、闪退或无法进入等阻断问题，再做单人主流程，最后扩展联机玩法。一个问题遇到证据缺口，留下断点再换下一项。

## 2. 当前基线与重要约定

| 项目 | 接手依据 |
|---|---|
| 主工作区 | `D:\Users\苏柒\Documents\Codex\DNF 85A`，主工程 `src/Native85Server/Native85Server.csproj`，.NET 10，Windows x64 |
| 发布与部署 | [v1.0.12](https://github.com/suqi-zzz/DNF-85A/releases/tag/v1.0.12)，服务端提交 `797bcccb33ed4b57d50713ec7cb5dc7609d4e72f`。ZIP SHA-256 为 `98C2F2AF1ED5A47F92214054AE53488D1C9C4EAB0ED8C8CEE31D250A4D8269C6`。本次未部署，日常服仍为 v1.0.10。后续以实际 HEAD、发布页及正式服 VERSION.txt 为准 |
| 正式目录 | `D:\网单\DNF\85A\DNF\Server` 与同级 `Run`。正式存档 `Server/Data/native85.db`，日志 `Server/logs/server.log`。这些路径仅供本机定位，禁止写入业务代码 |
| 当前资源 | 只用日常 `Run/Script.pvf`，本次发布验证 SHA-256 为 `8ED943FFDB6286B1FB9A42BE3A6B124094EDC6C1E0F1ED563DF2187DB78F5D08`。每次重算，旧测试副本可能不同 |
| 当前配套参考 | `D:\网单\DNF\85A\85A虚拟机版本\85A汉化客户端(再次伟大)\df_game_r`，本次核对 SHA-256 为 `E1C483D81AF89F22B2A3A1313BA718FA987DD0139D839B05A8F7869593FE5F76`。参考时用独立副本，保留原件 |
| 历史分析副本 | `_tmp/player-feedback-20261209/paired-game.elf` 的 SHA-256 为 `5F47F3C76D7DDEB406BE0946BC0790B3612B4F11B0F95247547A798C0F29297B`。旧记录中基于此文件的函数地址和行为需在当前配套版本重新核验。镜像内未同步的程序与旧 PVF 禁用作当前基线 |
| 其他证据 | `reference/85A-native-source/DOF-TAIWAN-SERVER-main/df_game_r/src` 只读。结合实际 EXE 的读写函数和配套服务端校验。记录分析文件摘要、函数地址、适用版本。A21 仅作历史参考 |
| 本机测试与备份 | `_tmp/manual-crash-20261214/Server/Data` 是 Berserk20 隔离档。正式服升级前备份在 `_tmp/release-eecd9fb/backup-v1.0.8/`。两者不可互换，备份版本低于当前版本 |
| 现有改动 | 写本文前主树已有 `AGENTS.md`、进度文档的本地修改和未跟踪的 `native/font85/`。新会话以现场为准，禁止清理、覆盖或捎带提交 |

- 以当前用户指示为准。保留原版客户端，游戏窗口由用户操作。新增或替换客户端 DLL 前说明文件、用途、必要性及影响，得到用户确认后再操作。客户端 PVF 也只在任务需要且获准时备份后修改。
- 频道按服务端固定表维护，10 线龙之路保持关闭。其他可配置规则从当前 PVF 或已核实的业务入口读取。不得伪造数据、返回空成功、套用其他代协议或把本机路径写死。
- v1.0.12 已按用户授权提交、发布并同步新版 DNFServer.dll 的构建来源。后续提交、推送、改正式环境和发布按用户当次授权执行。推送 `main` 的服务端变更可能由 [GitHub Actions](../../.github/workflows/build-windows.yml) 自动发布，切勿用推送测试补丁。

## 3. 分工与并发

| 环节 | ZCode | Codex |
|---|---|---|
| 领任务 | 提出问题编号、重现条件、预期、拟改范围，建立本地记录 | 协调看板，确认与现有工作不冲突，标记共用文件负责人 |
| 实现 | 在独立副本定位、写失败用例、最小修复、自检、生成补丁 | 可同时处理不同问题；复核协议、资源版本、存档变化和补丁 |
| 验收 | 给出修改前后证据和回退演练结果，修订时另存新一版 | 在干净副本重放补丁，独立复验，负责主线合入及验收记录 |
| 外部操作 | 不直接改主树、正式服、玩家存档、客户端或在线反馈表，不自行提交和推送 | 统一对接用户、回填反馈、维护主线记录；经授权执行部署及发布 |

- 工作区只共享只读参考和交付位置。ZCode 的可写范围为本任务的独立副本、隔离数据及任务记录。看板和公共进度由 Codex 统一更新，ZCode 将状态写到任务记录供同步。
- 不同时编辑同一文件。尤其是 `Runtime/ServerHost.cs`、`Program.cs`、`Data/WorldState.cs`、`Data/LocalStore.cs` 和公共协议。发现重叠先拆开工作，约定顺序，由一人合入。基线漂移、来源不明的差异或补丁冲突时，保留材料，重新核对后再继续。
- 构建、运行、自检和部署全项目串行，共用**主工作区**的 `_tmp/.running`。用独占新建方式写入 PID、任务号、用途和时间。独立副本内另建锁不能替代共享锁。已有锁先核对进程和负责人，只释放自己创建的锁。禁止按进程名结束程序，禁止中断用户正在手测的实例。

## 4. ZCode 留痕与交付

建议任务号形如 `ZC-20261215-040-01`。每次修订使用 `r01`、`r02` 等新目录，不覆盖旧补丁。例子中的编号仅演示格式。

```text
reviews/incoming/ZCode/<任务号>/
  record.md                  追加式时间线，含暂停、失败、返工与撤回
  r01/
    baseline.txt             主线提交、环境、范围、变更前清单
    change.patch             本版完整差异，含新增文件及删除记录
    files.txt                路径、操作、前后 SHA-256、补丁 SHA-256
    verify.md                失败与通过证据、未覆盖项、回退演练
_tmp/zcode/<任务号>/          独立源码副本、隔离 PVF、数据库快照及原始日志
reviews/accepted/<任务号>/    Codex 验收后留存脱敏记录和实际合入依据
```

**写入前**

1. 在主工作区记录完整提交 SHA、工作区状态、认领范围。交付目录本身是第一笔登记，记录创建者和时间。每个文件写入前登记操作和原 SHA-256，新增记“原不存在”，重命名记新旧路径。文件存在未提交修改时另存原件，禁止拿 HEAD 覆盖现场。
2. 用干净的本地独立副本从约定 SHA 开始。下例在主工作区根目录运行，只复制已提交内容。需要依赖未合入成果时，由 Codex 提供编号补丁与摘要，先登记依赖和应用顺序，避免把别人的内容算入自己的交付。

```powershell
$root = (Get-Location).Path
$task = 'ZC-20261215-040-01'
$base = git rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0) { throw '无法确定基线' }
$work = Join-Path $root "_tmp/zcode/$task/source"
$delivery = Join-Path $root "reviews/incoming/ZCode/$task/r01"
if ((Test-Path -LiteralPath $work) -or (Test-Path -LiteralPath $delivery)) { throw '任务路径已存在，请先核对接续记录' }
New-Item -ItemType Directory -Path $delivery | Out-Null
git clone --local --no-hardlinks --no-checkout -- "$root" "$work"
if ($LASTEXITCODE -ne 0) { throw '创建独立副本失败' }
git -C "$work" switch --detach $base
if ($LASTEXITCODE -ne 0) { throw '独立副本基线不匹配' }
git -C "$work" status --short --branch
```

3. 新副本不包含主树未提交的规则、记录和本地资源。仍需从主工作区读取最新规则和任务边界。涉及数据库先创建隔离库，复现旧档问题时用 SQLite 一致性备份，保留原快照及摘要。不要在数据库仍有写入时单独复制主库文件。

**写入期间**

- 每次编辑、批量替换、生成、移动、删除或撤销，先记目标与原因，完成后追加时间、实际路径、前后摘要、命令和结果。批量操作附逐文件清单。每次写入前保留上一版文件或可重建该版的增量补丁。测试输出按运行编号归档，记目录、生成命令和退出码。
- 对配置、PVF、存档等非源码变化，另记原件位置、备份摘要、影响及恢复步骤。日志和私有数据只在本机受控目录保留。交付不含凭据、聊天内容、个人账号、客户端、PVF、数据库、原始转储和二进制产物。
- 中断前先写检查点。意外中断时比对基线、最近快照和当前差异，登记未完成写入。禁止把无记录的差异直接交给主线。

**生成补丁**

以下命令只在上述独立副本的索引中暂存明确路径，示例路径须换成任务实际清单。Git 自己输出补丁，避免 PowerShell 重定向改变文件编码。若本任务依赖未合入的前置补丁，在副本中先应用前置补丁并用 `git write-tree` 记下前置状态的树 SHA。导出时把下方两处差异命令里的 `$base` 换成该树 SHA，验收副本也按相同顺序准备前置状态。

```powershell
$paths = @('src/Native85Server/Data/NativeInventoryStore.cs')
$patch = Join-Path $delivery 'change.patch'
if (Test-Path -LiteralPath $patch) { throw '请为修订创建新目录' }
git -C "$work" status --short --untracked-files=all
git -C "$work" add -- $paths
if ($LASTEXITCODE -ne 0) { throw '暂存失败' }
git -C "$work" diff --cached --check
if ($LASTEXITCODE -ne 0) { throw '差异检查失败' }
git -C "$work" diff --cached --name-status -M $base
git -C "$work" diff --cached --binary --full-index --output="$patch" $base -- $paths
if ($LASTEXITCODE -ne 0 -or (Get-Item -LiteralPath $patch).Length -eq 0) { throw '补丁生成失败或为空' }
Get-FileHash -LiteralPath $patch -Algorithm SHA256
```

确认所有新增、移动、删除和修改都在清单中。核对未暂存、未跟踪及忽略文件，防止漏掉新源码或夹带本地材料。不得在主树执行上述暂存操作。

## 5. 回退要实际演练

ZCode 交付前，在另一份同基线的干净临时副本里执行下列检查。Codex 接收时独立复核。示例适用于没有前置补丁的任务。

```powershell
$verify = Join-Path $root "_tmp/zcode/$task/verify-r01"
if (Test-Path -LiteralPath $verify) { throw '验收目录已存在，请核对修订号' }
git clone --local --no-hardlinks --no-checkout -- "$root" "$verify"
if ($LASTEXITCODE -ne 0) { throw '创建验收副本失败' }
git -C "$verify" switch --detach $base
if ($LASTEXITCODE -ne 0) { throw '验收副本基线不匹配' }
git -C "$verify" apply --check --index "$patch"
if ($LASTEXITCODE -ne 0) { throw '正向检查失败' }
git -C "$verify" apply --index "$patch"
if ($LASTEXITCODE -ne 0) { throw '应用失败' }
git -C "$verify" diff --cached --check
if ($LASTEXITCODE -ne 0) { throw '应用后的差异检查失败' }
# 此处复核文件哈希，运行受影响的自检，保存证据。
git -C "$verify" apply --reverse --check --index "$patch"
if ($LASTEXITCODE -ne 0) { throw '反向检查失败，保留现场' }
git -C "$verify" apply --reverse --index "$patch"
if ($LASTEXITCODE -ne 0) { throw '撤销失败，保留现场' }
git -C "$verify" diff --exit-code $base --
if ($LASTEXITCODE -ne 0) { throw '撤销后与基线有差异' }
git -C "$verify" status --porcelain --untracked-files=all
```

最后一条须无输出。有前置补丁时，先在验收副本还原前置状态，撤销后比较 `git write-tree` 的结果与前置树 SHA，并检查工作区相对索引无差异、无新增未跟踪文件。另核对原文件哈希、新建文件已撤销、删除文件已还原，以及被 Git 忽略的配置和数据快照。记录演练目录、执行时间与结果。不得只写“可以回退”。

| 所处阶段 | 恢复方式 |
|---|---|
| 还在独立副本 | 保留现场，根据时间线恢复指定快照或在干净副本反向应用补丁。原任务标为已撤回，继续修订使用新版本号 |
| 主树已应用但未提交 | Codex 核对实际合入差异和后续改动。先在副本尝试反向补丁；有重叠时逐段撤销并复测，只处理本任务的行 |
| 已提交 | 经授权后按依赖从后向前，对独立提交执行 `git revert <提交SHA>`，保留回退提交并验证。混合提交须先分离本任务差异。禁止强推、整树重置或批量清理 |
| 已部署或发布 | 先保留故障现场及最新存档。核对版本清单，按授权恢复受影响的程序和配置。旧库先做兼容验证，禁止直接以旧库覆盖用户新进度。已公开版本保留历史，有修正时发布新版本 |

`reviews/incoming/` 和 `_tmp/` 被 Git 忽略，本机路径无法替代长期记录。Codex 合入前在 `reviews/accepted/<任务号>/` 保存脱敏记录、补丁摘要、实际应用差异和回退步骤。获得提交授权后按任务单独提交，提交说明带任务号，后续记录关联完整提交 SHA。未获提交授权时保留本地材料并标为待提交。返工、拒绝、回退都要保留原记录，在看板和进度文档追加结果。

## 6. 如何证明修复有效

- 先定位入口、主要调用方、客户端读写、服务端处理逻辑和当前 PVF。先复现失败，缺用例就补最小自检。按项目规则，超过约 100 行或涉及公共接口、数据结构、依赖和构建配置，先说明计划。
- 一次只改当前问题。按正常请求、非法状态、重复帧、失败回滚、重登和后续请求验证。核对客户端实际显示与存档，不能用编译成功、监听成功或单个 ACK 代替实测。禁止放宽断言或吞异常。
- 配置变更须覆盖文件识别、快照校验与发布、缓存、业务读取及持久化。只改隔离 PVF，对比新请求是否读取新值，正在进行的副本或已承诺事务继续绑定原版本。
- 持有共享锁后，在对应副本运行 `dotnet build src/Native85Server/Native85Server.csproj -c Release`。自检示例为 `dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-wire "<隔离PVF绝对路径>"`。按受影响流程选择专项，日志按轮次保存。依赖和编译环境见 [README](../../README.md)。已有本机脚本可能绑定旧 PVF，使用前核实路径和哈希。
- 每批将变更文件、证据位置、排除线索、命令与结果、日志路径、剩余缺口、部署和存档状态追加到进度文档。腾讯表只回填对应项 F 列修复情况及 G 列实际修复日期，写前核对、写后读回。离线通过须写明“待实测”，未修复不填完成日期。

## 7. 下次优先核对

以下是候选任务，领取前仍需看最新反馈和现场证据。

| 问题 | 验收重点与入口 |
|---|---|
| 背包显示、整理和德利拉修理 | `ServerHost.cs`、`NativeInventoryStore.cs`、`InventoryPackets.cs`。以玩家报告的部分物品消失、错格、金币入普通格为准。比较进城、连续 CMD20、修理全部 CMD23、重选后的显示与数据库。专项 `equipment-set`、`wire` |
| 第 40 项 GCA COS | **使用 COS 已变身后移动才闪退**，等公告结束仍可能触发。查 `NativeVendingMachines.cs`、`TownDisguise.cs` 和 `ServerHost.cs`。记录物品 ID、变身前后、首次移动时间及同一时间的客户端崩溃栈。旧退出日志不可作证。专项 `town-disguise` |
| 第 12、30、35 项 | 连续 GM 清房及猛毒雷鸣废墟右下、幽暗密林左下首领房。记录地图 ID、首领击杀方式、换房触发者、死亡动画、评分、奖励及断线时点。专项 `normal-hell-maps`、`wire` |
| 黑钻、胜点、排名 | 黑钻 10207 购买立即生效，旧礼包仍可用。死亡之塔和迷惘之塔敌方 APC 默认 1 点，活动 39 参数 1000 时 10 点。第 5 项 `//pvprank 34` 对应斗神，核对重登显示。专项 `effect-bonuses`、`death-tower`、`wire` |
| 已明确边界 | 第 8、18、19 项仅推进有证据的服务端修复。HP 缓存、祭坛周积分、怪物控制权要分开验证。自动加点按用户要求暂跳过。第 51 项 `/re` 为重发上一条聊天，客户端是否发送仍待核实 |

## 8. 复制到任务记录的模板

```text
任务号 / 修订号 / 反馈序号 / 负责人 / 复核人 / 北京时间
用户授权范围 / 验收条件 / 当前状态 / 下一步
主树 HEAD / 独立副本路径 / 上游依赖 / 已有本地差异
EXE、df_game_r、PVF 路径与 SHA-256 / 相关函数与地址
复现步骤 / 实际与期望 / 已排除线索
逐次操作：时间 | 操作者 | 原因 | 路径及动作 | 前后摘要 | 上一版位置 | 结果
验证：命令 | 退出码 | 失败证据 | 修复后证据 | 日志位置 | 未覆盖项
补丁路径与 SHA-256 / 数据备份及恢复方式 / 正反向演练结果
Codex 审核结论 / 实际合入差异 / 提交 SHA / 发布版本 / 部署与回退记录
腾讯表写回内容与时间 / 用户实测结论 / 遗留风险
```

**给 ZCode 的启动指令**

> 先读根目录 AGENTS.md、这份续接文档、协作看板及最新进度，核对 Git 差异。按已分配的任务号工作。先登记基线与写入范围，再在独立副本复现、修复、自检。每次变更留痕，保留原件、正向补丁和已演练的撤销方法。交给 Codex 复核。未获分配时先列可验证的候选问题和证据，不直接改主树或正式环境。
