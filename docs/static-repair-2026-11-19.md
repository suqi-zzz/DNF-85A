# 2026-11-19 全功能静态修复批次

用户要求修复已报告问题后继续使用全部现有参考推进静态可完成的内容；本批次不启动客户端，不用逐项实机试错代替可静态完成的工作。前一批部署与用户存档保留，构建和隔离回归串行并使用运行锁。

## 持续目标与续做入口

持续处理所有能通过静态证据和离线回归确认的在范围内问题，逐一核实相关参考的适用性，直到参考无法支持进一步进展。先读工作区 `AGENTS.md` 和本记录，再核对 Git 差异与测试日志。记录每批改动文件、依据、验证结果、未解决事项和参考的局限，避免再次分析已证实的问题。

受支持的 PVF 设置从当前归档动态读取。新配置被识别、验证并发布后，新业务请求采用新快照。已开始的副本和已提交的账务保留原配置语义。EXE 决定的行为使用可用的现有入口，并记录规则归属。待证实的行为留作缺口。期间保持客户端关闭，验证使用隔离数据。

## 范围与证据

| 问题 | 当前入口 / 拥有文件 | 本轮进展 |
|---|---|---|
| 商城不能购买 | `NativeCeraStore` | 普通商品、普通商品及复活币赠礼的扣款、投递和重复请求已通过隔离验证。专属时装和宠物等商品仍有缺口。 |
| 装备不能卸下 | `NativeInventoryStore` | 12 职业隔离回归通过。11 月 25 日普通客户端右键将短剑卸入背包，再右键穿回，两次均与数据库位置一致。 |
| 拖技能播放升级音效 | `NativeSkillStore`、`ServerHost` | 11 月 25 日鬼斩在 A、S 快捷格间拖动可即时换槽，等级与 SP 保持一致。三次换槽录音均匹配图标放下声，同一角色学习鬼斩另行扣除 15 SP。从技能树向快捷栏拖放尚待取得成功样本。 |
| 邮箱不能用 | `NativeMailStore` | 普通客户端已实测收件提示、领取 7 金币和领取拍卖撤单退件。批量寄件、宠物饲料和商城付费复活币包裹已有隔离回归。时装与宠物个体附件仍待处理。 |
| 女鬼剑教程对白不冻结 | `native_tutorial_dialogue_owner.js` | 普通客户端首房实测看到了开场视频和多句对白。对白期间两名士兵静止，关闭最后一句后恢复移动并攻击赛丽亚。后续房间和玩家移动仍待独立核验。 |
| 决斗场点击无反应 | `ServerHost`、`NativeMatchingQueue` | 11 月 24 日两份普通客户端在希罗克 53 完成一对一匹配、进图、超时平局、入账和回到大厅。击杀结算、邀请重赛、接力和死斗仍需分别验证。 |
| 拍卖行不能用 | `NativeAuctionStore`、`NativeAuctionBidStore`、`NativeAuctionPriceStore` | 普通客户端已验证消耗品拖入、数量确认、询价、上架、分类搜索、整单直购、双方领取邮件。押金、货款和手续费与数据库一致。撤单和邮件退件另已实测。分件购买及非一口价竞价已有隔离回归。 |
| 扩展技能栏点击无反应 | 额外六槽的账号设置 | 11 月 23 日实测系统设置的复选框能关闭扩展栏，重登保持关闭，重新开启并保存后六个快捷键重新出现。 |
| 普通装备强化无法使用 | CMD80、204、205、267～269，强化、增幅及分解 PVF | 已验证普通强化、净化、赋予、扭转、随机书、增幅和固定等级券。城镇修理按装备实例选择费用表。普通装备锁已接入。活动、会员增益、专用库存、公告统计及实际界面仍有缺口。 |
| Z 键及流心姿态 | 二阶段教程技能操作 | 目标 PVF 明确允许刺、跃、升单独释放并降低攻击力，狂要求流心姿态。目标 EXE 普通状态与流心状态存在不同分支。二阶段 Z 指令、伤害差异及狂的实际释放仍待正式客户端验证。 |

## 参考边界

主线仍为`src/Native85Server`，使用当前85A EXE与原生PVF以及`reference/85A-native-source`。`D:\网单\DNF\85A\85A模拟服务端(直接解压运行)`是已知同EXE可用VM，`opednf-win-0.4.0`是现有Windows运行参考；原`rednf-master.zip`、`源码.zip`及`D:\BaiduNetdiskDownload\dnf-winport`用于交叉核对。其他版本协议编号、资源、数据库不能直接迁入主线，外部参考默认只读。

## 离线验证与交接

初轮 Release 构建零警告、零错误。`--selftest` 有 251 项通过，`--selftest-services` 有 25 项通过。PVF 热更新、城镇业务和城镇通信专项均已通过。此前同批的独立加密通信、装备专项和暂停生命周期测试也通过。日志位于 `_tmp/static-repair-20261119/`。

本轮改动留在工作区。客户端未启动，新构建未部署。原版游戏复刻与通用数据事务在此处划定范围，未完成的原版兼容项保持上述状态。

## 续跑记录

- 邮箱 `NativeMailStore.cs` 与 `ServerHost.cs` 将筛选和每页 20 条的选择交由 SQLite，以自增邮件 ID 续读。待收件数提醒使用相同的可见条件。领取按收件人、邮件 ID 和有效附件条件查单行。测试覆盖跨页、重开、损坏的历史附件和并发领取。
- 商城 `NativeCeraStore.cs` 留存成交时的各币种报价、实际扣款、入账及前后余额。回执与账本、物品同事务提交，旧回执继续按已存结果重放。单次活动限购以活动开始时间分账，调价和改额度保留同一活动计数。旧计数第一次遇到同范围的有效活动时绑定该活动。
- `NativeInventoryStore.cs`、`NativeDungeonResultStore.cs`、`NativeQuestStore.cs`、`TutorialProgress.cs`、`NativeSkillStore.cs`、`NativeSkillTokenRefund.cs`、`NativeTownStore.cs` 和 `NativeTownEconomyStore.cs` 的涉及全角色状态或物品的读改写统一使用同一 SQLite 写事务，避免独立连接用旧快照覆盖新提交。
- PVF 发布见 `NativePvfRuntime.cs`。本地 NTFS/ReFS 用打开句柄的文件身份和 ChangeTime 验证快速路径，其他路径读取内容摘要。相同内容保持原版本。旧快照清理失败保留重试记录。测试覆盖同大小、同创建时间、同修改时间替换，文件体原位变化，清理失败和强制摘要路径。日志 `pvf-runtime.log`。副本继续持有已选版本，回城后新请求读取当前版本。频道标记随请求资源版本更新，教程场景缓存仅保留当前使用的版本。
- 85A 的 `stackable_script.cpp` 和 `equipment_script.cpp` 将道具 `[cash]`、`[medal]` 分别读作现金和胜点价格。原解析标签偏差已在 `NativeItemCatalog.cs` 修正。隔离测试用商店 7 的实物条目与改价后的 PVF，核对胜点不足、扣点与现金购买的现有拒绝链。
- `NativeNpcShopCatalog.cs` 每次读到 `[sell item]` 都按 `item_shop_script.cpp` 替换该店清单。隔离 PVF 测试确认旧条目从新清单移除、保留项仍可购买。商店 37 的公会和个人战点商品现在读取对应价格。余额系统缺失时事务拒绝发货。全修只计算快捷栏与已穿装备的可修理物品，修理券只在单件修理时消耗。城镇专项和城镇通信回归通过。
- 技能配置变更后的已学等级重核仍待实现。参考与已完成的技能换组保护见下方 2026-11-20 记录。
- `NativePvfResources.cs` 在候选发布前解析商城、NPC 店铺和修理价格表。隔离归档的目录、内容校验和词元均有效，但商城活动月份为 13 时，新版本会被拒绝并报告商品及日期。恢复原字节后重新可读。物品详情等按需读取的数据仍在读取时校验。最新验证见 `selftest-pvf-runtime.log` 和 `selftest-services.log`。
- `NativePvfRuntime.cs` 按内容摘要记住最近一次确定的解析错误，同一无效内容重复请求时跳过复制与解析。文件替换竞争和 I/O 失败可重试。关闭时仅清理本实例创建的快照，阻塞解除后可重试。对应的两项回归已通过。
- `LocalStore.cs` 将基线确认、建表、旧账号注册时间迁移及现有经验数据初始化放入同一 SQLite 写事务。两个独立连接同时打开旧格式数据库的回归已通过。

## 继续核查业务数据完整性

- 邮件领取、普通发奖、已生成奖励入包和地面拾取共用 `WorldItem.CanStackWith`。只有物品编号和持久元数据匹配且均无实例标识的栈才合并。有效期、附加信息或实例身份不同的物品保留在各自的槽位。邮件专项覆盖 12 职业、满包回滚、腾出槽位后重试。
- 商城结账在一次操作内共用时间戳，活动限购、回执及账本记录一致。周期限购与历史计数处理见下方 2026-11-20 记录。
- NPC 出售按当前 PVF 的绑定标签判断，账号绑定普通道具可按配置价格回收，`[trade delete]` 道具禁止出售。超出本地金额范围时拒绝，隔离测试覆盖 12 职业和失败回滚。参考 `store_sell_item_runtime.cpp` 及物品脚本导入代码。
- `NativeDungeonRecoveryStore.cs` 逐条校验待结算记录，坏记录按持久编号报告并保留，其他有效记录继续处理。`NativeDungeonClearStore.cs` 将旧角色初始化、经验、任务奖励和结算记录置于同一写事务。隔离测试注入失败验证全部回滚，原记录修正后可以重试。
- `WorldState.cs` 统一校验角色世界记录。无效 JSON、空字段或物品行以及负余额会被识别并返回角色编号。角色读取、教程状态写入及结算均使用此校验，隔离回归验证坏记录未改写，恢复原文档后角色可继续读取。

## 2026-11-20 续跑

- `NativeMailStore.cs` 逐件校验活动邮件的附件。列表仍显示信件文字，用邮件 ID 和错误类型在服务端日志中定位损坏附件。整份附件连同附带金币都不能领取，原数据库记录保持完整。专项覆盖五类损坏数据、20 条分页边界、后续有效邮件领取和重开列表。
- `NativeTownEconomyRules.cs` 在舍入和缩放后才检查最终出售金额，避免可表示的金额因中间乘法溢出被误拒。真正超出上限的成交保持失败并保留库存。城镇专项使用变更后的 PVF 实测。
- PVF 读取器在转换职业号、初始属性和表情号前检查范围，对本应唯一的区段明确诊断缺失或重复，掉落权重总和越界时拒绝候选。热更新专项用真实归档变体验证错误带资源和字段、同一坏内容不反复解析、恢复正文后重新可读。该批只验证已接入读取器及其候选发布路径。
- `NativePvfHistory.cs` 只清理本次创建的暂存文件，保留原始发布错误。`NativeDungeonRecoveryStore.cs` 在同目录暂存 SQLite 备份，完成完整性校验和刷盘后再发布最终文件。恢复命令只处理该备份中的待结算记录。回归验证已提交但仍在 WAL 中的记录进入单文件备份，以及备份后由另一个连接新增的记录留到下一轮。
- `NativeQuestRewardRules.cs` 和 `NativeExperience.cs` 用宽整数计算缩放与累计值，完成向下舍入或应用 PVF 等级上限后再验证最终值。任务专项覆盖中间值超出 `Int32` 但最终结果可表示的场景。
- `NativeGameOptionStore.cs` 与 `ServerHost.cs` 在对会话发布设置前完成持久化。快捷聊天的两个分段在同一写事务中合并，使用最新已保存数据，避免不同连接覆盖对方刚提交的分段。城镇通信专项覆盖部分更新与数据库写入故障。

### 周期限购与续做入口

- `NativeCeraCatalog.cs` 在候选 PVF 校验中检查活动起止日期是否可转换为 UTC。`NativeCeraLimitSchedule.cs` 与 `NativeCeraStore.cs` 从当前 PVF 读取范围、周期、数量与有效期，按活动起点与周期起点记账。`Program.cs` 和 `ServerHost.cs` 接收显式 `--serve <原生PVF路径> --checkout-reset-hour <0..23>`，缺少重置小时的正周期商品拒绝结账。普通整期规则仍可使用。
- 参考 85A `environment.cpp` 的 `fatigue_time` 和 `cerashop_add_restrict_runtime.cpp` 的 `GetCalcDay`。本地选择 UTC+8，第一周期从活动实际开始时间起算，首次重置在开始日期加周期天数后的配置时刻，精确到秒的重置边界归新周期。没有把参考实例的具体重置小时设为默认值。
- 成功扣款和发货后，规则身份、周期计数、账本和回执同事务提交。调价、额度及活动结束日期可更新且保留用量。活动开始日期相同而范围、周期或重置时刻改变时拒绝结账。旧整期计数与未绑定历史计数缺少周期信息，转换需显式迁移。即使旧库没有规则身份记录，范围变更也需检查历史计数。
- `NativeCeraSelfTest.cs` 使用隔离 PVF 和 SQLite 测试活动开闭、首次及后续重置、跨周期重放、重开数据库、改价、规则变化与回执写入回滚。`--selftest-services` 通过，记录在 `_tmp/static-repair-20261119/services.log`。
- `NativePvfArchive.cs` 和 `NativePvfResources.cs` 把稳定截断及已打开归档内的必需脚本缺失归为内容无效。磁盘文件打开等 I/O 失败仍按原方式重试。`NativePvfRuntimeSelfTest.cs` 用一字节归档、目录仍有效但引用缺失脚本的归档，以及本地时间可表示却不能转成 UTC 的日期分别验证拒绝发布、错误定位和相同内容只解析一次。热更新专项通过，记录在 `_tmp/static-repair-20261119/selftest-pvf-runtime.log`。

### 技能学习与配置更新

- `NativeSkillStore.cs` 在当前主技能树的普通槽位按技能 ID 查找已学等级和前置技能。PVF 变更分组后保留原槽位，继续按真实已学等级扣点。新技能按当前分组入槽。已有重复 ID 或只存在于公会保留槽的历史记录会被拒绝并保留，旧存档不会被自动搬移。原生槽位分组见 `skill_slot.cpp` 的 `SkillSlot::get_skillslot_group`。
- `NativeSkillCatalog.cs` 对 `[purchase cost]` 和 `[special purchase cost]` 读取最后一张价格表，对应 `skill_script.cpp` 读到该标签就清空并替换旧表。`NativeSkillBuySelfTest.cs` 用变更分组且追加价格表的隔离 PVF 验证下一等级按 23 SP 扣减、重开数据库后仍只有原槽位的一条技能记录。旧版保留槽用例验证拒绝时技能和点数保持原值。全职业技能专项通过，记录在 `selftest-town-skills.log`。
- `skill_tree_param_runtime.cpp` 和 `skill_slot_over_level_runtime.cpp` 已确认原生加载时分别处理两棵树的技能、SP 和 SFP，自动超限回退逐级舍入，主动退款是另一条路径。现有持久模型只有一套技能等级和点数。继续推进前需要解决第二棵树的持久归属、缺失定义和旧价格表记录处理，并核对赠送、前置、契约和副职业等级分支。自动重核尚未写入存档。

服务专项 28 条 `PASS`。随后以含周期限购和 PVF 错误处理的构建串行运行 `--selftest-pvf-runtime`、`--selftest`（251 条 `PASS`）、`--selftest-quest`（6 条）、`--selftest-town`（14 条）、`--selftest-town-wire` 和 `--selftest-inventory`，全部通过。加入技能变更后重新 Release 构建，零警告零错误，`--selftest-town-skills` 通过。验证日志在 `_tmp/static-repair-20261119/`。客户端保持关闭，本批未部署，实机存档与运行实例未改动。

参考核查仍在进行。此批使用了当前角色、商店、技能、任务、地下城和教程资源及 85A 的物品导入代码。其他参考的前期结论见 `reference-sources.md` 和各问题记录。现有回归覆盖的资源类别不能外推为每一个 PVF 字段都已接入业务。

### 技能候选校验与邮件附件续领

- `NativeCharacterSkillGrants.cs` 的转职和觉醒赠送记录解析由 `NativePvfResources.cs` 在候选发布前调用，与退款事务共用每职业的缓存。`NativePvfRuntimeSelfTest.cs` 把非初始觉醒技能编号改为 256，验证错误包含角色脚本、区段及记录位置，而且相同坏候选只解析一次。
- `NativeSkillCatalog.cs` 在发布前解析每职业支持的普通技能定义，检查同职业索引是否存在已声明的前置。只读扫描确认当前 PVF 有 1,867 个在此范围的技能条目。隔离归档用非初始技能 210 引用缺失前置 24，验证错误含 `.skl` 路径、候选不发布、恢复原归档后可继续读取。历史存档中保留的技能 ID 不要求出现在新索引中，既有公会与第二技能树待核查项仍在上段。
- `NativeSkillLearning.cs` 用 `Int128` 计算多级 SP 或 SFP 及适性、偷学倍率，保留原计算和舍入顺序，最终超范围走技能数据错误。对照 `skill_slot_buy_runtime.cpp` 的 `SkillCost` 和 `global_tools.cpp` 的 `getSkillSpendSPOnSteal`。`NativeSkillBuySelfTest.cs` 的极值用例确认不会在检查最终价格前抛出中间乘法溢出。
- `NativeMailStore.cs` 与 `ServerHost.cs` 在当前 PVF 缺少或无法解析附件定义时，按既有状态拒绝寄送或领取并记录物品、邮件及收件人诊断。邮件原文、物品、金币和领取状态保留。`NativeMailSelfTest.cs` 用隔离 PVF 的无效堆叠上限验证寄送无扣款、领取无发放及无标记、邻近纯金币邮件仍可处理，以及恢复定义后能成功领取一次并重试此前失败的寄送。
- 寄送和领取共用附件入包检查。持久物品与当前定义的堆叠属性不一致、实例数量超过可保存的上限，或当前分类无法进入普通背包时拒绝全包。新增一份定义有效但把原物品改成 `[feed]` 的隔离 PVF，验证寄送无扣款、旧附件及附带金币保留、诊断与错误定义区分，恢复原归档后仍可领取。
- Release 构建零警告、零错误，`--selftest-services`（29 条 `PASS`）、`--selftest-town-skills`、`--selftest-pvf-runtime` 和 `--selftest`（251 条）通过。加入邮件入包检查后重建 Release 并重跑 `--selftest-services`，同样通过。日志位于 `_tmp/static-repair-20261119/`，本批在 `_tmp/.running` 下串行执行。客户端保持关闭，本轮未部署或改动实机存档。
- `NativeInventoryStore.cs`、`NativePreparedInventory.cs` 与 `NativeMailStore.cs` 共用同编号物品的持久堆叠属性校验。普通发奖已使用该规则，邮件领取及堆叠物品、装备拾取也在写入前校验。`NativeInventorySelfTest.cs` 和 `NativeMailSelfTest.cs` 分别验证旧记录与当前类型冲突时，背包、包裹、金币及领取标记保持原值。最终补丁 Release 构建零警告、零错误，库存和服务专项通过。
- `NativeCeraStore.cs` 将同一入包冲突、缺失或无效商品定义记为单行结账失败，继续走原有回执审计。`NativeCeraSelfTest.cs` 给结账角色保留一个旧类型的同编号物品，核对两条相关商品均被拒绝、实际扣款为零、旧物品仍在。最新 Release 构建零警告、零错误，库存与服务专项复跑通过。

### 账号设置与重选刷新

- `NativeChatEmoticonStore.cs` 将当前配置读取、应用文字修改、按本次 PVF 整理及写入放在同一事务。`ServerHost.cs` 的表情编辑与自动刷新共用此入口。`NativeProtocolSelfTest.cs` 用独立连接写入表情槽后再编辑另一槽，确认两处改动都持久化并通知客户端。现有故障夹具继续覆盖写入失败后的重选重试。
- `ServerHost.cs` 每次选角读取当前账号和职业类型对应的快捷键文本，仅在类型或文本与当前同步值不同时发送。城镇回环让同账号的另一连接在原连接退回大厅后保存同类型快捷键，随后验证原连接在选角应答前收到新值。Release 构建零警告、零错误，`--selftest-town-wire` 通过，日志 `_tmp/static-repair-20261119/selftest-town-wire.log`。
- `LocalStore.cs` 在一次左连接查询中读取角色与可见装备，避免列表资料和外观来自不同提交。库存专项核对卸下武器的角色仍留在列表、装备归属及排序。该改动后的 Release 构建、库存和服务专项通过。

### NPC 交易素材与旧物品类型

- `NativeTownEconomyStore.cs` 根据当前 PVF 校验素材存在且仍可堆叠。素材先选对应背包页的首个同编号槽，再查快捷栏，并核对选中堆叠的数量。对照 `packet_dispatcher_buy_item.cpp` 的 `get_data` 及 `cinventory_front_runtime.cpp` 的 `CInventory::GetInvenData`。出售也要求持久记录和当前定义的堆叠属性一致。
- `NativeTownEconomySelfTest.cs` 用配置了素材价格的隔离 PVF 覆盖首个堆叠不足、旧类型冲突、精确扣减和旧堆叠无法按当前装备价格出售。Release 构建零警告、零错误，城镇交易和城镇联机专项通过。实机运行资料未改动。

### 金币上限候选校验

- `NativeGoldLimits.cs` 拒绝已声明区段中的无效或截断记录，报告 PVF 路径、区段和位置。核对 `etc_parameter_script.cpp` 的 `importGoldLimitByLevel` 后保留空表、缺项、显式零值及后来重复键覆盖的语义。数值类型和每区段 100 对记录的核对见下方「金币上限热更新与缺失商品定义」。
- `NativePvfRuntimeSelfTest.cs` 将真实金币限制表的首个键换为非有限数值，验证候选拒绝、保留原因及相同内容只解析一次。Release 构建零警告、零错误，服务、技能与热更新专项通过。客户端保持关闭，本轮未部署或改动实机存档。

### 商城回执重放校验

- `NativeCeraStore.cs` 在重放前检查旧回执和新版回执共有的商品编号、行位置、总行数与输出结构。新版审计还核对数据库记录中的成交时间和原始支付模式。`ServerHost.cs` 的结账调度沿用既有的失败响应处理数据读取和事务失败。
- `NativeCeraSelfTest.cs` 在隔离库验证损坏 JSON、空行、空输出、商品编号和成交时间不符时拒绝重放，保留余额和库存。恢复正常旧回执后原结果仍可重放。`NativeProtocolSelfTest.cs` 注入回执 INSERT 失败，验证本地回环收到失败应答、连接继续可用、余额和物品回滚，移除故障后再次购买仅提交一次。最新 Release 构建零警告、零错误，库存、服务和城镇联机专项通过。此前同批的金币限额、NPC 交易、账号设置和角色列表改动已共同通过基础回归（251 条 `PASS`）、PVF 热更新、任务、城镇、城镇联机及库存专项。

### 邮件远期有效期

- `NativeMailPackets.cs` 用宽整数计算邮件剩余时间，显示秒数限制在现有正数范围。永久邮件显示 0，过期和领取继续使用数据库完整的 64 位时间。`NativeMailSelfTest.cs` 覆盖远期、普通及永久邮件共同显示、原始到期时间保留及准确到期。Release 构建零警告、零错误，库存和服务专项通过。
- 邮件创建时间的服务端 2038 边界修正见下方「邮件创建时间」。

### 邮件金额、账号编号与旧限购计数

- `NativeMailStore.cs` 在读取历史附件时直接校验 SQLite 金额的存储类型和整数范围，拒绝小数、超范围整数与文本金额组成的整个包裹。`NativeMailSelfTest.cs` 验证原金额和附件留在数据库，信件文字及后续正常邮件仍可读取，分页与正常领取照常工作。服务专项通过。
- `LocalStore.cs` 仅在账号名不存在时执行自增插入，避免重复登录消耗账号编号。`Program.cs` 的隔离回归使用两个独立连接验证重复登录保留原资料以及首次注册竞争只分配一次编号。含这两处修复的基础回归通过 253 条检查。
- `NativeCeraStore.cs` 预检只读取本期用量和可计入本期的旧计数。余额不足等普通失败只写原有审计回执。成功结账，或旧计数本身填满仍有空间的活动额度时，才将正数旧计数绑定到该活动。后续活动使用独立额度。`NativeCeraSelfTest.cs` 验证余额不足、旧计数已满、后续活动额度及回执写入故障回滚。Release 构建零警告、零错误，库存和服务专项通过。客户端保持关闭，运行实例、部署和实机存档未改动。
- `NativeCeraStore.cs` 同时检查钱包和充值回执中的金额确实是 SQLite 整数且在 0 至 `Int32.MaxValue` 之间。此前类型化读取可能先将小数或文本转成整数，再在新交易中把原值覆盖。`NativeCeraSelfTest.cs` 验证三种坏值保留、拒绝期间无扣款发货或回执写入，以及恢复值后可正常重放。最新 Release 构建零警告、零错误，库存及服务专项通过。
- 邮件到期检查同时用于列表和领取。`NativeMailStore.cs` 只接受非负整数期限。浮点数、文本和负数会阻止整个包裹被领取，仍可读取信件正文。`NativeMailSelfTest.cs` 覆盖这三类损坏值、完整原始行保留以及同页正常邮件领取。
- 商城限购检查对旧计数、整期计数和周期计数保留完整 64 位整数范围，拒绝相关的非整数负载。`NativeCeraSelfTest.cs` 验证异常计数不改余额、物品、绑定和审计记录，修复后可用原结账编号重试，并覆盖合法的 `Int64.MaxValue` 额度耗尽。Release 构建零警告、零错误，库存和服务专项通过。

### 结算恢复记录的数值校验

- `NativeDungeonClearStore.cs` 和 `NativeDungeonRecoveryStore.cs` 共用整数读取规则。直接读取和恢复扫描均核对副本编号与版本号，直接读取再校验结算标记、成员席位和归属编号。版本号耗尽的待结算记录会返回明确错误，推进事务会保留下一次写入所需的版本空间。
- `NativeDungeonRecoverySelfTest.cs` 在同一隔离库放入文本副本编号、浮点版本号、达到 `Int64.MaxValue` 的待结算版本号和浮点席位。直接读取会拒绝这些记录，恢复会逐条报告并保留原值，同批有效记录正常完成一次结算。Release 构建零警告、零错误，基础回归通过 253 条检查。客户端保持关闭，本轮未部署或改动实机存档。
- 恢复扫描和维护备份用同一条件识别待处理或状态异常的结算记录。例行扫描逐条诊断损坏状态并继续处理同批有效记录。维护备份仍执行完整的 SQLite 完整性校验。若损坏的结算状态触发约束错误，报告受影响的实例编号并停止维护写入。隔离回归覆盖同批有效结算、损坏记录原值、备份拒绝与暂存清理。最新 Release 构建零警告、零错误，基础回归通过 253 条检查。
- `NativeDungeonClearStore.cs` 重放已结算回执时核对账号和角色归属、已准备的奖励行、请求金币金额及物品快照。历史回执按其准备记录校验，当前角色后续消费不影响合法重放。`NativeDungeonClearStoreSelfTest.cs` 覆盖损坏 JSON、错误归属、缺行和缺物品快照，并验证保留原记录和余额、恢复回执后重放不重复发奖。Release 构建零警告、零错误，基础回归通过 253 条检查。

### 商城回执与原账本核对

- `NativeCeraStore.cs` 重放含审计快照的回执时核对同事务写入的账本账号、成交秒数及三种币种的净变动。旧回执沿用原有重放路径。`NativeCeraSelfTest.cs` 验证账本缺失或变动、金额类型不符、恢复后重放及更换当前 PVF 时的历史记录一致性。Release 构建零警告、零错误，库存和服务专项通过。
- 商城限购旧计数与整期计数分别补上商品、商品与活动起点索引。用实际兼容查询和内存 SQLite 核对执行计划，确认两条历史表查询由全表扫描改为按索引查找。结账仍校验同商品的相关历史记录。补索引后的 Release 构建、库存与服务专项通过。

### 邮件显示字段隔离

- `NativeMailStore.cs` 在读取历史邮件时限制寄件人和正文的存储类型及长度，单独诊断无效寄件人编号、创建时间和信件状态。无法表示的显示字段回退为空文本或零值，异常信件状态拒绝更新。附件与金币继续按自身条件校验，读取与领取保留原始显示字段。`NativeMailSelfTest.cs` 验证损坏显示字段的诊断、同页正常邮件、有效金币领取及原记录保留。最新 Release 构建零警告、零错误，库存和服务专项通过。客户端保持关闭，本轮未部署或改动实机存档。

### 邮件创建时间

- `NativeMailStore.cs` 写入完整的 64 位 Unix 秒数。现有邮件列表的 32 位日期字段在超出有符号范围时发 0，客户端如何显示更远日期仍待核对。`NativeMailSelfTest.cs` 验证 2038 年边界前后正常寄送、完整到期与创建时间、重开后同编号寄送重放，以及每包只领取一次。Release 构建零警告、零错误，库存与服务专项通过。

### 修理倍率与商城回执金额

- `NativeTownEconomyRules.cs` 对照 `script_initializers.cpp` 的 `InitEquipmentScript`、`upgrade_table.cpp` 的 `importUpgradeTable` 和 `rdar_script.cpp` 的 `ScanFloat`，读取紧随 `[repair cost]` 的数值。强化修理倍率表按原索引读入十进制整数、十六进制整数和浮点数。`NativeTownEconomySelfTest.cs` 验证三个强化等级的实际金币扣减及耐久恢复。
- `NativePvfRuntimeSelfTest.cs` 在隔离归档中修改全局修理倍率与首档强化倍率。新版本读取修改后的总价，绑定旧版本的流程仍读原价。另一份隔离归档带无效倍率，验证发布前拒绝并报告资源和区段。
- `NativeCeraStore.cs` 使用 64 位中间值计算审计行和合计金额。超出回执整数范围时返回数据错误。`NativeCeraSelfTest.cs` 注入有合法字段类型但运算越界的历史回执，验证拒绝时保留余额及库存。Release 构建零警告、零错误，城镇交易、服务、城镇技能和 PVF 热更新专项通过。客户端保持关闭，本批未部署或改动实机存档。

### 归档替换、修理耐久与首任务补发

- `NativePvfRuntime.cs` 在候选复制和解析后按摘要核对内容，发布时缓存最终稳定文件的身份。`NativePvfRuntimeSelfTest.cs` 覆盖解析后同字节替换仍发布一次、不同字节替换拒绝和还原后重试。每次强制摘要读取仍检查文件读取期间的稳定性。
- `NativeTownEconomyStore.cs` 根据当前 PVF 最大耐久修理旧装备。旧耐久高于新上限时写回上限且收费为零。单件耐久上限为零时，拒绝并保留修理券。参考 `store_repair_equip.cpp` 的单件与全部修理分支，`NativeTownEconomySelfTest.cs` 验证单修、全修、前值和持久化。
- `NativeQuestStore.cs` 的显式 `--grant-initial-quest` 与正常接取共用条件、依赖物品和任务槽计划。`NativeInitialQuestSelfTest.cs` 修改隔离 PVF 的首任务依赖，验证正常接取与补发一致、满包回滚、重试和重开后持久化。该入口仍为显式维护命令。
- Release 构建零警告、零错误。基础回归 253 条，城镇交易 17 条，任务 6 条，PVF 热更新、库存及城镇联机回环通过。日志在 `_tmp/static-repair-20261119/`。本批未启动客户端、部署服务或改动实机存档。

### NPC 装备购买跨午夜

- `ServerHost.cs`、`LobbyPackets.cs` 和 `NativeTownEconomyStore.cs` 使用同一次握手计算所得的台湾当地日期值进行装备购买校验。依据 `cuser_accept_runtime.cpp` 的 `CUser::accept`、`cuser_account_session_state_runtime.cpp` 的 `GetSeedFromDate`、`global_tools.cpp` 的 `get_seed_from_date` 与 `packet_dispatcher_buy_item.cpp` 的购买检查。
- `NativeProtocolSelfTest.cs` 将离线连接时间固定在台湾午夜前一秒，再在午夜后验证次日值拒绝且库存和金币不变，握手时的值购买成功且按当前 PVF 扣款。Release 构建零警告、零错误，新增城镇联机回归通过。

### 金币上限热更新与缺失商品定义

- `NativeGoldLimits.cs` 对照原生 `ScanInt` 和 `importGoldLimitByLevel`，读取十进制、十六进制和可表示的浮点数，并按原生整数转换截去小数。每区段最多读 100 对记录。`NativePvfRuntimeSelfTest.cs` 将等级 1 的额度换成 `2001.75`，再附加超出读取上限的重复记录，验证新版本拾取 3000 金币时实际入账 2001，旧流程仍读原上限。
- `NativeItemCatalog.cs` 将 PVF 索引指向缺失条目的错误转换成带编号和资源路径的数据错误。`NativeTownSlotWireSelfTest.cs` 用固定连接时间和隔离 PVF 验证购买失败后库存及余额保持原值，后续同连接请求仍成功。
- 本批 Release 构建零警告、零错误，服务、城镇技能与 PVF 热更新专项通过。客户端保持关闭，未部署或改动实机存档。

### 全修处理缺失的装备定义

- 对照 `store_repair_equip.cpp` 的快捷栏和已穿装备扫描，`NativeTownEconomyStore.cs` 全修仅修理当前 PVF 中有有效定义的装备，跳过确认缺失定义的旧装备。格式损坏的定义导致整单回滚。单修缺失定义时拒绝并保留修理券。
- `NativeTownEconomySelfTest.cs` 用隔离 PVF 验证全修费用只计有效装备，缺失定义的旧装备和修理券保持原样，损坏定义使余额与耐久均保持原值。最终 Release 构建零警告、零错误，城镇交易专项 18 条检查通过。

### 寄信回执归属与限购活动记录

- `NativeMailStore.cs` 重放寄信回执时核对原邮件仍存在且寄件人相符。`NativeMailSelfTest.cs` 验证损坏旧库里的邮件链接不会被视为成功，也不会覆盖回执或再次扣款。恢复原链接后可重放原结果。
- `NativeCeraStore.cs` 校验已存周期、重置时间和旧用量活动绑定的 SQLite 类型，拒绝缺少活动定义的周期用量。`NativeCeraSelfTest.cs` 验证异常数据保留原值，余额、库存与审计记录不受影响，修复记录后可重试。
- 本批 Release 构建零警告、零错误，服务专项通过。客户端保持关闭，未部署或改动实机存档。

### 任务依赖物品与归档更新

- `NativeQuestStore.cs` 接取任务时将依赖物品清单和物品类别写入 `WorldState.cs`，与任务槽及库存同事务提交。放弃任务按接取时的清单回收。参考 `cuser_quest_action_runtime.cpp` 的 `giveup_quest` 保留回收完整清单的行为，新增快照用于区分接取前后两份 PVF。旧存档没有快照时沿用当前定义；有快照的任务遇到物品定义缺失或类别冲突时保留任务和库存。
- `NativeQuestDependSelfTest.cs` 用隔离 PVF 修改已有依赖及给空清单任务新增依赖，验证重开数据库后回收原物品、保留新增物品，并覆盖旧存档与类别冲突回滚。首任务维护与正常接取继续共用同一事务路径，离线联机回归保留选角、接取与完成顺序。
- 最新 Release 构建零警告、零错误，服务专项和基础回归均通过。日志为 `_tmp/static-repair-20261119/services.log` 和 `_tmp/static-repair-20261119/selftest.log`。客户端保持关闭，本批未部署或改动实机存档。

### 任务条件、账号设置与选角失败恢复

- `NativeQuestStore.cs` 在接取时保存触发类型、子类型和条件。PVF 改变这些条件时，原进度不能用于推进或领奖。显式放弃仍可按接取时的依赖清单处理，旧存档缺少清单且当前目录缺少任务时仅清除任务槽。`ServerHost.cs` 仅把角色已持有的缺失任务交给放弃事务，普通未知任务与称号任务保持原响应行为。参考 `cuser_quest_action_runtime.cpp` 和 `quest_state_runtime.cpp` 的放弃路径。隔离 PVF 与联机回环覆盖条件变更、重新接取、保留被暂时移除的任务及显式放弃。
- `NativeQuestCatalog.cs`、`NativeQuestStore.cs` 和 `QuestPackets.cs` 共用当前 PVF 的紧急任务标记校验。任务列表忽略失效标记，成功请求时事务替换，等级提升可清除失效标记，保留已接任务。参考 `userquest_leaves_runtime.cpp` 的 `ResetUrgentQuestWaitingList`，`NativeQuestSelfTest.cs` 用隔离 PVF 验证移除和变更品级。
- `NativeGameOptionStore.cs` 在写事务内核对最新已保存的设置。`NativeProtocolSelfTest.cs` 验证两个连接依次保存同一账号，后一份请求即使与发起连接的缓存相同也会持久化，与本连接可见性一致时无需重复通知。
- `LocalStore.cs` 从 SQLite 读取完整的整数注册时间。`LobbyPackets.cs` 在既有四字节字段中保留无符号范围内的日期，参考原生注册时间类型和 `Inter_LoadEtc::SendResult` 的写入宽度。客户端如何显示超过有符号范围的日期仍待核对。`ServerHost.cs` 在发布选角成功前准备入场数据，记录加载或表示失败时释放选角占用。联机回归覆盖超范围日期、缺失城镇、同会话修复重试及入场顺序。Release 构建零警告、零错误，基础回归 256 条，城镇联机回环通过。

### 邮箱操作故障回滚

- `ServerHost.cs` 将邮箱读写错误转为对应请求的失败结果。列表成功编排并发送后才推进游标，发送与领取只在存储事务提交后更新会话。`NativeTownSlotWireSelfTest.cs` 注入寄信回执、领取状态和留存信件写入错误，并构造不可读取的隔离分页行。回归核对无重复扣款或发放、游标保持和原连接恢复重试。最新 Release 构建零警告、零错误，服务专项 38 条通过。日志位于 `_tmp/static-repair-20261119/`。本批为离线验证，客户端保持关闭，实机部署与存档未写入。
- `NativeMailStore.cs` 只接受 SQLite 整数 0 和 1 作为附件领取状态。`NativeMailSelfTest.cs` 验证浮点、超范围整数及文本状态会阻止领取金币和物品，原记录、信件及同页其他可领邮件保留。`ServerHost.cs` 对异步到信提醒的计数读取也加入会话内故障处理。最新 Release 构建、库存和服务专项通过，异步提醒读取故障尚未单独注入回归。

### 角色选项与任务通关奖励的续接

- `NativeCharacterOptionStore.cs` 读取角色选项时核对 SQLite BLOB 类型和长度。`NativeProtocolSelfTest.cs` 在隔离库写入等长 TEXT，验证选角返回失败并保留原文，完整替换为 BLOB 后可在同一连接重试。已通过 `--selftest-town-wire`，见 `_tmp/static-repair-20261119/selftest-town-wire.log`。
- `NativeQuestClearRewards.cs` 的生成和应用路径共用接取条件校验。`NativeQuestClearRewardSelfTest.cs` 改动隔离 PVF 的任务条件后，分别检查旧接取不消耗随机数、不发奖励，新条件下的接取可以领取，以及无接取快照的旧档可以继续按选定归档处理。此路径目前通过隔离结算验证。
- 上轮 `--selftest` 在比较两次生成的完整装备记录时失败。`NativeItemFactory.cs` 用当前秒数作为装备创建时间，自测已向独立的同种子工厂传入同一固定时钟，保留整条装备记录比较、按新条件应用与拒绝旧接取的断言。`verify.ps1 -Stage build` 零警告、零错误，`-Stage foundation` 完整通过，`selftest.log` 有 256 条 `PASS`。客户端保持关闭，本批使用隔离资料。

### 商城与邮箱的事务写入检查

- `NativeCeraStore.cs` 在提交前检查钱包、账本、商品限购和回执等单行写入。既有活动记录和无需绑定的历史数据按原事务预检处理。`NativeCeraSelfTest.cs` 注入最终回执写入零行，验证库存、余额、限购周期、用量及账本回滚，解除故障后同一编号可完成结账并重放。
- `NativeMailStore.cs` 使用 `INSERT ... RETURNING id` 校验邮件插入结果，并检查寄送回执、留存信件写入行数。`NativeMailSelfTest.cs` 验证寄送回执写入零行时，库存、金币与邮件全部回滚。同一请求重试只寄送一封，后续调用返回已保存的回执。
- `NativeTownSlotWireSelfTest.cs` 在隔离库暂时改名计数依赖的列，保持寄信写路径可用。核对寄信提交、收件连接保持和游标保留，恢复读取后原连接收到两封待收邮件的计数。`verify.ps1 -Stage inventory-mail` 构建、库存和服务专项通过，服务日志共 41 条 `PASS`。

### PVF 地图目录与频道监听

- `NativePvfResources.cs` 复用 `NativeMapCatalog.For` 的归档级地图目录，发布时通过默认场景读取。`NativePvfRuntimeSelfTest.cs` 复用已有改图归档核对旧、新快照各自共享目录且彼此隔离。独立 `NativeDungeonSceneLoader.Load` 未传目录时仍有直接解析路径。已核实 `ServerHost.cs` 在首包发送后主动释放握手租约，排除握手钉住旧快照的线索。各职业与迷宫的其余资源仍由对应读取器校验。
- `verify.ps1 -Stage resource-checks` 先完成 Release 构建，零警告、零错误，随后服务专项 40 条、城镇技能和 PVF 热更新专项均通过，日志位于 `_tmp/static-repair-20261119/`。该构建包含商城、邮箱和地图目录改动。客户端保持关闭，运行目录与实机存档未写入。
- `ServerHost.cs` 的频道公告原先直接使用新快照，可能早于新增端口完成绑定。两种公告现在都检查端口是否就绪，绑定失败时回滚本轮新增监听，成功发布后关闭移除的端口。若仅调整其他 PVF 配置且监听端口已齐备，公告可继续使用当前快照。`NativeChannelReadinessSelfTest.cs` 使用系统分配的回环端口验证绑定失败后关闭本轮已启动的监听、保留原有监听并暂缓两种公告。解除故障后，两种公告恢复，移除的监听已关闭。Release 构建零警告、零错误，`--selftest-pvf-runtime` 通过，见 `_tmp/static-repair-20261119/selftest-pvf-runtime.log`。测试使用隔离 PVF 和 SQLite，保持客户端关闭，未部署到现有实例。
- `ServerHost.cs` 由监听循环独占监听器集合。退出时先取消循环并等待监听任务清理，随后释放 PVF。并行退出调用共用清理任务。`NativeChannelReadinessSelfTest.cs` 在换版的新增绑定中请求退出，核对退出等待绑定返回、循环结束、所有监听端口关闭。`verify.ps1 -Stage resource-checks` 的 Release 构建与服务、城镇技能、PVF 热更新专项全部通过，监听退出结果见 `_tmp/static-repair-20261119/selftest-pvf-runtime.log`。已接受连接各自响应会话取消，未纳入此次监听任务等待范围。

### 库存与已存在的奖励事务

- `NativeInventoryStore.cs` 校验暂存更新的行数等于旧库存条目数，且每条不再保留的记录恰好删除一行。`NativeInventorySelfTest.cs` 模拟最后一件物品的删除未生效，在隔离库比较世界记录与物品表的回滚结果，并在恢复后重试。
- `LocalStore.cs` 要求已有奖励流程的回执插入影响一行。隔离回归在发放物品后模拟回执写入未生效，核对世界记录、物品和回执全部回滚，并验证同一请求重试和重放。`verify.ps1 -Stage inventory-mail` 的 Release 构建零警告、零错误，库存与服务专项通过，见 `_tmp/static-repair-20261119/selftest-inventory.log` 和 `selftest-services.log`。

### 账号和角色设置写入

- `NativeGameOptionStore.cs`、`NativeChatEmoticonStore.cs` 和 `NativeCharacterOptionStore.cs` 检查快捷聊天、游戏选项、聊天表情和角色选项每次实际写入的影响行数。无变更时仍走原有路径。`NativeProtocolSelfTest.cs` 在原有 SQLite 抛错之后另注入零行写入，检查数据库保留原值，随后在同一连接重试，保留另一连接已保存的独立设置分段。`verify.ps1 -Stage build` 零警告、零错误，`-Stage town` 通过，见 `_tmp/static-repair-20261119/selftest-town-wire.log`。客户端保持关闭，测试使用隔离库，未部署到现有实例。

### 结算记录与关闭已接入连接

- `NativeDungeonClearStore.cs` 要求结算准备记录、参与记录和奖励回执各自写入一行。`NativeDungeonClearStoreSelfTest.cs` 在原有 SQLite 抛错回归之外检查回执写入零行后余额、库存和原结算文档保持原值，同一请求仍可成功提交并重放。`verify.ps1 -Stage build` 零警告、零错误，`-Stage foundation` 退出 0，`_tmp/static-repair-20261119/selftest.log` 有 259 条 `PASS`，隔离测试资料已清理，运行锁已释放。
- `ServerHost.cs` 在全局停止后等待已接入连接完成清理，移除单个监听端口时仍由该端口独立停止接收新连接。`NativeChannelReadinessSelfTest.cs` 阻塞空闲连接的断开步骤，验证等待实际清理后才返回，并核对本地连接 EOF。`verify.ps1 -Stage resource-checks` 的服务、城镇技能、PVF 更新及关停回归均通过，关停验证见 `_tmp/static-repair-20261119/selftest-pvf-runtime.log`。退出等待依赖已进入的同步 SQLite、PVF 读取或日志操作返回。

### 建角和删角事务

- `LocalStore.cs` 要求建角插入返回有效角色号，每条初始物品和删角回执实际写入一行。核对 `ServerHost.cs` 的既有应答，建角写入未完成返回 `19`，删角回执写入未完成返回 `2`。`NativeInventorySelfTest.cs` 用独立库验证三处零行写入的回滚及重试，覆盖重名、同日删除限制和重复删除。`verify.ps1 -Stage inventory-mail` 的 Release 构建零警告、零错误，库存与服务专项均通过。日志位于 `_tmp/static-repair-20261119/`，运行目录和实机存档保留在原处。

### 快捷键与角色初始属性

- `NativeHotkeyOptionStore.cs` 校验 SQLite BLOB 类型和格式，写入后核对影响行数。选角沿用 `ServerHost.cs` 已有读失败处理，保留原记录并完成选角。`NativeProtocolSelfTest.cs` 验证旧 TEXT 记录、零行写入与显式完整保存，随后另一连接重选时收到新值。`verify.ps1 -Stage build`、`-Stage town` 均退出 0，见 `_tmp/static-repair-20261119/build.log` 和 `selftest-town-wire.log`。
- `WorldState.cs` 将初始属性的异常 SQLite 类型或 JSON 归入现有选角恢复路径，并在初始化库存前确认世界记录已写入。原先库存初始化会再次更新世界记录，已核实原实现遇到首次插入零行时仍会回滚。`NativeInventorySelfTest.cs` 验证坏值保留，恢复原文后重读得到原存档。`verify.ps1 -Stage inventory-mail` 的构建、库存和服务专项均通过。

### PVF 编译脚本引用

- `NativePvfArchive.cs` 使用显式文件栈读嵌套引用，保留展开顺序、来源偏移、缓存、路径规范化和循环引用检查。对照原生 `df_game_r/src/old_data/PVF/common/dnf_lex.cpp` 的 `CompiledDNFLex::PushInputStream` 与 `PopInputStream`，源码位置 877 和 911。`NativePvfRuntimeSelfTest.cs` 的隔离归档验证三层文件、可选文件头、重复引用以及首次和缓存读取一致。`verify.ps1 -Stage resource-checks` 构建、服务、城镇技能和 PVF 热更新专项均通过，见 `_tmp/static-repair-20261119/selftest-pvf-runtime.log`。

### 损坏的账号设置与登录恢复

- `NativeGameOptionStore.cs` 读取游戏选项与快捷聊天时验证 SQLite BLOB 类型和长度。`ServerHost.cs` 让损坏项使用会话默认值并记录原因，登录读路径保留坏行。完整游戏设置可修复原行。快捷聊天在同一事务内读取最新记录，已有畸形记录时须有两个已修改分段才能从该路径覆盖。与默认值相同的分段仍按原规则视作未修改。
- `NativeProtocolSelfTest.cs` 用等长 TEXT 验证默认值登录、保留原文、完整游戏设置修复、拒绝快捷聊天单段覆盖以及双连接修复和重试。`verify.ps1 -Stage build` 零警告、零错误，`-Stage town` 退出 0，见 `_tmp/static-repair-20261119/selftest-town-wire.log`。本批未启动客户端、未部署或写入实机存档。

### 表情配置与 PVF 字符串表

- `NativeChatEmoticonStore.cs` 将非 BLOB 的表情配置归到现有数据错误处理。`NativeProtocolSelfTest.cs` 在原连接上验证损坏记录不会中断选角，拒绝部分编辑并保留旧行。恢复有效 BLOB 后同连接重试，保留另一槽位并发送已保存的配置。`verify.ps1 -Stage build` 零警告、零错误，`-Stage town` 通过，见 `_tmp/static-repair-20261119/selftest-town-wire.log`。
- `NativePvfArchive.cs` 对照 85A `df_game_r/src/old_data/PVF/common/script_string_manager.cpp` 的写入及 `importFromBuffer`，从偏移表之后读取物理数据，并按相邻偏移差取长度。首次读取检查整个偏移表的长度和顺序。文本解码及原始字节共用校验结果。`NativePvfRuntimeSelfTest.cs` 验证整体偏移平移、尾部附加字节、原始终止字节、嵌套展开及截断诊断。`verify.ps1 -Stage resource-checks` 退出 0，服务、城镇技能、PVF 热更新及频道关停回归全部通过，见 `_tmp/static-repair-20261119/selftest-pvf-runtime.log`。

### 技能配置覆盖与退款依赖

- `NativeSkillCatalog.cs` 读取受支持的等级、类型、适性、费用与前置记录时采用最后出现的区段。原生 `skill_script.cpp` 的读取循环继续更新当前记录，固定等级区段则有独立重复检查。`NativeSkillStore.cs` 根据当前定义检查退款依赖，保留当前 PVF 已移除的无关历史技能。参考 `skill_slot_buy_runtime.cpp` 的 `HasBlockingPostLearningSkill` 和 `skill_quest_runtime.cpp` 的反向前置表。
- `NativeSkillBuySelfTest.cs` 修改真实 PVF 技能脚本及技能索引，验证后置等级阻止升级且原状态保留，后置前置表生效，退款无关技能时保留已移除记录，直接退款该已移除技能仍拒绝。`verify.ps1 -Stage build` 零警告、零错误，`-Stage skills` 通过。包含本批全部改动的 `-Stage resource-checks` 退出 0，服务、城镇技能、PVF 热更新和频道关停回归均通过，隔离目录已清理。日志在 `_tmp/static-repair-20261119/`。本批未启动客户端、部署或修改实机存档。

### PVF 编译文本边界

- `NativePvfArchive.cs` 对照 `script_string_manager.cpp` 的 `importFromBuffer`（215 行附近），文本先取最多 1023 个源字节，再在首个空字节截止并使用 CP950 解码。`dnf_lex.cpp` 的 `CompiledDNFLex::getStr(std::string&)`（784 行附近）消费该导入结果，地图等编译脚本走同一路径。`StringBytes` 保留完整记录。
- `NativePvfRuntimeSelfTest.cs` 用包含末字节落在 1023 边界的双字节字符和内嵌空字节的引用，验证解码、原始字节保留及嵌套展开。`verify.ps1 -Stage resource-checks` 的构建、服务、技能、PVF 热更新和关停回归均通过，见 `_tmp/static-repair-20261119/selftest-pvf-runtime.log`。
- 另一处待核是子文件显式 EOF。85A `dnf_lex.cpp` 的 `CompiledDNFLex::getToken`（943 行附近）在物理末尾弹回父文件，显式 EOF 则交给调用方。当前读取器在两种情况下都返回父文件。只读扫描当前归档的 402,567 个带原生编译头条目，均在完整词元后到达物理文件末尾。43 份装备脚本的 8 个不同递归引用目标也均为物理末尾。显式 EOF 行为保持现状。

### 邮箱普通分页与保存信件

- `NativeMailStore.cs` 以同一 SQLite 读取事务返回 20 条普通投递和独立的最多 10 封保存信件。保存的纯文本不推进普通游标或计入剩余投递，有有效附件的保存信件仍有普通包裹名额。参考 `db_mailbox_req_list.cpp` 的 `SelectLetter` 以及 `mailbox_helper_runtime.cpp` 的 `SetMailBoxInfo`。当前本地模型仍共用邮件行和单普通游标，原生分别跟踪邮包与信件 ID；本批覆盖保存信件分组。
- `NativeMailPackets.cs` 先写依附本页包裹的普通信件，再写其他普通信件和保存信件，关联同一包裹的保存信件正文只写一次。`NativeMailSelfTest.cs` 检查两类上限、同一包裹的两类归属、增量来信和空页游标。`NativeTownSlotWireSelfTest.cs` 验证只有保存信件时也发送列表，并保留同连接错误恢复用例。`verify.ps1 -Stage inventory-mail` 构建零警告、零错误，库存与服务专项通过。日志位于 `_tmp/static-repair-20261119/`。客户端保持关闭，本批未部署或写入实机存档。

### 技能栏与任务提醒写入恢复

- `ServerHost.cs` 在已有技能栏移动和任务提醒保存分支处理 SQLite 写入失败。技能栏沿用原有错误，任务提醒保持无应答路径。`NativeTownSlotWireSelfTest.cs` 和 `NativeProtocolSelfTest.cs` 分别验证原状态完整、同一请求在原连接恢复后成功。`verify.ps1 -Stage inventory-mail` 和 `-Stage town` 均退出 0，日志见 `_tmp/static-repair-20261119/selftest-services.log` 和 `selftest-town-wire.log`。隔离目录已清理。

### 技能栏缺失定义与 Python PVF 检查

- `NativeSkillStore.cs` 对照 `change_skill_dispatcher.cpp` 的 `SkillSlot::skill_move`，按两个槽位均空、定义均不可用、两槽已占用且仅一个定义可用分别返回 `21`、`1`、`19`。两个已占用快捷槽的定义仍有效时，保留原生交换条件，包括有技能改为被动的情形。`NativeSkillSelfTest.cs` 用隔离库中的历史技能记录验证拒绝路径完整保留存档，以及定义仍有效时的交换。`verify.ps1 -Stage build` 零警告、零错误，`-Stage skills` 通过。
- `tools/native_pvf.py` 的只读工具按物理数据区和偏移差定位文本，校验完整偏移表，并按 1023 源字节和首个空字节处理 CP950 文本。Python 内存用例验证平移、尾随字节、双字节边界、截断及无效索引；正式归档频道脚本中全部字符串词元与旧算法一致。首轮基线断言误把首词元预期为 `[server]`，实查为 `[dungeon]`，修正断言后验证通过。未写入原归档。
- 同一工具的 `--tokens` 输出保留 `(类型, 原始值, 解码值)`。依据 `dnf_lex.h` 和 `CompiledDNFLex::getInt`，3 号词元解码为有符号整数，4 号才解码为浮点数。引用词元按 6 字节读取，通过显式文件栈展开，同时保持父文件顺序。Python 内存回归覆盖重复引用、十六进制负数、浮点数、截断及 EOF 后剩余数据。正式 `601570061.equ` 验证展开 `swordman.lay` 后仍读到父文件末尾的整数 `0`，`export_native_channel.py` 的正式归档频道导出通过。本批未启动客户端、部署或修改实机存档。

### 商城奖励活动的启动状态

- `event_table.cpp` 的 `CEventManager::LoadEventFromDB` 启动时读取 `event_runtime_db_sync.cpp` 的 `dnf_event_log`。筛选适用大区、已开始且未结束的行，校验重复 ID 和参数。`npc_dialog_value_types.cpp` 的 `CCeraShopBonusItemEvent::StartEvent` 负责活动 17 标志和奖励参数。台服 Windows 移植参考的 `LoadEventFromDB.inc` 同样读取该表。现有项目运行配置未提供可核验的活动快照，VM 参考目前仅有磁盘镜像。
- `item_vending_machine_ipg_runtime.cpp` 确认只有成功的 CERA 扣款计入累计，CERA 点、金币及里程均不计入。`item_list_cerashop_bonus_runtime.cpp` 按有符号金额匹配 `[bonus item info]` 闭区间，零金额也可能命中。`NativeCeraCatalog.cs` 现在读取区间和有界奖励行，校验行长度、`ScanInt` 可表示的数值及权重合计。`NativeCeraStore.cs` 用钱包 CERA 与整车报价总和界定可能的累计金额。区间无交集时使用原结账，存在交集时保留保护。此判断是保守上限，不能排除部分失败组合或活动未开启造成的误拦。权威活动快照以及活动已开启时的奖励结算仍待接入。
- `NativeCeraSelfTest.cs` 用隔离 PVF 验证余额上限、跨行价格合计、闭区间、零金额、CERA 点和回执重放，再用表样例验证非有限数值、截断行和错误权重。`verify.ps1 -Stage inventory-mail` 和最新 `-Stage resource-checks` 均退出 0。Release 构建零警告、零错误，PVF 热更新、服务和城镇技能回归通过，见 `_tmp/static-repair-20261119/`。本批未启动客户端、部署或修改实机存档。

### 归档读取长度

- `NativePvfArchive.cs` 用 `Array.MaxLength` 检查目录和对齐后的条目缓冲区，避免归档接受后才因不可表示的长度失败。打开和读取的临时 I/O 错误仍走原有重试。现有 PVF 集成回归覆盖正式归档、截断和换版，未创建接近 CLR 数组上限的测试文件。

### 商城回执类型与快照临时文件

- `NativeCeraStore.cs` 对购买回执的角色、哈希、文档、PVF 摘要和时间字段采用不转换类型读取。`NativeCeraSelfTest.cs` 将充值理由写成 BLOB，将购买回执元数据写成 BLOB/REAL，验证重放拒绝、原字段、余额、物品、账本和回执保持不变，恢复字段后旧回执仍可重放。`verify.ps1 -Stage inventory-mail` 的 Release 构建、库存和服务专项通过，服务日志为 43 条 `PASS`。
- `NativePvfSnapshotDirectory.cs` 为每个运行时实例提供私有目录和独占所有权标记。启动清理受根互斥锁串行化，只考虑目录名与标记匹配、且所有者锁可独占打开的实例。清理只删除目录内命名匹配且非重解析点的直接 PVF 快照，绝不递归；未知文件、子目录、未标记目录及旧式系统临时目录平铺文件都保留。根锁遇到 Windows 共享占用时跳过本次孤儿扫描，仍创建独立新目录；后续独占扫描可回收遗漏的孤儿。其他 I/O 错误仍拒绝初始化。Windows 上实现跨进程孤儿清理，非 Windows 保守跳过。
- `NativePvfRuntime.cs` 将归档关闭与快照文件删除分离。归档关闭失败时保留代际租约和文件；关闭成功但删除失败时只记录该文件并释放租约，运行时后续重试删除，跨进程则交给下一次所有权扫描。隔离用例用 Windows 文件共享锁验证关闭一次、删除待重试以及目录锁释放。`verify.ps1 -Stage foundation` 通过。

### SQLite 结算元数据和接收器清理

- `NativeDungeonClearStore.cs` 及 `NativeDungeonRecoveryStore.cs` 对 `run_id`、PVF 摘要、格式和文档核对 SQLite 原始字段类型。恢复扫描对损坏 ID 使用类型区分的诊断键，所以字节相同的 TEXT/BLOB 不会混作同一结算。`NativeDungeonRecoverySelfTest.cs` 在备份范围、单行恢复及有效 sibling 混合恢复中注入 BLOB，检查原字节保留、损坏记录留待修复和恢复后的正常读取。
- `verify.ps1 -Stage build` 零警告、零错误，随后最新 `-Stage foundation` 退出 0，`selftest.log` 共 265 条 `PASS`。其中包含结算元数据回归和 `NativeGameInbox` 读取失败后恰好报告一次、随后清理成功的内存流用例。所有自测使用隔离数据库、PVF 和快照根，测试目录已清理。

### 完整基线回归

- 纳入备份版本校验前的基础回归通过 265 条检查。此后的 Release 构建通过，最近一次基础回归在独立进程恢复用例中遇到 SQLite Error 14，未完成。当前日志位于 `_tmp/static-repair-20261119/selftest.log`。
- `verify.ps1 -Stage resource-checks` Release 构建零警告、零错误；服务、技能、PVF 嵌套引用/字符串表、快照目录所有权、孤儿扫描、根锁竞争、PVF 热更新与网络关停专项全部通过。隔离工作目录均已清理。测试中的 `ServerHost` 和直接构造 `NativePvfRuntime` 均使用本轮目录下的 `pvf-snapshots`，未扫描系统正式快照根。
- `NativeDungeonSceneLoader.cs` 在构造 `byte` 怪物序号前拒绝超出 `START_MAP` 计数上限，并报告资源路径和地图编号。候选 PVF 回归向真实起始地图追加超限的完整怪物记录，确认候选以稳定的 `InvalidDataException` 被拒绝且未发布。基础回归 264 条 PASS 和 PVF 专项通过均覆盖此修复。
- 世界存档 `format` 和 `document` 两个 SQLite TEXT 字段由读取与修改入口共用严格校验。隔离回归使用字节内容完全合法的 BLOB 行，确认拒绝修改且原类型/内容保留。恢复为 TEXT 后相同角色可用。结算和教程升级读取也共用同一校验入口。
- 维护恢复现在会在 SQLite 写事务内核对备份记录版本。备份后另一连接更新相同实例编号，或两次写入之间正文发生变化时，恢复会拒绝继续写入。上次保留的隔离库显示备份版本用例已结算一次，后续混合恢复用例未完成。
- `NativeGameInbox` 在交出待读取任务前解除自身引用。释放阶段取消并观察剩余任务，保证释放取消源。内存流用例已随 265 项基础回归通过。

本批构建与回归只用隔离工作目录。客户端保持关闭，现有服务端实例及实机存档未改动，本批未部署。

2026-11-20 13:00 按用户要求启动现有已部署的服务端和 DNF Taiwan 客户端。启动前备份到 `_tmp/pre-start-20261120-130002`。服务端监听回环端口 7001 和 30011，客户端已完成频道列表交换。此次未替换运行目录中的构建，也未加载客户端注入层。

### 下一处静态检查点

- 通用 PVF/SQLite/监听基础回归最新已通过，但现有商城奖励活动状态仍缺本地 `dnf_event_log` 权威快照，教程地下城仅在候选阶段部分预读；需要继续核对可用参考并完善通用数据恢复及配置装载，直到静态证据确实耗尽。

### 2026-11-20 实机问题排查

- 角色 1 和 3 成功交付任务 101，见 `runtime85/logs/server.log` 的 128、268 行。客户端和服务端的 Script.pvf SHA-256 同为 `B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38`。当前 PVF 定义任务 102「冒險開始」由 NPC 1 发布，1–99 级，前置为 101。两名角色的完成位均为 1，当前无活动任务，分别为 2 级和 1 级。
- 将实机存档以 SQLite 只读备份复制到隔离目录。使用 `_tmp/quest-101-20261120/Inspect.cs` 对照运行 DLL 和 Release DLL，两者均将 102 放在可接列表首位。再用 `InspectWire.cs` 复用部署版的加密回环入口，在随机回环端口完成两个槽位的选角，实际收到的 NOTI21 均包含 102。日志见同目录 `deployed-candidates.log`、`release-candidates.log` 和 `deployed-wire.log`。首次辅助程序因 .NET 文件应用的 JSON 反射默认设置失败，显式启用后复算和回环均退出 0。实机原始日志只记录包长。用户确认原角色重登后委托仍不显示，实机重登见 366、486 行。
- IDA 在分析库副本上核对客户端 `0x590610`。NOTI21 按等级字节、16 位计数、16 位 ID 读取，通过 `0xB26800` 查 PVF 任务。主线还经过 `0xB25C50` 的章节表匹配，当前 PVF 的 `n_quest/epicquest.lst` 第一章包含 101、102、103。尚无实机证据确定 102 在客户端哪一步消失。
- 重登位置明确复现于角色 2。移动到城镇 17 区域 2 后重选仍进入相同区域，见实机日志 589、632 行。`NativeTownStore.cs` 将位置存档，`ServerHost.cs` 选角后直接把存档位置交给入场通知。参考的 `world_entry_channel_runtime.cpp` 在 `GameWorld::reach_game_world` 中选择当前城镇的入口区域。任务 102 的接取条件没有区域门槛。
- `start-client.cmd` 设置工作目录，随后调用 `tools/run-native.ps1 -Client`。自动启动使用了该 PowerShell 脚本的 `-Client -NoClientCompat`。13:28 自动启动完成频道发现、登录和角色列表回包，随后在选角前退出。用户手动启动后完成选角并复现任务问题。Windows 应用日志记有自动启动进程 4844 的退出异常 `0xC0000005`。手动启动进程 12064 在正常断开后也出现同类异常，故障模块为 `imm32.dll`。现有记录无法确认界面显示连接失败的直接原因。
- 本轮只写入诊断记录和隔离测试资料。服务端 PID 3308 持续监听，未更新部署。实机进度由用户测试产生，诊断未写入实机存档。

### 当前城镇入口修复与林纳斯任务实机取证

- `NativeTownStore.EnterTownOnSelection` 在选角事务中根据当前城镇 PVF 的入口区域和坐标更新世界记录。有明确入口的城镇使用该城镇的配置，特殊城镇缺少入口时沿用已有位置。没有修改通用读档或普通移动的入口。`ServerHost.cs` 使用选角后的同一份状态生成入场通知。`NativeInventoryStore.SaveWorldDocument` 复用已有世界记录写入校验，重登调整位置时只写世界文档。
- 更新 `NativeTownDirectionWireSelfTest.cs` 和 `NativeProtocolSelfTest.cs` 的重选预期。Release 构建 0 警告、0 错误，`--selftest-wire` 通过。12 职业在实际移动、回选角、重登后收到当前城镇的 PVF 入口坐标，朝向保留。日志在 `_tmp/quest-101-20261120/entry-build.log`、`entry-wire.log`。
- 用户在线时使用 Windows 只读进程访问读取任务容器。角色 1 的客户端可接列表为空，已接列表为空，178 个章节中第一章的 101、102 均有本地任务记录。客户端连接日志在 13:52:26.337 收到普通 NOTI21 的完整 47 字节帧。隔离回环已确认同一状态的服务端候选包含 102。客户端收包层到任务列表的具体拒绝原因仍待确认，未调整任务资格或为角色自动接取。记录在 `_tmp/quest-101-20261120/live-quest-list.log` 和 `live-quest-episodes.log`。
- 核对 85A 的 CUser::AntibotSend 与 Windows 移植参考的角色列表故障记录。原生服务端的安全组件按会话决定下行封装。当前 Windows 服务端缺少该集成，自动启动会话到达角色列表回包后未选角。现有兼容脚本干预客户端安全处理，未加载或扩展。85A VM 的 /home/neople/game 中存在原生 Linux libantisvrimport.so。Windows 移植参考适用于较早版本，其适配器省略若干原生组件。现有资料尚未确认可直接用于本 Windows 服务端的完整同版本模块。对当前会话具体哪些消息需要封装仍缺直接证据。
- 用户退出后于 14:01 完成服务端部署，PID 4864，核对构建摘要与回环监听。备份 `_tmp/quest-101-20261120/pre-entry-deploy-20261120-140128`。新部署启动时创建了已提交版本中的 11 张商城和邮箱表。逐表核对备份的全部既有表结构与行数据相同，11 张新表均为空，SQLite 自检通过。摘要和核对结果分别见 `entry-deploy.json` 与 `entry-deploy-store.json`。出生点尚待本版客户端实机验收，两个客户端问题仍在排查。
- 补充核验了 85A VM 中 `libantisvrimport.so` 的文件头与 SHA-256。它是 32 位 Linux ELF，摘要 `8f6263dae6fcd1eb19baece6f7c9408d2161abd1a05bd492d398d5cb7783d2a7`，与 rednf 的 tss_sdk README 标注的目标原版一致。VM 同时带有 secsvr。Windows 参考的 build_tss.py 明确排除原有插件管理和 secagent 通道，故参考的 Linux 目标相同这一点不能验证 Windows 适配器的完整性。结果见 `vm-sdk-inventory.log` 和 `vm-sdk-sha256.log`。

### 2026-11-20 登录 UDP 登记与林纳斯后续任务

- `ServerHost.cs`、`SessionReports.cs` 和 `LocalStore.cs` 实现大厅和城镇的 CMD2 地址登记应答。实机旧会话反复收到该请求，旧分支直接忽略。85A VM 的 0x80D2450 和原生 set_ip_dispatcher.cpp 均按 TCP 对端与上报 IPv4 校验。直接通过时回复 class 1、编号 2、成功字节 1。需要代理查询时按账号读取 allow_proxy_user，未列入返回错误 7 并结束会话，列入则不额外应答。未导入任何代理例外或记录客户端硬件地址。该批覆盖本地登录应答，组队 UDP 转发仍无消费入口。
- `GameWire.cs` 按当前 EXE 0x93E4D0 与原生 PacketBuf::isCompressRequired，只依据编号对下行 2、9、87 做 zlib 压缩。两个协议回环读取器同步更新。NativeProtocolSelfTest 验证正常应答、截断后的同连接重试、代理账号静默、其他账号的错误 7 和会话结束。
- 85A VM 的 0x85B6E40 生成 NOTI21，0x81AF110 先按任务品级选择器逐组调用，再由 0x81AEF70 遍历 NPC。只有第三个调用的重复标记为 1，按 85A 源码对应品级 4。修正 NativeQuestCatalog 之前将 NPC 放在最外层、品级 3 也忽略完成位的问题，此处纠正历史记录。NativeQuestSelfTest 对使用 1016 开场的职业实做 101 接取、触发、交付，核实 102 出现并可正常接取，同时检查通知顺序。该修正尚未证明能恢复客户端的空列表。
- Release 构建 0 警告和 0 错误，任务回归和完整加密协议回归均通过。日志见 `_tmp/quest-101-20261120/udp-build.log`、`udp-quest.log`、`udp-wire.log`。两份临时 IDA 副本已清理。VM 中 secagent 位于 /home/neople/secsvr/zergsvr，另有 gunnersvr 与 zergsvr。现有 Windows 适配器仍未证实包含完整的同版本会话安全服务。
- 14:35 部署并核对运行 DLL，服务 PID 23376，备份 `_tmp/quest-101-20261120/pre-udp-20261120-143513`。备份的全部 29 张表与部署后逐表相同，仅增加空的 allow_proxy_user 表。部署摘要在 `udp-deploy.json`。14:36 通过普通启动路径打开客户端，等待同一版实机选角及委托反馈。

### 14:43 角色列表后的 UDP 断线

- 同一会话 14:43:10 完成频道 11 登录，客户端 14:43:11 收到三名角色的列表帧。14:43:20 发送 CMD2，服务器返回错误 7 并断开，本次未收到选角请求。旧服务日志没有保存上报地址，无法事后确认具体地址。CPP 的远端部署以 TCP 与 UDP 端点做网段比对，在 Windows 单机部署中，同机游戏可经回环连接但上报另一块活动网卡的地址。
- `SessionReports.RequiresProxyLookup` 对回环 TCP 会话额外核对活动网卡的单播 IPv4，精确匹配才按同机处理。外部地址仍按原规则处理。每次登记都读当前网卡，无需账号例外。测试在隔离库中用没有代理例外的账号上报本机活动网卡，再上报外部网段。前者收到成功应答，后者收到错误 7 并断开，见 `_tmp/quest-101-20261120/local-udp-town-wire.log`。Release 构建零警告零错误。旧游戏进程 4396 尚占用测试窗口时，部署等待退出。
- 用户退出后，完整加密协议回归通过，见 `_tmp/quest-101-20261120/local-udp-wire.log`。14:50 已部署到服务进程 9796，运行文件摘要与 Release 匹配，回环端口 7001 和 30011 已就绪。30 张 SQLite 表的结构和全部行数据与备份一致。部署报告 `_tmp/quest-101-20261120/local-udp-deploy.json`。重新启动普通客户端供实机复核。
- 14:54 实机：同一账号通过自动启动的客户端登录频道 11，服务端发送三角色列表。14:54:20 收到 CMD2 并记录 UDP_ADDRESS accepted，14:54:35 同一连接继续收包，原错误 7 断线已在现场验证消除。此处只确认 UDP 登记，角色列表的画面与随后 CMD4、林纳斯任务仍需分别核对。
- 用户确认 14:54 会话画面角色为空、无提示。客户端 DNFServer_Protocol.log 在 14:54:10.666 收齐服务端发送的 87 字节角色列表帧。对正式存档只读查询返回三个角色；用部署 DLL 和存档副本生成 197 字节的列表，按 85A mode 2 格式逐行解码，三条记录结束位置分别为 72、135、197。见 `ReadRoster.cs` 与 `local-roster-verify.log`。IDA 核对当前 EXE 的 USERINFO mode 2 及选角窗口获取入口，用只读进程句柄读取该窗口的就绪标记、待处理标记和实际列表长度，结果依次为 0、0、0，见 `live-roster-state.log`。测试连接在 UDP 登记后继续双向通信，未见 CMD4。历史的 native-roster-antibot.jsonl 曾记录同类通知解压成功、客户端未进入列表分发；该记录来自旧会话。此次未修改角色数据、客户端或收包校验。空列表仍待完善正常的服务端会话协议对接并验证。

### 17:09 会话对照与登录版本校验

- 已部署的同一服务端在 14:54 普通启动会话中发出三个角色，界面一直为空。17:09 的另一会话有客户端兼容层记录，列表依次就绪为 3、3、4，服务端实际收到旧角色选角、新建及新角色选角。新角色交付 1016 和 101 成功。17:09:37 的 NOTI21 后，到退出都没有接取 102 的请求。以上限定了各次观察的启动条件与覆盖范围。
- 通过 IDA 核对 85A VM 的发送路径：CUser::Send（0x8610660）进入 CUser::AntibotSend（0x80ABC60），按会话和原生安全组件的判断选择封装。与 85A 的 common/manager/user.cpp 一致。Windows 移植参考源码包没有预编译的同名 SDK DLL。其适配器省略若干原生服务，rednf 的 secsvr README 仍列出共享内存通道和完整会话验证缺口。当前 85A 虚拟机的希罗克 11 频道配置为组 3、频道 11、服务器类型 0，与本次本地首包的三个字段一致。这个静态对照无法还原 14:54 会话中安全组件的实际决策。
- 在 NativePvfResources.cs、LocalLoginTicket.cs、ServerHost.cs 修正 CMD1 把 [script version] 写死的缺陷。85A 的 login_dispatcher.cpp 比对 ServerParameterScript 的该字段，遇到不匹配时发送错误 23 并断开。正式 etc/serverparameter.etc 含两个同名设置，依原生解析顺序采用最后的值。新登录在账号写入前使用当前请求的 PVF 快照比较。当前正式包两个值都为 20080418。
- NativeChannelReadinessSelfTest.cs、NativeNetworkRecoverySelfTest.cs 与 NativePvfRuntimeSelfTest.cs 的隔离测试覆盖更新最后一个重复值、换版前建连而换版后用旧值登录、更新后的值成功登录、已登录连接继续工作及不可解析的候选被拒绝。Release 构建零警告零错误，城镇协议和 PVF 热更新回归退出 0。日志位于 `_tmp/quest-101-20261120/login-version-build.log`、`login-version-town-wire.log`、`login-version-pvf-runtime.log`。本批仅在工作区构建和测试。普通启动的角色列表与任务 102 仍未通过实机验收。

### 2026-11-20 自主实测授权与 GM 模式

- 持续目标已建立。按本次用户授权，自行启动游戏并操作本地窗口；副本测试可使用原生 GM 功能。当前优先项是普通启动选角、林纳斯后续任务与副本验证。
- 85A 的 Gm_List::LoadGmListFromDb 读取 gm_manifest(m_id,level)。登录 ACK 在时间之门 NPC 编号前写入账号是否在名单内。本机 EXE 的登录 reader 0x55F2D0 消费该字节并传给 0x940340。CMD107 子命令 0 在已选角、等级大于 0 时切换模式，无回复；返回选角清除模式。LocalStore、LobbyPackets 和 ServerHost 已按该流程接入。gm_manifest 为新建空表。隔离测试临时加入 GM，验证普通账号、授予后的登录字段、切换及重选清理；实际游玩账号没有自动授予 GM。
- 正式 PVF 的 clientonly/gmcmdmap.co 中列有 //kill、//allkill、//kill u、//kill all。它们的目录编号不直接用作 CMD107 子命令。地图击杀、开门和奖励仍待普通客户端进入副本后验证。Release 构建零警告零错误，城镇加密回归通过；日志位于 _tmp/quest-101-20261120/gm-login-build.log 与 gm-login-town-wire.log。本检查点尚未部署本批 GM 改动。
- 19:53 备份并部署 GM 名单与登录版本校验，服务端 PID 10928，原有 30 张表核对一致，新建空的 gm_manifest。部署记录为 _tmp/quest-101-20261120/gm-deploy.json。普通启动路径的实机验收继续使用现有账号。
- 副本入场修复已于 20:21 部署。ServerHost 在扣疲劳前生成首房及完整入场包，TutorialProgress 在写入事务中重读角色并校验职业、等级及剩余疲劳。首房资源错误保留选择状态，同连接可重新选择。在隔离测试中注入首房准备错误并重试，失败时两个疲劳计数均保留，成功后各加一。完整加密协议回归覆盖 12 职业，日志见 _tmp/quest-101-20261120/entry-retry-wire.log。部署 PID 8408，核对 31 张表，见 entry-retry-deploy.json。
- 本机普通启动的游戏窗口已显示希洛克频道界面。Windows 截图提示弹出后，窗口输入被 PickerHost 遮挡，未在这一轮进入副本。PVF 原始说明中 //kill 清当前房间，//allkill 对随后进入的房间生效。两项命令的实机击杀与结算仍未验证。

### GM 当前房间清理命令与原生包布局

- `ServerHost.cs` 接入 CMD176 的当前教程房间清怪处理。仅允许已选角、已登记 GM、GM 模式已开启且教程当前房间已加载的会话。`TutorialRun.GmKillCurrentRoom` 只对当前活着的敌对单位复用普通死亡状态路径，正常发送死亡通知并触发既有房间清空和 Boss 完成状态。重复命令不重复记杀或发送死亡通知。该入口目前仅覆盖已接入的教程地下城。
- 首轮 Release 构建发现循环局部变量重名，修正为 `monsterUid`。新联机测试的 `START_MAP` 地图号偏移修正为 14，与 `NativeProtocolSelfTest.MapId` 和全局教程回归一致。
- 85A 原生 `dispatcher_new_gmdebug_command.cpp` 从 body 起点读取 DSTR 长度，随后 `getSeparatedTextUnits` 从同一指针偏移 6 字节分词。IDA 核对当前 EXE 的 `sub_BAE710`，它经 `sub_13C6E40` 把原始命令字符串写为 DSTR；该 writer 只写 4 字节长度和原始文本。结合 PVF 的 `//kill` 映射，偏移 6 正好跳过长度字段与文本中的 `//` 前缀。`GameMasterPackets.ReadDebugCommand` 因此按普通 DSTR 读取，要求并剥除 `//` 后返回命令名。联机 fixture 发送 `//kill`，与原生服务端分词结果一致。对应 IDA 数据库为 `artifacts/ida-native85/DNF-unpacked-analysis.exe.i64`。
- GM fixture 最初以简化 DSTR `kill` 通过。结合客户端 IDA 调用链修正为实际发送的 `//kill` 后，Release 构建再次通过，0 警告、0 错误。完整 `--selftest-wire` 的最终日志为 `_tmp/gm-command-20261120/final-wire.log`，所有加密协议、教程、技能、任务及城镇测试通过，进程退出 0，隔离目录已清理。
- 备份正式运行库至 `_tmp/gm-command-20261120/pre-deploy/native85.db`，SQLite `quick_check=ok`，1 个账号、4 个角色，部署前 GM 行数为 0。通过 `tools/run-native.ps1 -Restart -Deploy` 部署修正版服务 PID 25348，启动时间 21:08:17。运行 DLL SHA-256 与 Release 构建一致。部署前后 30 张表的 schema 和内容逐表核对无差异，SQLite 自检为 `ok`，监听 7001 和 30011。部署报告当前尚未单独导出。
- 本机测试期间只向 `codex85` 临时写入 GM level 1，写入一行；实测开始前再次确认没有其它 GM 账号。客户端使用 `-NoClientCompat` 普通启动路径，于 21:10 启动，客户端 PID 由 `tools/run-native.ps1` 的 `_tmp/native-session.json` 记录。Windows 截图权限弹窗挡住 DNF 窗口，尚无实机频道、选角、副本或 `//kill` 执行结果。临时 `gm_manifest` 行随后已删除，删除 1 行，剩余 0；实机 `//kill` 仍待解决权限窗口后继续验证。客户端/服务端尚未为了此阻塞关闭或重启。
- GM 清房目前仅在教程副本 CMD176 路径实现；其复用教程运行时生命状态和区域门逻辑，不代表普通 PVF 地下城的生产入场、怪物、结算已经接通。已知普通副本静态数据包含 PVF 城镇入口、世界地图 membership、迷宫候选、地图和怪物读取器，但 ServerHost 当前 CMD16 仅允许初始教程及已配置的 GlobalTutorial，普通地下城完整生产 owner 仍是静态待修项。

### 地图脚本的重复区段与当前部署差异

- 对照 85A 的 map_runtime.cpp 中 ImportMapScript 对 [dungeon]、[monster] 和 [special passive object] 的处理，NativeMapCatalog.cs、NativeDungeonSceneLoader.cs 现在采用最后声明的地图归属、普通怪物列表和特殊物件动作表。普通怪物的队伍表可重新应用。选图和加载场景共用相同的归属判定。
- NativePvfRuntimeSelfTest.cs 和 NativePvfFixture.cs 复制真实地图脚本的一条怪物记录，在隔离 PVF 追加区段。验证后一次地图归属列表、单条刷怪记录和从零开始的刷怪序号。最初两版回归分别误把十个词元当作十只怪以及写反替换后的归属，已修正夹具与断言。2026-11-20 的 verify.ps1 -Stage resource-checks 退出 0，服务、技能和 PVF 热更新专项通过。日志在 _tmp/static-repair-20261119/selftest-pvf-runtime.log 等同目录文件。
- 部署时 PID 25348 对应 DLL 摘要以 4C0A8CE3 开头，包含按任意两字节前缀分割的中间版。最终要求字面 // 前缀的实现与地图脚本修复均尚未部署。21:10 的实机会话仅确认频道发现，客户端进程随后已退出。正式 GM 临时授权已撤销，查询返回 0 行。
- 在最终地图读取器与 `//kill` 解析器改动后，`--selftest-wire` 再次通过，日志 `_tmp/gm-command-20261120/final-wire-after-map.log`。覆盖授权/拒绝/重复清房，以及 12 职业入场、全局教程、技能、任务与回城。
- 完整备份部署目录的应用文件至 `_tmp/gm-command-20261120/pre-deploy/runtime-files`，72 个文件逐个 SHA-256 核对。`tools/run-native.ps1 -Restart -Deploy` 将最终 Release 部署为 PID 24696，21:49:07 启动。DLL SHA-256 `32B3C5DC163324EE64B31FEADFE6E95C57A3824DDCFA6E62003245B1D2FF4D2A` 与构建匹配。将正式 SQLite 以 `_tmp/gm-command-20261120/pre-deploy/native85.db` 为基线逐表 dump 比对，结果相同，`quick_check=ok`，GM 行为 0，四个角色保留。端口 7001 和 30011 正在监听。
- 21:49:50 按已授权的实机测试用例，为 `codex85` 新增唯一临时 GM level 1 并以 `-NoClientCompat` 启动客户端 PID 15248。窗口再次出现 Windows 截图权限提示，覆盖 DNF。频道列表、选角、GM 切换及副本仍未实机验证。等待用户本人处理系统提示，随后继续。关闭测试后撤销临时 GM 行。

### 最终部署后的验证检查点

- 21:49 会话的服务端和客户端连接日志都显示完成了三次频道发现交换，随后由客户端关闭发现连接。当前会话没有选角或任务 102 的验收数据。系统截图提示遮挡游戏后，本轮临时 GM 授权已撤销，删除一行。随后以只读连接比较整个 SQLite dump 与部署备份，完全一致。
- NativeMapCatalog.cs 按 map_runtime.cpp 第 1748 行清空重复 [greed] 的旧入口方向。NativePvfRuntimeSelfTest.cs 的隔离 PVF 追加方向、归属和怪物段后验证最终结果。服务、技能和 PVF 热更新专项通过。这一处方向覆盖修正在工作区，运行服务仍使用 21:49 的部署。
- NativeNetworkDungeonReturnSelfTest.cs 复用 NativeNetworkGlobalTutorialSelfTest.cs 的移动包和路线，在隔离加密连接上验证首登教程逐房清怪、换房、未完成加载时拒绝清怪、实际敌方 UID 全部返回、普通 Boss 确认及只发送一次允许通关通知。正式 GM 清怪分支当前发送空掉落，不验证普通掉落、翻牌和支付。Release 零警告零错误，完整加密回归退出 0，日志见 _tmp/gm-command-20261120/route-wire.log 和 route-build.log。
- 下一处普通地下城入口对应 dungeon_pvp_dispatchers.cpp 内 DisPatcher_SelectDungeon::process 的世界地图成员资格及后续 party->select_dungeon。普通结算的准备方法 PrepareDungeonClear 只在现有隔离回归中有调用；生产 SET_PLAY_RESULT 目前只保存报告。连接这两处需要按当前角色、房间和 PVF 核对费用、资格、奖励与恢复。林纳斯后续任务仍待普通启动角色能选中后核对 NPC 界面。

### 入场时选择迷宫、PVF 移动条件和账号角色列表

- ServerHost.cs 的 CMD15 绑定该次选择的 PVF，记录首登职业对应的地下城编号。CMD16 在该快照上读取本次进入的具体迷宫，准备房间成功后绑定场景与教学类型。此前按连接或整代复用已随机选定的迷宫，部分职业在 CMD15 读资源失败时会断开。参考 battle_field_move_select_runtime.cpp 的 SelectDungeon 及实际 EXE 首登选图映射。NativeNetworkDungeonReturnSelfTest.cs 在同一加密连接依次模拟读取场景失败、首房准备失败、第三次成功入场，核验同一角色仅扣一次疲劳。
- NativeDungeonCatalog.cs、NativeTutorial.cs、NativeDungeonSceneLoader.cs、TutorialRun.cs、ServerHost.cs 接入 [move map even enemy] 与 [individual map movement] 对单人带敌换房的作用。后者在 85A 原生 ImportDungeonScript 写 value_504，由 CDungeon::IsEnterEachMap 读取。源码里的函数名不是 PVF 标签名。两个开关各依原生 ScanInt 读取，各取最后一次设置，只有值 1 启用。原生 MoveMap 的地图存在、加载、入口方向等流程继续校验。NativePvfRuntimeSelfTest.cs 用隔离 PVF 核对旧代拦截和新代带敌离开再回来，存活怪物和击杀统计保留。本批不涵盖多人分房。资源、服务、技能专项退出 0，详见 _tmp/static-repair-20261119/selftest-pvf-runtime.log。
- LobbyPackets.cs、ServerHost.cs 修正 GET_USERINFO mode 2 的目标判断。85A cuser_userinfo_dispatcher_runtime.cpp 的 check_error 只检查登录状态，world_user_info_runtime.cpp 在查目标 UID 前直接生成请求者自己的角色列表。NativeProtocolSelfTest.cs 用不同目标字段核对回复完全相同。此前已发送角色列表而界面空白的实机记录仍待排查。
- 最新 Release 零警告零错误，完整 12 职业加密回归及城镇回归均退出 0。构建、完整加密与城镇日志分别见 _tmp/gm-command-20261120/account-build.log、account-full-wire.log、account-wire.log。22:33 已备份部署，服务 PID 25920。逐个比对部署文件与 Release 输出，SQLite 含数据、表结构和序列的完整 dump 与部署前一致。详情 _tmp/gm-command-20261120/selected-map-deploy.json。上轮测试客户端已退出。最后一次临时 GM 授权已撤销。副本普通掉落和翻牌仍未实机验收。
- 完整基础回归 verify.ps1 -Stage foundation 于本批退出 0，日志 _tmp/static-repair-20261119/selftest.log 有 273 条 PASS，含结算恢复、全部 451 份地下城定义、加密回环和 PVF 热更新。隔离工作目录已清理。复核 ServerHost 请求循环一直通过 NativePvfSession.Acquire 读取选图时保留的代际。上一条关于混用代际的现场判断有误，此处没有增加额外 lease。

### 85A VM 商城活动表与普通购买

- 以只读方式检查虚拟机 /var/lib/mysql/d_taiwan/dnf_event_log.ibd。三个 InnoDB 索引页的记录数均为 0，表空间摘要与逐页结果见 _tmp/gm-command-20261120/vm-event-log-pages.log。这是提供的磁盘镜像内的数据状态。
- NativeCeraStore.cs、LocalStore.cs 加入本地 dnf_event_log 配置表。参照 event_runtime_db_sync.cpp 和 cerashop_transactions_runtime.cpp，服务启动时读取当前大区与全区生效的商城活动 17，核对时间、活动记录唯一性和两个参数宽度。未开启活动时，PVF 含赠品价格区间也允许普通商品按原有货币、背包和限购规则结账。活动开启且可能命中赠品时仍保留原有保护，实际活动赠品发放待接。PVF 价格和区间仍由当前归档读取。
- NativeCeraSelfTest.cs 在价区间内验证无活动的购买、开启后重新加载、跨区/未开始/已结束行、已有回执重放。verify.ps1 -Stage inventory-mail 的 Release、库存、服务专项均通过。日志 _tmp/static-repair-20261119/selftest-services.log、selftest-inventory.log。原先 273 项基础回归覆盖此前部署，商城变更另由上述专项验证。
- 23:07 部署为服务 PID 15852。部署文件与 Release 输出逐个比对一致，原 31 张 SQLite 表的结构与内容核对相同，新活动表为空。4 个活动角色，临时 GM 授权 0 行。备份和摘要见 _tmp/gm-command-20261120/shop-deploy.json。

### 活动 17 赠品的结账与邮件

- NativeCeraCatalog.cs 按 85A 的 ReadCashShopBonusItems 和 CItemList::getCeraShopBonusItem 保留原 PVF 区间顺序、商品号、16 位数量及累计权重。活动命中使用原生 get_rand_int(1000)，奖品取第一个累计权重大于抽值的行。VM 活动表快照为空，正式 PVF 的 etc/newcashshop.etc 和三个 sudden shop 文件均未声明赠品区间。
- NativeCeraStore.cs、LocalStore.cs、NativeCeraPackets.cs 和 ServerHost.cs 参照 ProcessBuyRequestEx、ProcessIPGUserDataJpnEx 及 _processAdditionalItem。每次提交购物车重置累计消费，只有实际扣掉的 CERA 计入区间，且最后一行成功才抽取。复活币和已支持的普通物品在原购物事务发放，普通赠品满包走无限期邮件，正文按当前 n_string.lst 的索引 4 查 game_server_msg_104。原生堆叠子类 16 和 34 直接作为物品发放，满包邮件正文为空。特殊服务、随机词条、时装、宠物和专属强化赠品尚有专用生成流程缺口。成功的最后一行保存赠品并通过 CMD64 返回，重放复用旧回执。
- NativeCeraSelfTest.cs 在隔离 PVF 和数据库验证累计权重临界值、后继重叠区间、实际 CERA 和零 CERA 购买、满包投递与实际领取、回执写失败的扣款及邮件回滚、换 PVF 后重放及回包中的赠品字段。verify.ps1 -Stage inventory-mail 退出 0，Release 零警告零错误。日志 _tmp/static-repair-20261119/build.log、selftest-inventory.log、selftest-services.log。实机账号、活动表与 PVF 未修改。本批目前在工作区构建。

### 11 月 21 日实机日志中四件商城商品

- _tmp/tutorial-review-20261119/live-server-before.log 第 931 至 948 行记录普通账号购买商品 10060、10000、20003、10905 被旧版本以 external-billing-unavailable 拒绝。当前四个正式 PVF 商品分别是物品栏扩展券（一阶段）、金库升级工具、宠物饲料和“100 万金币”，每件标价 1 金币。最后一项的资源是可入包物品，购买时按 PVF 交付物品。
- NativeCeraStore.cs、WorldState.cs、NativeCeraPackets.cs、ServerHost.cs 按 85A 的 _CheckBuyingCondition、IsSpecialItem 和 SpecialItemHandler 核对角色已有容量，在购物事务内升级背包或个人金库。商品编号与价格来自活动 PVF，阶段和每步容量来自参考端的物品处理分支。CUser 加载旧的零容量金库时应用默认容量 8。当前 EXE NOTI66 在 0x5A6838 注册 0x5974F0，服务号与新容量都读 u16，已核对 7 和 11 分支。重复回执显示当前容量。
- NativeItemFactory.cs、NativeInventoryStore.cs、NativeMailStore.cs、WorldPackets.cs 完成普通宠物饲料购买、存储、合并、增量通知、重新选角后的完整宠物背包，以及超过可堆叠数量时的商城邮件。依据 CStackableItem::make_item 将 [feed] 映射为库存类型 7，CSlotBoundChecker 将其分配到 189–237 槽。EXE NOTI13/14 的 0x59F3E0、0x5A00F0 仅对类型 23 读取宠物剩余时间；饲料行走普通宠物物品字段。购买记录中保留实际宠物商品的物品编号。旧普通邮件在 PVF 改成饲料后仍保持原附件并报告存储类型变化，只有标注宠物存储的商城附件可转入宠物栏。本批未实现主动喂养、宠物蛋、宠物装备。
- NativeCeraSelfTest.cs 对 12 个职业的真实购买、升级重放、顺序、重新读档及宠物饲料溢出后领取进行了隔离验证。首次开放饲料邮件领取时现有换版用例发现旧普通附件被重新分类，修正后库存和服务专项通过。NativeTownSlotWireSelfTest.cs 追加了四件商品的加密 CMD64 与新连接重选测试，待最终构建验证。正式服务仍运行上一版，GM 名单为空。
- 最终验证：基础回归退出 0，273 条 PASS。追加四件商品整车购买和重登的加密回归后，Release 再次构建零警告零错误，库存及服务专项退出 0。具体回归见 _tmp/static-repair-20261119/selftest-services.log 的 reported goods 行。00:30 部署为服务 PID 1064，运行 DLL 与本次构建逐文件一致，SQLite 完整 dump 与本批备份相同，四个活动角色、零 GM 授权。部署报告 _tmp/shop-20261121/deployed.json。当前客户端关闭，真实窗口的购买及角色列表、冒險開始仍待验收。

### 普通洛兰入场、通关评级与任务 102

- ServerHost.cs 的 CMD16 曾直接排除所有非教程编号。本批在工作区接通普通单人坐标迷宫。NativeSoloDungeon.cs 从选图时绑定的 PVF 读取角色当前城镇入口的世界地图、地下城归属、固定难度、等级、迷宫与起点/Boss 候选。没有按任务、职业或洛兰编号代替这些条件。未实现的特殊模式和配置显式返回选图错误。目前普通战斗的难度、冠军怪和入场材料等扩展仍有缺口。
- 初次合法入场在扣疲劳的事务中重读角色、入口、已接任务对应迷宫与 PVF 版本。ServerHost.cs、TutorialProgress.cs、NativeLuckRules.cs、TutorialRun.cs 使用 85A CParty::changePartyMemberInfoOnMoveMap、CBattle_Field::check_visited_map、CUser::FatigueUp 与 serverparameter.etc 的 [point per fatigue]。首次进入房间才扣基础疲劳，回访不扣。房间建立和回包准备失败可在原连接重试。NativeClearRewardRules.cs 注释纠正为原生 map_move_count 跳过回访。
- 普通副本收到成功清房后的 CMD46 时复用 NativeDungeonResult 和 RecordDungeonBestTime，发送 NOTI34 真实评级、角色 UID 及个人纪录。重复报告不再次记分。CParty::SetPlayResult 在评分后还调用 clear_reward，这一轮尚未把普通副本随机奖励准备、经验及选牌支付串入 CMD46。测试用普通回城 CMD42。
- NativeNetworkDungeonReturnSelfTest.cs 使用隔离角色和真实加密连接，验证错入口错误 8、错误难度 19、选图重试、首房/逐房击杀和移动、回访、Boss 通关、评分与回城、任务 102 交付及服务端发送 103。角色预置完成 101 及进城所需的 PVF 前置。一次性 SQLite 写入故障覆盖未扣费和同连接重试。NativePvfRuntimeSelfTest.cs 的隔离换版样本把疲劳幸运点率改为 317，并核对新代实际入账。GlobalTutorial 初版测试仍按整局只扣一次疲劳，已按原生首访规则改正断言。
- 当前普通洛兰的加密专项已通过，见 _tmp/lorien-20261121/verified-wire.log；全套基础回归正在运行。本次为服务端回环，尚未在真实客户端看到任务委托。运行实例和存档仍是 00:30 部署状态。

- 最终 Release 构建及基础回归通过，0 警告、274 条 PASS，日志 _tmp/lorien-20261121/release-foundation.log。活动商城服务/库存专项及四件商品加密购买重登回归也通过，日志 _tmp/static-repair-20261119/selftest-services.log。客户端回环实测覆盖洛兰和任务102，不覆盖 UI 呈现。
- 最终构建于 01:46 部署为 PID 7108，SHA-256 与 Release 输出一致，端口 7001/30011 监听。部署前后 SQLite dump 完全一致，自检 ok，4 个角色、0 条 GM 授权、0 条活动表配置。报告 _tmp/lorien-20261121/deploy-report.json。客户端未启动。普通翻牌及奖励生产流程未接通，任务102的服务端单任务流程已经回环通过。

### 普通单人副本奖励、经验与翻牌到账

- 参照 85A 的 CParty::clear_reward、CClearReward 和 channel_script_t::getBonusRate，ChannelCatalog 从当前 PVF 读取频道适用的地下城组。NativeSoloClearPlan 和 NativeMonsterDropRandom 按本次副本绑定的资源、击杀、首访房间、评级、角色幸运点和基础经验表确定普通牌、付费牌及经验。本批覆盖基础单人结算。活动、会员、宠物、时装等额外倍率尚未全部对接，现有单人方案中这些分量为零。
- ServerHost 在已确认通关后处理 CMD46。TutorialRun 保留本局首次生成的方案，NativeDungeonClearStore 和 NativeDungeonResultStore 在同一事务内保存个人纪录、通关经验、成员及其奖励。成功提交后发送评分和奖励展示，选牌走既有费用、支付、回执和到期恢复流程。
- NativeDungeonClearStoreSelfTest 在最后写入参与者记录时注入 SQLite 故障，确认经验、个人纪录及结算记录共同回滚，同一方案可重试。NativeNetworkDungeonReturnSelfTest 在隔离加密连接上完成洛兰击杀、评分、NOTI35、CMD69/70、普通牌与付费牌选择，并核对数据库实际余额、卡牌归属、重放后的完整存档和后续任务。通过日志见 _tmp/lorien-20261121/card-build.log、card-wire.log。
- 02:41 部署报告 _tmp/lorien-20261121/card-deploy.json。服务 PID 18640，7001 和 30011 端口已复核。部署文件与 Release 输出一致，SQLite dump 与备份一致，4 个活动角色、0 条 GM 授权。客户端画面仍待实机验收。

### 普通副本活动金牌与保底物品

- LocalStore、NativeCeraStore、NativeSoloClearPlan、ServerHost 按 85A 的 CClearRewardCardEvent 和 CParty::clear_reward 读取启动时活动 16。启用时金牌使用当前副本地图完成倍率并免费，关闭时使用副本绑定 PVF 的金牌创建率和等级费用。两条路径使用 event 概率表。
- NativeNetworkDungeonReturnSelfTest 在同一 PVF、同一隔离库、两个启动快照上完成洛兰选牌，独立解析 NOTI35 的费用字段并按 PVF 计算期望余额。活动行覆盖其他大区、未来与已结束、重复及参数全零。两次 CMD71 实际收取 100 和 0 金币，重放后库存和余额一致。verify.ps1 -Stage inventory-mail 和 -Stage wire 均通过。加密回环结果保存在 _tmp/lorien-20261121/events-wire.log。
- 参考 event_value_types.cpp 的 CGoldCardBlankItemEvent::StartEvent、cparty_clear_reward_runtime.cpp 第 743 行与 item_generator_aux_drop_runtime.cpp 第 606 行，活动 19 只在金牌抽取落空时使用本局 PVF 的保底表。NativeClearRewardGenerator 使用独立的 libc 抽值，顺序减去各项权重，命中 -1 后继续扫描。NativePvfRuntimeSelfTest 已加入改版 PVF 的同抽值对照。Release 已构建，verify.ps1 -Stage resource-checks 运行中，待补最终结果。
- 实机服务仍为 02:41 启动的 PID 18640，当前工作区版本尚未部署。本批未写正式活动表或实机存档。Windows PickerHost 仍显示截图权限选项，已向用户请求处理，客户端实机列表、林纳斯委托及结算画面等待验收。
- 最终隔离验证通过。resource-checks 的 PVF 换版使用金牌创建率 0 和两行保底表，以相同抽值验证地图完成倍率仍能出奖、普通收费路径落空、开启 19 后按更新的保底表取得 3 件物品，原代保持其创建率。最终 Release 零警告零错误，inventory-mail、wire 均退出 0，日志在 _tmp/static-repair-20261119 及 _tmp/lorien-20261121/events-wire.log。
- 此外，Inter_LoadEtc::SendResult 在特惠记录之后写入 CUser::GetCera()。LobbyPackets 和 ServerHost 已改为从当前账号钱包取值。Program 和 NativeQuestSelfTest 的空钱包样本显式传 0。NativeTownSlotWireSelfTest 用独立账号在首次和重选时收到 37 和 48 点券，四件金币商品的实际购买、物品栏、金库、宠物饲料和重登测试通过。工作区修复尚未部署，存档未改。
- 正在审查普通副本门票。85A 的 CParty::CheckEnterAncientDungeon 按首个匹配背包槽检查单堆数量；CParty::OnStartMapFinishLoading 在首次加载完成时调用 do_after_dungeon_start 扣除，再发送库存变化。普通、远古、活动副本和绝望之塔有不同条件。当前 NativeSoloDungeon 仍拒绝带 [required item] 的普通副本。

### 普通单人副本 PVF 门票

- NativeSoloDungeon、TutorialProgress、TutorialRun、ServerHost 按 cparty_dungeon_inout_condition_command.cpp、cparty_dungeon_admission.cpp、cinventory_front_runtime.cpp 及 cparty_finish_loading_runtime.cpp 处理普通堆叠门票。CMD16 检查首个匹配单堆，数量不足返回错误 17 和成员席位。首次 CMD37 按绑定版本从数据库核对同一物品配置，在事务内扣票并发实际槽位变化。重复加载及后续房间不重复扣票。首房加载时门票已缺失会退回城镇。
- NativeNetworkDungeonReturnSelfTest 用隔离的洛兰 PVF 加入门票，先收到缺票错误，再使用隔离角色持有的一份物品入场，核对扣除、重复加载、完整通关与后续任务。普通收费及免收费的无门票对照仍使用原版 PVF。Release 零警告零错误，完整 wire 退出 0，见 _tmp/lorien-20261121/events-wire.log。特殊地下城入场、非普通背包门票及部分游戏模式尚待逐项实现。
- NativeDungeonCatalog 识别 85A 的 -1 无门票值，NativeClearRewardRules 允许原生未配置的保底表为空。隔离 PVF 再次验证中，见 _tmp/static-repair-20261119/selftest-pvf-runtime.log。运行服务仍是 02:41 版本，本批未部署。
- 最终 resource-checks 已退出 0，缺少 PC 房保底表、无门票标志、实际 PVF 换版和快照复用均通过。

### 希罗克每日重置和选角疲劳

- 只读检查用户提供的 VMDK 中 /home/neople/game/cfg/siroco11.cfg、siroco56.cfg，两份的 fatigue_time 均为 06。NativeChannelSchedule、cfg/siroco.cfg 和 Native85Server.csproj 将核实的希罗克配置随服务打包。可用 Data/cfg/siroco.cfg 覆盖，启动时读取。本地按台服 UTC+8 计算。普通启动的周期限购复用这个时刻，既有 --checkout-reset-hour 仍可单独覆盖限购。
- 85A 的 inter_load_etc_break_away_reward.cpp、global_tools.cpp 与 cuser_recover_fatigue_runtime.cpp 在跨日选角时恢复消耗疲劳与已用疲劳。WorldState 保存上次生效的重置日期，NativeTownStore 在选角事务内处理。旧角色缺少日期时保留现值并建立基线，同日重选不重置。当前范围是基础选角，在线跨日、蓄电池、活动和会员疲劳及每日任务需单独核对。
- NativeTownSlotWireSelfTest 验证 VM 的 6 时边界、隔离配置的 9 时边界、旧角色两种疲劳值、同日与跨日重选。Release 和库存专项已通过；服务专项和基础回归仍在运行。日志 _tmp/static-repair-20261119/selftest-services.log、selftest.log。运行实例仍为 PID 18640。
- 对照 GameWorld::ResetAllFatigue 补上在线角色的基础疲劳恢复。在同一游戏会话内等到频道日界或收到跨日后的首条请求时，以同一数据库事务更新日期和两项疲劳，发送一次原生疲劳通知。NPC 商店错误测试最初把选角前的旧文档当成购买前状态，因新增的选角日期记录而失败。将基准移到购买前，仍逐字比较拒绝前后完整角色，复测通过。测试还核对了跨日后同一连接只收到一次通知。电池、会员与特殊活动加成另有原生处理。
- NativeClearExperience、LocalStore、NativeSoloClearPlan、ServerHost 接入活动 3。原生 CExpDoubleEvent::StartEvent(Word_Param) 使用第一个 16 位参数，CParty 按百分比计算额外通关经验，原有奖励事务负责提交。NativeNetworkDungeonReturnSelfTest 对照无活动及 125% 额外经验，核对 NOTI35 的类型和经验数量、数据库实际到账及重放。可用原始配置及改过门票的两份 PVF 均通过。
- 基础回归退出 0，随后最终版 Release 零警告零错误，inventory-mail 及 wire 退出 0。日志 _tmp/static-repair-20261119/build.log、selftest.log、selftest-inventory.log、selftest-services.log、_tmp/lorien-20261121/events-wire.log。此批仅构建于工作区。真实客户端当前关闭。Computer Use 当前只列出 ChatGPT 窗口，Windows PickerHost 仍显示截图权限选择，实际角色列表、林纳斯委托、GM 和翻牌 UI 待该系统窗口处理。

### 11 月 21 日 09:16 普通启动与疲劳活动复核

- 系统截图权限由用户处理后，使用 run-native.ps1 -Client -NoClientCompat 启动，客户端 PID 12424。实际进入希罗克频道 11 后选角页持续为空，点击创建角色也仍停留在原页。连接 d396054b-244e-424f-9f3c-d81016accae3 在 runtime85/logs/server.log 记载账号 1、4 名角色、261 字节正文及 95 字节角色列表帧。DNFServer_Protocol.log 在 09:16:30.342 记录该通知声明 95 字节、接收 95 字节。随后 UDP 登记成功，连接继续通信。未进入城镇，未改角色、未进行副本测试。客户端接收后未展示的具体原因尚未确定。
- 对照 VM 所配汉化客户端与本次启动目录，DNF.exe、DNFServer.dll、TerSafe.dll、TenSLX.dll 的 SHA-256 分别一致，Script.pvf 不同。DNFServer.ini 的有效键值差异为 RedirectIP 和 RedirectPort。未替换任一资源。cuser_basic_info_runtime.cpp 的 mode 2、inventory_equip_list.cpp 与本地 Roster、CompactEquipment 均在紧凑外观后直接写入公会字段。缺少成功 VM 同会话的列表包对照。实际四角色与早前报告的三角色来自不同日期。
- 修正上轮疲劳活动的日历推断。game_world_daily_maintenance_runtime.cpp 和 event_runtime_db_sync.cpp 明确使用 DB 启动快照，GameWorld::SetWeekendBounsEvent 仅供显式调用。LocalStore 读取活动 2 低字及活动 87 启用状态，NativeFatigueRules、NativePvfResources 使用每代 serverparameter.etc 的 [weekend bonus fatigue]，缺项为零，重复项按最后一次赋值。选角及在线跨日均使用实际活动组合。NativeTownSlotWireSelfTest、NativeNetworkDungeonReturnSelfTest、NativePvfRuntimeSelfTest 覆盖零倍率、百分比、旧档跨日与改版 PVF 增加 47 点的对照。最终 Release 零警告零错误，resource-checks、wire 均退出 0。路径 _tmp/static-repair-20261119 和 _tmp/lorien-20261121/events-wire.log。本批运行时状态见后续部署记录。
- 09:28 已部署通过验证的活动/疲劳版，运行 DLL SHA-256 BCFE4BF1397952C9D03425459863FEDFD9ACC386707E4E11946E765665A17880，服务端 PID 25092，端口 7001/30011。备份 _tmp/lorien-20261121/pre-fatigue-events-0927 含数据库、部署文件和同次客户端/服务端日志，全部 Release 文件哈希一致，SQLite integrity_check 为 ok，完整 dump 相同，4 名角色。09:29 使用客户端 PID 19652 重测账号 1、频道 11，仍为空角色，服务端仍发布 4 条记录。未到达可验收林纳斯委托或副本 GM 的界面。
- 本机 QEMU 位于 D:/devtools/tools/msys64/ucrt64/bin。参考 VM 的只读 VMDK 仅作为 _tmp/lorien-20261121/vm-reference/session.qcow2 的基础镜像。该目录还存放来宾原始内核和 initrd、serial-ide.log、session.json。WHPX 可用。第一次尝试的模拟 SCSI 与 initrd 驱动不匹配，IDE 模式已进入 CentOS 登录页。原配置网卡 ens33 使用 192.168.200.131/24，当前 QEMU 网卡在来宾中名为 ens3，游戏开服脚本为 /root/run，普通 rc.local 仅创建启动标志文件。已向用户询问原配开服方式。参考端尚未完成频道选角验收。
- 09:51 改用 VMX 记录的原网卡 MAC 和来宾自己的 initrd 网络配置后，SSH 映射 127.0.0.1:12022 已实际返回来宾 OpenSSH 7.4 标识。QEMU PID 6904，启动参数使用受限网络和本机回环映射；运行文件、启动时间、PID 与启动日志分别在 session.json、serial-network.log。/root/run 是启动频道、数据库中间件、游戏与相关服务的入口。127.0.0.1:12701 和 :13011 分别映射来宾 7001 和 10011，当前均未取得游戏握手。不要将 QEMU 的监听端口视作游戏服务已上线。
- 当前 Windows 对照会话为 adb0bf8d-f4e3-47b0-81b2-1af936a4d0ee。09:29:34 登录、发送四角色，09:29:44 UDP 登记成功，仍停留在空选角页。林纳斯委托、教程和 GM 未实机验收。选角页之前的实际操作未创建、删除或选择角色。
- champion_break_runtime.cpp 的 WriteOrdinaryRights（第 479 行）对普通通关检查消耗疲劳与上限相等。工作区 DungeonRewardPackets 和 NativeDungeonRewardPacketSelfTest 已按此复核并覆盖超出新上限的情况。09:28 部署件仍使用之前的大于等于比较，最后一处改动尚未部署。
- 最终工作区 Release 构建零警告零错误，verify.ps1 -Stage foundation 退出码 0。_tmp/static-repair-20261119/selftest.log 第 95 行覆盖完整普通翻牌权限回包；本轮隔离目录标记 d6e63bbe9d4347c8a459b1656666c436，测试结束时已清理。

### 选角页移动角色位置

- 对照 85A 的 character_option_dispatchers.cpp 与 cuser_character_info_runtime.cpp 第 5448 行，CMD292 在选角状态读取两个 u32 列表位置，以插入方式移动人物并依次移动中间的人物，无成功应答。LocalStore.cs、LobbyPackets.cs、ServerHost.cs 实现同账号顺序事务和会话列表同步，已有存档中的空槽保留。两个连接的显示顺序不同时，过期连接会收到当前列表。事务中任意位置写入失败会整体回滚。
- NativeNetworkDungeonReturnSelfTest.cs 在真实加密连接上验证前移、后移、有空槽的存档、同帧重放、过期列表、末次写入失败、重试、移位后直接选角、城镇拒绝和重登持久化。Release 零警告零错误，完整 --selftest-wire 退出 0，日志 _tmp/lorien-20261121/events-wire.log，测试目录标识 eadb64bc1d584fc6a4312a5412db9ab1。普通客户端在收到列表前就显示空，CMD292 尚未发生，不能用此回归证明其恢复。
- 本批为工作区版本，运行服务继续使用 09:28 部署件。另一个已验证的工作区差异是普通翻牌的疲劳相等判断。参考 VM 仍等候正常游戏服务启动，以取得成功选角路径。

- IDA 再核 0x590610 先读等级字节、u16 数量，再依次读 u16 任务号。0xB26800 用 0x13CB150 查表，品级 0 的任务由 0xB25C50 与章节内的编号匹配并写回任务指针。0xB22A10 在该循环结束后才按照通知等级、任务字段和现有列表分类。历史现场 live-quest-episodes.log 的章节中 101、102 有指针，available 和 active 均空；仅凭章节命中无法确定 102 是否在当次被插入显示列表。此复核不变更任务资格或存档。

### 建角名称编码和 PVF 规则

- IDA 核对 85A 普通与活动建角 writer 0x138B930、0x1387FB0，经 0x13C6E40 调用 0x14327C0，将宽字符编码为 1 至 3 字节 UTF-8 后写 DSTR。当前客户端的中文名按 UTF-8 字节发送。原 LocalStore.ValidName 使用 CP950 并写死字母数字、下划线与连字符，可能拒绝正常汉字。NativeCharacterNames、NativePvfResources、ServerHost、LobbyPackets 已改为使用当前归档的 etc/restrictnameunicoderangetable.etc 和 etc/invalidname.etc，选角列表保留角色原有字节。原生 hasSpecialCharacter 所用 _isOneByteCharacter 在 85A 源码对每个字节都返回 1。建角和已有角色列表的标记分别核对相应处理条件。数据库 slang_list 和 slang_list_name 由独立词表加载，本批尚未接入。
- 正式 PVF 的允许范围为 48 至 57、19968 至 40908、65 至 90、97 至 122，禁用字节表当前为空。NativePvfRuntimeSelfTest 修改汉字下界和禁用字节表，验证旧代仍准入、新代拒绝。NativeNetworkDungeonReturnSelfTest 通过加密 CMD5 对包含下划线的名字和无效字节得到 159，再以“風月”建角，核对 SQLite 名称和 NOTI2 逐字节一致。操作只用隔离账号。
- Release 零警告零错误，resource-checks 和 wire 全部通过。日志 _tmp/static-repair-20261119/build.log、selftest-pvf-runtime.log、_tmp/lorien-20261121/events-wire.log。隔离测试标识 ffa77d57854a4370b93ddf6cedfe0d9c。本批待部署，普通启动空选角仍是独立问题。
- LocalStore 启动时从本地 SQLite 的 slang_list 和 slang_list_name 加载两张词表，按 85A CSyncSlangFilter::HasSlang/HasSlangName 做字节子串匹配，建角返回 159、已有角色只发布名称标记。隔离库已验证两个来源、大小写、重启快照和已存中文角色。只读确认 VM 中有两张同名表的定义文件，实际词条未从 VM 导入。最终 --selftest-wire 退出 0，隔离测试标识 f2531f150524401c8a55a7412b55fe77。
- 10:39 部署角色排序、UTF-8 建角、词表和普通翻牌权限修正。PID 10352，运行 DLL SHA-256 E50496B23B2DBA6D17927B161500EB0AC53B2ACB53F8AA6F142AF91963404EE3，7001/30011 已监听。备份在 _tmp/lorien-20261121/pre-roster-names-1040。原有 32 张表的定义、行和其余 schema 对象核对一致，新增两张本地词表为空，4 名角色，integrity_check 为 ok。上次实机的空角色页已退出，当前这次部署尚未验证实机选角。

- 10:41 以新部署版、同一账号和希罗克 11 频道重新测试。会话 37ec8d67-fcb4-435f-a0a0-6c6e74943e35 发布 4 名角色，正文 261 字节，网络帧 95 字节。客户端协议日志 10:41:39.775 记录 95/95 字节，实机仍显示空角色页，服务端 10:41:49 接受 UDP 登记。只读核对这四个名称均为 ASCII、均未命中本地数据库词条，当前 PVF 禁用字节表为空。部署没有解决实际列表显示。

### 商城角色栏扩展与选角确认

- 只读核对参考 VM 中 taiwan_cain/charac_view.frm 的 TINYINT 默认记录。slot_effect_count 与 charac_slot_limit 的默认值均为 18。提取件在 _tmp/lorien-20261121/vm-reference/taiwan_cain-charac_view.frm。VM 的 0x85D1290 写 mode 2，两个字段由 0x85F5C10 与 0x85F5C20 分别读取。0x8613FD0 在任一输入为零时才取 0x860B180 的环境默认值。
- LocalStore、LobbyPackets、NativeCeraStore、ServerHost 在购买事务内增加账号槽位，保留待确认的扩展数量。参考 cerashop_vending_closure_batch027.cpp 对希罗克普通服务的物品 2660239 使用特殊类型 8、增加 1 槽，原上限超过 20 时拒绝。当前客户端 0x5974F0 最外层 case 8 消费一个 u8。CMD412 在选角时确认，响应成功后两个字节均为新上限。旧库迁移时先按原角色栏数量初始化特效计数。
- 正式 PVF 含此物品但商城未上架。NativeTownSlotWireSelfTest 在隔离 PVF 上架每件 5 金币的同物品，通过加密 CMD64/NOTI66/CMD412 检查 18 到 21 槽、写回执失败整车回滚、重放、跨连接刷新、城镇确认错误 7 和重复确认错误 18。共扣 15 金币，角色物品栏不生成扩展券。Release 零警告零错误，inventory-mail 两个专项均退出 0。日志 _tmp/static-repair-20261119/build.log、selftest-inventory.log、selftest-services.log。测试标识 7266be0775194ed687f5b352f24bac5b。
- 本批为工作区版本。正式库和 PVF 尚未应用本批迁移；此前 10:39 部署的运行实例为 PID 10352。最近普通启动仍显示空列表；首包的两个默认 18 与本次核实的 VM 表定义一致。

### 金币拍卖返还邮件与服务离线回包

- 85A VM 的 /home/neople/auction/cfg/auction_siroco.cfg 指定 message_locale 为 taiwan.xml。原始文件保存于 _tmp/lorien-20261121/vm-reference/auction-taiwan.xml，SHA-256 为 bd74a57c86a5ed03eef9359e05c23c945e61592ce18e8a67bb2573d5e21ee458。台服条目 100 为发件人，3 为未成交到期正文，5 为主动撤单正文，7 为空后缀。原数据使用 &#10; 换行和 &#0; 结束符。Windows 移植参考 AuctionDictionary::RegistCancel 与无买家到期分支分别返还原物品、原物品加 10000 金币。结果限定于普通金币拍卖。
- NativeMailSelfTest 使用独立账号，按这些模板建立系统邮件，经过 MailPage、NativeMailPackets.List 和 ClaimMail，核对装备实例编号、强化、耐久、封装状态、金币、满包拒绝、金币上限拒绝和重复领取。此用例从已投递的邮件开始；挂单和产生邮件的后台流程仍待接入。
- ServerHost 和 NativeTownSlotWireSelfTest 对照 85A AuctionPreCheck、各拍卖 dispatcher 与 SendCmdErrorPacket，处理金币和点券代理离线时的请求。检查查询错误 140、点券挂单与竞价的等级错误 117/116、CMD187 用 CMD186 返回错误，及 CMD190 离线静默。尚无在线拍卖交易服务。
- verify.ps1 -Stage inventory-mail 退出 0，Release 零警告零错误。日志 _tmp/static-repair-20261119/selftest-services.log 第 25、51 行，完成标识 c2d42dcbd61446aa900ffed286208408。此批仅在工作区构建；正式服务及存档未应用这些改动。
- NativePvfResources 在候选发布前构造 NativeAuctionCatalog。NativePvfRuntimeSelfTest 修改 etc/iteminfo.dat 中 100260012 的分类为 13001，追加一个 100 至 200 的限售窗口，分别验证 100、101、199、200 时刻的判断和旧代数据。分类宽度为 65536 的损坏候选被拒绝。verify.ps1 -Stage resource-checks 退出 0，服务、城镇技能和 PVF 热更新专项通过。日志 _tmp/static-repair-20261119/selftest-pvf-runtime.log，隔离标识 ea3a87dd4cb048dab1ab52103f962297。尚未部署。

### 金币拍卖的个人挂单查询

- 85A EXE 的 0x566930 在 CMD188 成功时读取支付类型和条数，逐条复制 0x75 字节，金币分支把记录交给 0x10EB9E0。Windows 移植参考 AuctionPacket.h 的 MyRegistedItemInfo 与此行宽一致。行首含 8 字节挂单编号、竞价、一口价、13 字节买家名和剩余小时，其后 87 字节为物品、徽章及扩展信息。
- NativeAuctionStore.cs、LocalStore.cs、NativeAuctionPackets.cs、ServerHost.cs 已接入普通金币挂单的只读查询。数据库按账号与已选角色筛选，本地保留原始编号与展示数据，点券查询仍使用参考端的离线应答。NativeTownSlotWireSelfTest 用预置数据库记录验证两条相邻的 117 字节行、含高位的 64 位编号、两种物品展示数据和另一账号隔离。此次验证未通过玩家提交生成挂单；注册、撤单和到期生成邮件仍待接入。
- verify.ps1 -Stage inventory-mail 已退出 0。Release 零警告零错误，库存与服务专项均通过。_tmp/static-repair-20261119/selftest-services.log 第 51 行记录非空列表回环，隔离标识 147ceb5b467e4bd996a6ee30716cdd64。该批未部署。

### 无人出价的金币挂单到期返还

- NativeAuctionStore.cs、ServerHost.cs 的后台扫描只选择有托管物品、无人出价且已超过到期秒的挂单。移植参考 AuctionDictionary.cpp 的到期判断为严格小于。邮件插入和挂单删除在同一 SQLite 写事务内，提交后才通知已登录的卖家。
- NativeMailSelfTest.cs 的到期用例从隔离挂单和托管物品开始。检查到期当秒、下一秒、最后删除被触发器拒绝后的完整回滚、重试、重复结算、领取时满包和金币上限，并核对物品身份。主动撤单的用例仍从已投递邮件开始。正常玩家挂单入口和有竞买人的结算待接入。
- 运行 _tmp/static-repair-20261119/verify.ps1 -Stage inventory-mail，Release、库存及服务回归均通过。服务测试标识 07a48d837b3d48cdac7616a7a9e188b0，日志 _tmp/static-repair-20261119/selftest-services.log 第 25 行。本次仅写隔离测试库。
- 用户处理截图权限后，已重新观察 PID 12108 的选角画面。角色槽空白，“游戏开始”灰色。此前 10:41 会话计数 4。已核对 GET_USERINFO 的角色列表应答顺序，以及 CUser::SetCharacInfo 和 make_basic_info 对每行可见标志的处理。现版 LobbyPackets 写零，参考端登录时给每名角色设置基础位并按其角色记录恢复转职外观位。仍待验证该字段对实机画面的影响。

### 选角列表的逐角色外观

- LocalStore、NativeGameOptionStore、ServerHost、LobbyPackets 按 CUser::SetCharacInfo、CUser::make_basic_info(mode=2) 和 CMD197 的 dispatcher 修正选角外观。每个角色始终有基础位，发送该角色单独保存的转职外观位。已选角色保存外观与账号选项共用事务。旧存档没有逐角色记录时只发基础位。
- NativeNetworkDungeonReturnSelfTest 用三个角色独立解读列表，检查只有中间一名角色开启转职外观，重新排序和登录后仍对应原角色。首次回归的检查器沿用换位前的顺序，改为按当前列表读行，并以原角色 ID 判定期望值。Release 零警告零错误，完整 wire 退出 0，日志 _tmp/lorien-20261121/events-wire.log，隔离标识 66065efe7aa745d39dcbdfdbd3a3665b。尚未部署，实机当前画面来自 10:39 部署件。
- 14:01 工作区修正版实机复测。将正式库只读备份到 _tmp/lorien-20261121/roster-ui-isolated，完整性通过，有四名活动角色。Serve.cs 调用 Release DLL 原生服务入口，在第二个回环地址启动。ServerHost 按频道连接实际使用的本地地址公布游戏端点。第一次只改启动参数，DNFServer.ini 的 RedirectIP 仍将客户端送回原实例，此结果只用于旧版对照。第二次备份并临时调整 RedirectIP，TCP 观察到 PID 23880 连接 127.0.0.2:30011。隔离会话 f6f0e991-58fd-44f7-a3e6-7d0ccdbef99a 发出四角色、261 字节正文、95 字节帧，随后 UDP 登记成功。实际画面仍为空选角页，未进入城镇。该次实验排除了单改基础可见位足以恢复角色列表的解释。IDA 当前 EXE 从 0x73740E 开始依次读取装备后的字段，0x7374C6 读本次修正对应的字节，随后与 1 比较。
- 客户端和隔离服务已关闭，正式服务保留 PID 10352。客户端 INI 已按字节恢复，SHA-256 为 CAFEC711C97F33BF6BB779D4E1DA5F6F02D31391E85142719BCE17A579F69A6C。两端日志为同一隔离目录下的 serve.log 和 client-protocol.log。本批未部署。

### 金币拍卖的个人竞价查询

- 当前 EXE 的 0x566AF0 在成功分支读取 u8 支付类型、u16 条数和每行 125 字节，0x566B3E 为行宽。与卖家查询的 117 字节及 u8 条数不同。85A 的 Inter_AuctionResultMyBidding 检查角色归属后返回结果。Windows 移植的 GetBiddingInfo 和 HandlerFor_GA_ 将上限设为 60，在每行写卖家名、double 1.0、剩余小时和物品信息。
- NativeAuctionStore、NativeAuctionPackets、ServerHost 现在为金币 CMD189 查询持久挂单中当前竞买角色的记录，与 CMD188 共用归属检查、价格、名称及物品字段编码。NativeTownSlotWireSelfTest 从隔离挂单通过两条加密连接独立验收卖家所见的空竞价和竞买人所见的非空行，验证身份、价格、完整行边界和卖家名称。实际出价入口、历史查询仍待接入。
- _tmp/static-repair-20261119/verify.ps1 -Stage inventory-mail 退出 0。Release 零警告零错误，服务用例标识 f1af1785288a4eb6a51640d620f67360。本批未部署，正式角色未参与拍卖测试。
- 按移植版 makeSuccessfulBid 和 HandlerFor_DB_::insertPackageData 的落库流程，NativeAuctionStore 将无竞价流拍的原始标识、到期和结算时间、卖家、价格、完整物品及返还邮号与邮件和删除操作一起提交。NativeMailSelfTest 覆盖删除失败时结算记录也回滚、重试仅保留一份且对应实际邮号。买方列表的 double 字段改用 PacketWriter 的双精度写入。最终 inventory-mail、Release 均通过，测试标识 d8667da291dc478eb17c4810d1509a29。移植版 onAUCTION_MY_AUCTION_HISTORY_GA 自身只记日志，不能据此推定 85A 客户端应收到非空历史列表。
- DB_Login::GetPunishUserInfo 从 member_punish_info 的前 50 条生效记录读取类型 10，LocalStore 和 LobbyPackets 按原版在登录应答发布休眠标记。end_time 已过也要等 apply_flag 清除后重登生效。最初将交易写操作的 AuctionPreCheck 误用到 CMD188/189，测试标识 bac863c0f64e4a27a2a613a3190587d9 仅证明旧实现。逐个核对 85A 两个查询 dispatcher 后去掉多余限制，保留休眠账号查询自己的列表。NativeTownSlotWireSelfTest 使用独立合法账号验证休眠登录标记、查询和解除后的重登。

### 金币拍卖主动撤单

- 已核对 85A 的 Dispatcher_AuctionRegistCancel、AuctionPreCheck、Inter_AuctionResultRegistCancel 以及移植版 RegistCancel、TransErrToReason、insertPackageData。休眠账号的读列表对照通过，测试标识 edd08fde08d141c4bb3158ba85ed8396。CMD184 撤单在交易检查中处理休眠标记。
- NativeAuctionStore、NativeAuctionPackets、ServerHost 在同一事务内按卖家归属撤下金币挂单，给卖家发回原物品，主动撤单的押金不返还。有已托管出价时按确实留存的钱款给买家退款。两封邮件及结算历史一起提交。NativeAuctionLetters 读取 VM 的原版台服拍卖语言文件，构建随附 cfg/auction-taiwan.xml，可由运行目录 Data/cfg 下的同名配置覆盖。
- NativeTownSlotWireSelfTest 通过两个选中角色及独立的休眠账号测试所有权、缺少资金凭证、撤单历史写入失败回滚，再重试成功并核对两份邮件和重复撤单。此用例的挂单、物品与出价托管行预置在隔离库。玩家实际挂单/竞价生产这些行的入口仍需接入。inventory-mail 退出 0，服务专项标识 bffb1107f8ce4d3fafc158e5b0eb91d0。未部署。

### 普通物品玩家挂单与库存

- 当前 EXE 0x10E60B0 在 0x10E61DF 生成金币 CMD183，写物品空间、槽位、完整 ID、数量、两种总价与单价，并经 0x10F1390 写三组分类。85A 两个 dispatcher、Inter_AuctionResultAskRegistedItemNum 和 Windows 移植的 getNextAuctionId 提供入参、限售、押金、资格及编号的参考。
- NativeAuctionPackets、NativeAuctionStore、NativeItemCatalog、ServerHost 接入普通主背包物品的挂单。事务包含原物品扣除、保证金、托管、卖家列表和请求回执。程序使用请求绑定的 PVF 物品、限售窗口及两类物品脚本的 [auction free] 标记。初版覆盖普通账号、普通主背包和可表示的普通物品。会员扩容、特殊物品、逐件交易次数、玩家实际竞价、成交与搜索尚待补齐。
- NativeTownSlotWireSelfTest 用合法客户端包，从已持有 5 个物品和 20000 金币的隔离角色挂 3 个，检查末次回执写入失败的回滚及同包重试。成功后余额 10000，原堆剩 2 个，卖家列表显示 3 个，撤单后邮件含 3 个物品、不返押金。验证未预置该笔挂单。Release 零警告零错误，inventory-mail 退出 0，服务标识 2b7549b5c9804f3882c8a0abee1de60c。本批未部署。
- 只读检查原始 VM 的 /home/neople/game/log/siroco11 下 7 个文件，其中 history、debug、snap、money 为空。游戏 history 和频道旧日志目录没有历史会话。另一个汉化客户端的协议日志仅含启停记录，无法从这些位置还原成功选角数据。

### 金币竞价与一口价成交

- 当前 EXE 0x10DD1A0、0x10DD280 使用 CMD185 写价格、8 字节挂单号及 13 字节卖家名。NativeAuctionBidStore、NativeAuctionLetters、NativeAuctionPackets 和 ServerHost 依据台服回包及 AuctionDictionary::Bidding、makeSuccessfulBid，在同一事务内完成扣钱、竞价托管、被超价退款和普通一口价成交。买家获得物品，卖家获得扣除手续费的货款及押金。错误或重放不能重复发放。正常竞价与一口价使用相同入口。已加有买家到期的结算入口，尚待专项到期验证。
- NativeTownSlotWireSelfTest 由玩家实际挂单，首位买家价低被拒，再以 105 金币出价，同一人重复抬价被拒。第二位买家以 200 金币一口价成交。故障注入证明最终成交记录未写成时原出价有效且新买家未扣款，重试后买家得 2 件、卖家得 10190 金币、首位买家退回 105。重复成交包没有重复扣款。inventory-mail 退出 0，测试标识 27be30000294453082a64e125ccc2075。本批未部署。
- 限售窗口已接入真实挂单入口的隔离 PVF 换版测试，同一请求分别读取绑定的旧快照和新快照，新限制在起止秒之外解除。resource-checks 通过，标识 68d94471214045b784c98d823273c907。NativeAuctionStore 也按 85A 的 CheckTradeLimitItemCountToMove 检查普通堆叠物品已存属性字节的高三位。正常撤单保留次数，买家收取成交物品时扣一次。
- 定时成交已用玩家实际挂单和出价补测。卖家领取先前撤回的库存和售出所得，再挂出 3 个物品；有出价挂单在到期秒保持，超过一秒后给胜者寄送 3 件、卖家寄送 10100 金币。再次执行结算不再投递。原参考的 60 是一次个人查询的返回容量，核对 CharacterDictionary::AddAuctionId 后移除了先前多加的出价数量限制。最终 Release 零警告零错误，inventory-mail 通过，日志 _tmp/static-repair-20261119/selftest-services.log 第 55 行，标识 62824f59e5164816bd37eabe88b2ed58。尚待搜索、均价与部分购买的实际查询链，普通选角仍缺成功参考会话。

### 普通拍卖按物品检索与估价

- IDA 0x566797–0x566816 以 137 字节逐行消费公共搜索结果。NativeAuctionPriceStore、NativeAuctionPackets、ServerHost 依据 85A 的 182/186 dispatcher、移植版 Search、GetAuctionItemInfo、AveragePriceDictionary 实现普通物品按 ID、强化范围、分页和最低单价查询。成交事务记录普通物品均价并按台服 6 点发布。三档最低单价与数量取自当前挂单，未成交物品的均价为 -1。
- 实际两名玩家的隔离加密回环已通过挂单、公开搜索、分页、成交前估价、一口价、成交后均价与列表移除。服务标识 98ead3b386ce476499a845ee6abad871。上一批完整 wire 退出 0，标识 953c830e31e44ca790d8c239a79a6034。拍卖搜索当前覆盖普通主背包可上架的物品；分类目录、随机词条匹配、时装和部分购买尚有后续工作。未部署。

### 普通堆叠物品分件购买

- NativeAuctionBidStore、NativeAuctionLetters、NativeAuctionPackets、NativeAuctionStore、ServerHost 接入 CMD331。依据 85A Dispatcher_AuctionBuyItemApiece 和 commerce_inter_runtime、Windows 移植 BuyItemApiece、Purchase 及台服语言模板 6，核对独立单价、数量、已出价状态、可分件分类、邮寄、手续费和押金。在售余量、托管、剩余一口价、交易记录、买卖双方邮件及买家余额共同提交。
- NativeTownSlotWireSelfTest 对普通堆叠物品实际分两次购买，3 个单价 50 的物品先买 1 个，一次失败回滚后同包重试及重放。余量 2，总价 100。最后两个成交后才返还押金。两笔手续费分别为 2 与 5，买家实扣 150。Release 与 inventory-mail 通过，服务标识 a9c5d18a3b7446b2b18f2acf0df9526a，见 _tmp/static-repair-20261119/selftest-services.log 第 56 行。仅工作区验证。

### 拍卖分类检索与参考 VM 频道地址

- 只读提取 /home/neople/auction/df_auction_r 到 _tmp/lorien-20261121/vm-reference/df_auction_r.elf，SHA-256 b31eafd5068b450929133365f071fc2d0dedc7a8a5b80f9c81da44ce4008290c。IDA 从已有工作区别名 D:/DNF85A 打开它，实例 56b944d8e8d0。没有创建新的路径映射。0x807E6B0 构建的分类父子范围导出到 cfg/auction-category-ranges.json，实际物品归类、品级、等级仍取当前 PVF 的 etc/iteminfo.dat。
- NativeAuctionPackets、NativeAuctionCatalog、NativeAuctionPriceStore 与 ServerHost 处理 CMD187 的筛选，按原版通过 CMD186 返回。当前 EXE 0x10F1A00 发送筛选，调用方对默认 0–85 编为 0、0，表示不限制等级。参考 VM 0x8083471 与 0x808347C 拒绝显式等级高于 70；当前客户端及 Windows 移植的金币搜索支持 85，此处支持客户端显式筛选至 85。NativeTownSlotWireSelfTest 对实际挂单验证叶分类、品级排除与父分类，Release 和 inventory-mail 均通过，标识 0746e7469a714c8188c63fff6ef003ac。未部署。
- 修正旧的 VM 连通性判断。配套汉化客户端的 DNF.exe、DNFServer.dll、TenSLX.dll、TerSafe.dll 与本工作区对应客户端逐个 SHA-256 一致；其 DNFServer.ini 指向来宾 7101。VM 的 /home/neople/channel/cfg/channel.cfg 确认 TCP/UDP 均为 7101，siroco11.cfg 确认游戏 TCP 10011、UDP 11011。旧 QEMU 的 12701 误转发到 7001。新独立 qcow2 测试在同一证据目录，17101 转发 7101，17011 转发 10011。原版 CentOS 启动后，两端点分别返回连接重置、零字节，未得到频道握手。channel7101-check.json、serial-channel7101.log 和 channel7101-session.json 可复核。已向该隔离实例发 ACPI 关机，正式模拟端与原 VMDK 未变更。

### 决斗场按钮的频道请求

- 当前客户端在 0x710BCC、0x711323、0x129AB02 发送无正文的 CMD195。85A Dispatcher_PvPChannelInfo 在未选角时静默，佣兵派遣未结束返回 21，普通无学校角色返回成功、学校 0、0 条学校比赛记录。普通列表是一个请求应答，进入决斗房间另有流程。当前 12 职业均已在隔离加密会话收到前述普通应答。
- NativePvpChannelRules、NativePvfResources 读取当前 etc/pvpchannellist.etc 与 etc/mercenary.etc。LocalStore 从 member_login 和 charac_link_bonus 读取学校归属与派遣结束时间，NativeWorldSessions 按已选中账号计算学校频道成员，ServerHost 与 LobbyPackets 发送状态，并在 PvP 登录应答带上当前频道的强化修正位。希罗克原始 PVF 有 52–56 五条 PvP 配置，没有环境 9 的学校频道。
- Release 零警告零错误，resource-checks 的服务回环、城镇技能与换版 PVF 均退出 0，服务环境标识 afa130f5ba104e3695af90507ed34a15，资源测试标识 fe9cfc5ba95c4839ad0fb973296e681e。改版 PVF 将频道 52 的强化修正由 1 改为 0，旧快照保留 1。待验证学校活动和派遣拒绝的专门用例。决斗场 UI 尚未实机验收。本轮未部署、未修改正式角色。
- 补测使用一个确有学校编号的隔离账号。选角前 CMD195 静默，在原生 PVF 的佣兵起始等级，有效派遣返回 21，到期后重登得到学校 238 和 0 条学校频道。首次测试在生成一级角色文档之前提高了测试角色等级，触发存档校验，已修正夹具。Release、库存与服务专项全部通过，标识 80f2384402e140ed80c6356449907fa4，见 _tmp/static-repair-20261119/selftest-services.log 第 60 行。比赛活动下的非空学校频道列表和实机入口仍待验收。

### 入场角色数据的技能树索引

- WorldPackets 的普通外观和完整角色数据现使用存档 SkillTreeIndex。85A CUser::make_basic_info 的 mode 0、1 都发送 GetCurCharacSkillTreeIndex()。当前 EXE 0x7347B0 读取这一个字节，识别 0xff 对应第一棵树。此前直接把它写成 0，与已有 CMD28 对新角色发送 0xff 不一致。NativeSkillSelfTest 独立检查 -1、0、1 的这两处数据。选角前后均保留用户的技能操作设置。
- 未发现能判定二阶段男剑战斗中动作允许标志的历史观测。当前 EXE 对本地角色在 0x7347B0 读取角色详情时会跳过对其他角色的技能树激活逻辑。故此修改不能证明 Z 键或流心姿态已恢复。技能专项、基础完整回归和 wire 均通过，标识分别为 871f61b962784ecb851eb702d52eb3b0、2e17fbcfb9e14f1aa7b86ec4b35cc208 和 fcd5f696c8b142118e0878f9e7e6fe26。未部署。

### 原配参考端启动成功与首包比较

- 已解决虚拟机开服问题。_tmp/lorien-20261121/vm-reference/build-reference-autostart.py 在来宾 initramfs 副本后追加仅本次启动生效的 systemd 服务，在数据库与网络就绪后运行原配 /root/run。启动参数及复现所需 initrd、qcow2、二进制证据都保存在该目录；原 VMDK 只读。18:42 启动时 PID 10020。正常的 43 字节频道握手在 7101 收到 47 字节回复，游戏频道 10011 返回了 450 字节首包。此前使用空正文的 11 字节探测不满足 CsConnect，不用于判断正常频道握手。
- 原虚拟机实际发布 siroco 两个频道，其中频道 11 最大人数 1000，Windows 实例发布了当前 PVF 的 36 个频道。见 channel-registry-comparison.json。两端游戏首包的组/频道/模式与协议结束编号一致。VM 游戏首包包含三个 STUN 地址及端口 2311、2312，本地实例地址数和端口都是 0。见 verified-hello-comparison.json、vm-game-hello.bin、windows-game-hello.bin。尚未用登录器取得一份成功选角的参考会话。原配开服说明已不再是阻塞项。

### 本机 UDP 地址登记和最新实测

- NativeStunService、NativeChannelSchedule、Program、ServerHost、LobbyPackets 和 cfg/siroco.cfg 实现本地回环的三个 UDP 服务。按参考端向游戏首包公布三个地址和前两个端口。对照移植版 stun.cpp 的类型 1、5 和独立 MTU 服务，隔离回归检查原端口与备用端口、对端实际地址和端口以及 MTU 长度。resource-checks 通过，标识 8d33e77f6bc14f868b46596cbde4533b。后续仅重排自测为两个辅助函数，需再构建验证。
- 19:29 使用隔离库、独立回环地址和绑定成功的三个 UDP 端口启动。游戏发出 11、9、1 并收齐频道目录后主动结束目录连接。窗口保持黑屏，未向游戏频道发起 TCP 连接，因此本次根本未消费新增 STUN 游戏首包，不能判定对选角有无影响。服务日志、客户端协议日志在 _tmp/lorien-20261121/roster-ui-isolated/stun-live.log、stun-client-protocol.log。已关闭隔离客户端，确认配置 SHA-256 与备份一致。参考服务已经证明可以用原配脚本在临时启动服务下成功开服；正式 Windows 运行实例仍为 PID 10352。
- 最终重排后的 Release、服务、城镇技能及 PVF 热更新测试均通过，资源标识 8fe4d5cdf17445399dd330b242e132c8。最新隔离 UI 会话仍停留在频道前的黑屏，正式客户端配置已与备份逐字节核对。

### 希罗克频道目录和启用 STUN 后的实机结果

- 从正式 Windows 服务只读请求频道脚本，实际导出 1 个 [server] 开始标签、3 个 [/server] 结束标签，前两个结束标签分别残留自被过滤的大区。ChannelScript.cs 修正完整段落过滤，NativeChannelReadinessSelfTest 独立检查正式 PVF 导出后标签配对和大区号。Release、服务、城镇技能与资源回归全部通过，资源标识 7f08f569907b4a9e8a294c1f9da6df63。原始读取证据在 _tmp/lorien-20261121/windows-channel-script.txt。
- 20:36 使用隔离服务和 4 角色存档复测。初始黑屏按 Escape 后正常显示频道，选择希罗克 11 并点击游戏开始。隔离端点 127.0.0.2:30011 发出含有效 STUN 的 432 字节游戏首包，成功登录；随后服务器发送 4 角色、正文 261 字节，客户端记录 95/95 字节。UDP 登记成功。选角页仍为空，实际没有进入城镇。相关日志在 _tmp/lorien-20261121/roster-ui-isolated/discovery-live.log 和 discovery-client-protocol.log。正式 Windows 服务 PID 10352 使用之前部署，客户端和本轮隔离实例均已退出，INI 恢复哈希与备份一致。

### 参考端首次成功选角、进城与 Windows 频道状态

- 许可以本地单机账号自主登录、建测试角色和操作窗口已记录在 AGENTS.md。配套登录器连接隔离参考服，使用原来的本地测试账号，游戏频道端点仅做回环地址转换。参考 VM 的游戏通信通过 127.0.0.2:10011 进入原进程。账号首次选角页为空，创建 1 级鬼剑士「人8」后，角色立即显示在首槽，客户端弹出「新建角色成功」。点游戏开始成功进入艾尔文防线，屏幕提示点击赛丽亚完成任务。该测试角色只存在于参考 VM 的 qcow2 写入层。配套汉化客户端的 PVF 和目标台服客户端有差异，此次首登进城不能作为目标教程应当跳过的依据。
- 已存同次 successful-world-connection.log 和 successful-world-protocol.log，位于 _tmp/lorien-20261121/vm-reference。成功样本记录了配套登录器的 CMD1、频道 11、CMD8、CMD5、随后 CMD4 与世界加载完成 NOTI124。官方参考端已能自主复测，Windows 模拟端空选角仍待解决。
- 直接探测原 VM 的 7101，首次提交未知目录握手得到状态 0，再次提交有效握手得到状态 1 和全零密钥字段，新建连接也得到状态 1。ChannelWire 和 ServerHost 按 85A ChannelService 复用服务级目录密钥，并按本地服务日期轮换。NativeChannelReadinessSelfTest 经过真实 TCP 验证跨连接和截断拒绝。resource-checks 退出 0，标识 3e48111f85fa4e62b946394b17d900ca。
- VM 的 max_user_num 在 siroco11.cfg 为 1000、siroco56.cfg 与 zombie1.cfg 为 100，见 channel-limits.json；CmmChannelProxy::SendChannelInfo 按频道取上限和已进世界的在线人数。NativeChannelCapacity、NativeWorldSessions、ServerHost 及 cfg 修正之前所有频道一律公布 100 人、在线恒零。缺少独立参考配置的频道沿用本地通用 cfg 的 100，可通过数据目录 cfg/siroco频道号.cfg 覆盖。隔离测试独立解读目录，验证默认 1000、覆盖为 237、未选角人数 0、选角后 1、退出后 0。Release 零警告零错误，resource-checks 退出 0，资源标识 7d6cba56386f43a3b5908f50e41093ae。上述改动在工作区，正式模拟端仍用之前部署。
 - 参考端初始任务实机复核：在赛丽亚房间直接点击 NPC 本人后，实际弹出「与赛丽亚的初次见面」对白，F2 进行任务列表同时标记「已完成」，右侧追踪栏也标记「任务完成」。这是已接任务的完成触发，奖励交付另计。留存同次协议日志 _tmp/lorien-20261121/vm-reference/seria-click-protocol.log。
- 同次成功参考会话在登录应答前连续收到两次 NOTI183；85A 的 login_dispatcher.cpp 分别发布金币与点券拍卖状态。ServerHost 现公布本机金币拍卖在线、点券拍卖离线，随后才返回登录成功。NativeChannelReadinessSelfTest 从真实 TCP 收包检查两条状态的内容与顺序。Release 零警告零错误，resource-checks 的服务、技能、PVF 换版与频道专项通过，标识 9066987778c746d79bdce786d992c273。会话对照保存在 _tmp/lorien-20261121/vm-reference/selection-sequence-comparison.json。本项尚未部署或实机验证 Windows 空选角。配套游戏、隔离目录转发和本批 VM 已结束；临时角色保存在 channel7101.qcow2 供下次直接选角。

### 账号公告标志与登录顺序

- 参考端 successful-world-protocol.log 在两个拍卖服务状态与 CMD1 成功应答之间记录 NOTI416。原生 inter_login_info.cpp、cuser_inform_notice_runtime.cpp 与 inform_notice_dispatcher.cpp 确认其数据来自 login_common 的 16 字节账号标志，按标志编号升序发送。独立的角色提示使用另一个通知。
- LocalStore、NativeInformNoticeStore 和 ServerHost 已接通登录读取、角色已选中时的 CMD475、重复标记及重新登录。每次写入在即时 SQLite 写事务内读取最新标志并设置一位，旧账号无记录时保持空列表。NativeChannelReadinessSelfTest 在真实加密连接确认空列表、0/8/127 的跨字节设置、重复发送 127、重登顺序及另一账号隔离。
- verify.ps1 -Stage resource-checks 退出 0，Release 零警告零错误，服务、城镇技能与 PVF 资源专项通过，资源测试标识 b345dc776ef24c51a1b5f1854bf9a26e。尚未部署；本次 Windows 选角实机复核待进行。
- 11 月 22 日 00:03 完成隔离实机复核。希罗克频道 11 中，两条拍卖状态显示在系统聊天栏，客户端收到 23/23 字节 NOTI416、95/95 字节角色列表，服务端统计 4 名角色并接受 UDP 登记。实际选角页仍空白，无法选角。已关闭本轮测试客户端并恢复原 INI（哈希与备份一致）。两端日志位于 _tmp/lorien-20261121/roster-ui-isolated/notice-live.log 和 notice-client-protocol.log。本批没有部署到正式服务。
- 11 月 22 日 00:15 用配套客户端重登参考端，未新建角色。首个槽位显示已保存的 1 级鬼剑士「人8」，00:24 选角进入赛丽亚房间，收到 NOTI124。返回角色样本见 returning-roster-protocol.log、returning-world-protocol.log、returning-world-protocol-summary.json。CMD8 后，参考端在选角之前有 NOTI714（98 字节）；该观测日志未标出独立的 NOTI2。Windows 四角色样本有独立 NOTI2。抓到的帧头不足以认定 NOTI714 的内部内容。
- 本次参考实机成功交付「与赛丽亚的初次见面」，屏幕显示任务完成和实得 156 经验。随即自动出现后续「铁匠林纳斯」委托，完成对白后点「接受」，右侧显示「请与林纳斯对话」。参考客户端已将任务接取保存到隔离盘；化服资源的额外奖励未迁入目标 PVF。日志 returning-quest-protocol.log。
- 参考端重选已有角色时还在 CMD4 后、NOTI124 前收到角色提示 NOTI440。现已接入该通知及 CMD501 的持久确认。依据 Inter_LoadEtc、CCharacInformNotice、Dispatcher_InformNotice_2nd::send，两种提示均通过 CMD475 回执确认，角色提示以角色 ID 归属并校验账号。隔离 TCP 覆盖不同的账号与角色标志、重新选角及回执编号，resource-checks 退出 0，标识 1f6d325a714f4641a578967b457f6ba8。未部署。
- 公告通知增加角色作用域并保持 Cmd475 确认兼容后，重新运行完整 encrypted wire 回归，所有用例退出 0。测试标识 d732264a013845bfbf963b8dcf4dd269。测试后未动正式运行目录或服务。
- 进一步只替换隔离配套客户端的 Script.pvf 为目标正式 PVF（SHA-256 B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38），其余配套登录器、EXE、原生游戏服务与同一角色维持一致。2026-11-22 02:00 希罗克 11 展示「新手区 A」及已有 1 级鬼剑士「人8」；02:01 正常选角进入赛丽亚房间，NPC、人物模型及「林纳斯大叔」追踪都可见，收到 NOTI124。日志 target-pvf-world-protocol.log 和 target-pvf-world-connection.log。此结果排除目标 PVF 本身必然造成空列表。未交付林纳斯任务，不能据此认定后续 102 已恢复。隔离客户端 PVF 已恢复为原参考哈希 A9BFCD664DCAE61862112483C3048E2F5FAC34AA027924904D3877DA1F44D71D，参考 VM 正常关机，运行锁已释放。
- QuestComparison.cs 从两份实际 PVF 读取并比对任务 101、102、103 的常规约束、奖励字段及第一章节的任务引用。已比较的值一致；1016 与 4634 的参考服奖励确实不同。目标 102 由 NPC 1 发布、前置 101、要求通关条件，任务 101 要求与 NPC 1 对话。证据在 _tmp/lorien-20261121/vm-reference/quest-resource-comparison.log。
- 02:35 起继续隔离回归。按 85A 的 character_manage_script.cpp、CUser::CalcurateManagePoint/SetManagePoint/GetLevel 及 character_manage_script.etc 实现冒险团点数累计、封顶、等级阈值和通关经验加成。NativePvfResources 每个已验证 PVF generation 独立加载 etc/linksystem/charactermanage.etc；LocalStore 从当前账号活动角色等级计算，不写死等级或缓存旧版本。选角 mode 2、角色 USERINFO 末尾等级和 CMD439 均使用同一账号计算结果；单人结算仅当角色等级低于账号最高等级时应用 PVF 对应冒险团经验率。离线夹具替换等级点数和浮点编码的 PVF token，验证旧/新快照隔离、等级门槛、最高等级封顶和低于/等于最高等级的加成边界。
- 进一步按 85A CQuestShop::makePacket_BuyingStatusList 核实角色 USERINFO mode 1/3 的任务商店状态列表位于冒险团等级之前。当前角色存档没有任务商店已购状态入口，因此发送原生空列表计数，再发送逐角色保存的时装可见开关和当前账号等级。隔离网络回归实际检查 50 级角色尾部字段，避免把保存的可见开关当作任务商店计数。
- resource-checks 构建与服务、城镇技能、PVF runtime 三个隔离套件退出 0；Release 0 警告、0 错误。服务套件的加密网络检查验证 50 级角色在选角列表、进城 USERINFO 和 CMD439 中一致报告冒险团 1 级、1375 点，并验证任务商店空状态和外观字段顺序。日志 _tmp/static-repair-20261119/build.log、selftest-services.log、selftest-town-skills.log、selftest-pvf-runtime.log。未部署，未修改正式存档。
- 选角空白继续保留为未解决项。IDA 0x737640 的 mode 2 reader 先读角色槽位容量、槽位效果、冒险团等级、u32 冒险团点数和 u16 角色数，再依数量循环读角色条目；角色详情字段位不能替代获取容器就绪的实证。曾收齐 95 字节 mode 2 响应但界面未显示角色，现有本机参考会话没有保存成功服务端的 mode 2 原始帧。暂不改协议封装或增加客户端不识别的通知。参考 VM 为完成任务 101 交付仍可重启，客户端登录 UI 尚未执行。
- 05:12 完成最终 Release 资源回归和 12 职业 wire 回归，均通过，构建 0 警告、0 错误。详情尾部保留原生一字节任务商店购买状态数量；无已存购买项时发 0，随后按账号保存选项发转职时装可见位和冒险团等级。资源套件、服务套件、城镇技能、完整 wire 日志分别为 _tmp/static-repair-20261119/selftest-pvf-runtime.log、selftest-services.log、selftest-town-skills.log、_tmp/lorien-20261121/events-wire.log。改动只在工作区，未部署。
- 本轮以 `_tmp/lorien-20261121/vm-reference/linus-followup-20261122.qcow2` 在已保存的 channel7101 角色快照上做只读游戏验证。此盘独立基于 channel7101 QCOW2 创建，原始 `channel7101.qcow2` SHA-256 `B1692CE653354A0D90BE1993E7F47BC0B5F65B218974781208BF229AF89079C4`，测试 overlay SHA-256 `C4F46ED05708367F21180D573D9BA1F4A3A618F5B419AB037BE724482FAB4E51`；测试盘 qemu-img 报告 `corrupt=false`，原始快照未变。通过仅绑定 `127.0.0.2` 的 7101、10011、3306 转发、原配 DOFLogin 和存档测试账号，成功进入普通频道，看到原有鬼剑士并进入艾尔文防线。F2 显示当前任务为「铁匠林纳斯」，任务说明为前往艾尔文防线拜访林纳斯。该次没有触发任务交付，未观察 102 的出现或接取。尝试多个方向键与鼠标移动未能离开赛丽亚房间，没有对新角色使用任务入口或修改任务状态；因此这次没有生成交付后的新状态作比较。VM 已 ACPI 关机，客户端及目录代理均已退出，`_tmp/.running` 已释放。复现材料为 linus-check.py、linus-followup-session.json、serial-linus-followup.log、linus-directory.out 和 linus-followup-stop-report.json。该结果只确认已有角色的任务与描述在配套客户端/PVF/参考服上显示，不证明目标 102 的模拟端 UI 流程或房门传送已修复。


### 11 月 22 日　批量寄送普通主背包物品

- 85A 的 packet_dispatcher.cpp 注册 CMD312。Dispatcher_MultiMailBoxSend 读取收件人、金币、最多十条 11 字节物品记录和一次正文。DB_Multi_MailBox_Req_Send 调用 InsertLetter 一次，Inter_MultiMailBoxReqSend 将同一 letter_id 交给各包裹，金币只属首包。内存字段 multi_mail_text_length 在数据库函数中实际作为信件编号的输出引用。单凭回调循环会误判为每件物品各写一封信，已排除此解释。邮资取 85A 的 ReqDBSendNewMail，物品属性和收件人等级金币上限取当前 PVF。
- NativeMailPackets.cs、NativeMailStore.cs、LocalStore.cs 和 ServerHost.cs 接通 CMD312，给包裹分配独立领取编号并关联同一信件。分页按信件分组，旧邮件沿用自己的编号。整次请求的摘要绑定寄件人和回执，重复同一网络帧复用已保存的结果。通用词表 slang_list 用于信文过滤，角色命名专用表仅用于角色名。
- NativeTownSlotWireSelfTest.cs 用两个独立加密会话分别寄信、打开邮箱。全部 12 职业均核对寄件库存、金币与邮资、重放，以及收件通知中两件附件、同一信件编号和唯一正文。Release 零警告零错误。verify.ps1 -Stage resource-checks 退出 0，服务套件标识 8f81856b49d548639d7f15acb2357aa0，PVF 套件标识 8f433f2f36454f3c9968edd9cac41244。日志位于 _tmp/static-repair-20261119。尚未部署，未动实机存档。
- 原参考服的 101 提交后调用 get_quest_info 发送 NOTI21，与当前模拟端的正常路径一致。任务 102 的客户端显示、普通启动空选角仍待实机定位。批量邮件目前只覆盖普通背包。时装、宠物、交易保护与专用物品锁等入口仍需单独核对。协议回环不能证明当前客户端的批量按钮会发送同一请求。

### 参考服实机交付林纳斯并接取后续任务

- 使用保存的鬼剑士「人8」和原配参考 VM。隔离客户端采用目标台服 PVF，仅将 map/elvengard/(r)gate.map 与 (f)gate.map 的首条 [town movable area] 起点 Y 从 324 移至 252，以便鼠标走入。生成器对比整个资源目录，确认其余条目一致。任务与 NPC 资源均为目标版本。此为实机夹具，不能据此要求生产资源改门。
- 09:00:01 客户端发送 CMD36 后收到 NOTI23、24，画面进入艾尔文防线。直接点击林纳斯，F2 标出「林納斯大叔」已完成。推进对白后，奖励窗口显示 10 金币、15 Exp，系统消息确认经验到账。确认后客户端自动打开 F1，选中「冒險開始」并启动该任务对白。点击接受后，右侧任务追踪变为「冒險開始」，洛兰入口出现指引。同一会话于 09:15:21 发出 CMD31。已保存 _tmp/lorien-20261121/vm-reference/linus-101-to-102-protocol.log。
- 交付时参考端可直接观察到 NOTI348 及三条 NOTI714 外层记录，无法从这些帧头确认内部编号。Windows 模拟端旧存档的加密回环在 _tmp/quest-101-20261120/deployed-wire.log，两个角色都收到含 102 的候选列表。模拟端尚缺用同一账号条件实机显示并接取 102 的验证。原始门区也仍待验证。测试角色进度写入独立差异盘，参考 VM 已正常关机，隔离客户端原配 PVF 已恢复，SHA-256 A9BFCD664DCAE61862112483C3048E2F5FAC34AA027924904D3877DA1F44D71D。

### 副职业任务、奖励比例和每日刷新

- NativeQuestCatalog 和 NativeInitialQuestCatalog 读取当前 PVF 的 [expertjob level] 两列。Quest::check_possible 与 stSelectQuestParam 显示，该条件取角色当前副职业类型及对应等级。复用 NativeExpertJobCatalog.Level 计算等级。目标 PVF 有十条此类任务，原来全部以缺少外部条件为由判为不可接。换版回归用任务 173 和炼金术师，改变经验表后，同一角色的任务发布和接取资格同步变化，其他副职业会被拒绝。
- NativeQuestRewardRules、NativeQuestStore 与 WorldPackets 采用角色已有的 HelpControlRatio。85A 的 quest_basic_reward 按万分之一单位取整、最高 100，在严格超过 questparameter.etc 的 [bal kun penalty] 后调整经验和金币。原始门槛为 5，换版测试改为 20，对照等值、越界、取整和封顶。原生仅发正数任务点/碎片，负的配置值不会倒扣角色已有点数。
- NativeTownStore、TutorialProgress、WorldState 和 ServerHost 沿已保存的疲劳日边界重置普通每日任务完成标志。对应 85A 的 Inter_LoadEtc::SetFatigue、GameWorld::AddDailyItem 和 CUser::ResetDailyQuest。选角及在线跨日均走此逻辑，在线刷新一次 NOTI21。已有存档第一次记录日期时不清除完成标志。每日训练任务的随机候选另由 trainingquest.lst 管理，尚未接入。
- NativePvfRuntimeSelfTest、NativeTownSlotWireSelfTest 保留换版和跨日用例。12 职业 CMD312 已增加两件附件分开领取、逐件重领拒绝与余额校验。Release、resource-checks 及 regression 全部通过。最后一轮综合回归的基础套件标识 c7b3bfe3470a40649c2099497942732c，任务套件标识 01e8f9d0236a46499636c6809d1a76ce。日志见 _tmp/static-repair-20261119/selftest*.log。以上均为工作区改动，正式服务未部署。

### 普通商城赠礼与收件人查询

- NativeCeraStore、NativeMailStore、ServerHost 接通普通商城物品赠礼。商品价格和赠送资格来自当前 PVF，商城邮件正文读取 n_string.lst 索引 4 的 game_server_msg_02。85A 原生 CashShopModeItem、_processItemGift、ReqDBSendNewMailCashShop 与 DB_UpdateGiftCount 分别负责创建、投递不限期附件并更新收件账号次数。Windows 在一次 SQLite 事务中保存扣款、收件邮件、赠礼计数与购物回执。收件人告警只在新投递后发送。特殊功能商品、复活币及专属时装和宠物的赠礼仍有独立处理路径。
- 目标 EXE 在 0x1174382 所在函数写 CMD136，0x561E64 注册应答到 0x560750，依次读取名字、等级、职业、转职、性别和接收次数。邮箱使用 CMD321，少最后一个字节。普通邮件、批量邮件与商城赠礼依照 85A 的数据库和游戏回调校验收件人，区分不存在、已删除、GM 和收件人屏蔽的寄件角色。已有屏蔽关系可读，社交界面的新增与移除命令另待核验。
- NativeCeraSelfTest、NativeTownSlotWireSelfTest 覆盖 12 职业的赠礼、独立收件人领取、重复购买回执、CMD136 查询及加密购物指令。普通金币计价商品的扣款、GM/已删除/被屏蔽的拒绝已验证。verify.ps1 -Stage inventory-mail 与 -Stage wire 均退出 0。服务套件 f9d99bb9f17344fba6491c952eb7c098，完整 wire b265308232a743adb734ae612dce34da。日志 _tmp/static-repair-20261119/selftest-services.log、selftest-inventory.log 和 _tmp/lorien-20261121/events-wire.log。未部署。

### 选角与城镇装备强化外观

- 当前 EXE 的 0x733E90 把紧凑装备的强化字节右移一位作为等级，并以最低位读取增幅标志。85A 的 inventory_equip_list.cpp 在普通频道写入实例强化值，在 game_world_runtime.cpp 定义的综合决斗环境中按当前 PVF 的强化修正决定是否隐藏武器及 13–22 槽的强化。详情保留高三位再封装次数。已排除将全部决斗频道都套用此规则的做法。
- LocalStore 从现有世界文档读取装备实例，尚无世界文档时读取建角时写入的物品行。InventoryPackets、LobbyPackets、WorldPackets、NativePvpChannelRules、ServerHost 把实际强化用于选角、进城、换装、进入副本选择和回城的外观通知，保留 22 字节紧凑记录。当前没有可持久化的增幅字段，冠军挑战临时武器投影仍缺运行时归属。
- NativeInventorySelfTest 用带五次再封装的 +13 武器脱下、重新穿戴并重读存档，独立检查三种 USERINFO 的字段。已验证首次选角只有建角物品行时的外观。NativePvfRuntimeSelfTest 加入决斗规则换版及非综合决斗频道对照。verify.ps1 -Stage inventory-mail 退出 0，Release 零警告零错误，服务套件 eb7b9f6096584299bfdcb33925c6fcd8。日志位于 _tmp/static-repair-20261119。综合回归运行中。
- 普通启动空列表仍待定位。IDA 确认 0x737240 在读完尾部后调用 0x1390290，后者将角色加入列表并更新页面。0x736860 也独立读一字节，尾部三字节与现有写入数量相符。参考会话外层 NOTI714 尚无内层编号证据。本批未部署，仅操作隔离存档。
- 本机测试登录器可自行使用测试账号注册及登录，常规决定自行处理。确需本人介入的事项先留待办，继续其余修复。

### 普通启动空选角复现与主动查询角色

- 上批完整 regression 返回 0，涵盖 PVF 更新、基础协议、任务、城镇、城镇网络与物品，基础套件 6cf8009b6e37423f955161b1f1be0c50。
- 19:24 原目标客户端、目标 PVF 与本地测试账号连接隔离实例，在希罗克 11 频道直接观察到角色槽为空。服务端返回四条角色、261 字节正文，客户端 19:24:56 收齐 95/95 字节。19:25:05 UDP 登记成功，直到本轮关闭均无 CMD4。两条拍卖状态也实际出现在聊天窗口。实机未进入城镇，任务 102 的 Windows 界面验收仍挂起。日志 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261122-192145。隔离脚本 check-appearance.ps1 已退出，目标客户端原始 INI 已恢复，正式服务 PID 10352 未重启，测试使用已有隔离库。较早 14:55 用配套客户端目录替换目标 PVF 的尝试只到目录查询，原配 PVF 已按哈希恢复。
- 另存有 Windows 成功选角的既有对照。_tmp/quest-101-20261120/pre-entry-deploy-20261120-140128/server.log 的 13:10:58 会话进入 17 频道，发 2 角色列表后收到 CMD4，13:29:03 也有 3 角色成功选角。普通 NOTI2 外层确实曾随同可用的 Windows 会话出现。日志没有记载这些客户端的实际启动组件；单凭包头不能把差异归因给某项组件或频道。
- world_user_info_runtime.cpp 证实 CMD8 有获取目标角色外观和详情的入口，目标 UID 为 65535 时忽略，mode 2 取本账号角色列表。ServerHost 已接上已选角色查询自己的 mode 0/1。NativeChannelReadinessSelfTest 在加密会话取得真实选角 UID，对照入场与主动刷新的内容。resource-checks 退出 0，PVF 套件 e3999607a8f94ab8888f7c1a8d33b61c。其他在线角色、称号簿及 mode 3 查询仍有缺口。
- 85A 的 game_world_runtime.cpp、cuser_basic_info_runtime.cpp 与 data_manager_full.cpp 确认，环境 14–16 在外观显示原版修正等级 70，自身详情经验来自 character/exptable.tbl[68]。NativePvpChannelRules 按各自 PVF 快照读取该值。WorldPackets 和 ServerHost 用同一频道规则发送入场、回城、换装及主动查询，无需改动角色持久进度。NativeInventorySelfTest 核对两种通知的实际字节，NativePvfRuntimeSelfTest 用隔离 PVF 将该等级阈值加 1，验证新旧快照与普通频道。最后一组针对该修改的回归运行中。
- 决斗频道等级与经验的 inventory-mail、resource-checks 和完整 foundation 已通过，Release 零警告零错误。PVF 换版套件 758e5e2637ac4b20990d51dd19b14607，服务套件 ab5d663aa9774d8cbb8f64a40fd1ab45，foundation `5c6a944061354851a3096224c38531b3`。
- 继续接通已选角色之间 CMD8 mode 0/1。NativeWorldSessions 查找同一大区、频道内实际在线的世界 UID，由目标会话读取角色状态并生成通知。请求和返回各绑定一次选角身份，重选或离线后不向新角色发送旧数据。ServerHost、NativeDungeonPublication、NativeNetworkRecoverySelfTest 已更新。两账号加密测试分别请求对方的两种资料，与目标账号入场包逐字节比对。mode 3 的其他玩家专用详情还包含称号簿、决斗记录、创建日期及公会字段，参考 world_user_info_runtime.cpp、ctitle_book_runtime.cpp、common_time_game_option_abi.cpp。`git diff --check` 未发现空白错误。以上仍只在工作区，未部署，也未触碰正式存档或正式服务。

### 11 月 22 日　三角色存档对照与角色外观恢复

- 在最新构建上，用 11 月 20 日曾成功选角的账号三角色备份单独复制建库，使用目标客户端、原目标 PVF、希罗克 11 频道和既有本机账号。20:05:27 模拟端发送 3 条记录、197 字节正文，客户端完整收到 87/87 字节的 NOTI2，选角画面仍为空，UDP 登记成功。第四名角色的存在可以从必要条件中排除。该会话不足以确认 EXE 是否执行 mode 2 reader。日志在 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261122-200329，实机没有进入城镇。首轮测试夹具缺少 cfg/siroco.cfg，补齐原隔离配置后取得上述结果。两轮均恢复原 INI，未部署或改动正式存档。
- 参考 VM 的林纳斯成功会话在 NOTI124 之后依次出现 348、446、356。85A 的 Inter_LoadEtc、CUser::send_charac_visible_data 与 CUserCharacInfo::SetCharacInfo 确认，这里分别同步 QP、转职外观显示、带世界 UID 的角色可见位。客户端 0x5923C0 对 446 只读一个字节。在数据库枚举中的旧名字容易与任务碎片混淆。WorldState.cs 在选角事务内读取当前角色的外观选项，ServerHost.cs 统一入场和 CMD197 的通知，WorldPackets.cs 移出原先过早发送的 QP。相同账号切换角色时，入场最小资料、详情、城镇成员列表和入场完成后的刷新均依据本角色选项。
- NativeCharacterOptionWireSelfTest.cs 用同一账号下两名显示选项相反的角色，对全部 12 职业反复重选并验证消息顺序、世界 UID 和两种可见位。NativeProtocolSelfTest.cs 核对当前角色的选项，还覆盖保存失败回滚。Release 零警告零错误，verify.ps1 -Stage wire 返回 0，标识 2329da24fa7242a6811ceadba7e8cb9b。日志 _tmp/lorien-20261121/events-wire.log。选角空列表及 Windows 上领取任务 102 的实机验收继续保留。

### 11 月 22 日　职业成长条件、持有物品任务与选角对照

- 三角色备份在希罗克 11 和 17 频道均为空槽，客户端都收到完整 87 字节角色列表。四角色副本在 11 频道同样为空，收齐 95 字节。三份隔离日志分别在 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261122-200329、appearance-20261122-203005、appearance-20261122-210403。各次均未发 CMD4。348、446、356 位于 CMD4 之后，只验证入场阶段的角色外观。当前证据不能把空列表归因于 NOTI714。参考 VM 安全模块导出了 GetAntiBotInterfaceAll，原件副本与离线 IDA 库在 _tmp/antibot-static-20261122/home/neople/game，临时 ASCII 路径已清理，未改客户端安全处理。
- VM 0x85B3740 和 0x85B3680 与 85A 的 Quest::check_possible / checkMatchedGrowType 一致。NativeQuestCatalog.cs 按职业及 job change quest 模式判定发布、接取资格，保留重复的 target character 区块及脚本单列指定的职业。NativeQuestSelfTest.cs 对全部 12 职业核对普通模式、模式 1、10 和职业不符的 20。NativePvfRuntimeSelfTest.cs 以任务 7744 验证换版后同一任务保留原剑士及新增的枪手、格斗家目标。角色详情的旧服务测试把账号默认外观当作新角色的实存外观，已更正 NativeTownSlotWireSelfTest.cs 的断言并重跑通过。
- 任务 4805 的 [get item check index]，subtype -1 由服务端背包快栏、所属分页及 27 个装备槽判定。NativeQuestStore.cs、NativeQuestCatalog.cs 和 QuestPackets.cs 已接上类型 18 的进度与领奖。任何一个候选缺少有效定义均拒绝进度。完成条件后按已存触发计数领奖，保留资格物品。隔离任务套件 884c6fa91be04aff9bfdec85fff4cea6 验证未持有时拒绝、装备后完成、保留武器和奖励包类型。换版测试更改同一任务的首个候选 ID。日志 _tmp/static-repair-20261119/selftest-quest.log 与 selftest-pvf-runtime.log。
- 每日训练任务补充实证。85A VM 中的重选入口是 0x831F0D0。0x81CD600 在等级循环中向同一个集合插入绝对等级，0x831F0D0 却按每级 24 字节读取各集合。70 版 Windows 参考的 getApplyLevel.inc 按等级分别插入相对偏移。对当前目标 trainingquest.lst 的全部 366 个日期行独立计算，模拟一次从源文件初值重选时，85A 的一级原始集合中有 52–55 个已定义的训练任务，合法候选最低要求 58 级。二至七十级读取的集合为空。搜索原盘及参考服最近测试差异盘的 siroco11 游戏日志，未找到 TRAINING_QUEST 行。并无证据证明 85A 开服即重选，已知直接调用来自 GM resetdaily，70 版的重置计时器也会重选。生产训练任务尚未接入，此处保留版本差异和调度缺口。
- 本批未部署，正式角色库未用于写入。角色外观变更后的独立完整 wire 通过，标识 2329da24fa7242a6811ceadba7e8cb9b。职业条件的基础套件 da920b7abf6a4e3f8682b9c920bc2b56，PVF 套件 77282bbe3ae348759e5636deeea37d2c，服务套件 dff4f73f6ee74f8c93c1a2d524f7beef。类型 18 的最后综合回归见下条检查点。
- 类型 18 最终验证：Release 零警告零错误，inventory-mail、resource-checks 与 regression 均退出 0。完整基础套件 21a48e65d9fd41d59cbd44c517d7bc74，独立任务套件 a8a6849f6d73430abab721cd70a0e1c5，PVF 换版套件 2bd362aca3bd47b699c3be5f43a3d9ae。角色 4805 候选由单任务定义读取。已知下一项商城复活币赠礼需要独立付费币余额：85A 的 _processCoinGift 写附件种类 2，_DoGetPackageCoin 领取入 GetPayCoin 对应余额，之后通知背包 0 空间的 1 号槽；另有普通币与活动币。现有本地档只有合计 Coins，须先核对旧存档来源和消费顺序，再接购买、赠送和领取。

### 11 月 22 日　商城复活币赠送与邮件领取

- 85A CCeraShop::_processCoin、_processCoinGift 和商城活动奖励将本次发放记入付费复活币。赠礼邮件的物品编号是 1，数量写入 add_info，avatar_select 为 2。CMailBoxHelper::_DoGetPackageCoin 按领取前的余额比较 100000，成功后通知普通背包第 1 槽。
- WorldState.cs 保留旧档已有的 Coins 合计，仅为新增的付费币维护 PaidCoins 小计。NativeCeraStore.cs 对当前 PVF 允许赠送的复活币商品，在原购物事务中扣款和写信。NativeMailStore.cs 在同一领取事务中增加余额并核销附件。NativeCeraSelfTest.cs 对所有 12 职业核对寄件人已满额时赠礼、PVF 数量、付费币种类、重复结账、收件超限拒绝并保留邮件、等值边界领取及重领拒绝。verify.ps1 -Stage inventory-mail 退出 0。Release 零警告零错误，服务套件 f2057e3a9ee04078b7671e05ac5764fe。商城测试尚未覆盖该商品的实际客户端界面。未部署。
- 复活币专项后的完整 regression 返回 0。foundation aefae8a489bd46efa943bbc8c06918cd，任务 6dc33eaf3255440da69d6b04c72ef96c，PVF 5bb4b872758e49308d37bbc091261061。
- 同一三角色历史存档的逐字节对照已完成。旧构建 SHA256 28A25F9A6C0CC744673A6B5699C639D23F56EC66076F4295C82B02F2215960D4 和当前构建分别打开独立副本。两份 mode 2 正文都为 197 字节，只在 59、122、184 三处不同，各角色可见位由 0 变为 1。槽位、名字、职业、等级、装备数量与物品 ID 逐字节一致。证据为 _tmp/lorien-20261121/roster-ui-isolated/body-compare-20261122-221704/comparison.txt，测试程序为同目录上级 CompareRoster.cs。该对照针对序列化器的业务正文，未捕获旧成功会话客户端的内部分发记录。
- 22:28 用 11 月 20 日的历史 DLL 和同份三角色存档副本复测，普通启动仍为空槽。频道发现由当前版本单独提供，目标游戏连接在 127.0.0.2:30011 由历史 DLL 的 ServeGame 接收，未进入正式实例。旧版发布 3 名角色，客户端收到 87/87 字节，未发 CMD4。现象可在历史游戏服务端重现，回退可见位或整份游戏服务 DLL 均不足以恢复。隔离目录 appearance-20261122-222632，server.log、discovery.log 和客户端日志齐全。初次夹具误用了旧 DLL 不具备的 Run 重载，此次已改用真实 ServeGame 入口。INI 与备份 SHA-256 一致，测试进程已退出，运行锁释放。

### 11 月 22 日　账号屏蔽名单与游戏内收件校验

- IDA 对目标 EXE 的 CMD118、119、120 注册点 0x57ECE0、0x57ECF0、0x57ED00 分别定位到添加、删除和列表 reader。列表逐项读名字、年、月、日。85A RegisterToBlackList、DeleteToBlackList、RequestBlackList 与监控回调界定状态、容量、错误及格式；Windows 移植的 Monitor/DNFPacketTranslater、DBMW/DBManager 用于核对账号名单、目标角色计数和事务效果。名单最多十项，同一账号共享，邮件与商城赠礼查询同一持久关系。
- NativeBlacklistStore.cs、NativeMailStore.cs、LocalStore.cs、LobbyPackets.cs、ServerHost.cs 接通三个命令，在 SQLite 事务中登记和移除，删角时清理其他账号对旧角色的屏蔽。旧表缺少登记时间，迁移保留关系并以库的默认值 0 表示日期未知；现有客户端会把它显示为 Unix 纪元日期。旧关系计数按现存行汇总，新关系记录实际时间。尚未核实旧历史处罚记录。
- NativePvfResources.cs、NativeTownStore.cs、WorldState.cs、WorldPackets.cs 在选角事务内按当前 serverparameter.etc 的 [black list help parameter] 更新角色有效积分，并在最小角色资料中发送积分。存在处罚起点时发 NOTI236 两个 u32，目标客户端 0x5AB7C0。原版周期使用严格大于比较，达到完全恢复时清除起点；借助隔离 PVF 将 30 天/20 点改为 2 天/45 点，测试边界、部分恢复和全部恢复。
- NativeTownSlotWireSelfTest.cs 在 12 职业各用两个加密客户端实走添加、重复添加、列表、拒绝赠礼 77、移除以及赠礼重试成功。NativeCeraSelfTest.cs 的存档夹具兼容扩展后的表。inventory-mail 与 resource-checks 退出 0；最终 Release 零警告零错误。服务套件 734682b84adb4b7d86e13b9121fa1d1e，PVF 换版套件 9a90c28844b1438c89f1bcd4f03610e1，日志在 _tmp/static-repair-20261119。以上变更未部署，尚未实测屏蔽 UI。

### 11 月 22 日　12 职业转职与觉醒成长属性

- NativeCharacterInitialData.cs 原先在成长段中遇到第一个属性标签就退出，导致取出的增量为空。CharacterTemplates.cs 现于每次 PVF 快照加载时解析各职业的父段和觉醒段。NativeExperience.cs、WorldState.cs、NativeDungeonClearStore.cs 按当前角色职业与成长阶段重算属性。Program.cs 的未转职女鬼剑基准沿用原有期望。
- 在参考 VM 的 df_game_r 中，IDA 从角色属性调整日志找到了 0x8616C70。它调用 0x8616B70，按升级前等级 1–14、15–49、50 以上依次使用三段。0x81361BB 把标签数字用于脚本父段，0x86397A0 按相同下标复制到职业对象。0x8639660 的普通表下标为 first+1，觉醒表地址为 0x294+192*first+82*(second-1)。复核后排除了觉醒也加一的解释。未定义的可选增量来自原生清零表。
- NativePvfRuntimeSelfTest.cs 给隔离归档的 12 个职业分别写入可辨认的 MP 增量。测试跨越 14→15、15→16、49→50、50→51，区分四个转职和两个觉醒阶段，并比较同一次经验奖励在旧、新资源版本的结果。Release 构建零警告零错误。verify.ps1 -Stage regression 的 PVF 专项通过，标识 dc059b4c1d154938974bf5d4921e44ee。其余专项正在串行运行。日志位于 _tmp/static-repair-20261119。使用隔离存档，本批未部署。
- 随后完整 regression 返回 0，基础套件 00aa3dd0f680417aad8ebdc105f4c8d0。追加未转职及索引 5 的成长边界检查后，最终构建和 resource-checks 返回 0，PVF 套件 11ad91c3e2074fe190d3e33681fad586，服务套件 9213bb6532f746098a45a1ea69ba2bd2。12 职业各检查 6 个第一成长索引和 3 个觉醒状态。
- NativeMailStore.cs 迁移旧屏蔽关系时，先剔除已软删除的目标，再汇总仍有效的积分。NativeMailSelfTest.cs 重建缺少 occ_time 的旧表，同时放入已删及有效目标，验证连续两次打开数据库、保留旧登记时间、有效角色随后删除时关系和积分一起清理。已通过服务专项。独立旧库夹具见该测试中的 legacy-blacklist.db。

### 11 月 23 日　普通频道选角页实机复核

- 最终工作区的完整 regression 退出 0，基础套件 41505731916b4fa58af06d3aabed7eac，PVF 套件 3ac41c330e184e7aa6f656e17cc54a10。六个专项逐项通过。
- 用目标客户端、原目标 PVF、11 月 20 日三角色数据库的独立副本进行普通登录。已自行进入希罗克 11 频道，00:16:18 在角色页看到空槽、游戏开始灰色，旁边聊天窗口显示拍卖服务公告。服务端发 3 条、197 字节的角色正文，客户端协议日志完整收到 87/87 字节。00:16:28 UDP 登记成功，随后仍是空槽。
- 对本轮游戏 PID 17016 仅以读取权限采样。IDA 在 0x737640 的 mode 2 分支找到角色窗口、记录表和最后的刷新，另用 0x84BCB0 核对冒险团数据对象。进频道前角色窗口已有实例，就绪标志为 0；获取角色列表后和稳定时的两次采样中，角色对象数与记录数都为 0，就绪标志为 0。冒险团数据对象此时已经建立，同会话另有 CMD439 回包，可以独立更新该对象。这次样本还不能区分分发前丢弃和窗口状态在采样前复位。角色存档条数已用实际数据核对。未调整传输或客户端校验。
- 证据在 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-001307，含两端日志、window-before.json、window-after.json、window-stable.json。只读采样脚本为上一级的 read-role-window.py。本轮隔离进程已经退出，客户端原 INI 与备份 SHA-256 一致。实际模拟端选角、林纳斯后续任务 UI 仍待验证。

### 11 月 23 日　普通启动的选角读取路径

- 从历史客户端运行日志补齐了 11 月 20 日 13:28:57 成功会话的启动条件。在 _tmp/native-client-compat.jsonl 第 24571–24572 行，同一通知先由兼容层调整分发结果，随后原生选角窗口报告就绪、三名角色。服务端同时刻发送 197 字节正文、87 字节外帧，之后收到 CMD4。该次具有完整客户端记录，不能用于证明旧 DLL 的普通启动成功。相同历史库与旧 DLL 的普通启动空槽已于 11 月 22 日复测。
- 00:23 在普通启动的隔离客户端，以只读进程句柄观察角色条目处理标记。EXE 的 USERINFO 读取入口会清零该标记，首条角色处理函数在创建显示对象前置一。进频道前、收到列表后、UDP 登记后采样均为零。证据在 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-002245。
- 00:30 在三角色独立存档上重新登录希罗克 11，仅观察四个 UI 函数调用。已确认观测器在选择频道前加载，客户端收齐 87/87 字节，并实际调用冒险团数据入口；USERINFO 读取入口、逐角色解析函数、最终列表刷新均为零次。屏幕仍是空槽。结论是该次故障发生在进入列表 reader 前。此测试没有采样接收流程内部的具体拒绝分支。客户端原 INI 已核对恢复。本轮记录含 ui-reader.jsonl、DNFServer_Protocol.log、server.log；目录 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-002945，诊断脚本 trace-roster-reader.py 在其上一级。原始 85A VM 上运行正常的选角仍是服务端互操作的对照。

### 11 月 23 日　任务升级恢复体力与幸运点配置换版

- 85A VM 的 CUser::quest_reward 位于 0x8629D30。发放经验并升级后，体力低于 100 时先恢复到 100，再发送更新资料。NativeQuestStore.cs 将体力恢复并入原领奖事务，NativeQuestSelfTest.cs 校验未升级保留 25、升级后重载为 100；NativeProtocolSelfTest.cs 以体力 35 起步，从真实加密 CMD34 同次收到的角色详情读取恢复后的数值。基础套件 54964994be7f487f87bec71e2598017e 退出 0。
- server_parameter_script.cpp 的 [luck point]、[luck point deduction rare]、[luck point deduction unique] 逐行追加；每个 [luck point deduction gap] 读取四对数值并保存前三对的间隔。NativeLuckRules.cs 按 PVF 出现顺序读所有重复段，保留首次命中顺序和原生 ScanInt 的浮点截断。NativePvfRuntimeSelfTest.cs 以热替换增加阈值及扣减段，验证绑定旧包的行为和截断候选拒绝。Release 零警告零错误；resource-checks 退出 0，PVF 套件 ed07dcd6da744e148cac72b0bbd35bfa，服务套件 5c1f19824e604143be28e74ed784a536。日志 _tmp/static-repair-20261119。未部署。
- 已核对索西雅恢复服务的参考 VM 业务函数 0x861CCA0，费用从 0x81A4670 按等级取 [stamina recovery cost]，再按角色当前体力折算。普通在线恢复函数为 0x86435B0，每次加 9 点并封顶 100。恢复服务还区分鬼魂、满体力、服务限制、金币余额，在线恢复另有计时调度。这两条链路尚未作为本批已实现功能。
- 00:47 build 零 warning/error，resource-checks（services、town-skills、PVF runtime）逐项退出 0；foundation 的加密任务升级用例通过，完整回归和 PVF 专项日志仍在同一隔离目录。所有测试使用临时库，未部署。

### 11 月 23 日　在线体力与幸运点分钟计时器

- 85A VM 进世界函数 0x8372F10 插入消息 2，延迟 60 秒并携带该次登录和角色标识。恢复函数 0x86435B0 排除未选角及副本状态 5，其余状态在体力不足时加 9、封顶 100。Windows 移植的 TimerStamina::dispatch_sig 在恢复之后独立处理幸运点周期。NativeLuckRules 从当前 serverparameter.etc 读取 [point per play time] 两列，ServerHost 在会话事件循环中调度。TutorialProgress 在 SQLite 事务内处理体力和幸运点，NativeGameInbox 允许测试时钟唤醒等待中的连接。
- 首次综合用例误将解密帧的整段与单字节体力值比较。保留的隔离数据库显示体力 91、幸运点 10、计数 0。修改用例读取协议有效字节后，基础回归 5015bfac27a34b65818d217ae73f78d7 退出 0。随后增加状态 5 分支，独立加密测试 9a4651cf3fcd49dd874f442989a3553c 确认城镇从 82 恢复到 91、进入教程跨分钟仍为 91、无体力通知、回城后恢复到 100。该次也覆盖重选后的下一分钟。独立入口为 --selftest-stamina。最新换版测试已写入 NativeNetworkRecoverySelfTest，使用临时归档，等待重建验证。本批未部署，正式服务器和角色库未参与测试。
- 最终换版专项 08a94500bbc446c1af382cab7d9f01be 通过。以初始配置每 2 分钟 10 点、替换配置每分钟 23 点，在已进入的隔离副本中替换归档，旧副本依旧按原周期计数，回城首个到期周期实际入账 23 点。体力满时只增加幸运点；选角页停留 3 分钟无入账，重新选角满 60 秒仅入账一次。资源、服务与城镇技能专项退出 0，PVF 套件 5e0eaaec49944a5dac1409e7a908c939。最新 Release 构建 0 警告、0 错误。

### 11 月 23 日　NPC 出售与宠物饲料

- NativeTownEconomyStore、NativeTownEconomyPackets 和 ServerHost 对齐 Store::GetSellItemPrice、Store::user_sell_item、DisPatcher_SellItem。时装背包及穿戴时装槽 0–10 返回错误 23。金币超限的错误 22 后下发 NOTI51，原因 3、两项金额均为零。称号的拒绝已与源码核实。
- 已支持在城镇向 NPC 出售宠物背包内已有的饲料，沿用当代 PVF 的回收价、绑定限制和角色金币上限。NativeTownSlotWireSelfTest 覆盖全部 12 职业的禁售及金币上限，另以商城 20003 的真实购买和重登入场为起点，验证部分出售、卖空、余额及宠物页刷新。inventory-mail 退出 0，服务套件 b65690d832c5429ba85c5f208ae54fe2，库存套件 e4c05d4bd4e94bc0b0ca5d62f6e57ca3，日志在 _tmp/static-repair-20261119。Release 零警告零错误，未部署。最终计时复测将旧夹具周期延长至 3 分钟，先累计 2 次再选角，换版、回城和重选均通过，标识 d26346a2c2664de9847868799788c685。

### NPC 回购的客户端和参考服证据

- 参考 VM 的 0x8550B40 保存卖出的物品实例，回购价为卖价加 1000。插入前已有 21 条才移除最早一条，保留上限为 21。0x8550F50 检查物品类型、稀有度、强化和禁止回购标记。PVF 的装备及堆叠物品解析器都从 [impossible contents] 读取 ban redeemitem。0x8550D50 按从早到晚顺序发布列表。0x8642620 校验索引、余额、背包容量，成功后返还物品、扣金币并移除该记录。
- EXE 的 NOTI289 注册调用在 0x5A6DB9，reader 为 0x5A44B0，先读 u8 数量，每条先读价格、物品 ID、add_info、属性、耐久、封装，接着读附魔、增幅及扩展字段。CMD307 成功 reader 0x56B030 读取 u16 新背包槽位。当前工作区只有 opcode 枚举；NPC 回购尚未完成。后续应将出售记录与库存扣除绑定同一事务，保留已卖装备的实例、报价和背包类型，并核对重复请求与列表移位。

### NPC 出售后回购

- NativeTownEconomyStore、WorldState、NativeItemCatalog、ServerHost 和 NativeTownEconomyPackets 已接通出售记录、进城恢复、主动查询及回购。在同一个 SQLite 事务中保留物品实例和原报价，返还物品、扣款并注销记录。客户端 CMD307 会自行扣报价并更新目标槽位，所以成功应答后再同步最终库存与余额，避免预先同步导致画面重复扣款。
- NativeTownSlotWireSelfTest 的 12 个职业各自出售强化武器、断线重登、查询、回购并重放旧请求，核对价格、余额、原身份、强化和目标槽。另验证金币不足返回 70、背包满返回 4，失败后仍能回购；连续出售 22 笔只保留最近 21 笔，过期行标识不能换走后继物品。Release 零警告零错误，inventory-mail 退出 0，服务套件 d643e866b714481ba490758e052020ec，日志 _tmp/static-repair-20261119/selftest-services.log。未部署，客户端面板未实机验收。

### 11 月 23 日　NPC 回收价格与穿戴等级错误码

- NativeTownEconomyStore 按 Store::GetSellItemPrice 处理已失去 PVF 定义的旧物品，出售返回 17 并保留物品、金币和回购栏。NativeTownEconomyRules 按 InitEquipmentScript 的三个 ScanInt 位置读取回收倍率，保留浮点截断和十六进制编码。城镇套件 41be01cd1ed148309c599efa7055f46e 退出 0，覆盖普通与随机属性装备倍率、变更后的禁止回购标记以及缺少定义的出售。
- equipability_helper.cpp 的 IsEquipable 在控制指数检查后判定等级，game_world_runtime.cpp 的等级修正环境为 14 至 16。NativeItemCatalog、NativeInventoryStore、ChannelCatalog、NativePvpChannelRules 及 ServerHost 已将当前频道传入双向穿戴交换。NativeProtocolSelfTest 通过加密 CMD19 对同一低等级角色和同一件手镯验证环境 13 返回 14、环境 14 返回 7，失败前后物品位置与属性一致。Release 零警告零错误，完整 wire 套件 f07af7a6ce584760b41d02dde7c30e07 退出 0，日志 _tmp/lorien-20261121/events-wire.log。
- 本批在工作区和隔离数据库完成，未部署。普通启动仍在选角 USERINFO reader 之前中断；林纳斯提交后的后续任务还缺 Windows 客户端可见性验收。

### 11 月 23 日　宠物饲料回购叠加规则

- 核对 85A 的 CInventory::GetExistCreatureSlot 和 insertItemIntoCreatureStackable。它按槽号升序取第一个相同物品 ID，合并时只增加目标栈的数量。目标栈加上返还数量超过 PVF 上限时返回失败。现有 TryInsertCreatureFeed 在这两条路径与参考一致。
- NativeTownSlotWireSelfTest 新增真实 CMD22、CMD307 验证。先购买并卖出商品 20003 的饲料，再以逆序存放两叠属性不同的同编号饲料。低槽已满时回购返回 4，金币、两笔报价、两个槽均保留。低槽腾出一个位置后回购成功，返回槽 189，保留目标槽属性 7 和另一槽属性 11，只核销第一笔报价。inventory-mail 退出 0；服务套件 59b851c4379b42f986d5070a09f7890c。日志 _tmp/static-repair-20261119/selftest-services.log。使用隔离库，本批未部署。

### 11 月 23 日　林纳斯后继任务与职业分支

- 直接读取目标 Script.pvf。任务 102 由 NPC 1 发布，前置为 101，等级 1–99。它的 11 条职业目标均允许任意转职和觉醒，未列女鬼剑士，无势力胜负标签。女鬼剑士起始任务 4634 完成后得到 4635，要求遇见 NPC 150。以 4635 为前置反查全任务目录，唯一直接后继为 NPC 150 发布的狩猎任务 4637。探针及日志在 _tmp/lorien-20261121/vm-reference/QuestComparison.cs、quest-102-character.log、quest-4635-successors.log。
- NativeQuestCatalog.cs 对齐 quest_script.cpp 的 ScanRequiredInt：每组前置或冲突条件依次读取整数、十六进制整数或可转换浮点数，遇非数值终止。前置组逐组追加，最后一个冲突段替换先前冲突段。QuestList::check_anti_quest 对大于 29999 的冲突编号拒绝匹配。服务端业务继续从生效的 PVF 取任务编号和职业。
- NativePvfRuntimeSelfTest 用任务 102 验证 12 职业在真实 PVF 换版前后的发布与接取资格，包括同组全部满足、不同组任选一组和替换后的冲突条件。我起初误将 12 个职业全设为可接，实际 PVF 复查后已纠正测试。resource-checks 退出 0，PVF 套件 7efe100123a84fecb1dcd0e5b4c97857。NativeQuestSelfTest 验证职业 11 交付 4635 后，通知含 4637、无 102，成功接取 4637，重开存档保留狩猎计数和 4635 完成位。任务套件 3ef1eba436d04ef58bca6b8d34d91a47 退出 0。最新构建零警告零错误。未部署，正式客户端仍待普通启动选角成功后验收。

- 综合 regression 于 11 月 23 日 03:47 启动并于 04:00 左右正常退出，verify.ps1 输出六个 suite 全部 passed，最终 FOUNDATION 通过，隔离目录 b8156995e8ac4c9bb840b92024a07ede 已清理。新任务候选索引、职业条件以及前置/冲突解析均通过最新回归。最终验证日志 _tmp/static-repair-20261119/selftest-pvf-runtime.log、selftest.log、selftest-quest.log、selftest-town.log、selftest-town-wire.log、selftest-inventory.log。

### 11 月 23 日　NPC 商店商品列表的 PVF 数值

- NativeNpcShopCatalog.cs 对齐 item_shop_script.cpp 的 [sell item]、[NPC] 和 [only buy] 数值读取。NativePvfArchive 已把编码 3 的十六进制数归一为整数，原有列表提前终止的可复现输入为编码 4 的浮点值。按 rdar_script.cpp 的 ScanInt 向零截断，非数值结束列表，重复商品段取最后一段。
- NativeTownEconomySelfTest.cs 在原有商店替换夹具加入混合数值和字符串终止符，核对旧归档仍出售已移除的商品。12 职业分别购买由浮点编号指定的商品并验证金币及库存，终止符后的商品无法购买。verify.ps1 -Stage build 和 -Stage economy 均通过，Release 零警告零错误。隔离标识 bc524e2cce494cc88a47667862a0e607，日志在 _tmp/static-repair-20261119/build.log 与 selftest-town.log。未部署，正式存档未写入。
- 选角对照补查了 target-pvf-world-protocol.log。参考端成功会话同样在 CMD8 前收到 703 字节 NOTI173，可排除「登录时收到游戏选项必然导致空列表」这一解释。当前客户端缺少 USERINFO 分发的具体原因仍待验证。

### 11 月 23 日　任务 PVF 数值字段及选角检查点

- NativeQuestCatalog.cs 和 NativePvfRuntimeSelfTest.cs 对齐 quest_script.cpp、rdar_script.cpp。纳入混合数值的发布 NPC、等级区间、职业和觉醒条件已完成一轮真实 PVF 发布及旧快照检查，PVF 套件 b6639ae037f448d698960b6b1f7c139a 通过。后续追加了副职业门槛、依赖物品和可选奖励的混合编码用例，需重建后验证。前一版完整 regression 于 04:18 开始，日志在 _tmp/static-repair-20261119。
- 参考端与模拟端的成功登录阶段都能见到 NOTI173。85A world_user_info_runtime.cpp 的 get_user_info(detail_type=2) 在业务层创建 NOTI2 并交给会话发送。现有参考日志只有外层头，没有成功样本内层内容，尚不能把业务层直接发送的编号等同于参考端实际外层编号。普通启动的空角色列表和 Windows 角色实际接取后续任务仍待实机确认。
- IDA MCP 通过既有 D:\DNF85IDA 路径可直接打开工作区 EXE 数据库。VM 的 0x861CCA0 核实索西雅服务依次检查鬼魂、已满体力、账号限制、金币，成功后扣金币并恢复体力。对应参考实现的价格为 PVF 角色级别位置的基准价乘缺少的体力百分数再除以 90。工作区尚缺鬼魂及该服务限制的数据来源，未将这条命令实现为恒成功。
- 任务解析最终补齐了副职业门槛、连续触发参数、依赖道具和带职业条件的奖励数量。初次运行新增夹具时，任务 201 两项替换的构造顺序有误；改为按顺序修改同一份资源字节后，resource-checks 退出 0，PVF 套件 3d6529dd3eaa40fcafdbe7ac9576052b，任务套件 52f0a888400244978a4667935973cff4。六套综合验收是在较早的任务改动上运行，基础标识 8a35423f9cbb434ab935a902d0b1f0a3。
- 本机 DNFServer.dll 与工作区分析输入的 SHA-256 一致。IDA 中可见该 DLL 的连接重定向和协议观测日志。目标客户端目录的 PE 导出表中，TerSafe.dll 提供 CreateObj，DNFServer.dll 没有此导出。实机普通启动这次只观测到角色 reader 未调用，未同时取得回调值或内层消息，不能据此确定具体拒绝原因。分析数据库 DNFServer-client-analysis.dll.i64 和 TerSafe-client-analysis.dll.i64 已从 _tmp 移入 artifacts/ida-native85，复用 D:\DNF85IDA，已关闭这两份 IDA 会话。原件 DLL 保留在原处。

### 11 月 23 日　NPC 每日轮换商店

- NativeNpcShopCatalog.cs 从活动 PVF 解析 [one a day start time] 和每个 [one a day item]。原型 item_shop_script.cpp 的 setOneADayItemListNo 在表内按已过天数选行，开始之前和超过表长取第一行。packet_dispatcher_buy_item.cpp 对这类商店另查活动 109。普通商品表、每日轮换和 [sell limit item] 对应不同入口。最后一项由 npc_shop_params.cpp 把请求交给 monitor，未并入普通购买。
- NativeTownEconomyStore.cs、NativeCeraStore.cs、ServerHost.cs 使用现有大区活动表和请求时间，在同一购买事务确认当天商品和活动状态。选角时发 NOTI341；在线分钟计时器按当前会话绑定的 PVF 重新检查列表，列表变化时发送。活动未启用时不发布新增通知。正式账号、存档和服务均未用于验证，未部署。
- NativeTownEconomySelfTest.cs 起初假设只有一间轮换商店，实际资源已有其他商店。改为解析全部条目并验证目标商店，城镇专项通过，标识 e36878256afa4134b7076c25ce248715。覆盖活动前拒绝、当日扣款发货、隔日拒绝下架商品及新商品可购。
- NativeNetworkRecoverySelfTest.cs 用加密回环观察选角通知、跨配置小时的分钟刷新和回城后的 PVF 换版。首轮模拟时钟在回城后等待通知超时。用同一条连接的只读请求唤醒模拟时钟的事件循环后，最终 --selftest-stamina 退出 0，标识 4508409f844a4f1c89ec5c42f993f009，日志 _tmp/static-repair-20261119/daily-shop-wire.log。Release 零警告零错误。普通客户端 UI 仍待另行验收。

### 11 月 23 日　城镇重登入口区域回退

- 原生 Village::get_gate_area 在城镇没有 [gate] 类型时返回 area 1；GameWorld::reach_game_world 每次成功进入世界都重设区域。NativeTownCatalog.GateArea 已按同一规则给出区域索引，NativeTownStore.EnterTownOnSelection 现在无条件恢复该索引；仅在该 PVF area 自身类型为 [gate] 时从它的 PVF 参数更新坐标。普通 area 1 不伪造入口坐标，保留角色当前坐标。
- NativeTownTravelSelfTest 使用目标 PVF 中实际没有 [gate]、但包含 area 1 的城镇，隔离存档放到其他区，再执行选角入城，验证恢复 area 1 并保留坐标和朝向。初次夹具选取了不存在的 town-area 组合，foundation 因此失败；基于真实无入口城镇修正后，Release 构建零警告零错误，最新 verify.ps1 -Stage foundation 退出 0。日志 _tmp/static-repair-20261119/build.log、selftest.log。未部署。
- 同轮先后完成的任务 PVF 数值解码和每日商店改动已有对应专项通过。完整 regression 曾在错误的无入口夹具下中断于 foundation，不将其记为全套成功；本轮 foundation 修复验证通过，其余套件分别在本轮日志中有通过结果。空角色列表还缺普通启动会话的精确拒绝点；已打开的 TerSafe 源二进制在这个发行版是带 packer 的节区布局，IDA 自动映射对出口函数区给出无效字节，暂不据此声称定位到回调内部原因。
- 85A VM 参考源码核实日限购商品使用 limit_npc_item 的 item_index/max_count/sell_count，并通过 monitor 跨角色累计销量；模拟端现有本地数据没有该表，也没有 Monitor 对应存储后端。暂记为真实数据依赖缺口，不把 PVF [sell limit item] 错当作普通商店购买或每日商店活动 109。

### 11 月 23 日　每日商店开始时间与当前验证版本

- NativeNpcShopCatalog.cs 按 item_shop_script.cpp 的 localtime_r/mktime 使用服务器本地时区解释 PVF 四个日历字段，随后按 86400 秒间隔选取已配置的商品行。NativeTownEconomySelfTest.cs 与 NativeNetworkRecoverySelfTest.cs 依照同一日历建立隔离测试。Release 构建零警告零错误。城镇经济专项 13e464d71a3746f091e77e8cdafc0d9e 和加密网络换日专项 4efbe764b3c342709f0a8026f7c49e9d 均退出 0。日志位于 _tmp/static-repair-20261119/selftest-town.log 和 daily-shop-wire.log。
- 无显式入口的城镇仅在 PVF 确实存在回退区域 1 时恢复该区域。最新基础专项 91050b7c2acb4a3dbc27fb24e54dbc09 已通过。所有验证使用隔离存档，本批未部署。普通客户端选角仍待验证。

### 11 月 23 日　教程奖励 PVF ScanInt 与重复区段

- 85A server_parameter_script.cpp 的 [escalade tutorial reward] 每遇同名区段就按 ScanInt 三字段一组追加到已有列表。NativeTutorialRewards.cs 此前只接受 type 2 的单一奖励区块，会把类型 3/4 数值或后续区块漏掉。现按本地解析器归一后的十进制/十六进制、浮点整数截断和原生组边界读取，并按 PVF 顺序累计所有匹配行。
- NativePvfRuntimeSelfTest.cs 对实际 flag 38 / item 8474 将 count 换成 3.75，并追加第二个同名区块 flag 77 / item 8474 / count 2.75；验证新一代为 3 和 2、留存旧快照不变、同一领取事务仍发出 count 3。文件长度和时间戳不变的后续更新将 flag38 count 改为 5.75，旧缓存失效并读到 5。首次测试曾误用 flag77 作为可领取奖励；原生 CMD143 的 flag77 特例不发教程奖励，只设置全部教程完成位，已从奖励副作用断言移除，保留它验证 PVF 表项能够完整解析。
- Release 构建零警告零错误；resource-checks 的服务、城镇技能及 PVF 三个专项退出 0；foundation 退出 0。日志位于 _tmp/static-repair-20261119/build.log、selftest-services.log、selftest-town-skills.log、selftest-pvf-runtime.log、selftest.log。测试使用隔离存档，未部署。
- 日限购商品仍需要 limit_npc_item 持久销量表及跨 Monitor 更新协议；在没有真实本地表数据时保持待办。临时账号与实机存档都未触及。

### 11 月 23 日 06:33　普通选角实机

- 我使用四角色存档副本普通登录了希罗克 11 频道。已实际看到选角界面、空角色槽和灰色的游戏开始按钮。服务端记录账号 1、4 名角色、正文 261 字节，客户端日志记录同次 NOTI2 收齐 95/95 字节，UDP 登记成功。此后仍无 CMD4。同次没有采集内部拒绝分支。林纳斯后续任务仍缺 Windows 客户端的界面验收。
- 日志在 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-062610。测试客户端及隔离服务已退出，已逐字节核对 INI 恢复哈希，正式服务 PID 10352 保持运行。资格对照中数据库限量表字段来源具体是 dnf-winport 的 DBMW/DBManager.cpp，85A game 侧提供请求与返还处理，当前未核实 VM 的实际配额行。
- 教程奖励的十六进制原由归档层归一为整数。本批新修正为浮点截断与重复区段累积。兼容脚本离线检查及 git diff --check 均退出 0。

### 11 月 23 日　NPC 账号点券、城镇入口和教程发奖

- NativeTownEconomyStore、NativeTownEconomyPackets、ServerHost 对齐 85A 的 packet_dispatcher_buy_item.cpp 和 CUser::UseCera。CMD21 按当前 PVF 的 [cash] 与数量计算价款，在同一事务内提交金币、胜点、账号点券、物品和点券流水。应答的第四个金额为账号剩余点券。已成功的相同会话序号再次到达时拒绝重复购买。
- NativeTownEconomySelfTest 在 12 职业核对已发布及旧归档的价格。NativeNetworkRecoverySelfTest.RunNpcCashPurchase 经真正的加密 TCP 购买两件单价 23 的商品，余额从 70 变为 24，重复发送原帧后余额、两件物品和唯一一笔 -46 的账本记录均正确。首次构建发现测试误引用其他类的 SetState，已改用专属隔离数据库。城镇经济日志 _tmp/static-repair-20261119/selftest-town.log，点券网络用例 _tmp/static-repair-20261119/daily-shop-wire.log，成功标识 994c582a281245fca923c4dadf3dd7c9。正式账号未参与购买。
- NativeTownCatalog 和 NativeCharacterInitialData 共用当前 PVF 中按区域编号选择的入口。对照 town_script.cpp 的 ScanInt、world_area_setup_batch027.cpp 的索引存储和 Village::get_gate_area 的扫描顺序。NativePvfRuntimeSelfTest 验证入口坐标的浮点截断和十六进制编码、换版后建角模板和原角色重登的一致性。该用例还验证了阶段 38 在重复奖励段按顺序配置 3 和 1，首次发放 4 件、重报后仍为 4，旧资源版本仍为 1。resource-checks、economy、wire 均通过，游戏客户端界面未在这批中重新测试。最新 Release 零警告零错误。本轮仅修改工作区，未部署。
- 选角现场的 finish 文件由上轮主动创建以结束该次隔离测试；断开时刻不能作为一个新的自行掉线故障。后续仍须验证普通客户端的选角互操作。服务端限购库存和索西雅服务的状态来源也仍有缺口。

### 11 月 23 日　原版下行名单、VMDK 限购数据与购买应答

- 原始 VMDK 中的 `/tmp/dp_comm_config`、`dp_comm_config_head`、`dp_code_config` 都存在。按 `dp_config.h` 的 DP_CONFIG_BODY 四字节时间前缀和 `formmog_conf_tsssdk_dp.h` 的内嵌配置偏移解析，当前名单 index 0 含 USERINFO=2。85A `user.cpp` 的 CUser::AntibotSend 按会话名单调用 IsCmdInDownList，命中后以 RecvBufferForEncrypt 产生 NOTIPACKET_DPROTO。85A opcode 是 714/0x2CA。旧版 `dnf-winport` 交接里的 0x231 仅是不同版本枚举，不能套用。文件摘要在 `_tmp/lorien-20261121/vm-reference/roster-dp-config-membership.json`，只读 VM 资源位于 `tss-analysis-85a/`。
- 只读检查原始 VM 的 `taiwan_cain/limit_npc_item.frm` 和共享 InnoDB 表空间。系统字典显示表编号 912，主索引 1578 根页 542 为叶页，记录数 0 且没有左右兄弟页。这证明原始镜像当前无限购配额行，不能证明此功能的数据库模式或 Monitor 协议可以省略。字典页证据见 `_tmp/lorien-20261121/vm-reference/npc-quota-primary-index.log`。
- NativeTownEconomyStore/NativeTownEconomyPackets 已返回 PVF 材料价购买后的材料物品 ID 与剩余 add_info。economy 专项核对完全耗尽、部分剩余 2 以及无材料商品的应答尾字段。NPC 点券 purchase 有真实 TCP 组件，刚加入 Program 的 town-wire 入口，需以最新 DLL 重跑确认余额、单次账本与重放。当前主工程仍未接入任何 TSS/DPROTO 提供者。普通登录窗口实测只覆盖到 95-byte NOTI2 收齐和 UDP 登记后无 CMD4；TSS 名单只证明原版会把该命令封装，不是本机 DPROTO 加密算法已经实现或实机验证的证据。

### 11 月 23 日　NPC 限购与抓取机材料价，普通选角接续记录

- 上一轮 07:48 的完整回归已收回退出码 0，六项为 PVF、基础、任务、城镇经济、城镇 TCP 和背包。CMD21 点券网络用例已从 town-wire 正常执行，解决上条记录的“需重跑”。
- LocalStore、NativeNpcShopCatalog、NativeTownEconomyStore、NativeTownEconomyPackets、ServerHost、NativeWorldSessions 和 NativeDungeonPublication 接入 CMD462 与 NOTI401/403/423。每个请求从当前归档读取商店限购表及 Etc/craneMinigameItem.etc 的材料轮换，SQLite 在发货和扣料的事务中增加大区销量。库存广播范围依据 dnf-winport 的 Monitor/DNFPacketTranslater.cpp 的 SendAllTcpGameServer。当前资源的 nessman.shp 将 2660547 配为普通商品，目标字符串表无 [sell limit item]。实机存档和原始 PVF 均未改动。
- 已用 IDA MCP 核实实际 VM 的 CMD462 预检 0x859A750 调用 0x82A3BB0 查询映射，未配置材料返回 23。普通价访问器 0x8372430 对缺省映射回退物品脚本。0x8567690 按种子对本版 PVF 的价格行数求余并设置映射，0x85676E0 发送 NOTI423。种子取值和早六点轮换采用参考 Monitor 的实现。
- NativeTownEconomySelfTest、NativePvfFixture 构建带限购配置的隔离 PVF 和独立 SQLite，实测两个角色同时买最后一件，只有一个成功，另一方收到 95 并保留材料。空库存、缺记录、仅普通资格、成交后余量为 0、材料价格换版及旧快照均有检查。08:19 的完整 regression 六项退出 0。日志在 _tmp/static-repair-20261119，包括 selftest-town.log、selftest-town-wire.log 和 selftest.log。08:11 的 resource-checks 同样退出 0。首次经济运行使用旧 DLL，当次没有覆盖新增用例，以后续打印 PASS CMD462 的运行计数。后续改动核实最终版本时以实际日志为准。
- 角色列表仍缺原版会话集成与界面验收。工作区已有 _tmp/toolchain/w64devkit/bin/i686-w64-mingw32-g++.exe，经 -dumpmachine 核实目标 i686-w64-mingw32。Windows 参考的 tss_win_adapter.cpp 接有本地 DP 用户注册，但 build_tss.py 排除了原始插件框架，tss_win_stubs.cpp 未提供与后端的用户注册和其他 IPC。应独立核对原版组件注册和封包，不得以一次成功编译说明 85A 客户端已显示角色。正式服务 PID 10352 在运行，这一批未部署。登录器与测试账号由代理按用户授权处理，需要本人介入的环节留档并继续其他工作。

### 11 月 23 日　限购网络验收与启动器

- Program、NativeNetworkRecoverySelfTest 将 CMD462 加入 --selftest-town-wire。真实加密 TCP 依次验证选角后 NOTI403、NOTI423，使用本次通知的活动材料单价购买、成功应答和 NOTI401，再次发送相同帧返回 17。重读独立存档确认商品仅一份、材料只扣一次。最新 build 和 town 分别退出 0，网络专项标识 0af53ca0b99c40c58d876fc26d2a825d。经济专项标识 c0d7627559e247d3b6d0d483a971d3e1。正式服务尚未部署这些改动。
- tools/run-native.ps1 原本在复用已存 PID 时跳过启动时间与 READY 检查。现在复用前核对 dotnet 身份和启动时间，对新启及复用进程都等待本次启动的 READY。重启与部署遇到 PID 身份错误会保留原进程。隔离启动器测试脚本、结果在 _tmp/static-repair-20261119/launcher-reuse/，两种场景均等待一次，正常复用启动 0 个新服，PID 已回收时启动 1 个。客户端启动均为测试替身。Program.cs 每次启动使用覆盖写服务日志，未复现旧 READY 行残留。此项没有实机证明空角色槽恢复。
- 选角 SDK 静态普查在 _tmp/tss-analysis/。现有 GCC 16.2 i686 默认通过 170/228，使用 32 位 time_t 后通过 203/228。参考自带的 GCC 14.3 报告通过 207/228，当前另有 4 个文件的 lseek 声明冲突。预处理确认相关源使用 64 位 off_t；只添加 -D_FILE_OFFSET_BITS=32 并不会修复这四处。构建清单仍包含 21 个参考端原本未通过的文件。所测为编译单元的语法与布局，未链接、部署或实机确认 SDK。参考源码和实际 VM 原库目标 SHA256 一致；该事实已在本记录 11 月 21 日部分记载。

- 后续复核。NativeItemCatalog 现在按 stackable_script.cpp 和 equipment_script.cpp 的 ScanInt 顺序读取金币、点券、胜点、终结点及材料价，同一标签后面的赋值生效。隔离 PVF 在同一物品上叠加旧材料价、十六进制材料编号、小数材料数量与金币价，实际购买按新价扣款扣料。最新 build、economy、town 串行退出 0，经济专项 899b68077e864fd3a51508046a3a83d8，城镇 TCP 专项 1c302b55056448309174a4bfc3e601f0。
- 工作区 _tmp/tss-analysis/check-i686.py 的隔离头文件使四个使用大文件的翻译单元采用 CRT 的 64 位 lseek 声明。census_i686_crt.json 与原参考的 census_tss.json 按文件名逐个核对，通过 207/228、余下 21 个文件完全相同。未通过项包括 POSIX 正则、信号量、共享内存和套接字接口。完整 SDK 仍未链接，客户端普通选角仍待验证。

### 11 月 23 日　Windows 原版 SDK 平台接口

- 继续以完整的 228 个源文件为普查范围。_tmp/tss-analysis/check-i686.py 在独立头文件目录适配原版框架取线程 ID、WinSock 地址解析以及 C++ 双参数 mkdir。最近一次输出 census_i686_network.json 为 216 个通过、12 个仍失败。参考端源文件保留原件。
- _tmp/tss-analysis/run-platform.py 构建并运行了独立 i686 程序，验证 addrinfo 和 sockaddr_in6 的长度与字段偏移、IPv4 与 IPv6 回环地址正反向解析、IPv4 映射地址识别，以及两个真实 Windows 线程取得各自的 ID。运行证据在同目录 verify-platform.log，退出码 0。这次没有选角实机结果，SDK 仍待完整链接。

### 11 月 23 日　85A Windows SDK 核心构建隔离

- 基于已通过 i686 运行测试的 POSIX 头文件，隔离构建脚本在保持参考源码和原 DLL 来源文件不变的条件下，使用 dnf-winport 的 Windows 虚表适配器跳过当前不参与 Windows DPROTO DLL 的 monitor 管理源及正则外挂过滤源。未排除配置解析、UserMgr、DPInterface、DP 消息、TenCrypt、字节码和配置源。
- 独立链接命令通过，194 个目标文件，undefined symbol 为 0，产物在 _tmp/tss-analysis/build/libantisvrimport.dll，隔离构建记录在 build_i686_dproto.log。运行时平台 ABI 测试另外验证地址解析结构及真实 Windows 线程回调。
- 原版由服务端加载 SDK。隔离 DLL 的链接已通过，使用 85A 活动配置注册会话、发送角色列表以及普通客户端进入城镇仍待验证。
- 本轮最终 Windows build 零警告零错误；串行 regression 全部退出 0，涵盖 PVF、基础、任务、城镇经济、加密城镇 TCP、背包。完整回归逐项输出位于 _tmp/static-repair-20261119/selftest-pvf-runtime.log、selftest.log、selftest-quest.log、selftest-town.log、selftest-town-wire.log、selftest-inventory.log。正式服务 PID 10352 未部署、未重启。

### 11 月 23 日　NPC 出售时读取生效的物品回售价

- NativeItemCatalog.cs 按 85A 的 stackable_script.cpp 与 equipment_script.cpp 顺序读取顶层 [value]，使用 ScanInt 的整数转换，保留缺少该标签时已有的 [sell price] 回退。装备的 [all skill item] 由独立的技能属性解析器消费，其中的 [value] 属于技能条件。
- NativeTownEconomySelfTest.cs 在隔离 PVF 上经 SellNpcItem 出售堆叠物品和装备。覆盖追加的小数回售价、旧归档保留原价、装备顶层 781 后出现技能条件值 3、成交金币持久化与售出装备移除。Release 构建零警告零错误，economy 与 town 均退出 0。经济专项标识 4248700a13e941eab50274460d5db7b8，town-wire 标识 4cf0b4e057124ebe84da3440a5d50840。日志在 _tmp/static-repair-20261119/build.log、selftest-town.log 和 selftest-town-wire.log。本批未部署。
- 已核对 ServerHost 的普通 Roster → Send → GameWire.Encode 路径。每条角色列表通知只调用一次 Encode。此前提到的重复计算连接级发送校验，是将来接入封装时要验证的约束。现有空角色列表的直接原因仍待普通会话确认。

### 11 月 23 日　成长装备修理计价和选角组件配置对照

- NativeItemCatalog、NativeTownEconomyRules、NativeTownEconomyStore 接入装备的顶层品级与修理单价、[level linear ability] 的等级及价格端点，以及 [level section ani] 的成长标志。按当前角色等级分别插值成长品级和基础修理费用。原生依据为 equipment_script.cpp、item_prototype_lifecycle.cpp、equip_item_accessors.cpp 的 getLevelLinearAbility 和 store_repair_equip.cpp，普通装备单价来自原型脚本 +0x178。全局 pricetable 与强化等级倍率随后参与费用计算。
- NativeTownEconomySelfTest 在隔离数据库以二级角色实际修理不同强化等级的破损装备，验证品级 12、基础修理值 199、金币扣款、耐久与持久化。同时覆盖六位小数插值、区间端点和旧归档。NativePvfRuntimeSelfTest 的价格比较也传入角色等级。构建零警告零错误，economy 退出 0，标识 bc66bf6b222943718f15ae07f87bfd9b。最新完整回归由 _tmp/static-repair-20261119/verify.ps1 -Stage regression 执行，结果另记。
- 使用 _tmp/tss-analysis/check-session.cpp 和 check-session.py 在独立 i686 进程中加载 Windows 适配器。缺配置组和 VM 配置组均返回 init=0 且分配了正槽号，底层 dp_add 分别为 -1 和 0，USERINFO 下行名单分别为 0 和 1。VM 三个配置以原始 SHA256 验证，实验使用临时副本，未联网或加载到游戏。结果在 _tmp/tss-analysis/sdk-startup-comparison.json。客户端显示原角色、点选后进入世界仍待验收，未部署。

### 11 月 23 日　活动 PVF 短剑修理结算复核

- NativeTownEconomyRules 和 NativeTownEconomySelfTest。参考 item_upgrade_repair_runtime.cpp 的单精度修理公式，核对原始装备 101000021 在 67 级、耐久从 0 恢复到 35 时的金额。成长品级 71、基础修理值 100000、全局倍率 0.07649999856948853、强化倍率 1。原有 double 路径收取 58139，按源码的 float 运算收取 58140。单价和倍率继续从当前 PVF 读取。
- 最终 build、economy、town 均退出 0。经济专项 819ddd0cfa334510aa0932161ded4b59，原始短剑在 1、2、67 级真实修理后重新读取隔离 SQLite，余额和耐久断言通过。城镇加密网络专项 01ec8f98014844c6a07541fdc8e815cf。日志分别见 _tmp/static-repair-20261119/build.log、selftest-town.log、selftest-town-wire.log。
- 成长装备初版此前通过六项 regression，基础专项标识 481208beee324dc9a108e6990bd3a91c。随后增加的 GameWire.FinalizePacket 和 NativeProtocolSelfTest 固定样本检查覆盖短包摘要、压缩前后校验及解压正文。当前普通选角仍走 Send → Encode，尚缺真实客户端显示已有角色及进入城镇的验收。本批未部署。

### 11 月 23 日　全职业第二个 NPC 任务交付与重登

- NativeOpeningQuestWireSelfTest 扩展到第二个 NPC 任务。原始 PVF 中 101 和 4635 均由赛丽亚（NPC 2）发布，触发子类型为 -1，要求遇见的 NPC 分别为 1 和 150。初版用例混淆发布者和目标，并在返回选角后等待整个连接退出，已修正用例。
- build 与 wire 均退出 0。_tmp/lorien-20261121/events-wire.log 第 31 至 42 行分别记录 12 个职业。职业 0–10 交付 101 后收到 102，职业 11 交付 4635 后收到 4637。每个角色经新的 TCP 连接登录并选角，收到后续任务、成功接取，重新读库确认前置完成位与新任务触发值。运行标识 46d0305f602943ef83962a075b888bf0。
- 本批仅扩展隔离网络验证，普通客户端委托窗口和已有角色选角仍待实机验收。未部署。

### 11 月 23 日　全职业技能指令保存、恢复与 PVF 换版

- NativeSkillCatalog、NativeSkillStore、WorldState、SkillPackets、WorldPackets、ServerHost 和 Program 接入 CMD328、CMD329、CMD29 和 NOTI19。原生 VM 的 0x86082A0 负责生成技能指令，0x85C3AF0 校验自定义指令，客户端 0x59E260 按每条记录的键码数量读取。现有存档缺少自定义指令表时按空表加载。登录和二段教程回城从当前技能表生成默认指令。
- NativeTownSlotWireSelfTest 在 12 职业验证保存、断线、重新选角和重置，客户端键码 8 在库中为 7。NativeNetworkGlobalTutorialSelfTest 核对教程返回后的技能数据。NativePvfRuntimeSelfTest 在隔离 PVF 同时变更女鬼剑 darkslash 的可修改标志和 rdarkeyindex 的技能键，验证新旧快照分别读到自己的规则。原始 darkslash 禁用改键。非法终止键导致已有改键按原版恢复默认。
- Release 构建通过。_tmp/static-repair-20261119/verify.ps1 的 regression 六项退出 0，日志在同目录。PVF 换版标识 0b2aadb4b0e346f8a89070ef2aef1204，独立 services 套件标识 a869907a9f4b487cba57105b7e9e826c。此批未部署。实机拖动音效、教程 Z 键、流心姿态仍待验收。

### 11 月 23 日 14:06　普通客户端显示旧角色、入城和接取「冒险开始」

- 原生 user.cpp、packet_buf.cpp、packet_integrity.cpp 证实 SDK 接收完整的内包。列表封装成功后，服务端把 SDK 输出原样写入外层 NOTI714，追加外层短包摘要并只计算一次连接发送校验。外层不再执行普通游戏加密。LocalLoginTicket 保留 script version 后面的实际 client version，本次普通客户端给出 33000801。GameWire.EncodeSdkNotification 写 SDK 外层通知。
- _tmp/tss-analysis/check-session.py 在缺配置组收到封包错误 -1，在 VM 配置组收到有效 76 字节输出。两组在注销后均返回 -1。结果见同目录 sdk-send-comparison.json。隔离实机构建脚本 prepare-live.py、32 位进程源 session-wire.cpp，使用管理员提供的 dnf-winport 适配器和经 SHA-256 核对的三份 85A VM 配置。隔离构建零警告零错误。
- _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-135823。原目标客户端普通启动，希罗克 11，读取三角色历史库的独立副本。角色页实际显示二级 test、二级 test1、一级 1243。选择 test 并点击游戏开始后，客户端显示角色模型与赛丽亚房间，服务端收到 CMD4，入场为 village=1 area=1。与之前使用同一来源存档的空列表对照，现已实证服务端下行 SDK 封装可以恢复正常选角。本轮未启用客户端兼容层。
- 在城镇的任务手册里实际看到「冒险开始」，点击后出现林纳斯对白，最终点击接受。客户端右侧出现追踪，服务端 14:05:58 收到 CMD31，quest=102、error=0。此项验证了任务手册入口；NPC 自身的委托面板还需单独确认。
- 游戏和本轮隔离实例已结束，客户端 INI 恢复后与备份的 SHA-256 均为 CAFEC711C97F33BF6BB779D4E1DA5F6F02D31391E85142719BCE17A579F69A6C。正式进程仍为 10352，未部署。测试中 CMD743 上行尚未连至 SDK。下一步将隔离接入整理到主工程，并验证上行解封、业务分发、断线和再登录。

### 11 月 23 日 14:18　主工程双向 SDK、重登验证

- native/dproto85/session.cpp 和 build.ps1，Runtime/NativeDprotoSession.cs、Runtime/ServerHost.cs、Protocol/LocalLoginTicket.cs、Protocol/GameWire.cs。每条已注册连接通过独立 Windows 32 位子进程调用适配器，复制三份运行配置，普通通知按该会话的名单封装，处理 SDK 回调。CMD743 解出的内部命令按实际头长、序号和 CRC 核验后走原业务入口；CMD744 只交 SDK 处理。登录时保留原始客户端版本。请求事务编号取 TCP 外包序号，同步样本中内包序号为 0。
- 独立运行组件在 _tmp/tss-analysis/native-package。native/dproto85/build.ps1 接收 32 位编译器、适配 DLL、配置目录和新输出目录。服务端按照数据库目录下的 dproto85/session.exe、libantisvrimport.dll 和 tss/ 三份配置加载。组件和私有配置不提交；隔离库继续独立于 runtime85。
- _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-141316，运行主工程 Release、不加载客户端兼容层。原客户端重新显示三个角色，二级 test 在赛丽亚房间恢复任务追踪「冒险开始」。14:15:29 收到 CMD743，SDK 解出 CMD35（内部序号 0，7 字节），服务端接着发 NOTI22。后续收到 CMD744、742，14:17:56 从游戏菜单正常退出，服务端响应 CMD3 并记录 DISCONNECT。无遗留 SDK 会话目录。最新 Release 零警告零错误。尚未部署正式实例。

- 原文中临时包 _tmp/tss-analysis/native-package 已迁至 artifacts/dproto85。Native85Server.csproj 在该包存在时把明确列出的五个文件复制到 Release/Data/dproto85，和部署工具的构建目录结构一致。3 份配置与发布输出逐文件 SHA-256 相同。NativeProtocolSelfTest 增加有自定义键码时的真实 CMD29 学习回复断言。NativeTownSlotWireSelfTest 增加 CMD329 后在新连接进入游戏时两棵技能树的 PVF 默认指令断言。最终 build、wire、services 均退出 0，wire 标识 86f3c72c7cff486aa13966e424d73565，services 标识 418ab3cec42044819804f68d0c9881ec。日志分别在 _tmp/lorien-20261121/events-wire.log 和 _tmp/static-repair-20261119/services.log。
- _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-143018 使用刚生成的 SDK 包和已接任务的隔离库。在城镇打开选单、游戏设置、系统，看见「使用扩展技能栏」已选中。点击取消并储存，14:38:59 客户端发 CMD197，服务端提交成功。只读检查测试前后两个 SQLite 文件，同账号选项 14 的 16 位值由 1 变为 0。隔离测试结束后原客户端 INI 的摘要与备份一致。
- _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-144709 从上轮存档副本重新登录，系统设置中的扩展栏未勾选。重新勾选并保存后六个快捷键立即恢复，14:52:58 CMD197 提交成功。右击装备槽短剑，物品进入背包第一格，再右击穿回；两次 CMD19 均为 0/9 → 3/11、error=0。鬼斩从 A 拖至 S 后图标即时换槽，15:05:51 收到 CMD28 并返回 4 字节成功应答；音效尚无录音证据。点击场景邮箱后打开收件箱，CMD96 和 NOTI97 成功。拍卖行和「我的拍卖」页面能打开，空列表 CMD189 已返回。这两项仅验收了界面打开和列表。
- 最后只读复核，账号选项 14 已回到 1。赛丽亚房间的这次鼠标操作后，隔离库仍为 1/1、474/234，同一连接没有发 CMD36。原始门区实机走出的验证仍待处理。测试已结束，客户端 INI 再次与独立备份一致。

### 11 月 23 日　宠物页可邮寄饲料的寄送和领取

- 85A mailbox_helper_runtime.cpp 的 ReqDBSendNewMail 接受物品空间 7，从宠物背包校验并扣除物品。NativeMailStore 之前只处理主背包。接入已有的宠物饲料领取逻辑，单封和批量寄信共用 PVF 绑定、包装、堆叠及邮资校验，批量记录保留来源背包和槽位，ServerHost 更新寄件人正确的背包页。
- NativeMailSelfTest 在换版 PVF 中把允许邮寄的普通物品改成宠物饲料。原普通背包发信和原普通邮件领取继续按储存类型拒绝。新建隔离账号从宠物页先寄 2 件再批寄余下 3 件，两次各扣 1000 金币；收件方实际领取后在宠物页同一槽读到 5 件。原 PVF 的商城饲料 24 使用 [trade] 绑定，仍按原版禁止邮寄。本项只覆盖饲料，宠物个体与时装需要独立的所有权数据。
- verify.ps1 -Stage inventory-mail 构建、背包和服务套件均退出 0。_tmp/static-repair-20261119/selftest-inventory.log 的标识 6cfc7db1d50b4a6d9bf797c4c7e33b8b，selftest-services.log 的标识 5db196beebaa492aac92eadad3612e98。未部署。

### 11 月 23 日　城镇入口数值和客户端日常维护

- NativeTownCatalog.cs 按 town_script.cpp 的 ScanInt 接受十六进制整数词元，覆盖区域 ID、入口坐标、职业条件、任务列表及小地图矩形。NativeTownTravelSelfTest 将独立 PVF 中艾尔文入口的 X 改为类型 3 的 511，新归档产生新的出生位置，旧归档继续读原值。Release 和 foundation 退出 0，日志 _tmp/static-repair-20261119/selftest.log，标识 f8cfe491da8845f59733ba92d716b4ae。
- ServerHost 在 READY 行记录 SDK 配置状态。tools/run-native.ps1 和 native_client_compat.py 在服务端有原生 SDK 时保留原客户端收发途径；旧实例使用原有启动参数。tools/tests/native_client_quest_carrier_test.cjs 新增验证原生模式下不替换出站函数。测试脚本此前把新增条件的闭括号截去导致失败，修正测试片段边界后，verify.ps1 -Stage compat 的三项均通过。普通客户端的实测与带兼容组件的启动方式仍分别记录。
- tools/clear-client-dumps.ps1 只枚举目标客户端 Run 根目录的时间戳 .dmp.z 及 Thread 时间戳 .dmp.z，按修改时间保留最近 14 天，跳过重解析点。首次发现 170 个，预览命中 158 个，实际清除 158 个，留下 12 个，再运行命中 0 个。已在 Codex 建立每日 04:00 的清理任务「清理 DNF 客户端旧转储」，自动化 ID 为 dnf。正式服务本轮未部署。

### 11 月 23 日　城镇区域覆盖和技能学习表的数值读取

- NativeTownCatalog、NativeTownTravelSelfTest。原生 town_script.cpp 用区域编号赋值，后定义的区域替换前一次完整记录。以同编号追加艾尔文入口并把 X 改为 511，换版后产生新出生坐标，旧归档仍返回原坐标。foundation 退出 0，标识 a6106854a7944288a368d928ca70bb21。另核对 NativePvfArchive 在分词时已将十六进制的 Type 归一化为整数，EncodedType 保留原类型。因此前一批对类型 3 的显式接受本身没有改变此处的十六进制行为；本次修复的拒绝来自重复区域。
- NativePvfArchive、NativeSkillLearning、NativeSkillCatalog 与 NativePvfRuntimeSelfTest。原生 skill_script.cpp 用 ScanInt 读取学习费用、职业适性、分组、固定等级和可改键设置。服务端改为按同样的规则截断有限的小数，并用已解析的职业适性表确定分组。隔离换版把真实女鬼剑技能的费用写为 7.75，单级与两级的业务报价分别为 7 和 14，旧快照仍为 15。此次换版断言核对报价，角色钱包未参与。verify.ps1 -Stage resource-checks 构建及三项回归退出 0。日志目录 _tmp/static-repair-20261119，services 标识 43c9e0fc990b44cd88908dfba5b07844，town-skills 标识 1a12ac28015c4f6db9e89b57ced9844c，pvf-runtime 标识 dc6234dc1b2a4b598ef9af1c03b25d2b。未部署。
- NativeSkillBuySelfTest 另在已有角色上先学一级，再换用技能分组 4.75、学习费用 23.75 的隔离归档。再次学习保留原技能槽，重新开库确认等级为 3、SP 实扣 23。build、skills 通过，标识 4cda927a4eda43f3871e250b076b37cc。

### 11 月 23 日　原始房门判定与寄信失败回包

- 原始客户端与服务端的测试记录在 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261123-164828。关闭任务提示后点击地毯下沿，服务端只收到入场位置，原始位置保持 474/234，未收到 CMD36。随后用 gate-spawn.py 只改变测试 PVF 中 town/elvengard.twn 的出生 Y，(f)gate.map 和 (r)gate.map 的原始门区都保留。appearance-20261123-170322 中服务端出生 Y 为 328，但原始客户端入场上报后存档 Y 为 234。appearance-20261123-172059 中两端使用同一测试配置，实际存档为 474/328，客户端仍未请求换区。这些试验未复现从外部跨入原始门区的动作。正式 PVF 未改动，对照客户端独立副本的原配 PVF 与 INI 已归还并校验。
- IDA MCP 核对同 SHA-256 的目标 EXE，0x13A5940 调用 0x9C3A40 枚举当前场景的门区并检查任务条件，0x14DDE30 以左上含、右下不含的矩形检查角色本地坐标。0x13A5D36 会比较上一帧命中对象与本帧对象，0x13A60F4 保存本帧对象。目标城镇须通过 0x13A0E30，正常 CMD36 构包点 0x13A5E2E。隔离样本尚未取得越过边界时的两帧命中结果，房门实机验收仍开放。
- NativeMailStore、NativeMailSelfTest 按 85A mailbox_helper_runtime.cpp 的 ReqDBSendNewMail 调整寄件校验顺序。金币不足支付邮资和随信金币时返回 10，余额足够但附件格物品已变化时返回 17。12 职业逐一核对两种失败均没有投递邮件，随后的正确请求只扣款一次。inventory-mail 构建与两项回归退出 0。_tmp/static-repair-20261119/selftest-inventory.log 标识 0b4af7bd77ee4652be27c3eb75c8f0e6，selftest-services.log 标识 db5d170e37e04067818c55eca6856415。未部署。

### 11 月 23 日　赛丽亚房间内的位置通知

- appearance-20261123-175059 的两端隔离配置只改出生 Y 为 323，位于原始门区边界外一个单位。read-town-gate.py 以只读句柄核对场景成员、当前角色坐标、上一帧命中指针和两个门区。actor 在场景成员表内，坐标 474/323，普通出口 330/324、宽 289、高 24，上一帧未命中且无等待中的请求。单击方向键后坐标仍为 474/323，本轮尚未观察到跨界，gate-samples.jsonl 的初版 last_sent_xy 字段读到了错误的实例，已用核实过的角色坐标读取函数 0x9E9890、0x9E98A0、0xAC5B60 对照修正。
- 原生 game_world_transition_runtime.cpp 0x86C5706 保存位置并按角色可见性发送 NOTI22，area_runtime.cpp 的 Area::insert_user 对 [gate] 私发 NOTI24 后直接返回，位置广播没有该区域的收件人。参考 VM 的 linus-101-to-102-protocol.log 第 229 行见门内 CMD743，第 253 行正常发出 CMD36，第 259 行是出门后的位置通知。ServerHost、NativeWorldSessions、NativeDungeonPublication 已区分私有入口与普通城镇。普通区域的可见角色位置送到同频道同区域的成员，源或接收方离开再回来会丢弃旧通知。
- NativeProtocolSelfTest、NativeNetworkDungeonReturnSelfTest 与既有 NativeTownDirectionWireSelfTest 覆盖门内位置落库、门内无 NOTI22、普通区完整坐标/方向/context 字段、同区投递和旧位置丢弃。最终 build 与 wire 均退出 0，_tmp/lorien-20261121/events-wire.log 标识 a9872e6c1a56477fbbd35dcb323114d9。当前没有把这项差异定为实机无法出门的根因。正式服务未部署。
- 修正后的实机对照 appearance-20261123-183940 与 appearance-20261123-185438 均在两端的隔离 PVF 中将出生 Y 设为 328，原始地图门区保留。客户端实际报告位置 474/328，服务端记录 CMD35，门内无 NOTI22。observe-town-entry.py 在进入选角前就绪，首次城镇更新时返回的目标 1/0 与客户端缓存的门区相同，故此次未到达目标资格检查，也未发 CMD36。对照证明出生在门内无法替代从外跨入。5 份可重建的临时 PVF 已清理，其 SHA-256 与大小在 spawn-fixture-hashes-20261123.json，夹具生成器、网络日志和只读样本保留。配套客户端原 PVF 摘要再次核对一致。

### 11 月 23 日　决斗场频道和佣兵 PVF 配置

### 11 月 23 日　普通决斗匹配队列

- 11 月 24 日复测纠正两处参考差异。实机 appearance-20261123-224606 报玩家已满。EXE 0x4EE6F0 将范围写作 u8、模式写作 u16，0x659D23 取面板范围。读取普通客户端的模式列表，范围 0 对应频道内模式，范围 1 对应四种一般匹配，1 对 1 请求为 (1,0)。首轮回归沿用了重建参考的范围 0，已经修正。appearance-20261123-231920 中成功 ACK 后虽出现 SEARCH，但同时弹出「配对失败」。核对 0x613080、0x60EA80 及 dstr.dat 的 FILE/103 资源，状态 1 取完整编号 36390「配對失敗。」，状态 3 取 36391「超過配對時間。」。成功 ACK 本身能启动搜索，去掉了多发的失败通知。
- 最终普通客户端在 appearance-20261124-001307 完成实机验收。35 级角色进入希罗克 53 频道，00:27:50 点击 1 对 1 游戏开始收到人数列表和成功应答，仅显示 SEARCH，00:28:43 手动取消后重新显示游戏开始。最终 inventory-mail 退出 0，双账号服务套件标识 d7b0ecb096ba43d98b4c93c3966e52e6。双方确认后的建房、选图、加载和战斗仍待接入，未部署。

- 参考 integrated_matching_runtime.cpp 的 CMD518、519、564、565、566 和通知 501、503、504、506。NativePvpMatchingRules 按归档读取 etc/matchingmode.etc 的模式、人数、席位，NativeMatchingQueue 按频道和角色会话维护单人排队、取消、模式更改、成员配对和断线清理。NativeMatchingPackets、NativeWorldSessions、NativeDungeonPublication 和 ServerHost 已接入收发。
- NativeTownSlotWireSelfTest 使用两个独立的加密 TCP 客户端验证普通频道类型 8 的人数查询、重复入队只计一次、取消、两条连接收到同一令牌与两个不同 UID、配对后等待人数清零、对手断线取消。build、inventory、services 通过，服务专项标识 4c1a00d97d2b460c9a72ba76c60201d8。实机频道入口已确认。新排队应答未在普通客户端复测。双方确认之后仍缺少决斗房间创建及开始战斗的实现，现走原参考的建房失败取消分支。正式服务未部署。

- 普通客户端实测：二级角色能打开决斗场模式选择页，选择一般决斗场时客户端提示等级 35 以上才能进入。35 级隔离角色由 NativeExperience.Add 按当前 PVF 升级，重新进普通频道后点击一般决斗场，进入 53 频道（environment 8），角色及决斗界面正常显示。日志 appearance-20261123-202530/server.log 中普通频道先回复 CMD195，53 频道随后完成登录选角，点击 1:1 游戏开始后按顺序收到 CMD566、CMD518。该版本两条均落入未实现分支。此结果未验证成功配对或战斗。

- NativePvpChannelRules、NativePvfRuntimeSelfTest。85A pvp_channel_list.cpp 和 mercenary_system_script.cpp 均按 ScanInt 取数。模拟端在决斗频道行和佣兵等级行统一使用相同整数转换，修复传入有效小数时整行被跳过或新快照被拒绝的问题。在隔离 PVF 将频道 52 强化修正改为 0.75，发布后的业务修正值为 0；把佣兵起始等级由 70 改成 65.9，新版本读取为 65，旧版本仍为 70。构建及 resource-checks 三套回归全部退出 0，services 标识 d5b1a97e1bd74f079ad2166284a7658f，town-skills 标识 ef16e01767c5433d98efb65b86ece344，pvf-runtime 标识 73f651576127489198aed088c1f47f0f，日志位于 _tmp/static-repair-20261119。决斗场实机入口尚待验证。本轮未部署。

### 11 月 24 日　双账号决斗建房、选图和战中断线

- NativeMatchingQueue、NativePvpMatchingRules、NativePvpArenaMaps、NativePvpRoomPackets、SessionReports、NativeWorldSessions、ServerHost。双方完成 CMD564 确认后，从该频道房间池分配房号，向双方发送真实角色资料和登记的 UDP 信息、座席、准备状态、匹配完成以及同一地图的 NOTI45。房间通知绑定选择会话与匹配令牌。依据为 integrated_matching_runtime.cpp、pvp_room_create_runtime.cpp、pvp_room_start_runtime.cpp 和 set_ip_dispatcher.cpp。
- 决斗房间绑定配对时的地图规则。NativePvfRuntimeSelfTest 通过匹配定义、地图索引和对战地图表的隔离换版验证，旧两人组仍启动普通战斗，新三人组只收到新池的地图 2 和死斗模式 5。原始配置下普通地图索引从 PVF 顺序和开放标志计算。
- NativeTownSlotWireSelfTest 的两个独立 TCP 会话分别确认，同一人重复确认不会提前开战。开战后房主断线，对手收到离场席位与原因、一次排名请求、空席位、转移后的房主座号。最后一人离开才归还房号。依据为 PvP_Room::Disconnect、set_seat_state 和 pvp_request_pvp_rank。双客户端画面、玩家操控、最终积分及奖励结算仍待验证。正式服务未部署。
- 最新 resource-checks 构建零警告、零错误，全部退出 0。日志位于 _tmp/static-repair-20261119，services 标识 0e149308889e499cb401b029e42ce107，PVF 换版标识 a96201caf4f140eea4ba824cb7379d85。

### 11 月 24 日　决斗房间通知和普通死亡请求

- NativePvpRoomPackets、NativeMatchingQueue、ServerHost 与 NativeTownSlotWireSelfTest。按 SendCreatorRoomPackets 和 make_room_info 核对 NOTI41，单房通知含两字节房间数量及 45 字节房间记录。两条加密连接核对八席、后续房号和 NOTI11 的内外网地址、各自 UDP 端口、NAT 与 MTU。
- 按 pvp_room_die_charac_runtime.cpp 和 pvp_room_state_machine_batch028.cpp 处理 CMD55。两账号各打一局测试房主直接断开、另一局房主被击败再断开。双方收到 NOTI46 的死亡席位 0 与击杀席位 1，重复上报收到错误 18，房主断开后对手整局只收到一次 NOTI49。验证为普通一对一队伍模式的隔离加密回归。接力、死斗、排名结果和积分发放仍开放。
- verify.ps1 -Stage inventory-mail 返回 0，Release 零警告零错误。日志 _tmp/static-repair-20261119/selftest-inventory.log（6f4c2cb08b774e2684c3ac6231d68bbf）、selftest-services.log（59f1aca2922e4add8df9170039e8d545）。未部署。
- 客户端旧转储任务 dnf 已启用，每日 04:00 清理 14 天前的时间戳 .dmp.z。11 月 24 日再次手动执行 tools/clear-client-dumps.ps1，命中 0，剩余 12 个共 192 字节。

### 11 月 24 日　普通决斗排名上报与角色统计

- NativePvpResult、LocalStore、NativeMatchingQueue、ServerHost。CMD58 按 packet_dispatcher_res_pvp_rank.cpp 读取 11 个有符号 short、10 个 int、2 个尾部 short。普通战房间发起排名请求后，每名在席成员可上报一次，数据库事务完成后才给席位登记结果。依据 PvpResultType::AddNewResult 将角色的 33 个 int 持久化，首份保留原下标 22，后续只平均 6..20，再增加场数。旧角色首次上报时建立记录。排名积分、胜点和发奖仍待接入。
- NativeTownSlotWireSelfTest 两条独立连接验证提前上报没有记录、对手的统计只写自己的角色、重复提交不同数据保留第一份，重新打开 SQLite 按原字段顺序核对正负值。另检查两场统计的整数平均和八字段总分。最终 verify.ps1 -Stage inventory-mail 退出 0，日志 _tmp/static-repair-20261119/selftest-inventory.log（ebf95479acc74cb6b9a8cc165601f16d）、selftest-services.log（de59da56cfed46b88da2db17123c55f4）。仅隔离数据库运行迁移，本批未部署。
- 后续依据。pvp_room_state_machine_batch028.cpp 的 10000 毫秒计时从收到第一份不完整上报开始，超时执行 check_recv_pvp_rank 检出缺报者。send_pvp_end 的积分和排名奖励见 pvp_room_runtime.cpp。等级阈值来自 CDataManager::set_pvp_grade 加载的 Etc/pvp_ref.etc。城镇简略信息发送的是角色已保存的 PvpResultType[5] 而非即时重算等级。环境 8 同时属于综合匹配频道与胜点频道。
- NativePvpGrades、NativePvfResources、WorldState、WorldPackets 等已接入入城 NOTI48。依据 game_manager_world_lists_runtime.cpp、CUser::send_pvp_record、CUserCharacInfo::get_pvp_grade。IDA MCP 在原生客户端核实 0x5A67D3 登记 0x30 的 reader 0x59A2C0，该函数依次读 5 个 int 和 2 个 byte。选角包按角色原胜负数、积分、段位和状态下发，段位上下界取当前 PVF。换版专项修改第一段位阈值后，原记录的通知和第二段位起点同步改变，旧快照仍为原值。加密重登用非零已存战绩验证通知全部字段和 NOTI124 之前的发送顺序。
- resource-checks 与包含最终重登断言的 inventory-mail 均返回 0。PVF 标识 058985abfe1841d0a1bd4a4724ac0cf1，最终服务标识 68fd825cc00b4c1baca32bc46930b28d，背包 f0bbdec6606e411da3928969005ba9ae。日志目录仍是 _tmp/static-repair-20261119，正式实例未部署。

### 11 月 24 日　决斗上报写入失败和 SDK 会话退出

- ServerHost、NativeTownSlotWireSelfTest 对 CMD58 记录写入失败保留当前连接和重报资格。隔离 SQLite 触发器拒绝首次写入，解除后同一连接重报成功，计数为 1，两个角色统计独立。
- NativeDprotoSession 对工作进程退出后删除临时目录时的 Windows 共享冲突或锁冲突进行有限重试。4 次以往实机退出日志中都出现了 tss_win.log 占用。_tmp/static-repair-20261119/verify-sdk-cleanup.ps1 启动真实本机 SDK，会话正常退出和刻意额外持有日志句柄 400 毫秒的两种情形均成功回收整个新目录。日志 _tmp/static-repair-20261119/sdk-cleanup.log。尚未确认先前 4 次占用者的进程身份。另行清理 4 个旧目录的命令被执行策略拒绝，目录保留在系统临时目录，与客户端 Run 下的 .dmp.z 独立。
- 最终 inventory-mail 退出 0。服务标识 1491982fd7c8447cadce29b7df191614，背包标识 6d18e56f8dba4e388d145d873ae6a7ad。build.log 零警告零错误。未部署。

### 11 月 24 日　新进频道角色读取现有决斗房间

- NativePvpRoomPackets、NativeMatchingQueue、WorldPackets、ServerHost 对照 CGameManager::SendPvpList 和 PvP_Room::make_room_info。进世界时下发本频道真实房间列表，环境 15 按原入口省略；房间号顺序、战斗状态、房主和 8 个席位由当前房间生成，使用与创建通知相同的记录格式。NativeTownSlotWireSelfTest 用第三个隔离账号在另两人的决斗开战后进入频道，读取其房号、战中状态、房主和两个在席 UID。
- inventory-mail 返回 0。日志 _tmp/static-repair-20261119/selftest-services.log（1744bf6610e64b3887278285745c0125）、selftest-inventory.log（9a9c04f5541a4c5c861dd0725a6741c3），本批未部署。决斗排行奖励、计时踢出缺报者、双端实际战斗尚待完成。

### 11 月 24 日　普通客户端购买三种商城商品

- 使用当前 Release 和隔离存档启动目标 DNF.exe，希罗克 11 能看到三个角色。选择 35 级鬼剑士 test，实际看到赛丽亚房间、人物和「冒险开始」追踪。本次键盘轻按和点击引导箭头时角色仍在 474/234，窗口内未观察到跨入门区，服务端仅收到入场 CMD35。没有据此判断玩家走到门口时的结果。
- 通过普通商城界面逐笔确认三件各售 1 金币的商品。9004 显示获得 100 个复活币，10905 显示获得一个「100万金币」物品，20003 在系统消息显示获得 1000 个宠物饲料。服务端 CERA_SHOP 三次 success=1 replay=False，隔离库三张收据、钱包由 210 变为 207、付费复活币 100。10905 的收据内物品编号 690001790。实机 Go 按钮与 F2 的轻按测试未产生房门跨界证据。10060 和 10000 仍只有隔离网络回归。
- 日志与隔离存档位于 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261124-114205。测试结束后确认 DNFServer.ini 和 before.ini 的 SHA-256 相同，试验锁已释放，正式服务 PID 10352。当前工作区未部署。商城打开后客户端另发 CMD621（行动点事件），该命令目前未实现，三笔购买均独立成功。

### 11 月 24 日　综合决斗战绩与查询

- LocalStore、NativePvpResult、NativeMatchingQueue、NativeWorldSessions、NativePvpRoomPackets、ServerHost。按 integrated_match_pvp_score_runtime.cpp、db_integrated_match_pvp_score.cpp、inter_integrated_match_pvp_score.cpp 接入逐角色 14 项计数，CMD371 在同频道解析世界 UID，返回 13 项公开计数。历史胜场只用于首次建行。普通个人战和队伍战的成员完成上报后，在保存最后一份报告的同一事务记录双方胜负。按原生席位确定胜方，1v1 连胜独立于最高连胜，未证明来源的 PERFECT 保留原值。多杀计数采用 85A 可运行参考源码明确标为重建的规则。
- NativeTownSlotWireSelfTest 在第三方退出后由对手查询胜者与败者。提前查询所有计数为 0，缺失 UID 错误 3，胜方一胜、最高连胜一次，重报后不增，败方仍为 0。verify.ps1 -Stage inventory-mail 返回 0，服务日志标识 d454777284bb407c8383e46d3d6f0523，背包标识 fe926f8146fa4197935a1b72d06cbd60。尚未部署；本项不包含胜点钱包和 NOTI47 结算窗口。

### 11 月 24 日　普通决斗胜点和段位经验

- NativePvpBattleRules、NativePvpRating、NativePvpGrades、NativePvpChannelRules、NativeMatchingQueue、NativePvpResult、ServerHost 与房间发布。按 PvpUserTable、PvP_Room::CalcuateVictoryPoint、CUser::add_pvp_result 和 update_pvp_point 计算普通个人/队伍战的名次、可消费胜点和段位经验。房间使用配对时的频道设置和段位、扣分表，期待胜率使用开战席位和双方等级。胜点只在原生胜点频道发放，胜负与金额在同一 SQLite 事务提交后按席位发送 NOTI48。
- 希罗克 53 的一对一加密回归观察到胜方钱包加 4、败方加 1；新手胜方段位经验加 700 并升至 1，败方原有经验为 0。通过注入第二名玩家的钱包写入失败，验证第一人的金额及综合统计回滚；重报后仅结算一次。inventory-mail 返回 0，服务标识 e3293172c5a1481ab6ac910bcac05bc1，背包标识 65d2e590dee54b3f9b7d04a9f9721ade。另在隔离 PVF 将频道 53 的类型从 0 改为 1，10 段扣分比例从 50 改为 20.75，原生 ScanInt 截为 20。两版同一原始扣分 -1000 依次得 -314/-179，新版开活动 54 时为 -89，9 段受保护。resource-checks 退出 0，PVF 标识 ef36b912025243918d324cc0059b64e8。
- 用 IDA MCP 定位可运行 VM 的 PvP_Room::pvp_reward 为 0x8456EB0。其最后两次 put_byte 分别写晋级任务标志及接力击杀数，随后直接 finalize/send。客户端注册点 0x5A67C3 对应 NOTI47 reader 0x593EE0，在这两字节后还读取一个 int，传入事件 25，0xB1EA90 在一种获胜任务分支中用该值执行整除判定。工作区收发层对短包会附加 4 字节校验尾。该额外读取的业务来源待核实，不自行猜测。普通 GUI 结算、晋级任务和超时缺报仍待完成，未部署。

### 11 月 24 日　普通战结算结果和双方关闭结果

- NativePvpRoomPackets.End、NativeMatchingQueue、NativePvpGrades、WorldState 和 NativePvpResult。按 VM 0x8456EB0 生成每人自己的 NOTI47，包括可消费余额、段位变化、同一排名、每人当前 PVF 上下界、最佳击杀者、接力标志及晋级任务状态。等分保持原席位顺序。未额外追加来源不明的 int，保留原生 finalize 的完整性尾部。原生 pvp_mission/mission.lst 和相应 .msn 的 kind 27、[within]、段位及胜率条件参与普通房间晋级判定。公平频道任务完成、可选事件和完整任务列表另计。
- NativeMatchingQueue、NativeWorldSessions、ServerHost。普通房内双方确认 CMD57 后，依据 packet_dispatcher_derived_batch040.cpp 恢复等待状态、转交胜方房主并向该频道广播 NOTI42。两名玩家和第三名旁观角色验证相同房号、状态和新房主席位，一人重复确认和结束后重发旧报告均无再次结算。
- 首轮构建遇到 ranking 局部同名已修正。最终 inventory-mail 构建、服务与背包回归通过，服务标识 8b8687041a6f41b0bac3742c592f0cf3、背包 a90ecf4fdbc3450e806f7bb21adc2cfb。核对席位、每人余额、积分、最佳击杀者、末尾字段与一次性奖励。均为加密 TCP 验证，未部署，双图形客户端实测及缺报超时仍待完成。

### 11 月 24 日　缺报与关闭结算窗口的原生时限

- NativeMatchingQueue、NativeWorldSessions、ServerHost、NativePvpResult。第一份有效排名报告落库后，缺报时限为 10000 毫秒。到期仅移出未交报告的成员，保留其网络连接；按实际留下的成员结算，并将已提交的战斗统计计数保留为一次。首人关闭结果后，另一个独立的 10000 毫秒时限可结束仍在等待的结果窗口。房间和阶段变更时取消旧计时器并校验代数。依据 pvp_room_timer_callbacks_runtime.cpp、pvp_room_state_machine_batch028.cpp 与 IMatch::GetEndPvPResultTimeout。
- NativeTownSlotWireSelfTest 两局真实加密连接分别验证缺报者可以原连接重新排队、只有上报者获结算，以及两人都上报但仅一人关闭窗口后按时回到等待状态。inventory-mail 退出 0，服务标识 5b4d81f4814443208dcb4af66cd6d657，背包 176044b85f054274a71ca39e6b8c6320。额外将 PVF 晋级任务 128 的段位与胜率条件换版，分别验证门槛、已完成状态和旧版隔离，resource-checks 通过，PVF 标识 e43e96aee6fe4c62b01657525f116786。未部署。

### 11 月 24 日　原房间继续下一局

- NativeMatchingQueue、NativePvpRoomPackets、ServerHost、NativePvpRating。按 DisPatcher_SetPVPReady、set_ready_state、check_start_state 和 check_team_pvp 接入 CMD53。普通成员准备或取消会广播席位状态；房主在对方尚未准备时收到 22，缺少另一队时收到 14。双方准备后复用原席位并按新局生效的 PVF 重新抽图，以新局在场成员、最新段位和人数计算结算。
- NativeTownSlotWireSelfTest 在原房间完成第二局，核对同一开战地图、独立的排名请求与结算通知及累计两胜两连胜。修正了一处与既有 ready 本地变量的命名冲突后，inventory-mail 返回 0。服务标识 180393342c314da496f68c1ce9988c6c，背包 8b8b1f686d64484f9c1b12a89258ce3c。未部署，普通图形客户端仍需验收。

### 11 月 24 日　两份普通客户端同时进入匹配

- 隔离数据目录 appearance-20261124-131707。通过原生 LocalStore 创建独立账号及女鬼剑 DuelPeer，使用测试经验升级到 35，在副本存档中采用已完成教程的标志；男鬼剑 test 使用原有 35 级存档副本。同一台机器正常启动两份目标 DNF.exe，两窗口分别成功选角、进入希罗克 11、经决斗场菜单进入 53 并点击一对一搜索。进程 12996、3188。本次无原存档写入。
- 13:27:09.612 服务端向两个会话各发送 11 字节的 NOTI501。两端保持连接，实际仍显示 SEARCH，日志无 CMD564。本轮尚未进入决斗房间及结果窗口。IDA 客户端 0x612E60 注册 501 reader 0x60F9D0，该 reader 确实依次读 u32、u8、每人 u16/u8，处理完调用 0x60F7D0。该函数受 UI 0x35 的状态及匹配对象字段控制，不能仅凭正文长度确认客户端接受了对手。后续须核对确认前所需的对手资料、连接通知及状态切换。试验已结束。

### 11 月 24 日　同频道世界角色资料

- 客户端上轮保存的 DNFServer_Protocol.log 在 13:27:09.622 记录完整收到 31 字节的外层 NOTI501。NativeWorldSessions、ServerHost 根据 world_entry_channel_runtime.cpp（reach_game_world、send_AllBasicInfo）、game_manager_world_lists_runtime.cpp 和 game_world_leave_runtime.cpp 补入频道可见玩家的 mode 0 基本资料及 NOTI6 离开通知。包括赛丽亚私有门区的玩家；城镇位置与频道资料有不同收件范围。只在角色加载成功后登记在线，接收队列绑定选角身份，后续入场使用当前业务状态和当前资源。
- NativeTownSlotWireSelfTest 确认两个加密连接在建房前都持有对手 UID 的基本资料，并能收到退出通知。inventory-mail 退出 0，服务标识 63565767b8d64e939b6fe8ec187599bd，背包 c03bbb81ea164d2788c4fa577e0a0b8c。修复尚待双窗口复测，未部署。

### 11 月 24 日　实机搜索窗口和名单时序

- appearance-20261124-134513。目标双客户端均收到新加的对手基本资料，仍停在 SEARCH。对本轮两个游戏进程只读采样得到名单 token=1、匹配阶段字段为 0、UI 53 实例数 1（matching-state.log）。客户端 0x60FA21 写入 token，0x60F800 检查 UI 53 后直接返回。由此可确认 NOTI501 已由两个客户端各自消费，继续广播名单无法启动搜索窗口的倒计时。
- IDA 在 0x60FC30/0x60F985 核实 NOTI502 调用 0x6168F0，启动搜索窗口内 5000 毫秒计时器；随后 0x61BAF0 清理旧令牌和旧分队。0x617210 在计时到期关闭搜索，窗口关闭回调 0x616AD0 再进入匹配流程。NativeMatchingQueue、NativePvpRoomPackets 改为真实成组时先发送 502，再发 501 安装新令牌，建房时去掉重复 502。NativeTownSlotWireSelfTest 验证两个参与者各恰收一次 502、501，顺序一致。inventory-mail 返回 0，服务标识 4c412c2586834ec0b92b5d3bdbc6ef12，背包 8eb54b3bf2b44661afeaaa5a9832c627。新版时序待实机复核，未部署。

- appearance-20261124-141342 已验证新版匹配。男鬼剑与女鬼剑在 53 频道各用独立客户端搜索；画面显示「配對完成」及倒计时，两条真实连接 14:31:58.394 和 14:31:58.413 自动发回 CMD564，随后进入同一酒馆地图。两端分别显示自己和对手的名字、头像、红蓝队及战斗计时。至此「一直 SEARCH」实机回归通过。本局等待倒计时结束，14:36:07.063 收到 CMD56，正文 32 字节。该分支尚未实现，无法结算。日志还见 CMD110 战斗心跳。原生 time_out 处理八个席位的 int 分值后发 NOTI49；继续补这一条实际触发的结束途径。

### 11 月 24 日　决斗战斗计时结束

- NativePvpRoomPackets、NativeMatchingQueue、ServerHost 和 NativeTownSlotWireSelfTest。接入原客户端的 CMD56，按 dungeon_pvp_dispatchers.cpp 和 pvp_room_timeout_runtime.cpp 读取八个有符号 int。普通队伍战按在席玩家的队伍总分、个人战按席位取最小值，八分完全相同则平局，首次判定后只请求一次双方报告。胜点、战绩沿用已验证的事务。
- inventory-mail 构建和两套回归退出 0，服务标识 07bdebb72834474b9536793681a08328，背包 3915bc94d1f248ff92af760e4ade0926。追加验证同房第二局超时在非等分下产生胜者，第三局等分时发平局并避免重复结算。正式服务未部署。

- appearance-20261124-144139 普通双客户端平局实机验证：14:54:58.904 收到 32 字节 CMD56，双方收到 NOTI49，两个真实 SDK 会话各发 CMD58（均 66 字节）。服务端向双方发送战绩和结算通知，两名角色各落库一场、胜点各 1、段位经验 0。实际看到战后「寻找其他对象」「进入大厅」选择。点击进入大厅后出现蓝色背景并未回到大厅；当前两端发送的命令为 CMD364，服务器日志为未实现。本次只验收到战后选择和入账。两个进程已退出，INI 与试验前哈希相同，正式服务未部署。

### 11 月 24 日　战后返回与另找对手

- NativePvpRoomPackets、NativeMatchingQueue、NativeWorldSessions、NativeDungeonPublication、NativePvpGrades 与 ServerHost。CMD364 读取客户端的单字节选择，按 CFairMatch::OnAskRematch 及实际 EXE 的 NOTI311/314 接收入口，通知成员结束结果展示并广播选择。关闭结果时，“进入大厅”归还席位并发区域和城镇状态，“寻找其他对象”另发 NOTI315。重赛次数门槛读取当前对局绑定的 Etc/pvp_ref.etc。此批的双账号加密回归验证进入大厅后重新排队、另找对手通知及双方的原城镇行。inventory-mail 返回 0，服务标识 82824d00171e4c80abe99dc98044ac87，背包 64e0cb93c8214d5a893978696415e38b。之前实机确认的是战后菜单，返回行为待使用本次构建复测。

- appearance-20261124-151847 复测通过双方战后返回。两个普通客户端再次匹配进同一图，15:34:35 收到 CMD56，双方完成上报并收到结算。15:35:18 两端提交 CMD364，服务端发 NOTI314 和 311；15:35:19 两个客户端各自发送 CMD57，随后分别收到原城镇 NOTI24 和世界状态。两窗口实际显示希罗克 53 的赛丽亚房间、35 级角色和可用的一对一「游戏开始」。当前已实机验收普通一对一的匹配、建房、开局、超时平局及返回大厅。未实际验收击杀结束、接力、死斗、战后寻找其他对象或邀请重赛。本轮未部署。

- 同对手重赛增加 NOTI316 剩余场数，按对局绑定的 [pvp rematch] 计算。双方都同意且未超过上限时，同一对手再次开局不需要另按准备；一方改找对手时按其选择解散旧对局。新增两条独立连接的第三局验证，真实入场顺序、第二次结算后一场剩余额度、共同申请后直接开局、第三次结算后额度为零。inventory-mail 返回 0，服务标识 a568863fc4644837887d05492c50f857，背包 df6fa90e4d7849baa5ef405d0eb1ca3d。邀请同一对手仍为隔离验证。

- foundation 首轮在 NativeNetworkRecoverySelfTest 对「同频道自身唯一一条 mode 0」的旧假设处失败。已调整为先验证新成员的自发到场通知，然后严格按请求目标的 world UID 检查 mode 0 和 mode 1，两类请求均由对方会话返回。重建与完整 foundation 返回 0，标识 d6f2c0be9e7b46e69e48c3ebb75f206a。日志 _tmp/static-repair-20261119/selftest.log。

### 11 月 24 日　实机领取普通金币邮件

- appearance-20261124-155822 内仅给隔离角色准备 50000 金币启动资金，使用 LocalStore.SendMail 让 test1 给 test 发 7 金币邮件。普通客户端进入希罗克 11 收到新邮件提示，打开赛丽亚房间邮箱看到寄件人、金币金额和期限。选择领取后显示「您获得7金币」，余额从 50000 变为 50007，列表清空；独立只读连接核对 native_mail.claimed=1、实存余额 50007。
- 拍卖场登记窗口显示押金 10000、手续费 5%。药草位于快捷栏 4，拖入登记框未显示商品，尚未发出 CMD183。下一轮隔离准备将同一可交易药草放到原生消耗品页后复核登记。此次未部署。

- NativeAuctionCatalog、NativePvfRuntimeSelfTest。参考 server_parameter_script.cpp 的 [auction register item limit] 用 ScanInt 连续读取商品号和两个 Unix 时间。当前生效表在换版测试中以十六进制词元和 100.75、200.5 表示限制，严格开区间在 101 与 199 阻止登记，在 100 与 200 放行；旧快照仍无该限制。resource-checks 三项均通过，PVF 标识 7785acc0d22542928ac18d7b05e76644，服务 be138c2af45f429182cc7a5cf4403f32。未部署。

- appearance-20261124-162728 复核苎麻花叶（物品 1004）。普通客户端消耗品第一个格子正确显示 3 件，拖拽与点选仍未触发 CMD183。用同一隔离数据库及正式业务入口 RegisterGoldAuction 建立一件测试卖单，扣押金 10000。随后实机「我的拍卖→上架的物品」正确显示物品、起拍 120、一口价 180 和登记 1/10。通过客户端撤单后返回登记 0/10，并在邮箱收到拍卖场退件。普通客户端领取后，独立查库确认 65 槽恢复 3 件，退件 claimed=1、卖单数 0、金币 40000，符合撤单提示的押金处理。此处只由服务端准备上架，实机验证了查单、撤单和收取附件。客户端已退出，INI 校验恢复。

- NativeItemCatalog、NativePvfFixture、NativeMailSelfTest。可包装标志按堆叠物品和装备原加载器的 ScanInt 赋值，并按脚本顺序应用重复定义。测试在隔离饲料定义依次写入 0 和 1.75，实际可从宠物页寄送并由收件方领取。首次夹具因原归档没有该标签字符串而失败，已使用扩展字符串表的夹具并保留原索引。inventory-mail 返回 0，服务标识 7fd38e98b4264f3490dd127b541820d5，背包 318700252f16469588822444b5b025d2。未部署。

- appearance-20261124-173245 用只读客户端采样检查拍卖登记手势。IDA 中 0x10E8F40 检查登记窗口矩形，0x10E80D0 仅在鼠标携带物品（模式 2）时检查来源及物品编号，成功放入后 0x10E62D0 发 CMD182 询价，确认价格后 0x10E60B0 才发 CMD183。auction-drag.jsonl 捕获在背包坐标 488/301 携带来源 3、物品 1004、槽号 65；下一次采样已经在原地释放。目标坐标的采样均没有携带物品。日志未见 CMD182 或 CMD183 上行。现阶段不足以判断玩家手动拖放结果，本次未改客户端或放宽物品资格。观测器及测试客户端已退出，INI 恢复哈希一致。

### 11 月 24 日　宠物页可交易饲料的金币拍卖

- NativeAuctionStore、NativeAuctionBidStore、ServerHost、NativeMailSelfTest。参考 85A 的 Inter_AuctionResultAskRegistedItemNum：源空间 7 对应独立宠物背包。金币拍卖接入当前 PVF 允许包装和交易的饲料，挂单扣除宠物页库存，部分出售、撤单和到期的托管记录保留投递到宠物页的归属。普通背包和遗留托管物品沿用原有投递路径。
- 隔离 PVF 将可交易物品改为饲料，收件人已有 5 件；错误空间登记返回 145 且无扣款。将其中 4 件正确登记，押金 10000；另一角色用 50 金币买走一件，卖家撤销余下三件。两边实际领取邮件后分别在宠物页恢复为 1 件和 4 件。inventory-mail 退出 0，服务标识 3ec3a15eea824d5bbe8910e7be28b6a5，背包 1e5c984c2f1c40dba883e94175ef7b99。正式服务未部署。

### 11 月 24 日　一级角色提前退出后的赛丽亚任务

- NativeOpeningQuestWireSelfTest 增加全职业 1 级首房中断、教程结束位和全跳过位用例。首轮加密测试通过（wire，a774a0d833574826ba8b497856411fdc）。实测的客户端行为与测试主动构造接取请求要分别判断。客户端 0x137AD50 读取 CMD4 中的教程位编号并取最大值。最大值为 1 时会直接发送 CMD143(77,1)，跳过 0x137A3B0；最大值至少 76 时也跳过此入口。0x137A3B0 按职业将 4634 或 1016 交给原任务入口，前提包括教程位 39 尚未设置（标志数组 0x1F3FD90 + 39）和 0xB1CF40 检查的 16 字节记录数少于 20。测试已按 IDA 结果修正时序，重登录后在选角阶段发送 77，待最终回归。仍需普通窗口验证跳过后能否从赛丽亚接取。
- NativePvfResources 原先在每次发布 PVF 前强制运行仅供显式存档修复命令使用的首任务推断。任务合法地更改等级也会导致推断失败并阻止整代 PVF 发布。移除运行时对该推断的依赖；实际候选继续通过 NativeQuestCatalog 读取。NativePvfRuntimeSelfTest 将隔离 PVF 的女鬼剑首任务调至 2～80 级，检查新旧资源下 1 级、2 级的 NPC 候选。回归使用 _tmp/static-repair-20261119/verify.ps1，日志 selftest-pvf-runtime.log 与 _tmp/lorien-20261121/events-wire.log。未部署，正式存档未改。
- 最终验证：按原 EXE 的选角时序重建，wire 的 12 职业 × 2 条提前退出路径全部通过，标识 af6126f4ec1f4bddb78b2904c8c09a15。resource-checks 的服务、技能和 PVF 三组通过，PVF 标识 fb6c8934e6d04f08ac6caa894bbce150。未启动客户端。

### 11 月 24 日　提前退出后的普通客户端验收与出售计价

- appearance-20261124-184650 使用目前 Release、普通目标 EXE 和隔离数据库。1 级魔法师进场前仅保留教程位 1，已接与已完成任务均清空。客户端选角后自行提交 CMD143(77,1) 并进赛丽亚房间。赛丽亚委托实际列出「赛莉亚」，点击接受发 CMD31(1016)，再点 NPC 本人即发 CMD33，F2 标记已完成，点击完成发 CMD34，实际弹出 156 EXP、两组各 3 件消耗品和一双鞋。三次服务端处理均 error=0，独立读库确认完成位 1、活动任务空。该样本验证了已中断进度的恢复入口，中断状态由隔离夹具提供。
- 实机刚领取的皮革拖鞋可从背包右键穿上、装备槽右键脱下，两次 CMD19 的 0/10 与 3/16 槽位交换成功。NPC 出售一双到账 28。随后卖出 6 个苎麻花叶，客户端报价 180，旧版实际处理为 0，余额仍为 38。卖出的花叶进入买回页。客户端已关闭，INI 恢复并核对哈希。
- NativeItemCatalog、NativeTownEconomySelfTest：85A 的 stackable_script.cpp:2266 与 equipment_script.cpp:4875 均在解析结束后把未指定或为 -1 的 [value] 取为最后一个 [price]。修正两类物品的出售基价，保留显式零价。使用隔离 PVF 设置先 [value] -1 再 [price] 540 验证跟随换版。原资源 6 个花叶的出售事务现收入 180，余额由 38 变为 218，回购价 1180。Release 及 economy 回归通过，标识 7cdc5dd350e14e5f839af7b9430de799，日志 _tmp/static-repair-20261119/selftest-town.log。实机修正版复核待记录，正式服务未部署。
- 价格类数值统一使用 ScriptToken.ScanInt，最终 economy（afa3db3b84ef40bd9784346861d01ffe）和 services（758cc3b63a48436db3e1430a0aaa4d05）均返回 0。后两次实机（appearance-20261124-190307、190907）到达频道服务，桌面观测返回 foreground window did not report a process id，恢复窗口选择后仍然失败。未执行第二次售卖或女剑首任务，按流程结束隔离实例。
- 同一物品目录修正最低等级、堆叠上限和装备耐久，按 stackable_script.cpp:784、947 / equipment_script.cpp:3998、4054 顺序读取 ScanInt。隔离脚本追加小数上限和等级，修理夹具追加小数耐久，单修和全修均以变更后的耐久为限。economy 通过（15c9f2f461e44c64b906133784f00d60），foundation 在运行中。
- foundation 最终通过（919a1e8d0b654f7b9959ae9ebc7655bc）。另按 GetExpertJobTypeList、stackable_script.cpp 的 [expertjob only] 补入重复职业资格段替换、非空校验和数值 ScanInt。隔离 PVF 依次定义附魔师与炼金师，最后实际解析为仅炼金师 6 级；更新 NativePvfFixture、NativeTownEconomySelfTest，economy 通过（893cf7dabe2348a192ab5fd87f2f3602）。
- NativeCeraStore、NativeCeraSelfTest。85A 的 cerashop_transactions_runtime.cpp case 3 与 _processCreatureGift 在赠送饲料时走商城邮件，购买应答的宠物编号维持 -1。接入可以自购的普通饲料赠礼路径；测试实际由每个职业购买原生商品 20003 送给另一个账号，领取后由宠物页接收，付款方背包未变，重试不会重复收费、寄信或领取。inventory-mail 返回 0，背包 ab23d744ef714c71893db87d5ecb9421，服务 fcd8fd4cf2864b0fa11b29ef32b7c4d3。未部署。宠物个体另由专用邮件、宠物库存与所有权记录处理。
- NativeCeraCatalog 按 item_list_pvf_lifecycle.cpp 的 Load_Goods_File、SetCashShopItemFlag、ApplyNotStackableBuy 处理商品分组、按出现顺序施加的限制及跨文件 gift only。时装染色与时装币使用原加载器分组，同商品号按分组顺序覆盖。NativeCeraSelfTest 检查覆盖、限制范围和隔离 PVF 的小数胜点价格。最初改用小数金币价格使两条后续按整数原始字节改价的夹具失效，已将小数样本改为胜点并恢复金币改价。服务回归 1084f181e15443ff8118f879ab1c5d2e、技能回归 f79becd947fc442780a0dc7e161cb301 通过；PVF 换版测试运行标识 58fe011fbbf348dfaa2626c905e86948。
- resource-checks 三项最终均通过，PVF 换版运行 58fe011fbbf348dfaa2626c905e86948 已回收隔离目录，退出 0。
- 商城限购 PVF：核对 ScriptLoader::LoadScriptDaily、InfoDaily 构造与 GetCalcDay，第三列用于周期，末列是另一字段。NativeCeraCatalog 按 ScanTypeOrInt / ScanInt 解析数值。NativeCeraSelfTest 的隔离限购文件改用小数数量与小时、十六进制周期，实际下单验证改价、额度、活动起止、拒购及账本重放。inventory-mail 返回 0，背包 ca1c2df678b5481ebef4ff231f1107be、服务 14bd32ade5b34a658c5e831207dbb0b1，日志 _tmp/static-repair-20261119/selftest-services.log。本批未部署。
- 会员物品识别：NativeCeraCatalog 按 user_premium_load.cpp 的类型、明确物品列表与目标物品构建注册表。类型已有明确物品时，其目标物品仍可作为普通商品结账；没有明确物品时使用最终目标。NativeCeraSelfTest 的换版 PVF 验证两种分支及小数编号，普通商品完成实际下单。inventory-mail 退出 0，背包 ad9422c98c86416da27e6b2c7ed0d12b，服务 8724d444f2a347f6b1869eedcc62c729。本批未部署。
- NativePvfRuntimeSelfTest 使用已绑定的第三代快照，向隔离会员表添加重复物品，验证候选拒绝发布、相同无效内容只解析一次、原有租约仍可读。最终 resource-checks 的服务、技能与 PVF 三组通过，PVF 标识 36db3f99c0d841bc832fd3182731043f。
- 实机 appearance-20261124-200844，普通目标 EXE、隔离角色 2 级女鬼剑 test1、教程全跳过位、任务进度预清空、初始余额 3000。赛丽亚报价 3 个苎麻花叶共 90，出售后 3090；确认回购报价 1090，快捷栏恢复 3 个，余额 2000。另在委托中接 4634，点击赛丽亚本人后 F2 标记已完成；领奖窗口显示 156 EXP 与三项物品。31/33/34 全部 error=0，独立读库确认余额 2000、回购空、完成位 1、已接任务为空。

### 11 月 25 日　普通强化与装备保护票

- 新增 NativeEquipmentUpgradeRules、NativeEquipmentUpgradeSelfTest 与 NativeEquipmentUpgradeWireSelfTest。85A 来源包括 equipment/upgrade_table.cpp 的行表、金币倍率和失败惩罚、item_upgrade_main_proc.cpp 的事务/回执顺序、item_upgrade_condition.cpp 的装备与资源前置、item_upgrade_penalty.cpp 的降级/销毁/保护票，以及 server_parameter_script.cpp 的保护票目录。Etc/Upgrade.etc 与 Etc/Disjoint.etc 均绑定在当前 PVF 归档代际读取。
- NativeItemCatalog 读取当前装备成长 grade、PVF upgrade cost discount、upgrade prob increase 与 stackable reinforcement ticket 的 portable upgrade 等字段。强化事务通过单次 SQLite 事务更新目标属性、材料、金币、保护票和销毁奖励。
- 回归覆盖了 PVF 普通表定价、替换强化金币后下一代价格变化、陈旧目标 item ID 拒绝且全态不变、+0→+1 成功、失败降级、达到 common 稀有度销毁点后的分解/保留同槽材料、原生 serverparameter 保护票失败保级且仅失败消费、便携强化券按 PVF 等级范围、零金币且成功只消费一张。
- CMD80 成功回包及 inventory detail 刷新通过全部 12 职业的真实加密 ServerHost wire 测试。release 构建 0 warning/0 error，verify.ps1 -Stage economy 与 -Stage town 均通过。wire 标识 99c13f6f1099473581301486989c0909；town 标识 ef21c5efe54641388303b7395c4cff94。resource-checks 的 PVF 热更、服务、技能三套回归也全部通过，热更标识 36db3f99c0d841bc832fd3182731043f。日志在 _tmp/static-repair-20261119/。
- 仍未覆盖 mode=1 增幅、Event Upgrade Jar、活动免费强化及相关事件倍率、随机保护票失败惩罚、强化券/装备强度自定义 PVF、强化公会广播与统计、低等级/保护券边界的 wire ACK、装备锁状态读取以及真实 GMNG 的概率流。其来源、时序与额外持久副作用需按 85A 原代码继续核清后再扩展。当前只接入普通 mode=0 强化，未部署，未修改正式存档；真实高强化概率流尚无普通客户端实测。
- 11/25 最终 resource-checks：build 0 warnings/errors，services、town-skills、pvf-runtime 全通过。终标识为服务 3b6a1b88cd434b56af853f386fb0cbdd、技能 8b5c7b1ee5534f5892be453a708c0715、PVF 96ad31f47bd44819ad30f1d14a53d228；运行环境已释放锁及隔离工作区。
- 普通强化 wire 最终回归通过：真实加密 CMD80 检查 12 个初始职业、ServerHost 业务 ACK、材料数量、服务端持久化属性及 item-list 刷新顺序。标识 8174bc32b1fb4f26813c81bae005530f。综合城镇回归标识 ef21c5efe54641388303b7395c4cff94。

### 11 月 25 日　客户端转储保留和拍卖挂单换版

- `tools/clear-client-dumps.ps1` 仍在每日 04:00 由已启用的 Codex 任务 `dnf` 调用。增加逐字节比较：普通和 Thread 两种时间戳转储分别去重，仅对超过 24 小时的 16 字节样本生效，从新到旧保留一份；其余按原 14 天期限。11 月 25 日 Run 顶层 12 个文件的 SHA-256 相同，WhatIf 命中 10 个，实际清除 10 个，复跑为 0；保留 2 个共 32 字节。
- 实机隔离目录 `_tmp/lorien-20261121/roster-ui-isolated/appearance-20261125-110915`。频道目录请求 11、9、1 已往返，随后客户端关闭该目录连接。重选正确的 DNF Taiwan 窗口后捕获仍仅有黑色主画面和灰色子窗，本轮没有观测到选角或 CMD183。通过该实例的 finish 标记结束测试，原 INI 与 before.ini 的 SHA-256 一致。
- `NativeAuctionStore.cs`、`NativeAuctionBidStore.cs`、`NativeAuctionLetters.cs`、`ServerHost.cs`、`NativeMailSelfTest.cs`。按 Windows 移植版 AuctionDictionary.cpp 的 BuyItemApiece、Purchase、RegistCancel、ProcessMostRecentExpireItem，及 85A VM 的台服邮件模板 2～5，核对新购买、退件及已承诺成交的资源读取。原实现撤单、到期成交均重新查询当前物品表，换版移出在售物品可能阻断退件或已收款结算。每次新上架和接受竞价时，在同一事务保存物品名、拍卖分类和交易次数规则。新购买仍检查当前目录；已收款的到期成交使用保存的规则。旧版挂单在启动时按可读定义补齐，单笔缺数据单独记录。旧记录缺少拍卖目录但保有完整到期邮件时，可从原模板核对出退件物品名。没有历史定义的旧单无法复原历史分类和交易次数，不能据此猜测成交。
- 隔离检查使用真实改写的 etc/iteminfo.dat 移除饲料条目，核验新上架、分件购买和一口价拒绝、撤单退件、旧格式迁移、严格到期秒和幂等结算。最终构建及回归进行中。仅在工作区开发，正式服务及存档未部署。
- IDA MCP 直接核对 85A VM 的 df_auction_r.elf：0x8055E46 分件购买按当前目录检查商品是否存在、是否为可分件分类；0x805B9DC 的四段分类范围与实现一致；0x80525EC 的已出价人加价、一口价和最低加价条件与实现一致。0x807CD9E 的 CNRDItemInfoList::Load 仅插入正编号，且同编号保留首行。NativeAuctionCatalog 原来会收录编号 0 或负数，现已修正，隔离 PVF 以编号 0 使原商品退出目录并验证不会注册为商品。分析使用本轮独立 IDB 副本，关闭租约后已清理副本及其临时目录。
- 物品规则另核对 85A 的 stackable_script.cpp 和 equipment_script.cpp。NativeItemCatalog 对稀有度、品级、可用期限、等级上限、所需技能、控制指数、交易次数和势力价格等数值按文件顺序调用 ScanInt，并分别按装备和堆叠物品支持的绑定类型处理。NativeTownEconomySelfTest 用重复标签、十六进制整数和小数修改实物定义，验证新物品实例有 5 次可交易次数、装备稀有度为 3。旧版目录仍保有原值。最终 economy 已通过（01c21ead49aa44dabe20ed2fb5d9ab02），正在进行服务及全套回归。
- 同批核对装备与堆叠物品的职业许可。equipment_script.cpp:3963、stackable_script.cpp:723 每遇到一段 [usable job] 就继续设置职业位，global_tools.cpp:612 的 getCharacterJob 遍历可玩职业后以 common 处理未匹配词元。原来的 NativeItemCatalog 只读取首段。现以累计职业位驱动 CanEquip，保持 [suitable job] 独立；通配词元仅使用物品加载入口的规则。NativeTownEconomySelfTest 将一把武器的男、女鬼剑资格写在两段中，用 12 个职业逐一核对能否穿戴。最终版本待复跑。
- 最终验证：Release 构建零警告、零错误。含两段职业许可的 12 职业城镇回归通过（f10a4206ae464ddeb1c10cec007fb817）。首次穿戴用例因测试角色缺装备要求的技能失败，补齐夹具技能后通过；该次遗留的隔离数据已核对所有权并清理。最终 inventory-mail 返回 0（inventory 5ec123e3ced34ce8ac93b4206a2d3b93、services ab07f6b59cb84650be8bf2ea4a61f324）。此前 regression 依次通过 PVF 热更、foundation、quest、town、town-wire、inventory，PVF 热更标识 145a3e0bac234960bdf4960d8c2cccd7，foundation 001fcc906bff4bf6bfc6fca2f542505c。日志位于 _tmp/static-repair-20261119；未部署。下一步仍需普通客户端上架验收，另查增幅与教程对白实机。

### 11 月 25 日　异次元属性、净化与装备增幅

- IDA MCP 读取目标 85A EXE 的 CMD204 注册 0x57F2A5、reader 0x56A730，CMD205 注册 0x57F2B8、reader 0x57BF60，以及 CMD80 注册 0x57EED9。CMD204 成功消费材料槽、余量、装备槽、属性类型和值。CMD205 另含操作类型，随机增幅书多一个等级字节。原生依据为 purify_item_dispatcher.cpp、packet_dispatcher_invest_item_amplify_option.cpp、item_amplifier.cpp、item_option.cpp、item_upgrade_main_proc.cpp、item_upgrade_condition.cpp、item_upgrade_penalty.cpp、item_upgrade_leaves.cpp、upgrade_table.cpp 及 CStackableItem::get_amplify_reinforce_count。已排除“任意装备按请求 mode 选表”及“客户可直接选定固定属性材料的属性”。
- NativeAmplificationCatalog、NativeAmplificationStore、NativeEquipmentUpgradeRules、NativeTownEconomyStore、NativeItemCatalog、NativePvfResources、WorldState、LocalStore、NativeTownEconomyPackets、InventoryPackets、NativeMailPackets、WorldPackets、NativeAuctionStore、ServerHost。资源来自当前 etc/amplifyitem.etc、etc/amplifyupgrade.etc、装备和材料自身定义，材料 ID、耗量、赋予数值、随机书等级分布、增幅费用和失败惩罚按所属资源版本使用。增加 CMD204 两类净化、CMD205 赋予/扭转/随机书、CMD80 模式 1。世界文档保存未鉴定标志及真实属性，客户端背包和详细装备显示隐藏标志及零值，交易所原始记录保留完整内容。老存档缺少新属性时按零值读取。支持 PVF 的 [limit upgradable level]、[usable world]、[not amplify]；分解时分别计算增幅表和普通表的附加补偿。
- NativeEquipmentUpgradeWireSelfTest 在 12 职业的真实本机加密连接逐一验证未鉴定错误 174、净化、清除、定向赋予、扭转、重复属性拒绝、随机书附加等级、普通和增幅的实际扣费及保存。初轮工作区 Release 构建与 town 通过（9dd4f52a8c34418183f899defbb70ee6）。后续补入固定等级券和增幅修理价格，尚待这部分最终回归。
- NativeItemFactory、NativeTutorialMonsterDropGenerator、TutorialRun、NativeInventoryStore 和 WorldPackets 将指定地图物品的增幅抽选放在原生的初始化之后、耐久随机之前，并支持地图物品 add_info=1 的拾取。NativePvfRuntimeSelfTest 在新一代 PVF 修改赋予材料数量、稀有度倍率、掉落概率以及增幅价格，通过实际生成、拾取、净化、赋予、扣金币来验证，同时检查坏候选和旧租约。该项验证进行中。正式服务、存档均未部署。

### 11 月 25 日　普通装备锁及实机拍卖登记

- IDA 核对原客户端 CMD204 writer 0x9A8B10、CMD205 writer 0x9A4330，随机书分支带长度前缀字符串；CMD267/268/269 writer 0x10CC730、reply readers 0x5650E0、0x56ACB0、0x5651C0。85A 的 item_lock_runtime.cpp、cuser_item_lock_runtime.cpp、packet_dispatcher_move_item.cpp 将锁记录绑定装备实例，最多 100 个，申请解锁后等待 259200 秒，等待中仍受保护；普通穿戴可逆。0、3 分别为背包和身穿装备的网络空间。
- NativeItemLockStore、WorldState、NativeTownEconomyStore、NativeAmplificationStore、NativeInventoryStore、NativeMailStore、NativeAuctionStore、InventoryPackets、ServerHost、NativeEquipmentUpgradeWireSelfTest。已接普通装备加锁、申请及取消解锁、离线重选和在线定时到期，阻止锁定装备的强化/增幅、出售、寄件、拍卖、受限移动。12 职业真实加密连接验证锁定拒绝 213、申请/取消和到期边界，原连接重选检查 NOTI251，实际出售也被拒绝。最新带锁 town 通过（e66c97690f9a4f46918a7640c72b8fca），Release 0 警告 0 错误。时装、宠物个体、仓库和扩展装备槽的专用库存仍待接入。
- 增幅的 PVF 换版及既有完整 regression 已通过；逐项验证旧租约隔离、替换材料耗量、增幅概率和品级倍率、实际持久化金币，以及无效候选拒绝。固定等级券以物品 PVF 指定的等级和概率走独立抽选；失败保留原等级，仍扣一张。+12 增幅销毁核对两张补偿表各自发放 4 件不同材料。NPC 修理读取当前装备所属强化/增幅表，在换版用例中同一 +1 装备的修理倍率分别为 3 和 4.5。日志均在 _tmp/static-repair-20261119。
- 隔离普通客户端 appearance-20261125-141459。通过前台激活 DNF Taiwan 的根窗格，频道画面恢复可见。成功选希洛克 11 和 test，进城后打开拍卖登记，拖入消耗品页三件苎麻花叶，经数量确认、询价和出价输入发出 CMD182、183。实际显示登记成功，挂单数 1/10、总起拍 120、立即购买 180。起始 40000，账本实际 30000、押金 10000；界面误显 20000。日志 14:21:08 证实两次绝对槽位刷新先于成功应答。ServerHost 将金币上架、竞价和分件购买的绝对刷新挪到成功应答后，包括重放；NativeTownSlotWireSelfTest 对上架确认后依次核验真实余额和余量。修正版实机复测进行中。此次均使用以前测试库的副本。
- 修正版普通客户端复测通过。appearance-20261125-142506 从同一基线库再次选择希洛克 11 的 test，拍卖窗口显示起始 40000。消耗品页拖入并确认三件苎麻花叶，设单价 40/60 后确认登记，实机弹出完成提示，列表显示总价 120/180、1/10、余额 30000。独立只读数据库得到一条卖单、数量 3、押金 10000、实存余额 30000。server.log 的 14:31:45.931 成功 CMD183 先于 .932/.933 两条 NOTI14，其后客户端自行请求 CMD188。均已结束隔离实例，客户端 INI 与 before.ini 的哈希一致。实际金币竞价和分件购买的客户端显示仍待分别验收。最终 inventory-mail 返回 0，服务标识 f2bf693157c04d9eb00146ad42b06e9e。
- appearance-20261125-143602：在上一轮已挂单的独立库副本中，普通客户端用女鬼剑 test1 从消耗品分类搜索出三件苎麻花叶，上行 CMD187，随后点「马上购买」以 180 金币整单成交（CMD185），余额 49893 → 49713。实机邮箱领取 3 件，已有堆叠由 3 变 6。重选男鬼剑 test，邮箱领取 10171 金币，角色余额 30000 → 40171。只读查询确认成交记录 seller=1、buyer=2、price=180、deposit=10000、commission=9，两封邮件均 claimed=1，在售条数 0。本项验证了普通客户端分类检索、整单直购、双方邮件领取和入账。

### 11 月 25 日　女鬼剑开场影片与首房对白复测

- 隔离实例 appearance-20261125-145248 使用 dialogue-fixture-20261124-202201.db 的副本及正式目标 EXE。仅将工作区现有 native_tutorial_dialogue_owner.js 装入该测试进程，按游戏路径、SHA-256、启动时间、测试父进程和回环连接核对归属。dialogue-owner.jsonl 记录就绪及首次取得 UI185。原游戏视频有连续变化的画面和字幕，播放结束后地图 61022 出现女鬼剑、赛丽亚和两名士兵。女鬼剑、赛丽亚及士兵依次显示多句对白，期间反复观察到两名士兵位置和动作保持不动，客户端仍能逐句推进。最后一句关闭后发 CMD143 flag3，移动/攻击/跳跃教学出现，两名士兵实际移动并攻击赛丽亚。测试器发送的短按键未能独立证明玩家角色恢复移动，因此仅把首房开场、怪物冻结和恢复列为实机通过。未在此次验收其他房间及其对白。结束时测试进程及观察会话均退出，原 INI 与 before.ini 哈希相同。
- IDA 核对 0x10D6FF0 从 UI185 注册表选正在等待输入的对白，鼠标松开进入 0x12441A0，首次松开可仅设置就绪位，后续才经 0x1243200 推进。0x137A170 在 UI185 关闭后切换文本或结束开场。鼠标继续成功，短按回车在该桌面测试中未观测到效果，未据此改变游戏的键盘设定。
- 男鬼剑 appearance-20261125-153112 也实测播放了多幅带字幕的开场漫画，并进入地图 61000 的首房对白。该样本仅在隔离库为测试角色设置首次教程进度、向本地测试账号临时授予 GM。16:01:36 的退出与启动器 1800 次 1 秒等待的结束时间吻合，连接此前持续正常，未见访问异常记录。未到二阶段，不能用首房证据判断 Z 和流心。已撤回该隔离库 GM 授权，原 INI 哈希恢复。隔离启动器新增可指定的 TestMinutes 并写入 end-reason.txt，与服务端时限联动。

### 11 月 25 日　客户端转储清理与二阶段教程实测断点

- 16:42 复核自动任务「清理 DNF 客户端旧转储」（dnf）已启用，每日当地时间 04:00 执行 tools/clear-client-dumps.ps1。普通和 Thread 时间戳转储在 14 天后清除。写入超过 24 小时的 16 字节转储按类型和相同内容各留一份。手动执行及其后的 -WhatIf 均返回 Eligible=0、Removed=0。递归盘点目标客户端 DNF 目录仅见 Run 根目录的两个样本，合计 32 字节。
- 隔离会话 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261125-161703 使用 dialogue-fixture-20261124-202201.db 的副本。16:42 核对启动器 PID 24824、子进程服务端 15656 和客户端 11048，额定 120 分钟。16:24 服务端发布 4 个角色，16:25 角色 1 进入村庄 1、区域 1，重复教程标志 36 无奖励。实机窗口显示男鬼剑 test 位于赛丽亚房间。此次重新选角尚未触发第二阶段 CMD15/16。历史通过的拍卖双向收件、女鬼剑开场怪物暂停与恢复、男鬼剑开场漫画分别见上两节。剑魂的 Z、流心普通姿态及进入流心后的操作仍需在教学战斗中对照。正式服与正式角色库未部署。
- 之后逐字节比对发现普通、Thread 两份样本相同。tools/clear-client-dumps.ps1 改为跨两种命名去重，每种 16 字节内容保留最新样本。-WhatIf 只命中 11 月 17 日的 Thread 文件，执行删除 1 个，复查命中 0 个。剩余 1 个 16 字节。原自动任务 dnf 已就地更新，仍为每日 04:00，仅失败通知。
- IDA MCP 核对目标 EXE 的 0x137F9E0 分派，阶段 4 在 0x137FA29 跳至 0x137AEF0，按职业配置从 0x137AFDA 调用 0x9350A0 启动二阶段。阶段 31 另走 0x137A3B0。0x137AD50 重登时会把孤立最大位 4 转入 77，单靠重登或只将测试存档最大位改为 4 无法重现同一阶段转换。
- appearance-20261125-161703 对照现有城镇回归。普通客户端右键卸下短剑 27600，独立只读查询在 main/9 看到该物品，再右键穿回后为 equipment/11。16:55:59 与 16:56:41 两次 CMD19 成功。16:58:48 在技能窗口把鬼斩从 A 拖到 S，城镇快捷栏同步显示，CMD28 成功，读库技能 5 位于槽 1、等级 1、SP 20。拖动音效仍缺独立观察。

### 11 月 25 日　技能拖动和实际学习的声音对照

- 对照会话 appearance-20261125-171624 从独立数据库副本准备了 35 级男鬼剑。17:23:10 实机确认学习鬼斩，CMD29 成功，等级 1→2、SP 2360→2345。17:23:33 在同一技能窗口从 A 拖到 S，CMD28 成功，持久化槽 1、等级 2、SP 2345。另两个方向的换槽在 appearance-20261125-161703 完成。
- Windows 进程回环录音仅采集测试客户端的播放声。以 sounds_ui.npk 内的原始音效比对，35 级样本拖动的 iconpick 和 icondrop 相关值分别为 0.378、0.512，两次低等级样本的 icondrop 为 0.339、0.213。35 级样本点击预览升级匹配 click2（0.518），三个拖动样本中 skill_learn 和 levup 最高绝对值均小于 0.02。该结果确认普通快捷格间拖动能听到图标放下声。点击技能树图标、直接从技能树向快捷栏拖放和二阶段战斗是不同操作，尚未获得成功从树中拖放的音轨。
- 证据在前述两个会话下，包括 server.log、拖动及学习的三秒片段和 ui-sound-comparison.txt。匹配脚本留在 161703 会话。清理了 4 份长录音及试录共 81,481,100 字节，两轮隔离启动器都已退出，分别校验原客户端 INI 与 before.ini 相同。

### 11 月 25 日　建角与技能退款共用职业赠送表

- character_script_runtime.cpp 的 ParsePairIntVector 读取两列数值，每段先 clear。同职业及觉醒组的后续段替换整表；rdar_script.cpp 的 ScanTypeOrInt 与 ScanInt 均接受十进制、十六进制和可表示的小数。NativeCharacterSkillGrants、NativeCharacterInitialData、CharacterTemplates 改为共用同一职业分组及数值解析。创建角色保有原先的槽位排序和初始技能范围检查。
- NativeSkillBuySelfTest 在加密 PVF 中将同一初始赠送段写两次，第二段的鬼斩对应测试技能（女鬼剑 DarkSlash）的编号和等级用小数表示，验证新角色实际等级、退款保底 2 及旧快照保底 1。测试首轮误把该技能当作段中第一条，已改按技能编号选取。最终技能专项通过，含原有 12 职业学习回归。首次失败的临时工作区 eb52e5c5ab43426aa84911329d57596a 约 1.8 MiB，清理命令被执行策略拒绝；保留其测试库和所有权标识。
- 同批按 character_script_runtime.cpp 的 ParseCreateEquipmentList 和 [start town] 处理出生地与初始装备。CharacterTemplates、NativePvfRuntimeSelfTest 核对装备三类各出现一次、列表闭合、装备与城镇编号按 ScanInt 转换，显式城镇限 1～255。隔离换版将武器改为 27601.75、城镇改为 2.75，新模板实际创建的武器在装备槽 11，旧模板仍是 27600 和城镇 1。重复装备段、显式城镇 0 均被拒绝。出生地断言核对模板选定城镇，尚未实机走该改版出生流程。
- 最终 verify.ps1 -Stage resource-checks 退出 0，Release 零警告零错误。服务 e03499fc54d243c0aec36ee2bde718c5、技能 8e946c92f9ee4068bfd983b1485518c9、PVF 热更 e32b52cd920e49729bc90309a0dcdcdc。日志在 _tmp/static-repair-20261119。工作区修正尚未部署，正式存档未使用。

### 11 月 25 日　升级经验及建角、教程的 SP 奖励

- NativeCharacterInitialData、NativeExperience、CharacterTemplates 和 NativePvfRuntimeSelfTest。85A 的 importSpPerLevelReferenceTable（pvp_reference_tables.cpp）对每个 [sp table] 先追加 0，依次读两列数值并追加第二列。CDataManager::set_reward_sp 按位置取 1 到 85 级，角色创建及普通升级调用 GetSpAtLevelUp。旧实现根据第一列标号匹配，还要求一级奖励在首行写为十进制整数。现在建角和升级按同一套规则读取，每代 PVF 分别保存经验与 SP 表。InitCharacterScript、set_level_exp 与 get_level_exp 给出经验索引与 ScanInt 规则。可玩等级缺数据会在候选发布前报告资源名。
- 隔离 PVF 将两行标号同设为 2，第一行奖励 11.75、第二行 43.75，二级经验阈值 1234.75。实际创建男鬼剑获得 11 SP，教程升级后重开 SQLite 为等级 2、54 SP、经验 1234。旧资源仍给出初始 0 SP、升级 30 SP、阈值 1000。缺少可玩高等级的 SP 或经验候选均被拒绝。原版的 12 职业学习及服务流程通过。此处验证了隔离存储事务，剑魂二阶段 Z 和流心动作仍待测试。
- verify.ps1 -Stage resource-checks 退出 0，Release 零警告零错误。服务 efc75fec11a5475d9a83bd9dc651603f、技能 39e8e134e790436389f0580a8f58934f、PVF e1b78479671a4701ac425ba9f7673b8b。日志位于 _tmp/static-repair-20261119。正式服务未部署。

### 11 月 25 日　个人金库的存取、移位及重选

- 原生 cuser_move_item_runtime.cpp 的 MoveInventoryToCargo、MoveCargoToInventory，ccargo_runtime.cpp 的 IsOperatorable、move_item、tryInsertItemSpecialSlot，以及 ccargo_item_list.cpp 的 MakeItemList。当前目标 EXE 的 0x570B70 成功应答 reader 核实了取出（2→0）和存入（0→2）两条分支，0x9AD980 使用应答给出的落点。角色个人金库使用空间 2，最大物理槽数为 152，实际开放数取角色已解锁容量。金币、账号和公会金库另有业务入口。
- NativePersonalCargo、NativeInventoryStore、WorldState、NativeItemCatalog、NativeItemLockStore、WorldPackets、InventoryPackets、ServerHost 已接入普通装备和背包堆叠物的个人金库存取。物品和存档在同一事务中移动，装备保留原属性、身份和锁记录。金库清单及已锁物品使用实际空间和槽号。受限物品来自装备或物品 PVF 的 [impossible contents] 下 charac cargo，另外保留原生服务端对 6500 至 6999 编号区间的限制。
- NativeTownSlotWireSelfTest 的 12 职业实际加密请求分别验证了卸武器、存入自动选槽、移动至第八格、取回、穿回及重开数据库。首轮 inventory-mail 退出 0（inventory 71e932d252314a9aa728fb6e2f8e3a6c、services 588eb7794a9c4dafb3478c8e1ad08a86）。NativeInventorySelfTest、NativePvfRuntimeSelfTest 和城镇 wire 已增加堆叠部分取回、重选后的实际登录包、切版禁止存入后仍可取出等断言，最终回归进行中。正式服务未部署。
- 最终隔离检验 inventory-mail 和 resource-checks 均退出 0，背包 ea1026ec3ee84ab8bc72044668445116，服务 2c63aae50c62441b8b8550a2216b9e20，技能 6b7e1cb877ca4c9fa480156da99013ce，PVF af3038c90ae740969c28177317528714。实机 appearance-20261125-185019 中从金库「放入」模式选中短剑 27600 后显示 1/8，独立库为 cargo/0。点「取出」并选剑后显示 0/8，数据库为 main/9。两次 CMD19 成功。
- 同会话点击「整理」在 19:06:11 收到未处理的 CMD20。对照原生 packet_dispatcher_sort_item.cpp、cinventory_sort_runtime.cpp、item_lock_lookup_runtime.cpp 和 EXE 的 reader 0x571630，补入 CMD20 事务、对应空间的物品及锁清单。普通背包按原生分页整理，快捷栏和徽章页独立；当前已有的宠物饲料页与角色金库各自排序。时装及账号金库仍有专用入口。相同排序键保留原槽次序。NativeTownSlotWireSelfTest 验证了整理后的槽 0、ACK→NOTI13→NOTI251 和继续取回。inventory-mail 两套通过，最终背包 29283c4e21b240e9909e6dea6affcc6a、服务 bdb04f995af94c26b948b9409bf73e1c。
- 普通客户端 appearance-20261125-191359 实测整理成功。通过上一轮测试库副本构造有空格的起始摆放，显示短剑在第八格、三件苎麻花叶在第五格。19:17:04 点击「整理」后两者移到第一、第二格；独立查询为 (0,27600,1)、(1,1004,3)。两个测试会话均由各自启动器收尾并核对原始 INI。正式服未部署。

### 11 月 25 日　新角色首次选角跨 PVF 换版

- 85A character_dispatchers.cpp 在建角时取出生城镇、装备及技能，db_create_charac.cpp 同次写入两棵技能树和初始 SP。LocalStore.Create 原来只保存角色行、初始属性和简化装备行，到首次选角才生成世界记录。若中间发布新 PVF，角色会得到新版本的 SP 或技能。
- LocalStore、CharacterTemplates、WorldState、NativeInventorySelfTest、NativePvfRuntimeSelfTest 和 Program 已改为在建角事务内同时保存世界记录、创建时间和装备耐久。旧版缺世界记录的一级存档仍通过现有迁移读取。隔离测试在旧版建角、换版后才首次选角，核对出生城镇、武器和 SP，另核对三张表任一被跳过写入时全部回滚并可重试。首次全量回归暴露了测试仅在角色主表回填未来时间，已同步准备世界记录时间字段，再验证原始四字节时间与 UID。独立 foundation 7074d8d7cd7a4e03a9405c7d85f185ef 通过。此刻串行 regression 正在进行中，锁归属 PID 7424，结果以最终退出码为准。
- IDA 对二阶段教程新增追踪。原客户端 NOTI31 在 0x58F8B0 注册 0x5828E0，0x582A65 向 0x13766E0 传入地下城编号，属于四个首登教学地下城时置位 0x1F3FD7F。第三阶段轮询在 0x137BB80 消费该位后进入阶段 4，然后才启动对应职业的二阶段。该链路为后续验收确定了第一段的通关输入，当前没有二阶段动作实测结论。
- 19:56 串行 regression 退出 0。PVF 热更 ea3a2f783e4c447693e40619dccdbc78，基础 8b5a9b4d3480416faf90c884ab0ecaad，任务 57fe53fc4f2047359f1653c8f38bce5d，城镇 9e62f0396e67449692df082cc187fada，城镇协议 e703d36497aa4b8abf9e51af71928e8a，背包 76d5cd6e7dfd40159a0c98b6c40b19d5。六套隔离目录均由自测回收，正式服务未部署。

### 11 月 25 日　教程手动退出与首任务样本纠正

- 普通客户端 appearance-20261125-200359 使用隔离角色 4（男鬼剑），测试启动器仅将第一阶段起点改到 PVF 中的首领房 61006。漫画、对白和攻击指引实际出现。测试账号登记了 GM 身份，输入文本命令后仅有 CMD176，没有 CMD107 开启模式。85A 的 Dispatcher_New_Gmdebug_Command::dispatch_sig 先检查 GM 登记再检查 isGMUser，后者读取 game_master_mode_。没有取得清房或剑魂预览证据。
- 21:05:45 点击「新手教学结束」并确认后，服务端先执行 CMD42 回城，再收到标志 31、接取任务 1016、标志 36。接取返回 18。对照夹具源库与实测库，两者的 ClearedQuests[1016]、ClearedQuests[101] 在本轮前已是 1。之前仅重置教程位，误将正常的重复接取拒绝视为新角色缺首任务。此轮只验证了手动提前回城及客户端主动请求首任务。启动器正常收尾，INI 与备份一致；已撤回本次隔离库的临时 GM 登记。

- 新建角色实机对照 appearance-20261125-211430。通过普通建角存储入口创建 IntroExit（角色 5、男鬼剑、等级 1），选角前核对所有任务完成记录、已接任务、教程位均为空。未授予 GM 权限，首房为原版 61000。尚未击杀两只怪时点击「新手教学结束」并确认，21:42:18 回到赛丽亚房间，客户端随即请求 1016，服务端成功，隔离库为 active 1016、trigger=1。21:44:48 直接点击赛丽亚，F2 显示已完成，CMD33 将 trigger 置 0。21:51:33 领奖成功，奖励窗显示 156 经验、三份草莓、三份花叶和一双鞋。独立读库确认经验 156、完成记录 1016=1、物品 1055×3、1004×3、100260012×1。客户端随即显示「林纳斯大叔」接取对白。这个样本验证了男鬼剑首房未杀怪时主动退出及首任务领取的完整流程。其他职业的退出接取路径目前见 12 职业隔离协议回归。
- NativeOpeningQuestWireSelfTest 新增同一加密连接中首房加载后主动回城、上报教程位 31、接取首任务、上报位 36，再重登与 NPC 对话并领奖的回归。首次断言误等 NOTI23，按实机的私有入口成员列表 NOTI24 修正后，12 职业全部通过。Release 零警告零错误，wire 退出 0，标识 e8abe71fbd2f4bf0a8cb933bb4db83fc。两次首任务实机样本均已退出并核对 INI，使用隔离角色库。

### 11 月 25 日　暂停时的商城调查断点

- 原生 85A 的 cerashop_transactions_runtime.cpp 在商城组 2、7、9 中把自购物品交给 CCeraShop::_processItem。cerashop_vending_preconditions_runtime.cpp 中该函数在背包插入失败时使用字符串表 4 的 game_server_msg_104 将购买物品邮寄给本角色。组 4 有单独的插入失败返回 4 分支。当前 NativeCeraStore.BuyCeraItems 的普通商品自购入包失败统一 CompleteLine(4)。本轮仅完成定位。续做时先核实当前客户端实际商品组及结算入口，覆盖合法商品的原子扣款、满包邮件、重放和腾出空间领取；现有赠品及饲料的邮件测试不能覆盖普通购买。
- 最近一次已通过的 12 职业提前退出教程与首任务协议回归见 _tmp/lorien-20261121/events-wire.log，标识 e8abe71fbd2f4bf0a8cb933bb4db83fc。剑魂二阶段 Z 与流心动作的实机验证仍待进行。本轮没有构建或部署。
- 22:26 再次确认客户端旧转储清理任务已启用，每日 04:00 运行。手动执行 tools/clear-client-dumps.ps1 返回 Eligible=0、Removed=0。目标客户端目录仅有一份 11 月 23 日的 16 字节转储。

### 11 月 25 日　正式客户端普通洛兰击杀后缺少结算

- 手测旧版在 22:41:33 确认地下城 1、首领房地图 15 已清场，BOSS 校验成功。7 毫秒后收到 45 字节 CMD46，解析器因报告头不等于常量 1 拒绝，评分和奖励通知均未发送。客户端随后手动回城。旧日志保存在 _tmp/lorien-result-20261125-224536/before-server.log。
- SessionReports.cs 修正了旧记录对 DisPatcher_SetPlayResult 的解读。packet_buf.cpp 的 get_byte/get_short 将实际值写入引用并返回读取状态。目标客户端 sub_AD8A40 在 CMD46 先写零，再写角色统计量。保留四个成员槽上限、逐字段长度检查及服务端已清场的前置条件。通用解析对所有职业生效。
- Program.cs 和 NativeNetworkDungeonReturnSelfTest.cs 使用零开头与可变统计值，检查截断、人数边界、洛兰评分、经验到账、翻牌费用、选牌、重复报告及后续任务。Release 和 wire 已通过，wire 标识 e58b45ad9e644d758b2e4e6d566a7054。日志和本轮备份在上述同一目录。旧实测报告只记录了长度，没有保存解包后的字段值；回归使用依据客户端写法构造的输入。
- 完整 foundation 与 wire 均退出 0。确认先前游戏已退出且服务无活动连接，备份包含 1 个账号、1 个角色的现有存档后，于 22:57 更新正式服务。运行 DLL 与 Release 的 SHA-256 相同（7EB4B884ADA981ECAF08BC547FDB58D64414786775F519DF964FE16DA004DE2A）。以原生 SDK、普通客户端启动供手测。修正版实际结算画面待验。

### 11 月 25 日　商城自购满包与里程商品子类

- 85A 的 ItemVendingMachine::ProcessIPG_ResultOutput 与 Arad_IPGProcess::CashShopModeItem 把普通自购交给 CCeraShop::_processItem。它先生成物品，再按整件尝试入包。放不下时，ReqDBSendNewMailCashShop 用原物品、本人收件、无限期标志和当前字符串表 4 的 game_server_msg_104 寄件。Arad_MileageProcess::BuyMileageItem 另按 CCeraShopGoods::SetItem 从 PVF 取得的有符号子类分派复活币、普通物品和宠物物品。
- NativeCeraCatalog、NativeCeraStore、NativeItemFactory 和 NativeMailStore 已把普通自购接入既有成品入包流程。失败时原件作为同一购物事务的邮件附件保存；领取重新检查当前 PVF 容量。NativeCeraSelfTest 验证全部 12 职业满包自购、仅扣款一次、重登后领取、回执故障回滚。首轮 inventory-mail 通过；加入下调/恢复堆叠上限、里程商品子类用例后的第二轮正在验证。正式服务继续运行洛兰修正版，商城改动在工作区。日志在 _tmp/static-repair-20261119。
- 最终 inventory-mail 退出 0，Release 零警告零错误。背包 e633fd13c5dd4aedb4cbb36ccb32820a、服务 2c7519bf4a1f48dc84a9f301e16235a9。隔离换版把商品单堆上限调至购买量以下，同一份邮件在低上限拒领，恢复原版后整件入包一次。里程商品子类 1 和 3 分别记入付费复活币与宠物饲料，子类 0 走专用时装路径前拒绝扣款。

### 11 月 25 日　商城消费返里程和技能报告字段

- NativeCeraMileage、NativeCeraCatalog、NativeCeraStore、NativeCeraSelfTest、NativePvfRuntimeSelfTest。85A 的 Arad_DataManager::initAradData 通过 Arad_ScriptLoader 打开 PVF 的 nexon/cerashopmileage.txt。Arad_Mileage_Data::parsing 读取 default 的 percent 和 item 的 ipg_no/percent。GiveMileage 按每千单位向下取整；未匹配、负值和大于 1000 的特例使用表内默认值。当前真实资源默认 20，有 32 个特定商品为 0。原生支付回调对 CERA 和 CERA 点自购走返里程流程，组 11 的里程消费通过独立回调返回。
- 成功购买在原事务内更新余额、账本、商品行收入及回执。按原生预检，用本车开始时的里程判断本车能支付多少。隔离夹具消费 23 时按 500 千分比返 11；本次返还可在下一次结账使用，重复请求保留原版回执。原有共用赠品流程误让组 11 抽取活动赠品，已按回调返回位置修正。加入快照隔离与非法默认比例拒绝后一轮 resource-checks 正在运行。
- IDA 复核技能上报。目标 EXE 的 0xA77B00 经 0xA7820F 发 CMD38，第二字节来自查技能对象时的编号；后两个 u16 分别来自 0xB42340 与 0x1440C80 的伪随机返回值。原生 DisPatcher_UseSkill 同样用第二字节查职业技能。TutorialRequests、ServerHost 和 Program 的诊断已纠正。旧日志中的 slot=46、skill=1900 代表技能 46；二阶段本次没有 CMD38，单凭这些日志无法判断 Z 的输入状态。剑魂当前 EXE 在状态 62 根据对应技能是否已学设置动作指令可用标记，相关 PVF 三个技能分别声明普通攻击、跳跃和技能键。尚待验证正常状态与流心状态之间的实际操作。商城和日志修复尚未部署。
- 最终 resource-checks 退出 0，Release 零警告零错误。服务 e548e3f315ea4db99fd4e0e03b44d42a，技能 c6c0ba2c6a89486dad6de6945574d498，PVF fd099e185de24d348eb82bd600a198ae。测试确认活动快照与新旧租约采用各自的里程比例，默认比例 1001 的候选被拒绝。

### 11 月 25 日　洛兰实机客户端来源更正

- 23:25 至 23:49 的隔离尝试误用了 vm-reference/paired-client。232514 使用配套客户端，233709 在加载测试配置时退出，233826 和 234331 使用了缩短路线的测试 PVF。这几次从正式客户端洛兰验收中撤回。22:41 的原始故障日志和 CMD46 的隔离协议回归各自保留。
- 两个目录的 DNF.exe 校验值相同，原始 Script.pvf 不同。正式目录 D:/网单/DNF/85A/DNF/Run 的 PVF SHA-256 为 B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38，与 runtime85/Data/Pvf/Script.pvf 一致。配套副本恢复后的 PVF 摘要为 A9BFCD664DCAE61862112483C3048E2F5FAC34AA027924904D3877DA1F44D71D。隔离进程已结束。
- 23:53 通过 tools/run-native.ps1 -Client -NoClientCompat 启动正式目录。已从 Windows 进程核对 PID 21116 的映像路径；实际 EXE、PVF、INI 摘要和服务 PID 保存在 _tmp/lorien-result-20261125-224536/target-client-relaunch.json。正式服务已返回频道列表。普通洛兰评分和翻牌画面仍待正式客户端实测。
- AGENTS.md 已补充正式验收路径。隔离启动器 check-appearance.ps1 默认选择正式目录，使用配套参考副本需显式指定 -ReferenceClient。新隔离会话会记录启动进程路径、双端 PVF 摘要及是否使用测试场景。

### 11 月 26 日　按账号累计商城购买奖励

- 核查 85A VM 的商品奖励表加载器 0x8595F60，数据库查询 0x81EC990、更新 0x81ECAA0、新增 0x81ECB50、回调 0x81ECBF0。参考源码的 cerashop_purchase_bonus_runtime.cpp、db_update_cerashop_purchase_count.cpp、inter_cerashop_purchase_count_return.cpp 与实际 VM 的账号键和 16 位累计数一致。现金或点券成功买入已登记商品时，每一商品行计一次，同账号的角色、商品共用累计数。按 PVF 行序取最后一条次数已达到的奖励。里程消费走独立回调。
- NativeCeraCatalog、NativeCeraStore 和已有商城自测接入 cashshop/purcahsebonusitem.shp；文件名沿用原始拼写。原版 32 个商品号均配置返里程，四张当前商品表中没有在售匹配项。隔离 PVF 上架商品验证共享计数、付费复活币、里程、实物、满包定期邮件、领取、失败回滚和跨版本回执。购买商品本身满包的邮件与累计奖励的邮件分别使用原生的无限期和普通邮寄期限。
- 已排除 nexon/aradspecialuseitems.txt 的 purchase_limit_item 段作为普通 CMD64 限购依据。源码调用来自另一购买入口 Dispatcher_BuyAutomatItem，reserved 为零；Windows 移植 dispatch_sig_50.inc 与此一致。原 CMD64 继续读取 newcashshop_restrict.etc。本批 inventory-mail 通过，日志已保存到 _tmp/checkout-count-20261126-001346。加入热更后双租约及重复门槛的拒绝用例，目前串行 resource-checks 正在运行。正式服务仍为已部署的洛兰修正版。
- 购物车的下一处已在 VM 确认。CMD64 0x859AB50 调用 0x858CE60、0x858BF40。该函数先给符合条件的商品累计价格，再对整车校验余额，整车拒绝使用商品组 -1；旧模拟端会先售出能支付的前几件。原有“部分买成”的测试用了错误预期。需保留接取旧回执、单行预检拒绝及限购的已有事务行为。
- 累计次数奖励的服务回归 c7fc171f76ba4778a21fd852943f7839、PVF 快照专项 759bdb16607947af81f20f090ac4c54a 通过。原表当前 32 个商品号没有在售交集，实测奖励用例来自隔离 PVF。回放早于这项实现的历史回执沿用原先结账结果。

### 11 月 26 日　商城整车购买前的余额及重复商品校验

- VM 的 0x858BF40 在第一轮取得每件商品的价格后检查整车总额。余额不足发单条 CMD64 失败，商品组 -1、商品号 0、序号和总数均为 1。点券支付中出现禁用点券的商品时，会先返回前面已经发现的逐件错误，再指明该商品并终止。0x8591350 检查同一限制商品重复加入、连续有效条目中的特殊服务类型和礼包。原生商品加载器按物品建立特色商品限制映射。
- NativeCeraCatalog、NativeCeraStore、ServerHost、NativeCeraSelfTest、NativeTownSlotWireSelfTest。结账先预留限购份额和汇总价格，再在同一事务中交货。购物车预算拒绝、重复加入和点券禁买采用原生回复形状，账本仍保留每一行的原始报价。旧版带独立逐件结果的回执继续原样重放。已修正过去测试中“余额不足先卖前几件”的预期。
- 用隔离金币余额 4 买总价 5 的商品并带一个无效商品。在同一真实加密连接上收到无效商品错误 21，随后收到整车余额错误 10。重发同一帧得到相同两条应答，核对金币仍为 4，未发布库存、钱包、扩容成功通知；紧接着总价 4 的正常购物成功。另测点券中途禁买、跨商品限购及历史回执。最终 inventory-mail 退出 0，背包 c6a16b7fc3e246bab02ab9adcf4ecff7、服务 db6b0a1dc51a4f569c0c79c0bff6c414，日志存入 _tmp/checkout-count-20261126-001346。正式库与客户端未参与这些回归。

### 11 月 26 日　正式客户端邮箱整份领取

- NativeMailStore 与 NativeMailSelfTest、NativeCeraSelfTest。原生 mailbox_package_runtime.cpp 的 _DoGetPackageItem 对普通附件先调用 tryInsertItemIntoInventory，再调用 insertItemIntoInventory。cinventory_front_runtime.cpp 优先尝试同物品的首个快捷栏或对应背包堆叠；该堆叠超限即返回。现与商城共用已生成物品的整件入包流程，保留装备实例和堆叠属性。回归调整了两项过时预期：装备分页满时尚有六个备用快捷格，仅挪空不匹配的槽也无法把超限附件拆开领取。十二职业已回归容量边界、原件及金币原子领取和重试。
- 使用正式目录 D:/网单/DNF/85A/DNF/Run/DNF.exe，未加载客户端兼容层。两轮 client-origin.json 均确认服务/客户端 PVF 的摘要为 B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38。使用独立库事先准备了两封邮件。003929 会话：已有 999 片且另一格有 5 片，尝试收 2 片和 137 金币，游戏提示苎麻花叶不能超过 1000。独立库仍为金币 159，两封均未领取。这次拒绝是客户端本地提示。随后成功收另封 1 片和 7 金币，界面与 SQLite 一致为 1000、166。
- 005103 会话：从上轮数据库复制，只在测试夹具中将满堆调为 998，保留原邮件 ID。用正式客户端重登领取原先那封，游戏提示获得 137 金币，余额 166→303，快捷栏 998→1000，另一格仍为 5。两封邮件均为 claimed=1。两轮日志在 _tmp/lorien-20261121/roster-ui-isolated，下有对应日期与时间戳的 appearance 目录。本批实机确认了容量提示、成功领取和存档结果，测试夹具中的邮件来源是预置。正式服务仍运行洛兰修正版。

### 11 月 26 日　普通难度精英怪与地图机关怪

- 正式客户端邮箱两轮测试会话均已退出。对应 before.ini 与目标目录的 INI 摘要一致。第二轮邮箱测试后走到了赛丽亚南门前，未进入普通洛兰首领房，结算画面仍待独立复核。邮箱最终 inventory-mail 回归标识见 _tmp/static-repair-20261119/selftest-services.log。
- VM 的 0x83D6FF0 按地图精英怪基础数量、固定标志、地下城难度的概率和迷宫面积计算额外个数，0x83DA4D0 从候选 UID 中不放回抽取。原生 CMap::set_map 在资源加载时处理特殊物件产生的怪，CBattle_Field::check_grid_clear 排除其物件标记。NativeMapCatalog、NativeDungeonSceneLoader、NativeSoloDungeon、NativeTutorial、TutorialRun 和 WorldPackets 已接入普通难度的生成与入图。原生范围内的具名怪、首领和已有精英保留原分类。地图物件编号和生成角色随对应资源代绑定。
- NativeDungeonSelfTest 新增从对应世界图入场和 START_MAP 的普通/精英/具名/首领及机关怪检查。NativePvfRuntimeSelfTest 用同一张洛兰正式地图的隔离变体设置两个精英和确定触发的机关怪，比对旧代的原房间。此刻正在验证，尚未部署。高难度解锁规则、精英专属数值及普通洛兰正式画面仍有后续工作。
- 含幽暗密林入场和 PVF 换版用例的完整 foundation 已通过，标识 d1c6ad55132f42978d7cafbd8bf971cb，Release 零警告零错误。日志位于 _tmp/ordinary-champions-20261126-014730/foundation-retry.log。首次运行在读取教程网络测试日志时与写入并发。NativeNetworkTutorialModeSelfTest 改为同一连接等待后续应答并持锁读日志后，职业 9 和 10 的教程入图用例及完整回归通过。
- 02:28 最终 resource-checks、services 和 town-skills 退出 0。技能动作静态记录保留为未修正。普通精英/机关地图改动完成 foundation 回归，正式服务未部署。

- 地图怪物记录现在按原生 ScanInt 处理十进制、十六进制和浮点值，保留可选 NPC 编号的字段位置、显式精英/超级精英分类、队伍编号和掉落数量的低字节。隔离资源用例先因原 PVF 没有 [super champion] 字符串而中止，已在测试用字符串表追加该词。最终 resource-checks 通过，服务 7ddf5138f1e245478f2f309dc297beba、技能 b9be4c80b9a54bf0974f92bf339d4b4c、PVF cc3c1b9d10164b72909bcbca9a5f14e1。详见 _tmp/ordinary-champions-20261126-014730/monster-fields-pvf.log。

### 11 月 26 日　流心姿态与单独使用

- 从正式 PVF 的 n_string.lst 索引 12 读取 Skill/Skill.kor.str，逐个解析四份男剑技能脚本的说明和操作指令。刺、跃、升均写明未采取流心姿势可以单独使用且攻击力降低，流心：狂的说明要求先进入姿势。目标 EXE F14BB0 中的 F151B1/F151C8/F151E1 和 F15352 等指令进一步确认普通状态有启用前三个技能的分支。动作 62 明确按已学等级启用各指令，详见 docs/global-tutorial-skill-actions-2026-11-19.md。本批修正了旧分析中的相反说法。二阶段普通 Z、姿态中 Z、伤害变化和狂的实战测试仍待完成。

### 11 月 26 日　台服客户端来源复核

- 初始交接的用户原话指定 `D:\网单\DNF\85A\DNF` 为台服目录。11 月 25 日的四次洛兰隔离尝试使用 VM 配套客户端，其中两次使用改变路线的 PVF。四次均已从洛兰实机验收撤回。11 月 26 日两次邮箱测试的进程凭证则指向台服 `DNF\Run\DNF.exe`。洛兰首领的评分和翻牌画面仍待该客户端复核。
- 以本机 `D:\网单\DNF\85A\DNF.zip` 为对照，逐项核对包内 3124 个文件的长度和 CRC32，共 3122 个匹配。台服目录的游戏主程序和 PVF 另经 SHA-256 核实，与包内对应文件相同。1885 份 ImagePacks2 包内文件、886 份视频、音乐及音效均匹配，图像目录另有零字节 minidump.dmp。包内 `Run\DNF1.exe` 在安装目录中缺失，父目录 `85A\DNF1.exe` 的 SHA-256 与包内副本相同。
- 台服运行目录替换过 `dbghelp.dll`，另装有 `DNFServer.dll` 和配套 INI。原始 dbghelp 备份与包内文件 SHA-256 相同。早先记录中的普通启动只表明该次未启用额外进程兼容层，不能证明整份目录与压缩包逐字节相同。VM 配套汉化安装与目标 EXE 的 SHA-256 相同，其 PVF 为 `A9BFCD66…`，台服包和正式服务均为 `B4EE7EF6…`。另一份 `85A\地下城与勇士` 为原交接中明确列出的国服，EXE 版本为 8.0.118.0。
- `tools/get-client-origin.ps1` 从指定映像目录读取相关摘要，对照本机压缩包和当前服务端 PVF。`tools/run-native.ps1` 在启动时记录实际映像、PID、兼容选项与这些摘要，隔离 UI 入口也使用同一脚本。台服目录和汉化目录均已只读验证。完整台服实测前的磁盘摘要在 `_tmp/lorien-result-20261125-224536/installed-client-origin.json`。这份文件记录磁盘状态，进程来源另见各次启动记录。此轮核对没有改写客户端文件。

### 11 月 26 日　普通副本难度解锁

- 85A 的 `CParty::DungeonPermission` 和 `addDungeonClear` 处理普通难度通关、后续评级和成员条件。评级门槛分别由 `data_manager_full.cpp` 的第 2、0 号表项给出（从零计数），适用地下城由 `importUltimateDungeonList` 读取 `Etc/UltimateDungeonList.etc`。洛兰另受自身 DGN 的固定难度限制。
- 主要改动在 NativeDungeonRankRules、NativeSoloDungeon、NativeSoloClearPlan、NativeDungeonClearStore、NativeDungeonResultStore、WorldState、ServerHost 和 DungeonResultPackets。通关记录与难度权限同事务提交，增量和重登通知分别发对应权限。旧存档仅从有席位、角色、账号、资源和副本匹配的历史普通通关记录恢复。普通单人分支的复活币操作仍未接通，特殊副本需要各自的通关条件。
- NativePvfRuntimeSelfTest 和 NativeNetworkDungeonReturnSelfTest 增加真实 PVF 换版、固定难度、一次通关后的增量、重复报告和缺字段存档重登用例。发布前先运行隔离构建及回归，日志前缀为 `_tmp/ordinary-champions-20261126-014730/difficulty-`。正式服务继续运行 11 月 25 日 22:57 部署的洛兰结算修正版，DLL 摘要 `7EB4B884…`。本批未部署或写入实机存档。
- 完整 foundation 使用本批初次构建通过（5651d1f223494b83af2ab7d4960bbb10）。补入难度与换版断言后，Release 零警告零错误，wire 通过（f115bb90ff7745a4934d567201cc47ae），其中三次洛兰普通通关均验证权限、重登及翻牌。resource-checks 的服务、技能与 PVF 热更新通过（PVF 为 c05eb50886f7452e9fe98d23fb24cf81）。普通客户端的评分、翻牌界面仍单独待验。

### 11 月 26 日　台服压缩包原样启动

- 从 `85A/DNF.zip` 新解压的目录启动 `Run/DNF.exe`，使用包内 dbghelp.dll。启动前核对 EXE、PVF、dbghelp.dll 与压缩包的 SHA-256 一致，服务端 PVF 与客户端相同。未安装 DNFServer.dll、未用进程兼容层。实验日志放在 `_tmp/lorien-result-20261125-224536/archive-review-data`，两次使用同一已隔离的测试存档。机器已有的 `start.dnf.tw` 本地解析为 127.0.0.2。
- 03:21 在 127.0.0.2:7001 正常启动隔离模拟端，客户端出现 DNF Taiwan 窗口，同一场测试的服务日志没有频道连接。03:26 选择 VM 的频道目录 TCP 端口 7101 再开原包。03:27:06 同一窗口实际发来频道请求 11、9、1 并收到对应回复，随后客户端关闭这条目录连接。日志 `server-7101.log` 记载真实绑定端口和应答。频道目录以后的步骤以客户端界面和游戏会话为准。
- 依照 85A 的 `df_channel_r/src/daemon_config.cpp`，NativeChannelSchedule 与 ServerHost 现在从 `cfg/channel.cfg` 读取 `this_tcp_port`，缺少配置文件的既有安装沿用 7001。启动脚本读取服务就绪日志里的实际端口。NativeChannelReadinessSelfTest 使用 7101、带引号的值、行末注释和后置其他节，实测监听及目录应答。Release 零警告零错误，服务、技能和 PVF 换版回归全部通过，末轮资源标识 e6b1c2f1b02546248b49b0786f7c2c7c。正式实例未部署。
- 03:38 再用原包进程 7760 验证这套服务端配置，启动日志确认实际端口为 7101。三个目录请求均收到应答。窗口捕获仅见黑色主画面及灰色子窗，可访问性树仅有两个窗格，服务端没有选角或入图会话。验证凭证在 `_tmp/lorien-20261121/roster-ui-isolated/appearance-20261126-033751`。隔离客户端各轮均已退出，正式存档未参与。本次创建的原包验收副本约 5.69 GiB，文件清单与压缩包共 3124 项。自动审批拒绝了递归清理该目录的命令，仅返回 blocked by policy。后续隔离验收默认复用同一 `archive-client/Run`，手动安装仍走原有入口。

### 11 月 26 日　洛兰评分、奖励重试和翻牌配置

- `packet_dispatcher_set_play_result.cpp` 在确认清场及首次报告时启动 15 秒定时器。单人报告收齐立即调用 `CParty::SetPlayResult`。该函数先保存最快时间，调用 SendResult 发评分，然后进入 clear_reward，最后设置 30 秒的卡牌定时器。原模拟端要等翻牌准备事务成功才发评分，准备失败会连评分也收不到。
- ServerHost、NativeSoloClearPlan、TutorialRun 现按这项顺序处理普通单人副本。每局保留首次收到的报告。评分发出后，后续报告或该局的一次定时重试继续原来的奖励准备。已生成的卡牌保留，经验、钱包、卡牌和难度权限仍各按原有事务入账。离开本局即丢弃这局的重试安排。
- NativeNetworkDungeonReturnSelfTest 在隔离库拒绝写入奖励账本时，检查客户端已收到评分、角色保存最快时间、经验和金钱原值保留、无卡牌及难度通知。撤销故障后，普通收费场依靠定时器发奖，免费金牌场重发不同评分的报告仍使用第一次的成绩。随后两场都完成选牌、入账和重复提交验证，门票场正常通过。Release 零警告零错误，wire 标识 `0fa02e8a4bdb48d4a585f910d30c8b4e`。日志在 `_tmp/lorien-result-20261125-224536/score-order-wire.log`。
- NativeClearRewardRules 按 `CClearReward::loadScript` 和 `CGeneratorCommonData::loadScript` 的 ScanInt 读取结算整数。NativePvfRuntimeSelfTest 在真实 PVF 的隔离副本将翻牌费用改为 77.75，掉落概率改为 3333.75，基础金币改为 39.75，分别核对生效值和旧资源结果。资源专项正在验证。本批未部署，实机角色存档未参与。
- 上述数字换版的服务、技能、PVF 热更新专项均通过，资源标识 8174beca937840629323ce424a7ada17。进一步按脚本顺序解析重复段。等级区间表写入对应等级，金牌价格和按地图数量的倍率覆盖指定键；每次保底段保留前段条目，但抽取所用总权重由这次的权重重新累加。测试以同一份资源复写 5 级费用，保留 1 级费用，单独更新 pcroom bonus，并在保底池验证行序、抽取上限和实际产物。待本轮整合回归结束补记。

### 11 月 26 日　原包普通频道登录与城镇

- 原包窗口打开后按 Esc 实际显示希洛克选服页。双击第 11 频道后，03:58:29 的 `appearance-20261126-035607/server.log` 显示游戏首包和客户端登录请求均已到达。失败发生在 LocalLoginTicket 将合法本地票据的目录端口固定为 7001，而本次目录与启动参数均为 7101。
- LocalLoginTicket、ServerHost、NativeNetworkRecoverySelfTest 使用正在监听的目录端口匹配本地票据。原有回环地址、启动格式、账号格式与版本检查继续生效。04:02 使用独立 7101 服务，从台服压缩包原样解出的目录登录。画面确认第一个槽位显示二级男鬼剑士、选角进入赛丽亚房间、模型和任务指引均可见。服务端记录 SELECT_CHARACTER 对应角色 1，村庄 1、区域 1。证据在 `_tmp/lorien-20261121/roster-ui-isolated/appearance-20261126-040054`，client-origin.json 含 EXE、两端 PVF 和 dbghelp 摘要，DNFServer.dll 与配置均不存在。
- 本局已点击出口指引、尝试方向移动，未观测到换区请求。使用原 PVF 指令 `//move area 1 2` 的逐键输入在外置聊天栏可见，触发 CMD176；此会话没有启用 GM 模式，也未送出换区请求。原包选角和城镇已实测，普通洛兰首领房与翻牌画面仍待单独实测。隔离进程已结束。正式 service PID 25708 及角色存档均未参与本批构建、登录和验证。
- 票据端口修复后资源专项通过（830a25655cd140dfb200b2b528ba4cff）。包含重复翻牌表的整合版 Release、服务、技能、PVF 换版（53014df039504ef59e1b577957e71b13）、加密通信（60fa4471b555402aaf1b404165bc7b1c）和完整基础回归（c8aa95dc461f48cbb7aa1c541473338d）均通过。日志在 `_tmp/lorien-result-20261125-224536/reward-tables-*`。IDA 复核本版 EXE 的 0x582DA0 按 UID 消费单人成绩、最快时间及新纪录位，评分通知字段布局保持一致。

### 11 月 26 日　普通启动入口支持原包使用的本机地址

- NativeChannelSchedule、ServerHost 读取 85A `df_channel_r/src/daemon_config.cpp` 的 `[server]` 下 `this_ip` 和 `this_tcp_port`。本机服务在配置的 IPv4 回环地址上监听目录和各游戏频道，返回连接抵达的本机地址。既有未配置地址的安装使用 127.0.0.1。NativeChannelReadinessSelfTest 的配置用例包含后置注释、重复端口和独立 bridge 节。
- `start-client.cmd` 支持将台服 `DNF.exe` 的实际路径作为首个参数。指定路径时 `tools/run-native.ps1` 从当前 READY 记录取得目录地址和端口，直接启动该客户端；无参数仍使用原有安装的启动方式。通过实际进程记录所选映像，供后续防止重复启动、备份部署与验收查验。没有改写已安装客户端或 Windows 网络配置。
- `appearance-20261126-044527` 用普通 `--serve` 加独立的数据库、原版 PVF 副本和 `cfg/channel.cfg` 完成频道、选角、进入赛丽亚房间。04:53 在该会话的 `launcher` 子目录以 `start-client.cmd <台服原包的 DNF.exe>` 复测，程序与配置为同版，数据库来自独立测试夹具。日志 `launcher/runtime85/logs/server.log` 记录 04:55:39 的选角成功和城镇区域 1/1。客户端凭证 `launcher/_tmp/client-origin-7896.json` 记录双端 PVF 相同、EXE 与压缩包匹配及兼容脚本关闭。窗口显示二级鬼剑士和赛丽亚。
- 第二轮外层实验脚本在已确认进城后，等待 .cmd 的重定向输出迟迟未返回。按保存的 PID、映像和启动时间关闭这次的客户端与独立服务后，外层取已退出的 PID 导致其状态码为 1。启动脚本本身写入成功的会话和来源记录，两者的结果分别保留。正式服务仍在运行。副本首领的评分和翻牌等待原包实机验证。
- 正常监听地址版本完成 Release、服务、技能和 PVF 换版专项，最终资源标识 5fd607801bd34d53ac2cce650e0b622e。两次测试的额外服务端 PVF 文件在退出后按本轮路径和 SHA-256 清理，保留同源的原包验收目录、独立数据库和启动记录。

### 11 月 26 日　评级配置与服务端地图版本

- NativeDungeonRankRules 依据 `importRankSystemScript` 按出现顺序读取平均通关时间、时间奖励及评级。平均时间可追加其他副本的记录，同键仍报错。时间奖励按原顺序追加，后写的评级段从第一个 16 位阈值覆盖，未覆盖的后续阈值仍保留。NativePvfRuntimeSelfTest 的改版覆盖增补副本及 40 秒奖励，并用后置短评级段验证 16 位写入和尾部保留。Release、服务、技能及资源专项通过（3658eb07b8a9455ca75a9287b5fda87e）。
- `rdar_script.cpp` 的 LoadStreamFromPack 优先读请求路径，缺失时调用 findFileWithServerToken 尝试同目录同名的 `(R)` 文件。编译脚本 include 也经 LoadStream。NativePvfArchive 在根脚本和嵌套引用上复用此规则，保留真实来源偏移、版本缓存和物理文件提取。NativeTownTravelCatalog 从选中的服务端地图取得移动区域、任务条件和路径。Python 静态读取工具 tools/native_pvf.py 的令牌模式采用相同顺序。原包共存例子为盗贼的 `nicolasblackareaex.skl` 及其带前缀副本。赛丽亚的 `Elvengard/Gate.map` 只有前缀版本。
- 后续城镇传送核对：台服 EXE 的 `0xBD34A0` 依据消耗品的 int data 选择目的村庄。原生 `CAlchemist::OnTeleportCharacter` 选择村庄的入口区域，取服务器地图第一块 virtual movable area 的整数中心。该药在当前台服脚本要求 60 级，不能作为二级鬼剑士的洛兰验收途径。地图来源已定位，传送药品的使用、冷却、交易状态和通知流程尚未完成。本批使用隔离资料。

### 11 月 26 日　本机 DNF.zip 副本的普通洛兰结算和回城（项目目标安装目录待验）

- `appearance-20261126-060322/client-origin.json` 记录进程 19540 从台服压缩包验收目录启动。两端 PVF 同为 `B4EE7EF6…`，EXE、dbghelp.dll 均与压缩包匹配。服务端用 `_tmp/lorien-result-20261125-224536/client-verification/prepare.py` 生成隔离版，增加代走城镇入口和相邻房门的测试指令。生产源码、原包客户端与地图路线均未加入该指令。
- 账号在隔离库 GM 名单内。06:09 原包按 PVF 的 GM 模式命令发出 CMD176，模拟端开启模式。NativeGameMasterCommands 和 NativePvfResources 从当前资源读取启用及清房命令，ServerHost 在启用前检查已选角和名单等级。重复启用保留模式。普通账号拒绝、未启动时拒绝清房、资源换版后的中文命令等用例已通过。GM 对接属于本地模拟端适配。原 VM 的 CMD176 自身还检查已有 GM 模式。IDA 核对 0xBAE923 的 CMD176 writer 和 0x13C6E40 的字符串编码。日志在 `_tmp/lorien-result-20261125-224536/gm-command-*`。
- 客户端选择普通洛兰，在地图 3、8、14 依次加载。GM 清除各房 4、4、7 个敌人，房间移动由隔离指令触发。06:20:58 清场后客户端自行提交 45 字节的 CMD46，收到评分 NOTI34、奖励 NOTI35，随后发送 CMD69 和 CMD70。倒计时选择普通牌。SQLite 完整性检查通过，一个席位、一份收据、一局 settled=1。评分 50，经验 1171→1467，金币 159→180，最快时间 262736 毫秒，难度权限保存为 1。
- 原包显示“是否繼續？”菜单，点击“返回城鎮”后实际返回艾尔文防线，同一会话于 06:23:48 记录回城。交互式手动选牌尚缺该原包的实测样本，普通攻击击杀及步行跨门也未在此轮覆盖。隔离进程已退出。本批修复留在源码，正式服务运行先前部署。
- 服务端地图选择的完整基础回归通过（1383340f02214a0cab91652690c74f2c），包含嵌套引用实际物理来源的换版专项通过（12777e026e3d444785b54543cf67879f）。脚本索引验证覆盖无前缀优先和缺失时的服务端前缀选择。GM 批次在加密协议回归（7fb53811bb5c4442a5455333b8ff542e）及资源回归（4390128cf3a64be7a392cc93e3e73b38）通过。
- 第二次原包验收使用同一个隔离路线工具、独立数据库和相同的台服原包。证据目录 `_tmp/lorien-20261121/roster-ui-isolated/appearance-20261126-071254` 的 `client-origin.json`、`logs/server.log` 和 `server-data/native85.db` 可交叉核对。普通洛兰地图 15 的首领房清场后，窗口依次显示 Rank、Result 和八张可选卡。倒计时结算的一局获得 414 经验和 26 金币。随后同一角色再次进入普通洛兰，亲自点击上排第二张普通牌、下排第三张金牌。07:35:52 两次 CMD71 分别扣费 0 和 100，翻出的普通牌发放 33 金币，金牌发放装备 14400。余额 185→118，经验 1585→1999，数据库每局各一份收据，quick_check 为 ok。07:38:31 点击结算菜单返回艾尔文防线。主动选牌与超时自动选牌均完成原包验收，清怪与换房仍按本节记录的方式执行。
- NativeClearRewardRules 的概率向量扩容保留旧前缀，后补行在按等级取第一条时与原生零记录一致。只指定大行数时不预分配整张表，显式写入的行数由实际脚本内容决定。重复调整概率条数的隔离 PVF 回归通过（e1091f4eacb54f41b8ab395a2ff941a6）。

### 11 月 26 日　客户端目录更正与城镇传送回归

- 项目最初指定的台服安装目录在 `docs/handoff/DSH会话摘录-2026-11-05.md` 第 11 行。07:12 隔离会话的实际进程为 `archive-client/Run/DNF.exe`，其来源记录中 `projectImagePathMatches=false`。这轮观察到的评分、翻牌和回城只登记在该 ZIP 副本上。较早四轮使用 VM 配套汉化端的记录已撤回。安装目录与 ZIP 的 EXE、PVF 相同，dbghelp 与本地连接组件存在差异。正式客户端普通洛兰仍待验。
- 移除隔离脚本 `_tmp/lorien-20261121/roster-ui-isolated/check-appearance.ps1` 根据是否提供测试库自动切换 ZIP 的分支，并在 AGENTS.md 校正验收说明。使用隔离存档时也默认选项目安装目录。当前手工入口是 `start-client.cmd`。更正期间未启动游戏。
- 城镇传送药使用流程位于 NativeTeleportPackets、NativeTownStore、NativeInventoryStore、NativeStackableUseCatalog、NativeTownTravelCatalog、NativeWorldSessions 和 ServerHost。CMD237 读取道具格、物品标记、空间、目标村庄。85A 的 teleport_dispatcher.cpp、calchemist_stackable_runtime.cpp、game_world_runtime.cpp、stackable_script.cpp 以及 EXE 0xBD34A0 支持该流程。传送药等级、使用地点、冷却、目的地和地图入口中心来自当前 PVF；事务一起保存位置与消耗。按单人城镇实现，组队、交易状态及原版冷却拒绝应答待核对。技能动作与真实道具界面也仍有待实测项。
- 首轮普通通信测试标识 61e41a1bca5f460e810b896a9afcb036。NativeTownDirectionWireSelfTest 增加 12 职业等级、库存、目标中心、写入失败回滚和重复请求检查。NativePvfRuntimeSelfTest 增加真实资源换版，覆盖药品等级、可选村庄、维护冷却、重复段与入口矩形平移。当前正在串行运行 resource-checks、foundation 和 wire，专项日志保存在 `_tmp/lorien-result-20261125-224536/potion-*`。本批尚未部署。
- 资源换版回归和服务、城镇技能专项通过，PVF 标识 b8e39136dbd747bd8a14aeba63d8a094，Release 零警告零错误。隔离脚本的三个来源分支均以脚本自身的路径选择表达式离线执行，默认提供存档仍选项目目录，显式指定的 ZIP 和 VM 模式各取对应路径。下一次进程凭证另有 clientSource 和实际映像核对。
- IDA 复核 VM 彩虹积分查询。0x871FCE0 的分派表指向 0x84D7DB0，0x84D7D40 检查角色、账号和事件脚本管理器，0x84D7C50 从角色事件类型 15 读取阶段及积分。VM 与随源码恢复的启用条件一致，未提供独立的官方活动日期证据。此处仅记录调查，尚未增加活动开关或积分发放。
- 完整 foundation（af743e9fdc9a40f082c509d751d90042）与本版 wire（b1deb134667348b6af2f8cef28872e5b）均退出 0。普通洛兰、12 职业城镇与传送药均使用隔离库。前述资源换版、foundation、wire 的完整输出已分别保留。

### 11 月 26 日　项目安装目录普通洛兰实机复测

- 两次 Windows 进程均实际加载 `D:/网单/DNF/85A/DNF/Run/DNF.exe`。092614 的隔离脚本首次使用自定义端口时，PowerShell 把尾随问号当作变量名的一部分，导致传入票据缺少端口。改用显式格式化后，092839 会话 PID 16432 经希洛克 11 频道看到二级鬼剑士、选角进城、模型正常。两端 PVF 摘要相同。本机安装目录含原有连接组件。
- 实际选中洛兰并进入地图。隔离服务使用与先前 ZIP 对照相同的测试构建，角色通过 GM 指令清怪，跨门用测试服代走。地图 4、3、8、10 和首领地图 15 依次清场。09:56:48 首领房 7 个敌人清除，随后服务处理通关报告、发放评分和奖励，客户端显示 Reward。自动结算后游戏提示获得 33 金币，出现“是否繼續？”菜单。09:58:10 点击返回城镇，画面已回到艾尔文防线。
- 对照测试库复制前后，角色金币 118→151、经验 1999→2493，奖励收据 2→3，两库 quick_check 均为 ok。证据目录为 `_tmp/lorien-20261121/roster-ui-isolated/appearance-20261126-092839/` 的 client-origin.json、server.log、server-data/native85.db。此轮覆盖测试服清场后的自动结算、入账和回城，普通攻击击杀、步行跨门和主动点牌需分别验收。窗口和本轮服务已退出，安装目录的 DNFServer.ini 与本轮独立备份 SHA-256 一致。正式实例 25708 继续运行，本批未部署。

### 11 月 26 日　普通地下城的地图、怪物和物件通关条件

- 重新核对原始故障会话 `_tmp/lorien-result-20261125-224536/before-server.log`。22:41:33 地图 15 的首领先于最后一只哥布林死亡。两条 CMD39 都被接受，最后一只死亡后服务端发 NOTI31，随后的首领校验也成功。接下来收到的 45 字节 CMD46 被旧解析器拒绝。这份历史样本和上批 GM 实测分别覆盖战斗上报及修正版的结算展示。
- 现用 PVF 的 12 份 DGN 共含 23 条迷宫通关条件，其中 21 条要求摧毁指定物件，2 条要求清指定地图。Dungeon 110 的目标是物件 8500 四次。85A 的 map_runtime.cpp 读取每条目标和次数，清地图强制计一次。battle_field_select_helpers_runtime.cpp 按所选迷宫建立本局计数；battle_field_front_runtime.cpp 逐条累积，遇到已满的同类同目标行停止。cparty_die_mob_runtime.cpp 在有效击杀后先检查房间是否清空和终点坐标，再按怪物原始类别更新猎杀条件。CMD39 的物件分支查当前地图的静态物件，通关后晚到的死亡上报走拒绝应答。
- 变更位于 NativeDungeonCatalog、NativeDungeonSceneLoader、NativeSoloDungeon、NativeTutorial、TutorialRun、ServerHost、INativeDungeonRun、NativeDungeonResult、NativeDungeonClearStore、NativeDungeonCardRound。通关目标和各地图可摧毁物件随入图快照绑定，结算入口验证配置条件的实际完成情况。NativePvfRuntimeSelfTest 在同一真实洛兰 PVF 的隔离副本加入清地图和摧毁物件两次，验证新代在起始房可完成，旧代继续照原来的路线运行。旧帧、地图外目标和通关后上报均有专项覆盖。NativeDungeonRecoverySelfTest 已同步结算凭据，NativeNetworkDungeonReturnSelfTest 和 NativeNetworkGlobalTutorialSelfTest 增补加密连接上的物件通关用例。
- `_tmp/static-repair-20261119/verify.ps1 -Stage resource-checks` 通过，热更新标识 03140afce4b34c348e21d1be2a9eae1d。首轮 wire 通过（336bc5aca2a94c8c83926302a4416015），新增的加密物件用例需在重新构建后验证。日志在 `_tmp/lorien-result-20261125-224536/conditions-*`。本批使用隔离存档，未部署。特殊玩法另有各自的入口、演员或物件处理，单条通关判定的通过不能代表整个副本可玩。

- 完整基础回归退出 0（f2fe304e1a5245ef9215d8b1fa3d01a7）。新增的加密用例重新构建后通过（08a6ca1cbe03453c8ba63a1e000c0496）。隔离洛兰在首领与杂兵仍存活时，由第二个有效的物件报告触发通关，随后完成现有整套评分、经验、翻牌和任务检查。重放首个物件报告没有提前触发，通关后报告剩余活怪收到原生的 CMD39 拒绝回执。

### 11 月 26 日　精英怪死亡后的钥匙计数

- 85A 的 CBattle_Field::kill_monster 在角色分类 1 有效死亡后取一次 libc rand，余数 1 至 99 使本局计数加一。CParty::die_mob 先发 NOTI38，再给分类 1 发独立 NOTI50。IDA 在台服 EXE 0x583659 复核死亡通知的单字节读取，0x590C09 复核 NOTI50 对客户端计数的写入。reset_field 仅在重置副本时清零。原模拟端始终写零并缺少 NOTI50。
- TutorialRun、ServerHost、MonsterDropPackets 已按本局保存计数。GM 批量清房保留每只怪死亡时的值。普通角色类型保留死亡通知的哨兵值。NativeNetworkDungeonReturnSelfTest 将隔离洛兰起始地图的精英数设为 2，逐只验证死亡通知、同步通知和后续房间。Release 零警告零错误，包含物件通关的加密回归退出 0（7db1f92d6ba2476b9b5cd86f9d463b15）。日志在 _tmp/lorien-result-20261125-224536/champion-count-wire.log。本批未部署。

### 11 月 26 日　每图怪物掉落上限和地下城指定掉落

- 85A 的 CBattle_Field::ConsistMap 在生成房间的怪物和物件后调用 MapInfo::SelectDonsterItemDropLimit，按当前房间的 UID 列表打乱顺序。普通静态地图怪的 counted_by_map_info_ 为零。非零地图例外优先于服务端全局配置。挑选发生在入房时，回访沿用本房原选择。击杀奖励计数使用另一项地图例外。CBattle_Field::_MakeDropItems 独立调用 CDungeonDrop::generateSpecificItem，从地下城的 [dungeon drop] 按原顺序权重选取一个类型 1 成品。
- NativeDungeonKillRules、NativeMapCatalog、NativeMonsterDropRules、TutorialRun 和 NativeTutorialMonsterDropGenerator 已接入普通房间掉落资格与地下城指定掉落。NativePvfFixture、NativePvfRuntimeSelfTest 在隔离 PVF 写入两次地图例外并验证后值、新旧资源代、每房只选两只及受限怪物仍掉地下城指定物品。原来非零上限会导致所有怪物掉落被跳过。改版测试首次因原包词表缺少这些标签中止，改为沿用测试词表并追加索引。另一轮发现把资格放进怪物模板会影响客户端入图的模板一致性校验，现以房间 UID 集合保存。资源专项 09b9d5bcd77b4f48aaf12b5513fdc302、通信专项 9ed6d25c6e9b406b89d90036ef2a7f6d 通过。
- 同批补充地下城指定装备的怪物死亡通知及拾取。NativeGroundItemRegistry、MonsterDropPackets、NativeInventoryStore、WorldState、ServerHost 与 TutorialRun 使用掉落成品自身的显示增幅字段，保留物品的真实增幅、怪物来源与附加信息。NativePvfRuntimeSelfTest 对未净化装备检查 NOTI38、实际入库和后续净化。末轮使用 room-drop-*、ground-equipment-* 日志串行验证。本批使用隔离数据。世界掉落非空与独立掉落表、部分装备形态的端到端处理仍待推进。
- 指定装备的末轮资源、协议和完整基础回归均通过，分别为 c39b482868fd4f6f9b94e9b784f35646、264209303df9496aa66966ac7d6c8a40、314a2beffbe3452196b523d858362698。测试核对怪物死亡通知内未净化字段、地面物品身份、入库和后续净化。

### 11 月 26 日　怪物自身的物品表与世界掉落

- 85A 的 CMonsterDrop::_generateMonseterSpecificItem 和 CMonster::drop_item_index 先按脚本指定次数抽普通表，再按非零的怪物类别多抽一次。采用专属总概率表的怪物另用全局随机数来源。CWorldDrop::generateRandomItem 在普通单人场按怪物等级选择表，每次尝试先判概率，再按累计权重严格比较。世界掉落创建普通成品，地下城和怪物专属掉落使用类型 1。ImportWorldDrop 的重复索引沿用前面的候选物品并以本行重算总权重。检查了每张表实际启用的等级和候选行。
- NativeTutorialMonsterDropGenerator、NativeMonsterDropRules 和 NativePvfRuntimeSelfTest 接入上述路径。带独立掉落记录的哥布林也继续处理已经实现的普通、专属和世界掉落。改版 PVF 与旧代并存时，隔离测试得到物品顺序 1047、1004、1055，对应怪物、地下城和世界三个来源。正常 Release、服务与技能回归、热更新 d1101056347f49c09f461db792e823d8、协议 459ec5c9a8d74fa59cb04e508294837f 已通过。尚未完备的分支包括独立掉落、时装和部分特殊池。专属掉落的物品按普通背包模型覆盖。
- 继续将 CMonster::generateCatchMonsterItem 接到 CMD39 的完成标志。它在有效捕获时逐行判概率，按配置数量复制生成的成品，随后进入常规掉落。VerifyTeleportUpdate 所属的同一套资源热更回归增加成功和未标记捕获的对照，结果待当前串行回归。证据日志在 _tmp/lorien-result-20261125-224536/specific-world-* 和 capture-*。本批未部署或写实机存档。

- 捕获标志与普通击杀的最终回归通过。隔离配置发两件捕获物品时，通知内包含两条成品记录；同一配置未标记捕获时保留常规掉落。资源、通信、基础回归标识分别为 4738a07bdc9644edb660d1dc5d2ed4e2、466693a2da8c414b8450d7babbd36a3e、305bcabe2f6f4cd3a54470fd688c1df3。

### 11 月 26 日　普通单人怪物的独立掉落

- 原生 monster_runtime.cpp 按基础怪物脚本编号绑定 etc/independent_drop.etc 的分组零行。battle_field_die_mob_runtime.cpp 与 independent_drop_generator_runtime.cpp 共同确定调用参数：使用怪物等级检查区间、地下城难度选概率、队伍人数选尝试次数，按掉落物品匹配等级差修正。文件组和行内组按权重顺序选取。直接物品按本行成功次数和上限生成。
- NativeIndependentDropCatalog、NativeTutorialMonsterDropGenerator、NativeIndependentDropSelfTest、NativePvfRuntimeSelfTest。修正十六进制输入的读取，普通击杀按本局资源先生成独立掉落，再处理捕获与其他来源。隔离洛兰将哥布林的 3015 配置为三次尝试且最多两件，换版后实际获得两件，随后依次得到怪物专属、地下城和世界物品。原资源仍保持原始概率。Release、服务和城镇技能回归已通过，PVF 标识 8942cbf599cc4322854448441efb9538，通信标识 7d1b6066499a48669d6f8db2da1aa7d8。完整输出在 _tmp/lorien-result-20261125-224536/independent-*。当前覆盖普通单人场，特殊模式加成、时装生成及原版实机画面仍分别待验。本批未部署。

### 11 月 26 日　洛兰实机死亡与普通单人复活

- 隔离测试目录 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261126-154325 记录了台服安装目录 D:/网单/DNF/85A/DNF/Run/DNF.exe 的实际映像和两端 PVF。测试服预选普通洛兰并将起点移至首领房，客户端实际加载地图 15 和七个敌人。普通攻击期间出现耐久上报，角色倒地后显示幽灵状态。16:30:20 客户端发来 8 字节 CMD40，旧服务记录为未支持。这一局没有击杀首领，普通攻击击杀后的自动结算仍待实测。
- 已按 character_runtime_dispatchers.cpp、cparty_death_runtime.cpp、cparty_giveup_state_leaves.cpp、cparty_dungeon_fail_runtime.cpp、packet_dispatcher_use_coin.cpp 和 inventory_value_state_batch026_runtime.cpp 接入普通单人死亡与复活。TutorialRequests 读取死亡原因、数值及复活目标。TutorialRun、ServerHost 按本局身份处理 NOTI32、10 秒失败计时与复活应答。TutorialProgress 在事务内复读角色余额，先用普通余额，再扣付费币。NativeDungeonCatalog、NativeSoloDungeon 读取地下城及难度的用币限制与免费条件。NativeSoloClearPlan 依据本局实际复活次数校验无复活难度资格。
- NativeNetworkDungeonReturnSelfTest 在实际加密连接上验证普通与付费币扣减顺序、余额不足、错误目标、写库失败后重试、旧死亡请求与旧复活请求重发、超时回城和复活后正常通关。换用隔离 PVF 后，零余额、零次数上限的免费难度仍可复活，通知带免费标志，数据库余额为零。Release 零警告零错误，最终通信回归标识 6fcc0f25573b4388803da04c03efcdda，日志为 _tmp/lorien-result-20261125-224536/free-revival-wire.log。本轮修改在工作区，正式服务尚未部署。
- 独立掉落完整基础回归标识 2ad3c5b92661446a892da84c552dfa7c。随后修正怪物与装备数值读取，以及重复队伍人数掉落配置的字节覆盖。资源换版、通信和基础回归标识分别为 9567045293a74f1594cb22913496a2d1、14433f570cda4b61a05738eb6df7720a、2c271149e53b4165b8129f49f0f52f88。日志保存在同一目录的 numeric-drop-*。高级角色失败时的虚弱惩罚是下一处待核对分支。

### 11 月 26 日　客户端组件核对与普通副本倒地、通关竞态

- 复核工作区指定的台服安装。11 月 26 日 09:28、15:43 两次进程都在 D:/网单/DNF/85A/DNF/Run。该目录的 DNF.exe、Script.pvf 和正式服 PVF 对得上本机 DNF.zip，dbghelp.dll 不同，另有 DNFServer.dll、DNFServer.ini。ZIP 对照目录的 dbghelp.dll 与包内一致。tools/get-client-origin.ps1、tools/run-native.ps1 和隔离脚本补记磁盘差异及启动时实际加载的两个连接模块路径，按 PID 核实映像。两份磁盘复核 JSON 在 _tmp/lorien-result-20261125-224536/*-component-review.json。之前的 GM 清场、普通攻击倒地和 VM 对照使用的客户端及各自观察仍见上文。用户指出用错客户端后，本轮先做离线验证，普通攻击击杀仍待验。
- 85A 的 CParty::ClearDungeon 设置胜利标记。CParty::party_dungeon_fail 在计时器触发时再次检查胜利和成员生死，DisPatcher_DieMob 的普通分支准许最后一击在死亡之后上报。TutorialRun 保留倒地状态，获胜后撤销失败计时。NativeDungeonSelfTest 对多个洛兰起点与首领房组合覆盖倒地和胜利相邻的情况。
- NativePvfResources 从 etc/serverparameter.etc 的所有 [light server no] 段读取轻量大区。本机原始值为 8，希罗克为 3。ServerHost、TutorialProgress、WorldPackets 给普通单人场的失败回城和提前退出接上 CUser::giveup_panalty。角色等级大于 17 时按原生规则存体力 10，城镇区域通知后、基本资料前发送一次 NOTI33。城镇每分钟恢复体力仍走 NOTI4。IDA 核对客户端 0x5816D0 从包读一个字节并给本地人物写入数值。当前主线没有可激活会员权益类型 12 的入口，特殊玩法仍由普通副本入场校验拦截。
- NativeNetworkDungeonReturnSelfTest 和 NativePvfRuntimeSelfTest 增补 17／18 级、GM 模式、换版轻量大区、写库失败重试和重选后还原体力的验证。资源回归通过（310082b638ad471c9c7357e637579bd7）。第一轮通信测试发现误用了城镇恢复通知 NOTI4，当时数据库内体力确为 10。修正为失败回城专用 NOTI33 后重新构建。其余输出在 _tmp/lorien-result-20261125-224536/weakness-*。本批未部署，使用隔离存档。

- 客户端校验以本机 D:/网单/DNF/85A/DNF.zip 为对照，逐文件计算 SHA-256。原工作区已有解压副本的 3124/3124 个文件相同，额外文件为零。指定安装树有 3122 个相同，Run/dbghelp.dll 不同、Run/DNF1.exe 缺失，另有 14 个文件。文件级差异在 _tmp/lorien-result-20261125-224536/client-full-sha256-review.json。原包对照启动会同时核对实际进程映像和当时已加载的连接 DLL。
- 普通结算和倒地修复的 Release 构建零警告零错误。隔离 wire 为 2b5927caffc84b72bae8f93c939fdefe，完整 foundation 为 fe30f8c4e8da49a7b347074e966eff0b。验证轻量服额外入场会正常消耗第一间的疲劳，测试总数已计入这一次。测试日志读取与服务端写入使用同一把锁后，wire 再次通过（8b1d895f7bc04dc49cb78fec8b35a296）。正式服和实机库均未部署或改写。
- 原包实机只使用独立角色库副本。FighterFixture 在隔离构建内按游戏经验和 PVF 成长规则准备 50 级鬼剑士、装备有效的 50 级太刀 27672。191721 成功登录进城，193704 首领地图 14 的七个敌人实际加载，并收到客户端 CMD37。这份首领地图没有普通起点的 [dungeon start area]，该局没有收到怪物击杀 CMD39 或结算 CMD46。195510 改为从正常地图 3 开始，测试服立即发送地图 8，客户端没有完成第二次加载。200227 取消自动选图后，客户端在打开选择界面约 29 秒后发 CMD132 回城。这些记录位于 _tmp/lorien-20261121/roster-ui-isolated/appearance-20261126-* 的对应时间目录。四次隔离会话均已退出。首领房尚缺玩家普攻击杀及随后自动结算的完整证据。保留已备好的测试角色供正常进门复核。

### 11 月 26 日　首房和后续房间的加载通知

- 原生 cparty_finish_loading_runtime.cpp 的首次 OnStartMapFinishLoading 在门票事务后应答 CMD37，后续各房只发 NOTI30。同房重报直接返回。cparty_accessors_runtime.cpp、cparty_dungeon_start_runtime.cpp 和 dungeon_runtime_constants.cpp 确认单人每次进图等待 120 秒，过期按无虚弱退出。引用的源文件内 IDA 地址与目前挂载的 VM 重编译 ELF 地址不同，本批按函数源码归属核对。
- TutorialRun、ServerHost 按已发布的房间和请求序号处理确认与超时。NativeNetworkDungeonReturnSelfTest 在普通洛兰实际加密通信中验证门票事务、旧房重报和后续房没有首房应答；NativeNetworkGlobalTutorialSelfTest 验证各职业全局教程。NativeNetworkRecoverySelfTest 用受控时钟验证 119999 毫秒仍等待，120000 毫秒无虚弱回城、迟到报告、重新进入和及时加载后撤销超时。
- Release 零警告零错误，加密回归 c10868dcc59043359c9e6196b6d7b816、完整基础回归 74cfcbab86ad492f8ae61bfc1906c1d8 均通过。输出在 _tmp/lorien-result-20261125-224536/room-loading-*.log。此次修复未部署。上轮由测试服务代走的房间未收到第二次加载确认，尚未证实与重复应答有关。

### 11 月 26 日　普通地下城击杀经验和周末加成

- CParty::kill_monster、getMonsterTotalExp、sumGainedEachExp、map_monster::isNamedMonster 和 CUser::gain_exp_sp 确认普通副本每只怪物的经验在死亡通知前到账。原模拟端只在通关时发经验。核对当前台服 EXE 的 0x5990C0，从角色等级、当前总经验到最后两个分类共读取 49 字节。服务端对照了 type 87 周末奖励的取整、队伍权重及具名怪物按编号的三倍系数；type 24 的队伍活动按 85A 规则需要多于一人。
- NativeDungeonEconomyRules、TutorialProgress、NativeTutorial、WorldPackets、ServerHost 已接通普通单人 CMD39 的经验事务。基础经验取现有 monster_reward_ref，角色与怪物等级、房间实际类型、难度和当前副本绑定的 PVF 共同决定数值。升一级时保存角色、成长属性、SP/SFP，并向客户端发送经验和角色详情。关闭后重开保留已获得的经验。有效击杀的掉落禁止标志不取消击杀经验；GM 清房没有经过这条正常击杀发奖入口。特殊副本、尚未激活的会员、持续药效和公会加成仍需要对应业务入口。
- NativePvfRuntimeSelfTest 在同一份隔离归档追加首领倍率和周末百分比，收入 288→720，持有旧归档仍为 288。NativeNetworkDungeonReturnSelfTest 逐怪核对加密 NOTI37 的经验、周末分类、数据库及后续 NOTI38，另验证 SQLite 中止后同一只怪可重试且重报不重复发奖。首次通信测试的重报读取提前消费了精英钥匙通知，已调整用例按正常顺序收包。
- Release 零警告零错误，资源换版 14a91fa869554eadab6dba3288e7c449、加密通信 3f4f344290ac4be6929bb854d523008a、完整基础回归 b00fa1ac45da445dbd9ff9d5a70d6a24 均通过。日志在 _tmp/lorien-result-20261125-224536/hunting-exp-* 和 hunting-checked-*。本批未部署。后续命中任务怪时还需处理 PVF 的任务材料。当前 PVF 有 1587 行 [monster reward item]、1510 行 [enemy reward item]，共 363 种物品，逐项均为 [quest] 类型。

### 11 月 26 日　任务怪材料直接入包

- NativeQuestCatalog、NativePvfResources 和 NativeItemCatalog 读取普通与轻量大区的击杀物品表、地图及难度限制、每条记录的尝试次数、背包数量上限和装备的 [quest item drop rate bonus]。相同用途的段以脚本中最后一次定义为准，发布资源时逐项校验生效奖励的物品类型。85A 的 ParseMonsterRewardItems、Quest::CheckKillMonster 和 CUser::CheckQuestMonster 给出字段和判定顺序。对照 dnf-winport 的 CItemList/insert_item.inc，其原版汇编注释确认装备索引是查询键，数值为掉率加成。85A 恢复源码在该索引处把键值写反。
- NativeQuestMonsterRewards、TutorialProgress、ServerHost、WorldState 和 InventoryPackets 按已接任务槽处理。每次实际死亡按怪物编号、普通敌人或 APC、所在副本和难度匹配。达到任务上限时从其余候选中重抽，命中的材料直接写现有任务物品格或走正常入包，随击杀经验同事务提交。现有任务格追加沿用原版 update_item，只受该任务的数量上限约束。未实现的持续炼金药效、会员 79 与特殊玩法的额外倍率仍需各自所有者。
- NativeNetworkDungeonReturnSelfTest 在加密洛兰修改任务 102 的普通与轻量表，核对两次击杀把材料累加至三件、数据库与物品变化通知一致。写库故障后重试只入账一次。NativePvfRuntimeSelfTest 用真实资源热换测试装备加成、新旧大区表、数量上限、普通怪与 APC 差异及满格原栈的直接追加。Release 零警告零错误，最终资源 cd6299f7808d4384862ba0b4b38b7260、通信 48a899504fc047d8ade47e284e96e81a、基础 4e8e5f7e96e24e3a91ffd02d2c0706c4 均通过。日志前缀为 _tmp/lorien-result-20261125-224536/quest-monster-full-*。正式端未部署。

### 11 月 26 日　普通副本的活动怪物

- 现行 PVF 有 29 个地下城仅因为声明 [event monster] 被旧的普通入场判断拒绝。已对照 85A 的 dungeon script importer、BuildEventMonsters、CBattle_Field::add_monster_event 和 MapInfo::SelectDonsterItemDropLimit，接入启动时的活动 36、迷宫内选格及实际房间出怪。未开启活动时使用普通房间，开启后按本局资源的尝试次数、权重和位置表生成。怪物类型、等级、掉落次数和原生四字节生成序号随本局保留。
- NativeDungeonCatalog、NativeDungeonSceneLoader、NativeSoloDungeon、NativeTutorial、LocalStore、TutorialRun、WorldPackets、ServerHost 及对应回归已更新。使用真实原包校验烈焰格拉卡和龙人之塔入场、首房序列化。独立 PVF 换版校验普通/活动怪掉落上限、候选房间及位置轮用。加密洛兰检测编号 10000 的活动怪，实际发出击杀和经验。首次通信测试的隔离库活动行主键重复，已更正该测试数据。
- Release 零警告零错误，资源 2bf46c02541741f6ad45f5635cb0f9b8，通信 699eb5c8d8f44d66803bdf5551869550，完整基础 dbd061499afc4f60835120505b9b9edf。证据在 _tmp/lorien-result-20261125-224536/event-actors-*。尚未验证这 29 个地下城的逐个通关画面；特殊活动类型另有自己的选图和入场规则。本批未部署。

### 11 月 26 日　首领先于杂兵死亡时的结算

- 85A 的 Dispatcher_BossDieCheck 按已分配首领 UID 消耗本局队列。最后一项触发一秒计时。CParty::OnTimeoutBossDie 先检查胜利标记，对剩余非零队伍单位调用通常的 kill_monster。Windows 移植 CPartyDepsD2/OnTimeoutBossDie.inc 也保留了快照后逐只处理的逻辑。用 IDA 查台服接收分派 0x58F8B0，通知 115 对应 0x5817C0，成功分支读取是否已全部确认与首领 UID。原模拟端只对已经收到 CMD39 的怪物回确认，缺少后续清房。
- TutorialRun、ServerHost 现以本局实际分配的当前房首领为依据。只消费一次有效确认，计时内先收到普通击杀仍走原入口。房间已经完成、已经切换或先到了失败期限时撤销旧清理。超时清房复用普通死亡事务，保留经验、掉落、任务物品与一次性结算。客户端发来的非首领 UID、旧 UID 和重复确认都不能启动清房。
- NativeDungeonSelfTest 验证各职业、双首领、加载前和结算后的计时状态。NativeNetworkDungeonReturnSelfTest 在原 PVF 洛兰最终房分别发送 CMD39 后确认和先确认两种顺序，保留其他活怪。每个实际房内敌人恰一次死亡和经验通知，迟到的同 UID 报告被拒绝。之后完成评分、奖励事务、翻牌、回城和任务交付。Release 零警告零错误，加密回归 eca29aa4681641e39454dc7ff5871deb。记录在 _tmp/lorien-result-20261125-224536/boss-resolution-*。正式端未部署。

- 完整基础回归 e7e2a387c827446c9d9f061b6a48c110 通过。随后在独立角色库实机使用与 DNF.zip 全文件相同的解压副本，实际进程 PID 29076 加载包内 dbghelp.dll，两端 PVF 摘要一致。会话 appearance-20261126-232910 由测试服代走普通洛兰，地图 3、8、10、15 均收到实际加载确认。首领房进入时有七只敌人。23:33:39 隔离测试服只处理首领的死亡，23:33:41 服务端发经验和死亡通知，余六只。后续只有耐久等上报，未收到玩家击杀报告、首领确认或通关报告。这个样本验证了加载和仅由服务端杀首领的表现，普通攻击验收仍缺。下一轮 234720 的游戏程序已启动并请求频道目录，computer-use 两次返回 failed to activate captured window；本轮已退出。屏幕键盘为本轮启动，窗口关闭请求后仍在运行，结束其 PID 时 Windows 返回拒绝访问。
- IDA 核对游戏逻辑中的普通死亡 CMD39 writer，包括 0xA3F289 与 0xA9F8F2。NOTI115 的 0x5817C0 先读成功位、确认耗尽位和 UID。直接向相同的包构造入口传常量 117 的查找没有定位出 CMD117 writer，该发送条件仍待核实。

### 11 月 27 日　通关菜单选择与回城

- 台服原包实机日志 appearance-20261126-071254 在 07:29 和 07:38 两次记录 CMD72 的 request=2、command=2，随后到达正式确认。旧服务端忽略第一包。原生 packet_dispatcher_eplp_command.cpp 在状态 2 先广播选择，只有 request=1 才执行。CParty::SelectEPLPCommand 把状态推进至 3 再安排计时，计时回调才返回城镇。dnf-winport 的 dispatch_sig_26.inc 复核了无效选项的应答顺序。
- ServerHost 与 NativeNetworkDungeonReturnSelfTest 接入选择更新、确认、重复请求及回城时限。三种隔离洛兰结算走实际 CMD72，验证结算凭据、选择回显、回城及随后交付任务。Release 零警告零错误，加密通信 4defb4f31927401bbfbb4d39f5b1c3ad，完整基础 93ca7daddcc548a980f8831d04f016c4，见 _tmp/lorien-result-20261125-224536/eplp-selection-*。正式端未部署。

- 对照 dungeon_pvp_dispatchers.h、packet_dispatcher_msg_template.tpp 的 state 5 下限，以及 Dispatcher_BossDieCheck::check_error 的无队伍错误 8。ServerHost、NativeMatchingQueue、NativeWorldSessions 现区分普通城镇、决斗频道大厅、已选副本的队伍和实际决斗房。城镇或匹配中迟到的首领报告静默，副本选择中不存在的 UID 收到错误 21，已进入决斗房的角色收到无副本队伍错误 8。NativeNetworkDungeonReturnSelfTest 覆盖 12 职业，NativeTownSlotWireSelfTest 使用两名真实隔离连接分别验证排队和实际房间。Release 零警告零错误，通信 7d08828fe6044aa8a01eb6b58366c234，城镇 4dbc1287b131495ca3b55bcd4bebceb9，服务 75afa7bf6900450aba6366479e8841dd。日志见 _tmp/lorien-result-20261125-224536/stale-boss-*。本批未部署。

### 11 月 27 日　觉醒技能的固定等级

- 85A 的 ReconcileAutomaticGiveSkillLevels 在获得升级点数后检查第一觉醒所赠的主动技能，按该职业 .chr 和 .skl 的固定等级规则添加、提升或下调技能。SkillSlot::growtype_skill 更新原槽；没有该技能时走 insert_skill。NativeCharacterSkillGrants、NativeSkillCatalog、NativeSkillStore、NativeExperience、NativeTownStore 和 ServerHost 把这一规则接到升级、选角和在线换版。技能条变化时发送 NOTI19。
- NativeSkillBuySelfTest 用隔离女鬼剑验证 54→55 级时 GigaBlade 在扩展快捷格 199 达到 2 级，SP/SFP 只按升级表增加。另验证技能槽已满、旧档技能等级偏高及未觉醒角色。NativeNetworkRecoverySelfTest 把同一 .skl 的成长间隔从 5 改成 1；在线角色保持原槽和点数，新客户端通知和独立读库均为 6 级，重复请求只发布一次。已开始的副本继续绑定入图 PVF。
- Release 零警告零错误，专项和完整基础均通过。日志在 _tmp/lorien-result-20261125-224536/awakening-*，加密换版标识 c6201eb7db464eb6afc6034c001ac483、基础 7854637c580e4d88a9ba46bced4aa633。本批未部署。检查第二技能树时发现旧存档模型只有一套技能、SP 和 SFP；其独立持久化、切换和商城开通仍需完善。

### 11 月 27 日　技能树风格的购买、独立存储和切换

- 台服实际商品 31200 在 etc/newcashshop.etc 的 [premium] 段，对应物品 821，默认售价 1 金币，禁止赠送。原生 CCeraShop::IsSpecialItem 将它分到特殊类型 10。对照 respond_special_item_skill_tree_style、CPremiumLetheManager::InitSkill 和 SkillInitialize，在购买事务中初始化第二套技能、SP 和 SFP。定价、禁赠和开通时的各职业赠送技能均读取本次 PVF。改版允许赠送后，附件领取事务开通收件人的技能风格。
- WorldState、NativeExperience、NativeCharacterSkillGrants、NativeSkillStore、NativeSkillTokenRefund、NativeExpertJobCatalog、NativeCeraCatalog、NativeCeraStore、NativeMailStore、ServerHost、WorldPackets 和 SkillPackets。两套技能分别保存学习、退款、拖动和升级后的点数，指令按原版共用。旧库缺少第二套资料时，第一次加载沿用旧版实际展示的两份相同布局，此后独立保存。IDA 在台服 EXE 的 0x57F37D 注册 CMD260 应答，0x564E10 读取切换后的技能树编号，0x59E260 读取双树技能列表。
- NativeCeraSelfTest、NativeTownSlotWireSelfTest、NativeNetworkRecoverySelfTest、NativeSkillBuySelfTest、NativePvfRuntimeSelfTest 和 NativeNetworkGlobalTutorialSelfTest。12 职业分别购买并核验初始化，另在加密连接对照旧档、购买写库失败重试和重放、两套独立学习与换槽、切回和重登。在隔离 PVF 解除禁赠并改为 7 金币后，发送者从 100 扣到 93，收件人领取并开通，第二次领取失败。二阶段教程恢复分别核验两个布局。首轮回归暴露了旧测试要求两棵树布局相同，现已校正，覆盖原槽和两套真实点数。
- 本批 Release 零警告零错误。资源 e1454dd2d64b47e7aff56587d52322c8，服务 ff8a8cab46414ac78a23c2a1908996ad，完整基础 a1d91b576c0d4e5eaecba0d2df8d545e。日志在 _tmp/lorien-result-20261125-224536/skill-style-delivery-*.log。工作区尚未部署，正式存档未参与。本批仅验证普通角色的两套技能，独立决斗技能数据和临时会员效果仍需各自的加载入口。

### 11 月 27 日　洛兰验收客户端更正

- 用户明确指定工作区的 `start-client.cmd` 和 `D:\网单\DNF\85A\DNF\Run\DNF.exe`。最后两次实机进程实际从 `archive-client/Run/DNF.exe` 启动。此前记为“原包验收”的 ZIP 副本记录统一降为对照。安装目录的 092839 会话曾以 GM 清场看到奖励，普通攻击击杀首领并自动进入评分仍待在指定入口验收。
- 包内 `Run/DNF.exe` 与项目主程序 SHA-256 同为 `378C3D66…64077`，Windows 显示未签名。`Run/DNF1.exe` 与 85A 根目录同名文件的 SHA-256 同为 `91DE2EA1…E05AF`，Garena 签名有效。二者文件版本均为 2.130.8.1。IDA 当前台服分析文件为 `artifacts/ida-native85/DNF-unpacked-analysis.exe`，SHA-256 为 `CD5D4B9D…53208`。分析文件、ZIP 条目和实际进程分别记录。
- `tools/get-client-origin.ps1` 加入实际映像的签名、签名者和命中的 ZIP 条目。项目安装、包内两份 EXE 和本机服务端 PVF 已实际交叉核对。证据在 `_tmp/lorien-result-20261125-224536/client-identity-*.json`。`tools/run-native.ps1` 支持在本次启动的环境内选用工作区 _tmp 下的隔离服务目录，进程记录与日志随测试库保存，客户端仍走原入口。
- 三次均无参数调用项目 `start-client.cmd`。PID 11940 受安装目录的连接配置影响连到正式频道，选角前结束。独立库的会话 26660 和 23240 临时将安装目录连接配置指向 127.0.0.2，使用原目录的 dbghelp.dll、DNFServer.dll 和生效 PVF。独立测试省略仅支持正式实例的可选 Python 兼容层。26660 完成正常选角、进城，23240 在普通洛兰完成结算。证据在 `_tmp/lorien-result-20261125-224536/project-launch/` 的对应 `client-origin-<PID>.json`、`selection-26660.log`、`logs/server.log` 和独立角色库。
- 23240 的路线辅助服务基于本轮源码独立构建，由测试服清理和跨过前置地图 4、3、8。首领地图 14 加载了七只敌人。游戏窗口能以鼠标操作；computer-use 的普通攻击按键尝试未产生客户端击杀报告。隔离服务于 12:42:52 触发一次首领死亡，并于 12:42:56 执行首领确认，剩余六只在一秒计时到期时处理。12:42:57.359 指定客户端自行发来 45 字节 CMD46，显示 Rank、Result、Reward，结算显示 17 经验，金币奖励为 23。点击返回城镇后出现艾尔文防线。隔离库金币 159→182、总经验 62557470→62557490，奖励收据从零变为一，quick_check 为 ok。普通攻击实际击杀首领并由客户端发出首领确认的样本仍缺。已退出测试进程，安装目录的 DNFServer.ini 与启动前独立备份摘要一致，正式实例 25708 在线，本轮没有部署。

### 11 月 27 日　两套技能树的 PVF 退点和前置槽位

- 普通技能选角和资源换版重核已接入 NativeCharacterSkillGrants、NativeSkillStore、NativeTownStore、ServerHost 和 SkillPackets。测试将鬼斩上限降为 9，按每级原价 15、折扣 50% 单独取整，两树各退 21 和 7 SP，强化技能各退 2 和 1 SFP。扩展快捷格上的觉醒技能同时依本代资源更新。加密换版 4cd2c8a0c6f044bcb929e5fd5862fcad，服务 a4baf587c9a0465fb924730fe8fbbbeb，完整基础 4067e1090a2143419b799d916a5b32cf 均通过，日志前缀 `_tmp/lorien-result-20261125-224536/skill-cap-checked-`。
- 此后核对 `CSkill::set_prelearned_skill`、`SkillSlot::check_skill_mastered` 和 `get_skillslot_no` 的两个重载。普通购买对本次暂存布局按 0–5、所属组、198–203 的顺序查找，已保存的树按 0–5、198–203、所属组。组 2 查找到 149。NativeSkillCatalog、NativeSkillStore、NativeCharacterSkillGrants 和 NativeSkillBuySelfTest 现覆盖错组旧档、138–149、扩展栏、两树不同布局、择一退点、重开无重复退点及被移除的技能定义。已学习技能自身在 PVF 重新分组时仍沿用原槽。专项 Release 零警告零错误，技能 e70b046ae6b945cc9ceda8e9b4fbf4ec，加密换版 0b26018bc3d24835b5b320620e092e47 通过。完整回归续见 `_tmp/lorien-result-20261125-224536/skill-prerequisite-selftest.log`。
- 完整基础回归退出 0，标识 e2d79e0a874541618f866ff021942423。源码和隔离测试保存于工作区。本轮正式服务仍运行 11 月 25 日部署的 CMD46 解析修正版。

### 11 月 27 日　物品类型换版与燃烧疲劳活动

- 原先 NativeItemCatalog 取首条物品类型，NativeItemDropCatalog 取末条。85A 的 equipment_script.cpp、stackable_script.cpp 按文件顺序更新类型。两个目录现共用掉落读取器已有的外层区段规则，并按原生 ScanInt 读取掉落等级、生成权重和稀有度。NativeMailSelfTest 在同一物品脚本末尾追加饲料类型，检查实际寄件、领取和背包归属。NativePvfRuntimeSelfTest 将拳套改为护肩，生成权重改为 41.75，验证新代在掉落池使用 41、装备格为 14，保留的旧代仍是武器。Release 零警告零错误，服务专项 c3a4dd7063d441c1aa242490478df507，资源换版 f899a62ba17a4116adc1224d84682c02 通过。各批日志在 `_tmp/lorien-result-20261125-224536/`，前缀为 `item-reclassification-`、`burning-fatigue-`。
- 85A 的 server_parameter_script.cpp 按脚本顺序追加每组十列燃烧疲劳数据。CBurningFatigueEvent::getBonusExpRate 取下一门槛前的上一档，末档之后为零。getRefillFatigue 只返回本次消耗跨过的第一档返还值。已核对 cuser_fatigue_runtime.cpp、gainCurCharacFatigue、CParty::set_clear_reward_exp_parameter 及 Windows 移植的两个活动读取器。VM 的字符串交叉引用把活动开始和结束分别定位到 0x84E83F0、0x84E8430。恢复源码标注的 0x810A0EC 在这份 VM 内属于另一函数。
- NativeFatigueRules、NativeClearExperience、LocalStore、TutorialProgress、ServerHost、NativeSoloClearPlan 接入活动 15。累计消耗决定档位，实际疲劳和幸运点按原有消耗顺序计算；返还与角色存档同事务，并在入场或首次进房成功后下发疲劳通知。普通结算使用本局绑定的 PVF 百分比。原包在 121 点返还 44，活动加成为 100%。本批添加真实资源热换和加密洛兰用例，检查点为 Release、通信、PVF 换版和基础回归排队串行执行。正式端未部署，客户端关闭。
- 对照时装、宠物和倒地规则。单人成员的时装经验加成 2%，宠物 5%，需来自真实的穿戴记录。现有主线尚缺时装背包和已穿戴宠物的独立存储。单人角色在倒地后禁止移动，最后一击可以晚到。原生金币和经验死亡扣减按席位的未参战房数计算，死亡次数不能直接代替。普通攻击亲手击杀洛兰首领的实机样本仍待取得。
- 物品换版完整基础回归 f96d34f6d57f4c60852e1f8025ff522f 通过。另核对了活动 1 的 CUnlimitFatigueEvent 和 CUser::use_fatigue 的返回顺序，接上 NativeLuckRules、LocalStore 和 TutorialProgress。使用量继续累计，疲劳账面值保留，幸运点按当前资源的 [event point per fatigue] 更新，先于活动 15 的返还。台服 EXE 的 0x5A672C 注册 NOTI36，0x593BA0 顺序消费四个 16 位字段。加密通信 b79f088410fc415f91d17cb0b3c8977a、资源换版 f637e8d85c2c4235b91ec8a3bd1239c6 均通过。换版后 121 点档改为返还 13、奖励 37%，两个活动同时启用的用例将事件幸运点设为 73，独立读库确认了两次累计值。

### 11 月 27 日　暗精灵墓地、暗影迷宫的封印怪和首领门

- 当前 451 份 DGN 中，35 和 37 仅因为声明 [boss room entrance condition] 遭到普通地下城入口拒绝。PVF 为墓地配置四种封印怪，为暗影迷宫配置一种。85A 地图读取器独立读取 [monster condition]，生成序号取两个列表在原始脚本当前位置的长度之和。BuildBossConditionPositions 排除起点与首领格，仅从显式地图候选均有条件怪的房间中按行取样，允许重复。add_monster_list_bossroom_condition 按本局分配和当次选中的地图生成匹配怪物。VM 的 0x83E1A70 更新击杀计数，0x83E2BA0 在实际首领坐标按目标逐行核验。Windows 移植的 check_boss_map.inc 也返回错误 7。
- 实现位于 NativeDungeonCatalog、NativeSoloDungeon、NativeDungeonSceneLoader、NativeTutorial、TutorialRun 和 WorldPackets。NativeDungeonSelfTest 在原地图中遍历、击杀、折返并检查门禁。NativePvfRuntimeSelfTest 在独立 PVF 把暗影迷宫的放置数量和开门要求从一只改为两只。目前检查点为等待上批基础回归退出后串行构建。日志前缀为 `_tmp/lorien-result-20261125-224536/boss-room-hunts-`，正式服未部署。
- 燃烧/无限疲劳完整基础 f6a8bd71b06b47369ec7421f3f11bff0 通过。封印怪的首次构建因 switch 局部变量重名失败，修正后 Release 零警告零错误。原图 35、37 的全部五个迷宫遍历、生成、击杀和进入首领房均通过；含真实加密换版的完整基础 65db1ee5511744f8b7c5044cd1677f4a、通信 cd1bcc0a445c4f2bb3925f1d13fc4010 通过。新加密用例把实际封印怪 50097 的 MAP 段加入隔离洛兰，首次揭示 ServerHost 在进入副本自身校验前用距离拦截 CMD45，返回 21。改用统一的 Move 校验后，封印未破时收到 7，合法击杀后通过首领门并完成结算和回城，最终通信 5cfe676c861d447ca0408f332fc6543d 退出 0，日志 `boss-room-dispatch-selftest-wire.log`。
- 普通副本 15、141 的任务迷宫因 [escape hell] 也被旧入口拒绝。Windows 移植的 ImportDungeonScript.inc、GetAppropriateMaze.inc 及 85A 的 battle_field_select_helpers_runtime.cpp 显示该位只在深渊派对过滤任务迷宫。NativeDungeonCatalog 现保存各迷宫的标志，NativeSoloDungeon 放行普通入场；实际剧情场景加载、两种选图方式与标志的对应关系由同一最终通信回归覆盖。未开放深渊派对玩法。该批测试使用隔离资源和角色库，未部署。
- 续做时优先检查商城时装币：选角目前以 LobbyPackets.AvatarCoinResult 固定发送零。85A DB_LoadInventory 按账号 m_id 读 member_avatar_coin，DB_SaveInven 按账号更新。AvatarCoin::BuyProcess 和邮件领取都调用 isAvatarPottery 与生效 PVF 中的 avatar_coin_item_no 比较；CUser::increase_status 第 25 类也会产生余额。当前 `etc/avatar_roulette_jar.etc` 的 [avatar coin info] 为 202，十二个职业的转盘成品列表均为空；`etc/newcashshop.etc` 的 [avatar coin] 段也是空的。核实台服消费入口、账户入账及同账号换角同步，可用隔离资源配置商品验证，成品需要实际 PVF 行。这是下一项已定位的工作。

### 11 月 27 日　商城时装币的账号余额和兑换券

- LocalStore 按 85A 的 member_avatar_coin 建立账号级余额。NativeCeraCatalog 从本代 avatar_roulette_jar.etc 读取时装币物品编号。NativeCeraStore 处理自购、适用的商城赠品和购买次数奖励；NativeMailStore 在领取附件的同一事务内入账。ServerHost、LobbyPackets 处理选角和主动查询 CMD658，并在余额变化后发同步。台服 EXE 在 0x56206D 注册 0x560E70，成功分支读取四字节余额。
- NativePvfRuntimeSelfTest 将时装币配置从 202 改为 8474，新增金币售价 2、数量 3 的时装币商品。验证自购三枚、同一收据重放、赠礼投递、收件账号领取、重复领取和重新打开数据库。资源换版 addb5162b0a74d20aa843d7bccf12714，服务专项 6b4986843c844c908842994ad3a78ea9 已通过。原 PVF 转盘列表为空，未生成虚构成品。
- 另行接入真正的兑换券 690000301，见原生 CUser::increase_status 第 25 类。NativeInventoryStore、NativeItemCatalog、ServerHost、NativeNetworkRecoverySelfTest 按 PVF 的 [minimum rank] 校验，并把减一件、给账号加一枚放在同一事务。CMD30 客户端 reader 0x56EF20 在成功分支读取槽号、状态类别、数值及两个等级字段。检查点为账号时装币首版完整基础回归结束后，构建 `avatar-voucher-*` 并验证加密连接上的有效余额、写入失败重试和成功重放。证据路径沿用上批目录，正式服未部署。
- 首版完整基础 623860b5a56b42029cf2d375058d9af5 通过。兑换券版 Release 零警告零错误，通信 c3e7352f00bc477a8ec83cef3ab4f32b 通过。其完整基础中，双账号、同账号异职业换角、兑换写库失败回滚、重试和重放都已执行到通过的网络恢复用例。完整基础结果以 `avatar-voucher-selftest.log` 的进程退出为准。

### 11 月 27 日　经验书与成长胶囊

- 当前 85A PVF 有 105 个堆叽物品声明 [increase status type]，例如普通经验书 10013004 指定 [expUp]、600。成长胶囊编号 8480 来自 event/growthcapsule.evt，当前物品指定 200000。stackable_script.cpp 的标志取最后一次声明，整数参数按段追加；CUser::increase_status 的普通经验书读取第一个整数，指定成长胶囊还检查角色最低使用等级和 71 级上限。rewardExp 的两个输出实为当前树 SP 的前后值；第一个短整数字段为获得的 SP，第二个为 SFP。前条记录对 CMD30 两个末尾字段的“等级”称呼据此更正。该入口豁免消耗的原生类别为 21，即 [unlimited etc]。
- NativePvfResources、NativeItemCatalog、NativeInventoryStore 和 ServerHost 按本代归档处理上述分支，沿现有经验事务更新角色、两树点数、技能和任务。NativePvfRuntimeSelfTest 更换胶囊编号、使用等级和实际发放经验。NativeNetworkRecoverySelfTest 用第二职业发送真实 CMD30，核对经验、点数、回执及重放。验证日志前缀 `status-exp-`，排在兑换券整合版之后串行构建，正式未部署。
- 兑换券整合版完整基础回归 ff4d0ef6b94c41ed9dbb2feff7df3be3 通过。经验书首轮编译因 ServerHost 局部变量 info 重名失败，改为 levelInfo 后 Release 零警告零错误。资源换版 df08e019652a4f27975fbc0c73749326 通过，完整基础运行中已走完经验书的加密回归。
- 接着核对技能点上限。DB_SaveSkill 分别存两棵树的 32 位余额，CUser::gain_sp 和 gain_sfp 对每棵树分别饱和到 INT_MAX。客户端技能列表与部分回执读取 16 位。原模拟端以 65535 作存档上限，既会拒绝升级，也会让另一棵树少得点数。WorldState、NativeExperience、NativeInventoryStore、NativeSkillStore、WorldPackets 和 SkillPackets 现区分存档余额和发包宽度；CMD30 技能书 1031 和 1038 给两树分别增加 5 和 20 SP，决斗专用树使用时返回错误 19。隔离测试用 65530 及 INT_MAX−5 的两树初值，核对重登后余额与发包低位。验证日志前缀为 `skill-point-books-`，与经验书上批串行。
- 经验书完整基础 3bfe1c4216614d1ebd74a8ba67d86b26 通过。双树技能书与 32 位余额的换版专项 8cf58e49a4134646b2a9a49e8fafecc1、完整基础 46b8de5f505445d6a36d1c896da194ec 均退出 0。仅用隔离存档。

### 11 月 27 日　任务奖励等级表和本地化难度

- 85A importQuestParameterScript 在每个经验、金币表出现处各追加至多 200 个数，难度以首字节为键、保留首次插入值，灰色和绿色等级惩罚取末次设置。任务定义自己的难度将 ASCII 小写转为大写。NativeQuestRewardRules、NativeQuestCatalog、NativePvfArchive、NativeScriptStrings 和 NativeCeraStore 依据这些规则处理分段表、难度键和 n_string.lst 的文本引用。复用相同的文本表读取商城赠礼邮件及满包通知，保留原始 Big5 字节，并识别原生换行转义。NativeQuestSelfTest、NativePvfRuntimeSelfTest 对照整份原包和改版副本，按第 14 级拆分两张表，设置难度 R 的首次值 125.75、第二次值 15，并给任务使用本地化的小写 r 开头字符串。日志前缀 `quest-reward-localized-`。首次编译局部变量重名已修正，Release 零警告零错误，12 职业任务专项 8bb5892b85214b2bbc387a8993517044 通过，换版及后续服务、基础回归正在串行运行。
- 换版用例发现无效难度引用的诊断漏了资源路径，已修复。隔离角色接取旧版任务 201、领取交付材料并完成条件，按新版交付时获得 500 经验和 100 金币，实际扣除材料。重开 SQLite 核对完成标志、经验和余额，重复提交返回 22。最终任务 857f0bdf437c47aa94f93a3ae05a51b3、换版 2fe38973efda44a998b0016b94c4e464、服务 360602836e18481793253a76755977ed、完整基础 0dfe0ef957484c3594bf032ba5e70c26 全部通过。日志前缀 `quest-reward-settlement-`。
- 85A 的 quest_script.cpp 将 [PVP RANK] 写入 value_124，Quest::check_possible 对照 stSelectQuestParam 中角色的实际决斗等级。NativeQuestCatalog 先前把所有正值要求当作不可接受，现比较已读入角色的 NativePvpRecord.Grade。完整扫描当前原包任务索引，要求正决斗等级的任务数为零；这项差异与原包林纳斯后继任务无关。隔离新版给任务 201 设等级 3，测试 NPC 列表、低等级拒绝、读取本地角色的等级 3 后接取和放弃，再重跑原任务结算。Release 零警告零错误，测试日志前缀 `quest-pvp-grade-`。正式服未部署。
- 决斗等级批次的换版 7c0220587c6641c6ad662b74a5fde6d4、任务 5c2bb614e6954f8a83e5ed7272d54dd3、完整基础 89f33cd2049744fbba2a4396af8a3014 都通过。每日修炼的 VM 复核与本记录“每日训练任务补充实证”一致。调用链从 0x86641E0 进入 0x831F0D0，0x81CD600 始终写入同一个集合，调用方按每级 24 字节读取。当前 123 个训练任务中，入选训练表且等级有效的最低等级是 58。已知入口为 GM resetdaily，尚无该 VM 的自动轮换时序证据。

### 11 月 27 日　任务完成信和升级剧情信

- 扫描当前任务索引得 8 个 [mail time]。4106 的 [hunt enemy] 条件完成后除经验和金币外还要寄剧情信，另有 6 个任务在角色达到规定等级时寄信。5486 的主奖励为 [ridable]，仍须骑乘奖励处理。原版没有 [light reward int data] 的解析分支，原 PVF 中也没有这个标签。原模拟端把该标签和非零邮件时机一起归为复杂奖励，导致 4106 直接拒绝领奖。
- 原生 QuestList::select_mail_quest 检查职业、等级、决斗等级、前置及排斥任务和完成状态。CUser::_postQuestTriggerItem 的无附件、金币附件与物品附件分别走系统邮件。寄件人是脚本标题，按 29 字节截取，正文按 255 字节截取。CUser::_check_level_up 在等级循环内逐级调用 _onLevelUp，CUser::quest_action 于成功领奖后、标记完成前检查交付信。NativeQuestCatalog、NativeScriptStrings、NativeQuestMail、LocalStore、NativeQuestStore、TutorialProgress、NativeInventoryStore、NativeDungeonClearStore 和 ServerHost 已接入这两种时机。每次进度及其邮件使用同一事务，在线提示在提交成功后发出。
- NativeQuestSelfTest 用真实任务 4106 验证接取、满足条件、数据库拒绝插信后无金币或经验进账、重试时只投递一封带原生本地化文本的信、重复提交拒绝。Release 零警告零错误，任务专项 82390571216248b9a51998c716ba45e6 通过，`quest-story-mail-*` 余项串行验证。NativePvfRuntimeSelfTest 另以换版任务测试分封金币和物品、独立领取和单次经验书跨多个真实发信等级，日志前缀为 `quest-mail-milestones-`。正式服未部署，客户端关闭。
- 首轮换版 8f959ce991dc4d70925209d88165eea5、服务 83f467efe4fc44cc89093a5824de02c1 和完整基础 6c5947f23edb4490a2fae45bd3d341ec 均通过。复核 quest_script.cpp 的轻量大区覆盖范围后，NativeQuestCatalog 从同代的 [light server no] 选用 [light exposed by npc]、[light level]、[light int data]。显示条件、接取等级和打怪计数随实际大区及 PVF 变化。换版测试令任务 711 的两组各两只怪改为一组四只，隐藏 NPC 委托并变更等级范围。
- 最终版本 Release 零警告零错误。换版专项 7599a26e863a4336962804a3e3658626 验证了金币和物品分封、分别从邮箱领取、跨越多个任务等级逐封投递及轻量大区条件；任务专项 3a996582a62243c9879e57e047b3b5a8 通过。完整基础继续记录在 `quest-mail-milestones-selftest.log`。

### 11 月 27 日　辅助装备、魔法石和活动任务 5486

- 85A 的 CUser::quest_reward 和 VM 的 0x8629D30 均按 PVF 奖励类型 22、目标槽 21 或 22 更新角色 add_slot_flag。台服 CMD34 的 0x57C580 在奖励类型 22 读取两个字节。USERINFO mode 1 的 0x735D6D 读取存档的解锁状态，随后 0x735D8D 读取穿戴物品。CMD395 和 NOTI339 属于另一套切换装备栏的功能。
- NativeQuestCatalog、NativeQuestStore、WorldState、QuestPackets、WorldPackets 和 NativeQuestSelfTest 接入材料、金币、解锁位与完成状态的同事务交付。原始 PVF 的 650（65 级）先于 649（60 级）交付时记录从 2 到 3，材料不足与重复提交都被拒绝。初版 Release 零警告零错误，任务专项 49aa0ff8222344978219bc82ae7081c8 通过。日志前缀在 _tmp/lorien-result-20261125-224536/equipment-slot-quests-。上一批剧情信最终完整基础 e810592d74ac42c792d34e31e8867a7f 通过。
- 原 PVF 的活动任务 5486 默认隐藏，需要 20 个材料 7913。VM 同一领奖函数对奖励 23 走公共完成出口，台服 CMD34 同样直接结束奖励字段。实际物品由任务的 [mail enclose] 配置为一个礼包 10000877。NativeQuestStore 和 QuestPackets 已接入。NativePvfRuntimeSelfTest、NativeQuestSelfTest 加入隔离换版用例，互换 649、650 的目标槽，并仅在测试 PVF 开放 5486，核对材料扣除、邮件可领取和重复领取。验证待下一次串行构建。
- 普通洛兰实机继续使用项目无参数 start-client.cmd。沿用隔离测试服和 50 级鬼剑士，在启动前移出了上次的首领确认信号，本轮不通过服务端触发首领死亡。正式端未部署。
- 槽位首版完整基础退出 0，标识 4e2dfe3676d94dabaabbf6ea8fff47e7。加入换版与 5486 后，Release 零警告零错误，PVF 换版 0150020d7c1e4f83aab79bbb14faacd6 和任务专项 712c364494124e688094d80628f3f1dd 均退出 0。新资源变更的是交付时目标槽，已领取角色重登保留原槽。5486 实际扣去 20 份材料，重开 SQLite 收到一份礼包，通过普通邮箱领取成功，重复提交和领取均被拒绝。原包这组五个骑乘活动任务仍使用各自的曝光条件。

### 11 月 27 日　指定客户端自行击杀普通洛兰首领并结算

- 两局均从项目无参数 start-client.cmd 启动，实际映像为 D:\网单\DNF\85A\DNF\Run\DNF.exe，PID 分别为 30244、5020，安装目录 PVF 与测试服 PVF 摘要一致。第一局地图 15，方向键及 X 的桌面输入尝试未产生客户端击杀。第二局给同一隔离角色穿戴原版 PVF 的受击效果装备 10971、20113、24142。戒指 24142 的效果为受击概率 20% 召出 55 级火精灵。备份和夹具见 project-launch/Data/native85.db.before-reactive 和 client-verification/ReactiveFixture.cs。测试服只代走前置房，没有触发首领伤害或首领确认。正式库未参与。
- 第二局地图 14，角色旁可见 55 级火精灵，六个普通哥布林和首领各自死亡均由客户端发 CMD39。17:02:35 服务端记录首领种类 3、UID 36520、累计伤害 7086、23 次命中、场内剩余零，发 NOTI31。客户端紧接着发送 32 字节 CMD117，以及经正常封装的 45 字节 CMD46。服务端发送评分 NOTI34 和奖励 NOTI35。实际窗口出现 Result（F，13 经验）、Reward、回城选项，回到艾尔文防线。SQLite 金币 182→204，总经验 62557490→62557506，背包新增物品 12400，通关收据 1→2，quick_check 为 ok。单独的 X 键直接击杀样本仍缺；本次已经覆盖由真实战斗产生的首领死亡、自动结算、奖励入库与回城。
- 可重查 _tmp/lorien-result-20261125-224536/project-launch/client-origin-5020.json 和 logs/server.log 的会话 dccb031b-6d4a-48ef-a1ab-fb5cde4b23bf。两次游戏和测试服均已退出，安装目录 DNFServer.ini 恢复到启动前 SHA-256 CAFEC711…F69A6C。本批未部署。

### 11 月 27 日　深渊挑战领奖和世界地图数字字段

- 原包有六个 [hell challenge] 任务。85A 的 quest_script.cpp 将奖励映射为 3，VM 的 0x8629D30 走公共领奖出口，台服 CMD34 的 case 3 不再取任何奖励数据。地区资格另由 CParty::CheckClearQuestHellParty 按世界地图的任务清单核验个人完成位。NativeQuestStore、QuestPackets、NativeQuestSelfTest 接入原包 2603 交付与继承资格，验证付清后重登能够接后续 2610。本项仅涉及任务。
- 85A 的 world_map_script.cpp 使用 ScanInt 和 ScanTypeOrInt，两个入口均接受十进制、十六进制与浮点。NativeWorldMapCatalog 对 [dungeon]、[hell quest]、通行证等改用同一数值约定。[item condition] 每行保留物品编号并消费可选的第二列。NativePvfRuntimeSelfTest 以浮点 3.75 配置入口、十六进制配置条件 2603，核对原版入口仍是洛兰，以及新增成对、独列物品条件的读取。Release 零警告零错误，专项及完整运行日志前缀为 _tmp/lorien-result-20261125-224536/worldmap-hellquest-。

### 11 月 27 日　洛兰两张首领图与普通迷宫人数条件

- 复核项目无参数 start-client.cmd 的会话 5020。独立保存的 project-launch/lorien-reactive-5020.log 与 client-origin-5020.json 对应指定安装。首领房 14 由受击召唤装备参与的实际战斗触发客户端死亡上报、45 字节通关报告、评分与翻牌。SQLite 中该局 03b730ccd2f14c6e8de1caee9e480277 已结算，角色 1 的收据恰好一份。较早备份中没有这局。此前笼统撤回这局证据的口头判断应予更正。
- 隔离脚本 project-launch/test-session.ps1 现在为每次实机使用独立结束标志，按本轮源码构建自动进图版本。上一轮残留的 finish-combat 会在启动后立即清理游戏及测试服，曾造成服务不监听的误判。重新通过无参数 start-client.cmd 启动的进程 10684 已核对安装路径、两个连接组件和双端 PVF。希洛克 11 频道显示 50 级鬼剑士，选角进入艾尔文防线，本轮沿用隔离库已有角色。测试服代选普通洛兰并代走前置房。本次首领地图 15 的七个敌人中，装备受击效果和召唤物在客户端产生了五条普通怪死亡上报。余两只尚存，结束时未收到首领确认和评分请求。该局未进入结算，不能据此判断击杀后的行为。证据为 _tmp/lorien-result-20261125-224536/project-launch/lorien-combat-10684.log 与 client-origin-10684.json。测试进程均已退出，安装配置恢复至 CAFEC711…F69A6C。正式实例 25708 仍在，正式库未参与。
- 人数选图曾按 70 版 Windows 移植的 ImportDungeonScript.inc 作试改。复核 85A 参考后已撤回。85A 源码 GetRandMazebyPartyCount 确实读取 MazeScript+0x68 和 +0x6C，未找到给这两个字段赋予 PVF 数值的 85A DGN 解析分支。扫描本机 451 份 DGN 和字符串表也没有 [party num check]。IDA 在 VM 的 ImportDungeonScript 0x8152430 确认 [clear condition] 和 [escape hell] 的分支，VM 只读数据内未检出该人数标签。仅凭另一版本与隔离构造的成功样本不能把该标签纳入主线。
- 另一项已确认的入场差异来自 [dungeon object drop]。85A 的 map_runtime.cpp 导入每项物品和权重，VM 的 0x8155041 与 0x8155087 引用同一标签。NativeTutorialMonsterDropGenerator.GenerateObjectDrops 已按房间物件动作抽取物品，但 NativeSoloDungeon.CheckEntry 漏列实际标签，导致在选图时就被拦住。已接通普通副本入场。原包 451 份 DGN 目前该标签计数为零。NativePvfRuntimeSelfTest 在真实 PVF 隔离副本配置物品 1055，验证新资源的物品与地图动作数，旧资源仍读到空表。NativeNetworkDungeonReturnSelfTest 在加密洛兰配置相同条目，经正常选图、结算和回城入口验证。验证命令为 _tmp/static-repair-20261119/verify.ps1 的 resource-checks、wire、foundation 三阶段，日志前缀 _tmp/lorien-result-20261125-224536/ordinary-object-。上批 worldmap-hellquest 的任务、资源与完整基础回归均通过。正式端未部署。
- 物件掉落首版已通过资源换版 d880200539354f9ab80ba4bbb39595bf 和加密洛兰 fb7f9152a8dc4985b383076eccb28c6e。随后沿原 PVF 的 451 个地下城定位到圣者之鸣号的 RollingStone（130）：世界地图 20 的原生入口列有该副本，DGN 写入最低等级 1、推荐等级 1 至 3。VM 0x8157B8B 起读取两次整数，分别写入脚本 +0x450、+0x454；最低等级由独立标签读取。85A 的服务器场景加载没有以该推荐范围拦截入场。NativeDungeonCatalog 和 NativeSoloDungeon 接通推荐等级标签，NativeDungeonSelfTest 以高于推荐上限的角色经过真实入口并加载首房。
- NativeMapCatalog 依 85A 地图解析器的 ScanTypeOrInt、ScanInt 修复 [dungeon] 和 [dungeon start area] 的数字编码处理。NativePvfRuntimeSelfTest 把洛兰起始地图 3 的起点宽度换为 2.75，归属表换为浮点 1.75 和十六进制 130。检查新代的两个归属及旧代目录，原件保留。当前已排队在前一批完整基础回归结束后串行构建并运行最终 foundation、wire，证据路径前缀为 _tmp/lorien-result-20261125-224536/map-admission-。仅隔离验证。
- 最终 Release 零警告零错误，完整基础回归 8090206bef4b40df826225cdbcc3329b 与独立加密协议回归 d98d2d2fb1d045a9a325a656ebcd4434 均退出 0。验证包含副本 130 在 17/2 入口通过原版最低等级检查并序列化首房、地图 3 归属随实际 PVF 换版变化、物件掉落、普通洛兰结算及回城。正式端未部署，客户端已关闭。下一项核对世界地图任务副本 501、520、522 的任务条件、NPC 入口和普通选择的差异。
- 已核实任务副本 501、520、522 在世界图 15、17、19 中各有实际进行中任务行。VM 的 0x8156452 把 [quest npc dungeon] 写到脚本 +0x2AA，0x816EA47 传入运行对象 +0x8FC，0x846EB50 读取，直接调用点 0x845EB3D 位于快速组队池初始化。70 版在 check_allmember_loading 的首领房还有 NOTI254 和 600 秒等待；85A 恢复源码的同名函数中没有这段。后续须核对 VM 完成加载的实际包和三张图的 NPC 任务交互。

### 11 月 27 日　按模块优先推进

用户要求先接通尚未涉及的大系统，再集中查漏补缺。已通过的验收沿用各批工作区证据。新业务和受其影响的入口采用针对性测试。首批选账号仓库，其后是好友、普通组队、玩家交易和生产分解，先查实际负责状态与持久化的代码。之前的三个 NPC 副本保留检查点：VM 0x8519F30 在 0x8519FC6 发完成加载通知 30；其余尾部分支包含地下城 53 的升降机计时。地图 15092、15410、14013 的 [NPC] 表直接提供任务角色，包含 1005、1022/1031/1023、1041。该方向暂不重复跑副本。

- 账号仓库新增 NativeAccountCargo.cs、NativeAccountCargoSelfTest.cs，修改 LocalStore、NativePvfResources、WorldPackets、InventoryPackets、ServerHost、Program。按账号存储容量和金币，角色扣费、材料扣除与仓库变更使用同一事务。入口包括创建、扩容、存款、取款和换角时的仓库清单。读取本代 etc/accountcargo.etc 的等级、消耗物、档位容量、费用和存款限额。85A 参考为 account_cargo_script.cpp、account_cargo_actions.cpp、packet_dispatcher_commerce_auction.cpp 和 caccount_cargo_item_list.cpp。客户端 0x57F493 至 0x57F4CC 注册 302 至 305，开通/升级成功由客户端读取各自本地配置，存取成功读取新的四字节余额并调整当前角色钱包。现有实现覆盖本地希洛克普通账号，原服独立的保护策略尚未接通，实物存取及商城扩容券待接。
- 隔离 Release 构建零警告零错误。--selftest-account-cargo 使用替换费用、材料数量、所需等级和金币上限的真实加密 PVF，实际跑通鬼剑士开户、超限拒绝、存 30 金币、重放、扣两份材料扩容、女鬼剑士重登看到 16 格并取出金币、重新打开库。证据 _tmp/account-cargo-build.log、_tmp/account-cargo-wire.log，测试标识 224599dd99fc483c8a86697f7bcfde12。正式服务、存档与游戏窗口均未参与。
- 普通好友已有请求枚举，原来的 Windows 主线没有关系持久化或 CMD60/61 处理。friend_dispatcher、db_check_add_friend、inter_social_return_dispatchers 与 EXE 0x5685B0、0x562B10 已核对。原版 Monitor 拥有好友关系和上线列表。VM 原件只读提取至 _tmp/lorien-20261121/vm-reference/home/neople/monitor/df_monitor_r，SHA-256 A099D2B3…DEA6D7。普通组队 CMD12 至 14、双方交易 CMD24 和普通分解 CMD26 也只有枚举，分别缺少组队生命周期、交换确认事务和站点分解入口。
- 普通好友已接入 NativeFriends.cs、NativeFriendPackets.cs、NativeWorldSessions、LocalStore 和 ServerHost。VM 的 dbmw_mnt/df_dbmw_r 已以只读方式取到与 monitor 并列的目录，SHA-256 0979EF16…49A967。0x8076778 依据未删除角色数据写入有方向的 charac_friends，0x8076C82 读取角色名、等级、职业、转职、角色号与性别。Monitor 0x809E5E0、0x809E9F2 处理上限 32、重复及删除，0x8071B74 生成 42 字节的在线名单，0x807F88F 和 0x807E753 在角色上线和退出时通知关注者。新版覆盖离线添加、删除、读取重登后的名单、在线频道和上下线通知。两个隔离账号的真实加密连接通过 --selftest-friends，标识 ab9ad61c101a4b9bbecbcc1857436ad5。构建与回归日志为 _tmp/friends-build.log 和 _tmp/friends-wire.log。回归仅针对新增模块。
- 普通装备分解、便携分解两条入口已接入 NativeDisassembly、NativeDisassemblyPackets、ServerHost、NativeEquipmentUpgradeRules、NativeExpertJobCatalog、NativeItemCatalog。CMD26 保存装备消耗、工具消耗和所得晶块的同一笔事务，分解产物读取 etc/disjoint.etc；便携上限按职业表的工具索引选择。核对 85A packet_dispatcher_disjoint_item.cpp、DisJoint::GetResult 及客户端 0x5764C0 的槽号、背包类型与产物记录。--selftest-disassembly 使用装备 16400、12400、27672 和原版工具 2600468，验证适用等级、拒绝后的库存、两种分解和 SQLite 产物。首次断言误将角色身上同编号裤子计入背包原件，已按原槽核对。最终 Release 零警告零错误，测试标识 88d7948e9ec04ed7aca4cbee2864f449，日志为 _tmp/disassembly-build.log 和 _tmp/disassembly-wire.log。玩家分解商店的交易状态、机器耐久和手续费仍待后续模块。
- 城镇普通队伍招募已接入 NativePartyRecruitment、NativeWorldSessions、LocalStore、ServerHost、Program 与 NativeRecruitmentSelfTest。CMD12 使用原版标题、人数、地下城和难度，NOTI9 发布创建、修改、移除及后来进频道玩家的列表。支持队长单人建队、编辑、离队、断线释放。客户端 0x118E1DD 和 0x597E20 的发送/接收与 85A SetPartyInfoUI、SendPartyList 对照。双账号 --selftest-recruitment 通过，标识 7187c36b4dcc467a9d22506dc88b6fa6，日志 _tmp/recruitment-build.log、_tmp/recruitment-wire.log。普通队员邀请/接受、多人入图、玩家交易尚未连通，不能据名单同步视为组队完成。
- 城镇招募随后接入 CMD10/11 的普通组队邀请、接受、来源匹配和四席成员状态，沿用实际 UDP 登记、角色疲劳和体力。队员收到实时成员表和队伍通信资料，频道收到八栏 NOTI9；队长退出后第一位在队成员接任并收到主机变更。个人设置及黑名单参与邀请判断。双连接专项验证收到邀请→加入→观察两席→普通成员修改招募被拒→队长断线移交→末位离队解散，结果 218ab3bcc2b44147b82a0676097ebe48。共用副本实例与玩家当面交易仍是独立待办。
- 账号仓库现有实物存取链路。NativeInventoryStore 经 CMD19 进入账号共享的 12 号空间，支持与背包或角色金库之间的转移、拆分、合并及仓内换位。仓库物品和角色世界数据在同一 SQLite 事务落库，换角色时 NOTI13 下发原物品。原版依据 cuser_move_item_runtime.cpp 的 MoveToAccountCargo/MoveAccountCargoOut、CAccountCargo::CheckInsertCondition 和 MoveItem。新专项用 5 份材料存入 3 份并换格，剩下 2 份支付扩容，第二职业读取完整记录；故意拒绝角色写入后仓库仍有 3 份，重试仅转移一次。最终 --selftest-account-cargo 为 99036cf100aa4bdc92b07cc3a872cb55。
- 玩家当面交易已接入 NativeTownTrade、NativePlayerTrade、NativeTradePackets、ServerHost 与 NativeWorldSessions。城镇两名角色经 CMD10/11 建立交易，CMD19 更新主背包普通物品或金币报价，CMD24 完成锁定、双确认或取消。会话绑定同一代 PVF。此模拟端在双方最终确认时检查原件、金额、携带限制和接收容量，把两份角色存档写入同一事务；报价期间原物品保存在原库。针对交易对手变动、断线和故障均以数据库为最终归属。该存储方式与参考端先移入临时交易格不同。专项以两个账号交换三份材料与 14 金币，故意让第二人的存档写入失败，检查两边均回滚、同帧重试仅结算一次、下一场断线仍保留原物。日志 _tmp/player-trade-build.log、_tmp/player-trade-wire.log，标识 b5c7f9305b8c43118327e6d0d7148abf。已打开的交易仅接普通主背包与金币，特殊库存交易和多人副本共用实例待推进。
- 普通图纸制作 CMD25 已接入 NativeRecipe、NativeCraftPackets、NativeCraftSelfTest、ServerHost、Program。配方、附加材料、技能前置、成功概率与失败产物从请求绑定的 PVF 读取。参考 85A 的 createRecipeInfo、CUser::compound_item、_ProcCompoundCore 和台服 EXE 成品读取器 0x575DE0。专项将原配方 5003 的产量由 30 改为 7，材料不足时拒绝，补齐后用两张图纸扣除 60、18 份材料并产出 14 件，重放后读库无额外产物。Release 零警告零错误，--selftest-craft 为 11c9a4c3d43a4189a628246b2b9ff8bd。证据 _tmp/craft-build.log、_tmp/craft-wire.log。带制作熟练度的装备配方、装备继承、付费与副职业配方、时装制作尚待接入。
- 宠物装备主流程已接入 NativeInventoryStore、NativeCreatureCatalog、WorldState、WorldPackets、NativeSoloClearPlan 和 ServerHost。7 号宠物背包与装备槽 23 的调换保存原实例、经验、饱食度与有效期，角色外观和详情从实际穿戴记录与本代 PVF 生成。普通结算按 CParty::CalcCreatureBonus 的已穿戴判定计入宠物经验加成。针对新增入口的 --selftest-pet-equipment 经隔离连接验证错误装备槽、穿戴、重登、卸下到另一个背包槽和原物归属；测试标识 532286d186fb4d748f93afd273c248c7，日志 _tmp/pet-equipment-build.log 和 _tmp/pet-equipment-wire.log。本批未部署。宠物养成、喂食和宠物装备另有业务入口。
- 多人副本的下一个实现入口已定位：普通队伍成员由 NativePartyRecruitment 管理，但 ServerHost 的 CMD15 仍按连接绑定 PVF，CMD16 为每个连接单独创建 TutorialRun 并由 TryEnterDungeon 扣疲劳。85A CParty::game_start 按队伍推进成员，check_allmember_loading 等有效席位报齐后再发 NOTI30。因此城镇双人组队不能计作两人共用副本通过；下一批从队长选图、同一份快照与房间、全队加载屏障及失败回滚开始。

### 11 月 27 日　普通队伍共用首房

- NativePartyDungeon、NativePartyRecruitment、NativeWorldSessions、NativeTownTrade、ServerHost、WorldPackets 接入了按席位选图、同一代 PVF、一次迷宫和房间实例、第一房加载集合，以及取消选图和队员断开。TutorialProgress 在独立 SQLite 事务加载并检查全体角色，完成场景构造才扣所有成员的疲劳。NativeDungeonCatalog、NativeSoloDungeon 按任一队员的进行中或已完成任务挑选迷宫，组队排除禁止放弃任务对应的布局。参考 CParty::game_start、make_blood_dungeon_info_blank、CheckQuestConnection、check_dungeon_start、CBattle_Field::GetAppropriateMaze 以及 cparty_finish_loading_runtime.cpp。NOTI27 第二列表及楼层沿用已核对的台服 reader 0x5AC245、0x5AC070。
- Program、NativeRecruitmentSelfTest 增加 --selftest-party-dungeon，隔离鬼剑士与女鬼剑士两条加密连接核对取消再选、队员单独选图无效、非法难度、第二席写库出错后双方疲劳回滚、成功重试只收一次、NOTI28/29 字节一致、重复 CMD37 及待加载队员断开后剩余席位启动。曾在两人回城后马上再选图时超时，修正 UpdateLocation 使选角绑定与频道内成员位置在锁内同步更新。Release 零警告零错误，最终专项标识 666ad14e949941dd910be4b65b2098c5，日志 _tmp/party-dungeon-build.log 和 _tmp/party-dungeon-wire.log。本批未部署，未使用实机或正式存档。多人击杀、换房、个人掉落、退场惩罚、通关结算仍待实现，没有把多人会话交给单人结算。
- 下一个横向模块为游戏内通信。已定位 CMD17 的 DisPatcher_SendMess::dispatch_sig（0x81F3540）、GameWorld::send_chat_msg、make_packet_chat_msg，以及城镇普通发言、队伍发言和同频道密语的不同路由。普通城镇区的发言计数和重复惩罚取自 ServerParameterScript。当前主线仅有快捷聊天和表情配置，尚缺消息发送与分发。

### 11 月 27 日　城镇通信

- CMD17 已从 ServerHost 接入 NativeWorldChat，按真实 UID 和频道投递普通队伍消息、城镇同区域发言、同频道私聊。LocalStore 复用启动时从 slang_list 读取的词库，按最短匹配逐字节遮盖；NativeChatEmoticonCatalog 依本代 PVF 和发言人等级处理内嵌表情。NativeTownChatRules 读取 etc/serverparameter.etc 的等级档位、重复惩罚和计数上限；历史仅保留该角色最近两条计数消息。门口和村庄 8 按参考的特例处理。依据 DisPatcher_SendMess、GameWorld::send_chat_msg、make_packet_chat_msg、CUser::isDuplicationMessage、ServerParameterScript 及 data_manager_emoticon_runtime。IDA MCP 在目标 EXE 查到 NOTI12 注册地址 0x5AF453、读取函数 0x5A9BF0，NOTI65 注册地址 0x5A6823、读取函数 0x59A620，分别消费发送人 UID/组和私聊状态/名字。
- --selftest-world-chat 以两条加密连接验证频道内队伍发言、私聊仅发给接收者、违禁词和不可用表情、不同区域收不到消息。隔离 PVF 限额 10 时阻止重复消息，在线把同路径资源换为限额 40 后同一重复消息到达同区域角色。首次换包夹具持有源文件，已在 ServerHost 启动独立快照后释放。最终 Release 零警告零错误，测试标识 5b75425c12a14489b733d14ca7dd1c15，日志 _tmp/world-chat-build.log 和 _tmp/world-chat-wire.log。未部署。跨频道 Monitor、付费喇叭、公会频道和超限后的原版人机验证为独立待办。

### 11 月 27 日　个人商店准备阶段

- 原台服 NOTI78、79 的客户端 reader 分别为 0x5A8B00 和 0x5A8BD0，IDA 确认开摊读卖家 UID、村、区、两坐标和人偶标记，收摊读 UID。NativePrivateStore、NativeWorldSessions、ServerHost 接入真实人偶开摊、城镇同区域广播、收摊和会话释放。NativeTownCatalog 保留 [use private store]，NativeTownTravelCatalog 读取地图 [NPC] 坐标，NativeItemCatalog 读取 [shop doll] 索引。对照 game_world_commercial_zone_runtime、world_area_setup_batch027、private_store_lifecycle、private_store_trade_validation 与 private_store_recall_remove。会员权限 8 与背包人偶为不同资格，当前普通本地账号接通人偶入口。
- --selftest-private-store 使用 2600471，验证入口、NPC 禁摆、无许可或无有效人偶、开摊与收摊协议以及准备阶段原物仍在。最终 Release 零警告零错误，标识 7341c8dd1b7f43d2b408374787ca7f0e。日志 _tmp/private-store-build.log 和 _tmp/private-store-wire.log。个人商店商品上架、购买、托管返还和拍卖服务关联仍待接入。本批未部署。
- 随后接通人偶商店的普通背包商品上架、进店、验价、购买、收摊返邮。NativePrivateStoreGoods 在 SQLite 同一事务中扣人偶、转移商品托管；购买则一并扣买家金币、更新库存、减少托管数量并寄出卖家扣佣货款。关摊和异常关闭后的选角恢复共用一次性托管返邮。NativeExpertJobCatalog 读 [shop doll info] 的格数，退货文字取 n_string.lst 的表 4 和 game_server_msg_183/186，成交回信用 184/185 和原物名。依据 CompleteDisplay、CheckValidItem、BuyPrivateStoreItem、SellItem、RecallPrivateStoreItemToMail；IDA 对照买家 CMD83、402、82 的 reader 0x569CC0、0x577CC0、0x572A00。两条独立连接实测卖家上架三份、买家购买两份共 50 金币、重复同帧仅结算一次、卖家取得 48 金币邮件、收摊退还余下一份，专项 a3d034c274504d57a2cb183abd1cdf1d。正式端未部署。会员摆摊、特殊库存、离线人偶经营及跨服务拍卖联动仍为独立缺口。
- 玩家晚到摊位区域时，NativeWorldSessions 现在依 village_object::CVillageObjectMgr::on_move_area 和 CPrivateStorePos::put_object_info 发送 NOTI202，包括摊主 UID、招牌、是否营业、位置和人偶标志。买家从区域对象列表的实际 UID 进入商店；同一专项最终标识 bb672ba9280040a1ad717f079a141a66。明确断开时若返邮写库失败，保留托管表，下一次成功选角时重试。

### 11 月 27 日　普通队伍共享击杀与换房

- NativePartyDungeon、ServerHost、TutorialProgress、NativeDungeonEconomyRules、TutorialRun、NativeTutorialMonsterDropGenerator 改为同一实例处理击杀。一个房间锁验证怪物 UID、准备掉落、一次事务给在场成员发各自的经验与任务物品，接着移除怪物并广播死亡。狩猎经验读本代人数倍率并按在场人数分配；首次进入新房才对全队扣疲劳，返回旧房沿用已创建的房间。每张图重新等待有效席位加载，消耗门票及个人 CMD37 成功应答仅发生在首房。参考 CParty::kill_monster、GetMonsterExpPartyWeight、MemberPenaltyRate、sumGainedEachExp、CParty::move_map 和 OnStartMapFinishLoading。
- --selftest-party-dungeon 两个职业的加密连接轮流报告同一只怪死亡，收到一次全队死亡广播及一次明确的过期拒绝。普通队员发起换房，双方收到相同目标房并各扣一次疲劳。本次首房死亡夹具设置 suppressDrops，专项验证共享死亡和换房，不涵盖多人掉落领取、首领确认、评分或翻牌。Release 零警告零错误，标识 69fe2d5f77bb40f7affee146f88c57d0。日志 _tmp/party-dungeon-build.log、_tmp/party-dungeon-wire.log，本批未部署。
- 多人地面物品 NativePartyPickup、NativeInventoryStore、MonsterItemPickupPackets 接入同一房间地面 UID、金币均分和拾取者得余数、普通物品和可自动掷骰的物品；依据 CParty::get_item 和 NOTI39 客户端 0x5A4A20 的八席布局。特殊分配物品 [routing priority] 和稀有度 4 仍需独立的分配界面。新专项给隔离洛兰写入 [dungeon drop]，双账号从实际 NOTI38 取出物品 3055 的 UID，第二人拾取、第一人重试被拒，两份存档合计只多一份。测试 f9099caf858046ac923b5ff41cd64296；金币扣帽与骰子特殊分支尚无单独的本轮双账号样本。

### 11 月 27 日　公会创建

- NativeGuild、LocalStore、WorldState、NativePvfResources、NativeCharacterNames、ServerHost 和 WorldPackets 已接上开窗清除临时状态、名称与地址查重、资格校验、建会扣费和创始成员持久化。公会与成员表、角色金币和公会标识同一事务写入，USERINFO 的公会字段取角色所属。原端 guild_double_check_dispatchers、guild_double_check_inter_receivers、Dispatcher_CallGuildCreateRight 与 Inter_ReplyGuildCreate 确定名称检查通过时同步给地址检查标志，建会结果和公会键由不同消息提供。IDA 确认 CMD156/157/68 对应 0x562E00、0x562E80、0x562F00。Windows 本地库在提交时生成稳定的公会 ID。NativeGuildSelfTest 将隔离 etc/guild.etc 的费用改为 18，实际验证缺名拒绝、扣 18、成员入库和重复创建/重名拒绝。标识 11934afaafbb4b6aa2d9afc4f09dead1，日志 _tmp/guild-build.log、_tmp/guild-wire.log，本批未部署。公会成员邀请、加入、名单和聊天需要各自的业务协议。
- NativeGuildInvitations 接入会长按角色名邀请、单人模式与拒绝设置、消费邀请并提交成员关系。NOTI147/148 在客户端 0x5AB360 / 0x5AB400，原版 inter_guild_pending_return 和 inter_guild_notification_return 提供包结构，dnf-winport 的 OnReplyGuildInvite 确认值 1 同意。--selftest-guild 两个不同职业的真实加密连接核对邀请内容、同意入会、成员读库、重复回复错误 103；标识 ed8d71d24976419da1c92450c7806f83。
- 公会发言依据 85A Inter_MonitorNoticeGuildChatMsg（signal 90）生成 NOTI65 子类 6，按真实公会键投递到同大区各频道成员。专项发言人为新加入的女鬼剑，创始人收到角色名与原文，标识 ae31e117a522415893926aee36ada5fb。

### 11 月 27 日　双人普通副本评分翻牌与回城

- NativePartyDungeon、NativeDungeonResult、NativeSoloClearPlan、DungeonResultPackets 与 ServerHost 接上双人普通副本通关后由主机提交 CMD46、按人数计算时间分、NOTI34 全体席位和个人最佳时间、NOTI35 各自奖励、CMD69/70/71 卡牌状态以及 CMD72 正常回城。本局双方沿用同一资源与同一奖励事务凭据。参考 85A set_play_result、makeBestClearTimePacket，客户端 NOTI34 0x582DA0；沿用现有结算入库与超时分发。隔离双账号选择不同卡，数据库得到两个独立角色的到账收据并正常回城，随后双方再次选图。标识 4bb801718fb94e99bf938104d9a91067。当前已验证两人普通洛兰；四人金币倍率读取、特殊分配、队伍死亡复活、首领确认后未报死亡的定时清场仍是缺口。客户端关闭，正式端未部署。

### 11 月 27 日　称号簿

- NativeTitleBook、NativeTitleBookPackets、WorldState、NativePvfResources、NativeWorldSessions 和 ServerHost 接上五个逻辑页签、存入 CMD409、取出 CMD410、选角时 NOTI357 及查看他人的 CMD421。业务读取本代 etc/titlebook.etc 的收藏条件、顺序和锁定区段。存取与背包或穿戴物品同事务，并保留实例。参考 85A CTitleBook::putTitle/getTitle、CAchievement::_getSectionIdx、importTitleBookEtcScript，目标 EXE 的 0x573770、0x573AA0 和 0x5A2CF0。首次专项将活动称号 26710 放入该原包第一段，被 PVF 锁定信息正确拒绝；调整夹具验证同页已开放格、重登列表和背包取回。--selftest-title-book 标识 e92757c4780a4516b02731dbb03242ca，Release 零警告零错误，记录在 _tmp/title-book-build.log 与 _tmp/title-book-wire.log。成就自动授予、收藏奖励、其他玩家查看与穿戴路径的实机表现仍待验收。本批未部署。
- 宠物孵化 CMD102 已接入 NativeCreatureCatalog、NativeItemCatalog 与 ServerHost，按装备的 [output index] 选孵化结果并保存原实例。--selftest-pet-equipment 将原蛋 63006 的孵化结果改为 63229，验证孵化、饱食度 100、重复孵化拒绝和重登原实例。依据 CEgg::Hatch、CCreatureMgr::Hatch 及 Dispatcher_HatchCreature，标识 e0e9d40d394247e594fc4c5023df0d56。未部署。

### 11 月 27 日　副职业就职与放弃

- NativeQuestStore、QuestPackets 接入奖励类型 20。根据任务 [reward int data] 选择副职业，按职业 .exj 配置为两套技能树授予技能，并初始化职业经验及分解机耐久。角色外观与 NOTI205 反映持久化职业。NativeProfession、NativeExpertJobCatalog 与 ServerHost 处理 CMD239，按放弃次数取 [giveup cost]、核验并重置 [clear quests]、移除两套职业技能并保存新费用档位。对照 CUser::quest_reward、CCharacExpertJob::InitScript/SendExpertJobInfo、CExpertJobMgr::OnGiveup。Windows 既有数据模型用无职业类型 0 与经验 0 表示未就职。
- --selftest-profession 通过正常接受任务 2708、更新条件与提交入口交付原材料，女鬼剑成为炼金术师并持有技能 193。隔离 PVF 把首次放弃费用改成 33，实扣 33、次数变一、重置任务和技能。Release 零警告零错误，标识 4be65a5a9b474c448a8244dde6e5966a，日志 _tmp/profession-build.log、_tmp/profession-wire.log。制作工具、已学配方、生产熟练度与分解商店仍待接入。正式端未部署。
- 11 月 28 日已接通普通副职业图纸学习、已学配方列表和批量生产。NativeExpertJobCatalog 读取 [items] 索引及 [compound rate] 等级差档位；世界存档保存已学格号。CMD44 按本职业和等级学习并消耗图纸，CMD238 使用图纸编号、批量扣除材料、逐次判定产物与熟练度；放弃时清除已学格号。依据 CCharacExpertJob::learnRecipe、CExpertJob::IsSuccess、CUser::compound_item、OnUseStackableItem。--selftest-profession 以女鬼剑炼金师学习 2600149、消耗两种材料各四份并制得两份 1110，重复同帧无额外产出，标识 2ded22648bdf48eeb320b86e510f2e42。此项覆盖无专业加成装备的普通配方；装备增产、减材、额外成功率/熟练度尚待实装。正式端未部署。

### 11 月 28 日　转职与觉醒任务

- NativeQuestStore、NativeCharacterSkillGrants、QuestPackets 和 ServerHost 支持任务奖励类型 1、2。按当前 PVF 的 [reward int data] 更新第一转职或觉醒位段；首次转职重建两棵技能树和 SP、SFP，按职业成长表刷新属性，后续觉醒保留已学技能并补当阶段职业技能。更新角色主表和任务、材料存档共用事务。对照 CUser::quest_reward、CUser::set_grow_type、get_give_skill、CSkillChanger::SkillInitialize，以及原版称号/职业通用 CMD34 消费入口。
- --selftest-growth-quest 枚举原包 34 个转职和 42 个觉醒奖励定义，逐个从对应职业模板生成成长状态；加密连接用同一鬼剑士接受并交付 7803、977、4730，转职、一觉、二觉之间各重登，角色主表读回 1、17、33。为了聚焦奖励接口，隔离角色预置等级、觉醒前置任务完成位与材料，副本任务条件通过客户端事件提交。未将其计作全职业全任务实机通过。Release 零警告零错误，记录 _tmp/growth-quest-build.log、_tmp/growth-quest-wire.log，标识 7926723d875f441ba9f2d4cc51a63011。
- 称号任务奖励类型 26 已接上 NativeTitleBook.Award。原包有 49 条 [title] 任务，目标槽按当前 titlebook.etc 的 condition_values 匹配，交付与称号册写入同一事务。--selftest-title-book 经普通任务 9 验证原材料扣除并取得 26609，格位与 PVF 对应；标识 24add3cfb08d48888d3bbc03554157d6。手动存入的区段等级限制与原版 putTitleOnly 自动授予入口各自处理。

### 11 月 28 日　称号成就进度

- NativeAchievement、NativeQuestCatalog、NativeTitleBook、WorldState、ServerHost 接入 CMD414 的三段计数、重登 NOTI358、完成 NOTI359、称号和系统邮寄。初值、等级和单项奖励来自任务本代 [check count]、[level]、[send postal]，区段奖励从 titlebook.etc 读取。个人进度、称号和同笔邮件在一个事务写入。按 CAchievement::setTrigger、_verifyTrigger、_getTabComplete、_sendComplete 和 Quest::get_init_achievement_trigger 核对。--selftest-achievement 将独立资源的活动成就 6701 开放等级调为 1、计数改为 3，报告 2、重复同帧、重登剩余 1、再次上报后完成，获得称号 26711 与恰好一封 10 件 690001517 的邮件。构建零警告零错误，标识 22213d6f05c94142b00bfc3a3605a62f，日志 _tmp/achievement-build.log 和 _tmp/achievement-wire.log。正式存档和正式客户端未参与。

### 11 月 28 日　玩家分解商店

- NativeDisjointMachineRules、NativeMachineDisassembly、NativeDisjointStore、NativeProfession、NativeExpertJobCatalog、NativePrivateStore、NativeWorldSessions、ServerHost 等接入玩家分解机开店、区域内显示、进店、收费分解、关店、维修与升级。按本代城镇地图可移动区域及 NPC 位置判定摆放。店主、顾客、机器状态和产物在同一 SQLite 事务结算。费用、耐久、等级与奖励均取自本代 EXJ/ETC。参考 CDisjointer::OnCreateDisjointStore、OnStartMission、get_disjoint_result_、complete_disjoint、OnRepairDisjointMachine 与 OnUpgradeDisjointMachine。--selftest-machine 将最高收费改为 13、二级升级费改为 20，两职业同区付费分解后顾客 50→37、店主 95980→95993，返晶块、扣耐久，重复同帧只结算一次。标识 263e1ff8aca8446f838f641a1912ecbc，日志 _tmp/machine-build.log 和 _tmp/machine-wire.log。特殊装备的经营加成、实时摆放范围的全对象碰撞、满包与断线时序还需专项验证。本批未部署。
- 家园搜索断点：85A 参考源码及 70 版 Windows 移植有协议枚举；当前 PVF 未检出 housing 名称的数据目录；VM 游戏端符号及目标客户端既有注册表范围尚未定位对应业务。在定位该版本实际启用入口或对应资源前先推进其他系统。

### 11 月 28 日　任务点商店

- NativeQuestShop、NativePvfResources、WorldState、QuestPackets、WorldPackets、NativeQuestCatalog、NativeCharacterSkillGrants 和 ServerHost 接入 CMD396 购买、CMD397 重置、剩余 QP 和角色详情中的已购属性。依 85A CQuestShop::buyStatus/clearUsedQp 读取 etc/questshop.etc 的每级累计上限、属性费用和重置金币，角色按属性保存购买数量。目标客户端成功回复读取器分别为 0x565AC0、0x565BA0。
- --selftest-quest-shop 使用隔离 PVF 将属性单价改为 7，首次重置费改为 19。15 级角色花 14 点购买两次后余 6 点，验证点数不足、等级上限、重登数量与重置重放。日志 _tmp/quest-shop-build.log 和 _tmp/quest-shop-wire.log，标识 71eb5bde2f4f4646991a2724e8833ca7。本批未部署；没有以此推断战斗中每一种属性的最终数值。

### 11 月 28 日　佣兵派遣与召回

- CMD439 按账号的有效角色及当前 PVF 最低等级生成佣兵名单，CMD440 持久化起止时间、地区、周期并保留此次派遣采用的 PVF，CMD438 用绑定资源计算已经过的周期与报酬，清除派遣状态及寄出对应角色的系统邮件。依据 CHARAC_LOAD_MERCENARY::Competition/Reward、GetCompetitionPeriodTerm、GetRewardGold、GetRewardItem、CUser::SetMercenaryInfoPacket 和 mercenary_system_script。主线改动集中在 NativeMercenaryRules、NativeMercenary、NativePvfResources、LocalStore、ServerHost 与 LobbyPackets。没有绑定摘要的旧数据只能使用当前资源，旧条目原来采用的版本无法从库中反推。
- --selftest-mercenary 的隔离角色 70 级。派遣周期缩短至 10 秒，立即召回无周期奖励，再次派遣后原位替换 PVF，提高基础报酬。到期名单显示状态 2，召回所得金币仍符合原来的报酬，重复同帧只寄一封。标识 1c550dd3bdd446a2bdb73b23cbf4119f，日志 _tmp/mercenary-build.log 和 _tmp/mercenary-wire.log。专项覆盖金币，随机实物及全套时装倍率仍待核验。本次未部署。

### 11 月 28 日　疲劳加速

- NativeFatigueAcceleration、NativePvfResources、TutorialProgress、NativeDungeonEconomyRules、NativePartyDungeon、ServerHost、WorldPackets 接通 CMD556 与按角色下发的 NOTI487。读取 event/fatigue/eventfatigue.etc、关联的 variousbufflist.etc 和世界地图。开关持久化，普通副本进入与新房加载按本局已消耗量计算，普通狩猎经验按原生 GetHunterExpBonusRate 走独立的加成栏。客户端增删加成由 NOTI484/485 处理。依据 fatigue_acceleration_runtime.cpp、CParty::sumGainedEachExp 及客户端 0x5F07E0。既有回城回归中固定为零的门槛断言已改为读取资源。
- --selftest-acceleration 把隔离 PVF 上限由 8 改为 3，从城镇开启、进入洛兰、获得个人加成后首房扣 2；以数据库业务入口验证后续房间再扣 1 并封顶。回城收到删除加成通知，开关保留，手动关闭后读库确认。标识 d68cf4a6faa04653aba1afef63a312bb，日志 _tmp/acceleration-build.log 和 _tmp/acceleration-wire.log。稀有物品和首领掉落倍率未接入掉落算法，参考文件只将相关字段写到配置。正式服务未部署。

### 11 月 28 日　装备宝珠附魔

- NativeBeadEnchantment、NativeItemCatalog、WorldState、NativePvfResources 和 ServerHost 接入 CMD271。宝珠对应的怪物卡片、装备部位及物品白名单由当前 PVF 决定。附魔记录与宝珠消耗在同一角色事务保存，背包和装备详情、交易、邮件、称号簿与个人商店读取实例上的附魔。原端对照 Dispatcher_EnchantByBead、CExpertJobMgr::OnEnchantByBead 及 CStackableItem::getUsableItemType。
- --selftest-bead 以鬼剑士使用 2600294 为武器附魔，误选防具返回 23，成功后 NOTI14 同时更新装备和宝珠格，存档附魔为卡片 3600。重放原请求后宝珠仍剩一颗。Release 零警告零错误，标识 02ff5efc99f14d949e712d912283012b，日志 _tmp/bead-build.log 和 _tmp/bead-wire.log。本批未部署。附魔师之间的委托与双方确认属于另一项业务。

### 11 月 28 日　物品词典的读取与重登

- NativeItemDictionarySelfTest 走登录、选角、打开 CMD437、断开和重登的真实加密入口。旧存档缺少词典字段时下发长度 0；已有 5,000 字节记录时，NOTI394 只发到最后一个非零字节，内部的零位保留。测试标识 3b712ad1858f4efd9b973e0dfab6917a，日志 _tmp/item-dictionary-build.log 与 _tmp/item-dictionary-wire.log。
- 当前 PVF 的 (r)baseitemdictionarytable.etc 含 8,131 对物品编号与位号。VM 0x8544CC0 调用 0x8544BF0 设置位标志，但前者尚未找到直接调用方。取得、交易与换格是否触发首次登记仍待证据。本批仅在隔离环境验证。

### 11 月 28 日　普通频道装备组切换

- NativeEquipmentSet、NativeInventoryStore、WorldState、WorldPackets 和 ServerHost 接上 CMD394、395、空间 18 以及 NOTI339。普通装备席位 11 至 22 交换时保留当前称号槽 12，锁、附魔和物品实例随原物保存。参考 CExpandEquipslot::EquipslotSwitch、Change_Equip、Send_Expand_Equip_Info 和 CUser::UpdateEquipslotFlag。
- --selftest-equipment-set 在隔离角色库准备两把可区分的武器，验证选角列表、整套切换、过期切换请求被拒、锁定武器归属、重登与还原。首次超时来自测试端重复等待选角时已收到的 NOTI339，已改为在有序应答后检查收到的列表。最终标识 e68da5a0ae73410796508ef90da7cb5b，日志 _tmp/equipment-set-build.log 与 _tmp/equipment-set-wire.log。本次验证普通频道，特殊频道退出时恢复默认套装、玩家从背包实际配置备用栏及实机界面仍待专项核对。尚未部署。

### 11 月 28 日　装备租赁静态断点

CMD491 类型 1 检查网吧资格，类型 2 检查活动 94。此前查到的客户端 0x5AFC05 注册的是 NOTI707，回调 0x5AE200。原生 etc/tw_rentalweapon.etc 含装备分组与选项。普通租赁 CMD707、708 的发送入口、租赁点价格和期限仍缺证据，留待相关系统有新材料时续查。

### 11 月 28 日　城镇用改名卡与选角改名

- NativeCharacterRename、NativeItemCatalog、NativeCharacterNames、LocalStore、LobbyPackets、ServerHost 接通 CMD507 扣卡和 CMD135 提交新名。85A Dispatcher_UseRenameCard 只读背包槽，用卡时即扣一张、设置待改名状态、发送 CMD7 返回选角。Dispatcher_ChangeCharacName 和 DB_ReqChangeCharacName 按角色号更新，重名返回 20，已删除角色占名返回 24。客户端应答入口分别为 0x57F129 → 0x5641A0 和 0x561DD8 → 0x55BA60。背包卡片动作、禁用字节、允许字区和合服前缀读取当代 PVF，角色列表按 SelectListRestrictionCode 写待改名标记 8。
- Release 构建零警告零错误。Program 新增 --selftest-rename，NativeCharacterRenameSelfTest 在隔离库验证未用卡拒绝、扣卡回选角、断线重登、重名重试、更名后以相同角色进游戏、旧请求重放，以及好友和邮件收件人按新名查询。专项标识 02e6ee90754b447e84cd066286992e3e，日志 _tmp/rename-build.log、_tmp/rename-wire.log。尚未部署或实机验证 UI。历史邮件保留发送时署名，本批未接入历史合服事件寄奖。

### 11 月 28 日　NPC 好感度调查起点

- 目标客户端 CMD222 注册点 0x57EB31，对应 sub_567600。源物扣除和好感值刷新由成功回包驱动。NOTI194、195 在 0x5AF822 和 0x5AF835 注册 nullsub_6。单发旧通知无法替代送礼应答。
- 已核对 npc/common.dat、npc/npc.lst、Linus.npc、packet_dispatcher_give_gift_to_npc.cpp、npc_favorable_runtime.cpp 和 npc_script_runtime.cpp。当前 PVF 含开启等级、四级阈值、NPC 名单，以及每个 NPC 的每日次数、心情周期、喜恶与回礼概率。普通送礼、关键道具触发与回礼到账属于后续实现入口。

- NativeNpcFavor、NativeNpcGiftStore、NativeTownTravelCatalog、NativeItemCatalog、NativePrivateStore、NativePvfResources、WorldState、ServerHost、Program 接入 CMD222。当前资源读出 43 位 NPC，地图 NPC 的编号和位置参与距离判断。礼物消耗、好感、当日次数和回礼在同一事务保存。VM 处理入口 0x85A0290，心情倍率在 0x85A2D70。[impossible contents] 的 gift 控制禁止送礼。不喜欢物品组在当前 PVF 实际为三列，源码和 VM 0x819986C、0x819988B 的读法与之有差异。按实际行宽读取，不喜欢组的负分仍待对照。当前频道的心情从该资源世代首次送礼起计时。等级奖励、周期增益及关系活动尚待接入。
- Release 零警告零错误。--selftest-npc-gift 验证跨房拒绝、靠近林纳斯后用 5 份食物 1002、心情加成、物品扣除、同帧重放、日上限及在线替换 PVF。日上限由 1 改为 2，原有关系从 1236 增至 1272。初测夹具保留旧 PVF 句柄导致 Windows 拒绝替换，释放后通过。最终标识 e7f5256ed93540559e136253f26f6853，日志 _tmp/npc-gift-build.log、_tmp/npc-gift-wire.log。随机回礼未强制覆盖非空分支。正式环境未部署。失败夹具 11230ff8c6ed4e6bafc5ccddef057767 的递归清理被本机执行策略拦下，位于用户临时目录 Native85Server-tests。

### 11 月 28 日　选角界面角色连接

- NativeCharacterLinks、NativePvfResources、LocalStore、LobbyPackets、ServerHost、Program、NativeCharacterLinkSelfTest。接入 CMD309 建立与 CMD310 解除同账号角色连接。ID 成对落库，使用显示顺序核对请求的两名角色，双向约束防止已有搭档被覆盖。在重登列表中，按相邻偶数、奇数席返回原版连接类型 2、3。删除角色解除双方关系。等级区间从当前 etc/characlinksystem.etc 读，独立的 etc/linksystem/characlinksystem.etc 配置的是收益，后者尚未接入本批。依据 packet_dispatcher_link_character、cuser_charac_link_runtime、DB_CharacLink，目标客户端 0x1388340 和 0x1388E30 分别发送四字节及两字节请求。CMD311 类型切换和连接角色经验、金币收益待查。
- --selftest-character-link 在隔离库使用 58、42、42 级角色，首角色门槛从 60 改 58，转职类型错误返回失败，正确组合建立双向记录，第三角色不能抢占。重登后按相反槽序解除成功。在线恢复原始 PVF 后，同一 58 级角色不再满足条件。最终 6ff499853d644c6ca36c591fc4846a6e，Release 零警告零错误，日志 _tmp/character-link-build.log、_tmp/character-link-wire.log。当前批次仅完成隔离验证，未部署或提交。

### 11 月 28 日　个人金库与背包扩容道具

- NativePersonalCargo、NativeItemCatalog、NativeStackableUseCatalog、ServerHost 接上 CMD405、428，复用商城容量变更对角色状态的写法。CMD405 以当前 PVF 的 [upgrade cargo] 动作和使用场所识别金库工具，CMD428 按原版直接比对两张券。VM 0x8611070、0x8611320 分别检查当前容量并增加 16、8。与客户端 NOTI66 的 0x5974F0、原端 CCargo::isUpgradable 对照。物品消耗和新容量一并落库。客户端先收到槽更新，再收到容量更新。已知源码里 43 的数字和其动作枚举不同，按物品定义和实际操作用途使用具名动作。
- NativeCapacityTicketSelfTest / --selftest-capacity-ticket 通过误用拒绝、金库 8→24、背包扩容值 0→8→16、同帧重放和满容量保留剩余券等验证。标识 b6b205b2b07a49e88e8861d2805f0e36，日志 _tmp/capacity-ticket-build.log、_tmp/capacity-ticket-wire.log。Release 零警告零错误。仅隔离验证。

### 11 月 28 日　公会捐款和成员留言板

- NativeGuildCommunity、NativeCharacterNames、LocalStore、ServerHost、NativeGuildCommunitySelfTest、Program 接通 CMD343 捐款及 CMD337 至 339 留言板。角色金币和公会资金同事务落库。客户端 0x565830 成功时自行从钱包扣本次金额。留言作者、职业、正文和发帖时间保存快照，按最新编号展示至多 50 条，每包 10 条，支持成员刷新、作者与会长删除，校验公会归属。目标客户端 0x5744E0、0x571BF0 与原生 guild_board_dispatchers、Inter_AddGuildFundResult 对照；页数和排序参照 dnf-winport 的 GuildBoard.cpp、DBManager.cpp。
- --selftest-guild-community 用两个角色验证捐款后双方账户、同帧重放、发 11 条后的分页、成员读帖和删帖权限。初次建会夹具受 1 级角色持金上限限制，改用隔离 PVF 的建会价格。最终标识 d9a693a89e944f80b7c4cc82a6587328，日志 _tmp/guild-community-build.log、_tmp/guild-community-wire.log。Release 零警告零错误，尚未部署。公会仓库要求已建公会基地，扩容还需公会资金、战争点和材料 3261，etc/guild.etc 的 [guild storage upgrade info] 是五列；已定位 guild_cargo_history_dispatcher 和 packet_dispatcher_upgrade_guild_cargo，后续应从基地建设、等级与战争点所有者接起。

### 11 月 28 日　怪物卡片合成

- NativeCardBinding、NativeExpertJobCatalog、NativeItemCatalog、ServerHost 接入 CMD411。合成器索引取物品的 [monstercard bind]，卡片与禁止合成分类从 [item category] 读取，稀有度升级概率、专属池概率及候选权重来自 character/expertjob.lst 指向的附魔师配置。参考 Dispatcher_MonstercardBind、expert_job_import、CInventory::insert_event_items 和目标 EXE 三槽发送函数 0x1150C40。同堆原料按两份扣除，工具、两张卡与结果同事务保存。
- NativeCardBindSelfTest / --selftest-card-bind 将隔离配置的普通工具升阶率改为 10000，测试材料稀有度不一致拒绝、同一堆两张卡、升阶结果入库、同帧重放。最终 2dc30b83f0284a9d9ae7a7cbc840e384，日志 _tmp/card-bind-build.log、_tmp/card-bind-wire.log。Release 零警告零错误。当前 PVF 专属池为空；专项验证普通池。未部署或实机验收。

### 11 月 28 日　普通副本加百利商店

- NativeSecretShop、NativeSecretShopStore、NativePvfResources、LocalStore、NativePartyDungeon、TutorialRun、ServerHost 和 NativeSecretShopSelfTest。入图按地下城编号或基准等级抽商人，结算开放时按个人抽售卖清单。当前局绑定资源世代。读取 etc/secretshop.etc 的概率、价格浮动、商品、材料和限购，支持金币和材料购买，扣费和物品写入同一事务。多人共用商人实例，列表、已买数量和开窗状态分别归属角色。来源为 CParty::game_start、die_mob、CSecretShop、SecretShopScript、IBuyRule 和目标客户端 0x581280、0x58E620、0x55B100。
- --selftest-secret-shop 只为测试新商店修改隔离 PVF，以普通单人连接触发 NOTI276、通关 NOTI277、购买两件扣 30 金币、重放与超限拒绝。最终 fe524bd1643c46b9af4f3b9a6d3a0acb，日志 _tmp/secret-shop-build.log、_tmp/secret-shop-wire.log。Release 零警告零错误。多人独立库存、材料购买及活动 58 的额外商品仍待专项覆盖。原端没有手动选择时的等待时间为开放商店后 PVF 配置的分钟数，自动回城计时尚待接入。普通商店与较晚的 CMD701/702 是不同入口。本批未部署或提交。

### 11 月 28 日　三个副职业的装备提取

- CMD413 通过 NativeExtractionRules、NativeExpertJobCatalog、NativeItemCatalog 和 ServerHost 接入。原版按副职业取工具等级上限、装备限制及不同产物权重表。85A 的 Dispatcher_ExpertExtraction、expert_extraction_runtime、expert_job_import 和 VM 0x85BF050 均指向处理目标装备并保留工具。客户端 0x57F694 注册成功应答入口 0x579B50。对照附魔师的全部装备、炼金的三个装备部位组、控偶师的三个等级组，各自使用 PVF 产物，装备消耗和产物入库同事务保存。
- --selftest-extraction 在鬼剑士、魔法师、女鬼剑士的隔离角色上分别设置三种副职业，验证独立加密入口、职业不匹配拒绝、复用工具、21 级稀有上衣提取数量及同帧重放。最终 ff1e73b4b6db451b93115caff09eef30，日志 _tmp/extraction-build.log、_tmp/extraction-wire.log，Release 零警告零错误。本批未部署或实机测试。

### 11 月 28 日　副本随机任务

- NativeDungeonMissionRules、DungeonMission、TutorialRun、NativePartyDungeon、WorldPackets、ServerHost、NativePvfResources 接通入图任务描述、换房资源、CMD552 接取、553 更新和 554 领奖。规则来自 etc/dungeonetc/dungeonmission.etc，按队长统计未触发次数、按迷宫分配接触房与目标房，队员在同一个布局各自计时和领奖。核对 dungeon_mission.cpp 的 PrepareState、BuildDungeonMissionCoordinates、WriteDungeonInfoTail、SendStartResponse 以及三项请求处理。客户端 NOTI28、29 消费任务描述及房间资源。当前实现包含隐藏怪、宝箱、密道、限时击杀和首领五类分支。
- --selftest-dungeon-mission 把首领任务放入隔离洛兰验证从实际连接入图、未清接触房拒绝、清房接取、返回 APC、目标房以外不发奖、首领房清空后领取与重复请求只得一份。首次测试读取 NOTI28 的偏移错两字节，修正为 14，并按实际抽出的 NPC 房寻路。最终 c3ff78d95e3e4f8cabf571facde54492，日志 _tmp/dungeon-mission-build.log、_tmp/dungeon-mission-wire.log，Release 零警告零错误。其余类型和多人的实机表现、NOTI609 隐藏怪计时布局仍未专项验收。正式环境未部署。

### 11 月 28 日　普通商城时装、穿戴与独立背包

- NativeAvatar、NativeItemCatalog、NativeCeraStore、LocalStore、WorldState、NativeInventoryStore、WorldPackets、InventoryPackets 与 ServerHost。普通商城组 0 自购读取装备脚本 [avatar type select] 的期限、金币、胜点和点券价格，校验商品期限编号与用户选择；扣款、时装实例和购物回执同事务保存。时装背包空间 1 有 105 个槽，穿戴部位 0–10 按 PVF 职业与部位检查，选角、城镇外观和详情取持久记录，时装实例包括期限、30 字节徽章孔和 4 字节扩展。依据 FillAvatarPrices、CCeraShop::_CheckBuyingCondition、CInventory::AddAvatarItem、RegistNotAssignedAvatarItem、GetRemainDate、MakeItemList、MakeEquipList 和客户端 0x5A3610。时间到后重读角色会清理过期件。
- --selftest-avatar 在隔离 PVF 中将实际商品 4800010、神枪手皮肤 604580010 的第三档改为 2 天和 34 点券。真实连接购买、重放、穿戴、重登、卸下及背包内换位通过，钱包从 100 降至 66，同一个实例号保留。标识 414907ad8c1c4aada509b1b27f5f54b1，日志 _tmp/avatar-build.log、_tmp/avatar-wire.log，Release 零警告零错误。时装赠礼、套餐、克隆外观、染色、主动镶嵌和已在线角色的过期通知未在本批验收。未部署。

### 11 月 28 日　支援兵选择与召唤资料

- NativeStriker、NativePvfResources、LocalStore、WorldPackets、ServerHost 与 NativePartyDungeon 接入 CMD482 的候选技能、CMD485 的选择/取消，以及 NOTI414 同步等级、转职、装备、技能树和任务点属性。支援等级门槛读取 etc/linksystem/characlinksystem.etc，候选技能读取 etc/linksystem/striker.etc；持久化的是同账号角色号。每次重登按当前 PVF 验证关联，对应角色被删除时清除。参考 Dispatcher_RequestCharacSkillInfo、SkillSlot::SendSkillInfo、Dispatcher_SelectStriker、ValidateStrikerInfo、CUser::MakeTagCharacInfo、CParty::SendPartyMemberTagChracInfo 及客户端 0x928F40、0x92B010、0x923E70。
- --selftest-striker 由女鬼剑士查询同账号鬼剑士，实际验证低等级拒绝、未查看技能拒绝、无效技能拒绝、已转职 50 级角色选中技能 9、重登收到 NOTI414、选择自身取消。标识 71772e2dceb345969d58ded883022668，日志 _tmp/striker-build.log、_tmp/striker-wire.log，Release 零警告零错误。普通队伍已接入进图通知，战斗内实际支援技能、冷却与多人显示尚未实机验收。未部署或提交。

### 11 月 28 日　收集箱登记、取回和延长时效

- NativeCollectionBox、WorldState、NativePvfResources、ServerHost 已接 CMD690–693 及 NOTI674。解析 localization/collectbox/collectboxinfo.etc 的箱号、基础与最大期限、续期道具及每个格子的宝珠，核对 collectboxbuffinfo.etc 定义的加成类型。角色背包与箱内珠子、延长期限在同一 SQLite 事务保存。当前原始配置的期限已过，选箱显示剩余 0。有限延期从原截止日累计，永久延期单独保存标志。参考 collect_box_script、collect_box_time_policy、collect_box_dispatcher 和 db_collect_box。
- --selftest-collection-box 在隔离配置里调整两项绝对时间和续期道具的有效期；验证开箱、登记、重复拒绝、续一天、重登恢复、取回和重复取回拒绝。最终标识 4cdb9d28c2564487b9cbd92b2018dd97，日志 _tmp/collection-box-build.log、_tmp/collection-box-wire.log，Release 零警告零错误。属性在客户端激活和实机期限 UI 尚未验收。未部署。

### 11 月 28 日　普通地下城快速组队

- NativeQuickPartyRules、NativeQuickParty、NativePartyDungeon、NativePartyRecruitment、NativePvfResources 和 ServerHost 接入 CMD441 登记、442 取消、443 提前入场。匹配按频道、地图、难度及已绑定的资源世代分池。地图黑名单和最低人数取 etc/quickparty.etc，组队完成后共享房间与加载状态。对照 quick_party_system_manager_runtime、quick_party_runtime、quick_party_waiting_timer_runtime、dungeon_pvp_dispatchers，使用 NOTI382–384 发布匹配状态。
- --selftest-quick-party 在两个独立账号上验证登记、单人提前入场返回 245、取消、重新入队、两人直接进入同一首房，以及等待双方加载才完成。专项 3c3b5ff05ec94921a31089165154644d，日志 _tmp/quick-party-build.log、_tmp/quick-party-wire.log。首次构建修正了测试中跨 await 的 span 比较。四人自动开局、20 秒定时入场、快速队伍专属奖励仍待专项覆盖。正式环境未部署。

### 11 月 28 日　固定地图 APC 与绝望之塔首层

- NativeMapAiCharacters、NativeDungeonSceneLoader 已从地图 [ai character]、aicharacter.lst 和对应 .aic 的 [minimum info] 读取固定 APC、阵营、等级、首领类型及掉落次数。楼层配置与 APC 配置分别归属当前 PVF。依据 map_runtime、CAICharacter::getLevel 及 CBattle_Field::add_monster_APC_AI。
- --selftest-map-apc 在绝望之塔首层地图 15130 验证 APC 20426 的敌对阵营、类型 8、入图记录、实例编号和击杀计数。将隔离 .aic 的等级从 70 改为 77，重新加载后入图记录同步变化。专项 4fd2fbb29f61441e91a51710b45c0593，日志 _tmp/map-apc-build.log、_tmp/map-apc-test.log。该专项通过场景加载器进入第一层；玩家选图入口、每日次数和扣票、楼层进度持久化、专用结算仍待接入。未部署。

### 11 月 28 日　绝望之塔普通楼层结算和死亡通知后断线

- NativeDespairTower、TutorialRun、ServerHost、WorldState、WorldPackets 和 NativePvfResources 接通选图、楼层映射、首房加载计次和专用结算。角色首领击杀与 GM 清房入口都在发送死亡通知前提交楼层和奖励，NOTI347 延后显示。每次进入和通关按副本实例号关联。依据 TowerOfDespairMgr::CheckEnterable、CDungeon_TowerOfDespair::_do_after_dungeon_start、CParty::die_mob 与 _Send_TOD_ClearReward。
- Release 构建及 --selftest-despair-tower 通过。专项用隔离 PVF 固定首层的五次奖励，每次生成一份材料 3055。角色经游戏协议选择塔入口，验证选层时尚未计次，首房加载计次且免费，首领死亡通知后立即断开，重登后材料增量恰为五份，楼层和本次副本标识一致。同日重入返回 245。标识 86e40791a326432ea2e81da8543b168c，日志 _tmp/despair-tower-build.log、_tmp/despair-tower-wire.log。动态 APC 楼层、隔日次层和实际客户端奖励界面尚待核对。未部署。

- 跨日选角与在线日切共用 WorldState.AtFatigueDay。修正绝望之塔当天进入次数在日切后仍显示前一天数值的问题，保留已通关楼层、上次结算标识和累计周次数。NativeDespairTowerSelfTest 使用隔离时钟推进一天，在同一角色上验证重登次数归零，从同一选图入口进入 PVF 配置的第二层，首次加载免费且计次一次，前一天五份奖励数量一致。Release 构建与 --selftest-despair-tower 通过，标识 ceaa0fc580794bd7a328c1d1e5932e81，日志 _tmp/despair-tower-rollover-build.log、_tmp/despair-tower-rollover-wire.log。未部署；动态 APC 楼层待查。

### 11 月 28 日　绝望之塔动态 APC 名单与楼层资料

- VM 的 DB_TOD_Random_Select_UserAPC 分派函数 0x811A5E0 直接返回 1。DB_TOD_Reset_UserAPC 从 charac_tower_despair_apc 顺序读取至多十行。接收端按索引对应排序后的 PVF [npc layer]，空号保留原位置。当前地图 15139 的敌对首领由 .map 定义为 APC 31505。
- NativeDespairTower、TowerApcProfile、NativeTutorial、LocalStore 和 ServerHost 已接入已有名单的按位置读取、选图时冻结角色资料、首房加载资格复核及动态层九次抽取和阶段奖励 1252。本地使用 SQLite rowid 保留显式名单位次。当前检查点待构建和独立第十层验收，尚未部署。第零层通知、已命名宠物及自动产生名单的外部数据来源仍待核对。

- Release 构建和独立 --selftest-tower-apc 通过。以隔离库中两名角色验证第 10 层空位拒绝、第 20 层按原位读取、补齐第 10 层后选图下发 NOTI346 及正确武器槽。选图后清空该记录，首房加载仍使用已绑定的资料。击杀后 NOTI347 返回九次抽取及阶段物品 1252，数据库核对九份 3055 和一份 1252。标识 3d8065e3dddb4fc4b987326941df89f0，日志 _tmp/tower-apc-build.log、_tmp/tower-apc-wire.log。测试明确预置了名单，正式运行库是否已有可用名单尚待核对。未部署或实机验收。

### 11 月 28 日　跨界石与账号仓库

- NativeCargoTransport、NativeItemCatalog、NativePvfResources、ServerHost 实现 CMD551，Program 和 NativeCargoTransportSelfTest 加入独立验证入口。85A 的 packet_dispatcher_cargo_transport_item 和 cargo_transport_stone_script 定义两槽请求、装备资格、费用与应答。原包类型 0 对 21 级稀有上衣 10020 收费 1。隔离 PVF 将该档改为 3，背包有 2 份石头时拒绝操作，有 4 份时成功后余 1。两名不同职业的同账号角色经过真实加密连接完成存取，确认附魔、强化属性和实例标识一致。
- SQLite 测试触发器在写角色存档时中止事务，核对仓库为空、装备和四份石头仍在。解除故障后重试同帧成功，再次重放被拒。Release 构建零警告零错误；构建命令 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，独立专项 --selftest-cargo-transport，标识 2a2e7d0ae379483bbaba40bd4101b7e8。日志 _tmp/cargo-transport-build.log 和 _tmp/cargo-transport-wire.log。现有成长装备仍待接入按 GUID 重置的业务，实例交易限制的优先级仍待核对。尚未提交、部署或实机验收。

### 11 月 28 日　公会基地与共享仓库的前置链

- 当前 NativeGuild 和 NativeGuildCommunity 已提供成员身份、公会会长、捐款与留言。公会基地的 CMD227、228、229、231 以及公会仓库收发未接入 ServerHost。85A 的 GuildParameterScript 从 etc/guild.etc 读取基地最低公会等级和五行四列的基地升级表。原版 Inter_NoticeCreateGuildAgit、Inter_NoticeDeleteGuildAgit、Inter_NoticeLoadGuildAgit 分别下发建基地、拆基地及当前基地资料。Windows 移植版的公会服务会校验会长、基地状态与资金，数据库初建记录的等级为 1，仓库容量为 8；有存货时拒绝拆除。成员进入时的区域分配在原生 world_school_area_manager_runtime 和 world_area_allocators_runtime。
- 续查 85A VM 中实际游戏分派和目标客户端注册表，核实费用各列、材料、阵营资格及是否启用指令。基地资格、资金和战争点写入须有共同的事务归属。该调查尚未改动正式存档。

### 11 月 28 日　公会在线名单与全员名单

- NativeGuildRoster、LocalStore、NativeWorldSessions 和 ServerHost 接入 CMD67、140。原生 FunctionGuildMember::MakePacketGuildMembersInfo 按完整转职字节、频道和公会职级分别写入成员记录。目标 EXE 的读取函数 0x569030 识别首包的公会名、点数、总人数和续包中的公会编号。Windows 移植版 CGuild::ReplyGuildMembers 与 ReplyGuildAllMembers 均以 96 条分页。名单按成员关系查询，小号删角后不再列入。在线成员取本大区实际频道，全员查询附上离线角色；新记录保存成员离开游戏时间。
- Program、NativeGuildCommunitySelfTest 的独立 --selftest-guild-roster 验证一人在线时两种名单人数不同、另一人上线后的频道和会长/普通会员职级。Release 零警告零错误，标识 2b1b639e76f84ecf938cf1dd9c5c32a7，日志 _tmp/guild-roster-build.log 与 _tmp/guild-roster-wire.log。两人夹具未覆盖 97 人分页。成员个人备注和公会点数尚显示初始值，交接会长和职级编辑仍待接入。未部署。
- 基地 CMD227–231 的直接注册在 VM 未找到对应具名 Dispatcher 虚表。目标客户端检索到的同号 0x5A6B78 等属于通知注册区域。通用注册函数同时用于应答和通知，后续须核实其表所属。避免把移植版内部公会服务的请求布局直接交给客户端。

### 11 月 28 日　队伍管理与跨系统入口盘点

- ServerHost、NativePartyRecruitment、NativeRecruitmentSelfTest 和 Program 接上 CMD14、332。队长换位后保留原队长身份，更新全队实时席位与网络端点。移出已入队玩家广播 NOTI10，再使用已有离队逻辑。原端 cparty_walkout_runtime 及 dungeon_pvp_dispatchers 定义了席位、方向、失败码与成功通知。当前实现仅在城镇队伍处理，对非队长与无效席位先拒绝，再决定是否广播，避免误显示。--selftest-party-seats 双职业隔离验证一次换位、同帧重放、成员越权、空位拒绝及踢出后的队伍归属。标识 10c91e3687b74f9d852c93bf14d6dbd9，日志 _tmp/party-seats-build.log 和 _tmp/party-seats-wire.log。未部署。
- tools/audit_native_protocol.py 修正带 when 条件的分派识别和 C++ 带命名空间的 owner 名，按现有客户端两张注册表重新导出 _tmp/native-protocol-framework-20261128.json。分派覆盖不能换算成功能完成率。源分派和目标客户端应答表都没有公会基地 227、228、229、231 的记录，当前已明确的仅为通知及公会内部服务。死亡之塔 CMD159 有原版处理器，通过通知返回楼层状态，后续应从正常选图处理。徽章系统的 CMD201、206、256 均有原版处理器及 EXE reader，可作为独立方向。

### 11 月 28 日　普通入场元数据和死亡之塔楼层

- NativeDungeonCatalog 按原生 map_runtime 的 ImportDungeonScript、IsCompleteSyntheticTowerMaze 读取死亡之塔的楼层上限与逐层地图号。死亡之塔 11000 实际为 45 层，迷妄之塔 11001 为 15 层，末层地图 31025。NativeSoloDungeon 的普通模式支持显示用 [worldmap info] 与练习限制标志，现有世界地图、等级、难度、门票及其他特殊模式检查仍参与入场。绝望之塔另有独立资料和实例。
- Program 和 NativeDungeonMetadataSelfTest 接入 --selftest-dungeon-metadata。独立 PVF 将死亡之塔首层地图由 30001 改为 30002，原包和改包的目录各自读出正确地图。另核对两塔末层、真实世界地图坐标记录和禁止练习标志。Release 零警告零错误，标识 c6a27535efe345d98d76d212ba9cdc86，日志 _tmp/dungeon-metadata-build.log、_tmp/dungeon-metadata-wire.log。此前误用了不存在的 --selftest-dungeon 并启动总自测，在读完 451 个地下城公共记录后中止重复验证，_tmp/framework-selftest.log 只计已输出的检查。
- 目标 EXE 的 NOTI142 在 0x584840，NOTI143 在 0x58C410。原版 handleStartGame 检查进入模式、队员物品与等级，设角色状态 10，发送塔资料和首层怪物。CStage::setState 只接受 0→1→2，CMD159 由队长报告。CStage::moveNextStage 检查敌对怪物与最后楼层。原包死亡之塔 13 个楼层、迷妄之塔 2 个楼层含 [apc random point]。楼层编排、进入及专用结算尚未接入游戏。当前证据不需要实机补充。

### 11 月 28 日　死亡之塔楼层静态编排资料

- NativeDeathTowerStages 从每个当前 PVF 的 [death tower map indexes]、map/{DeadTower,IllusionTower} 与 aicharacter 索引生成静态楼层记录。固定 APC、按 [appearance point] 权重池挑选且逐层去重的随机 APC、普通怪等级、怪物 UID 序列及首个掉落 UID 都绑定本次资源代际。楼层列表和两塔地图归属前置校验先于本次生成。
- NativePvfResources 持有该资料 reader。NativeDungeonMetadataSelfTest 对原包两座塔逐层构建数据包并反读 60 个楼层，核对 45+15 层地图号、怪物与种子字段；验证 15 层产生随机 APC。首层固定怪 55001 的等级为 50，改动 PVF 后地图仍按新层列表读回。构建和三个专项 Release 回归均零警告零错误，日志 _tmp/framework-final-build.log、_tmp/framework-guild-roster-wire.log、_tmp/framework-party-seats-wire.log 和 _tmp/framework-dungeon-metadata-wire.log。全量 --selftest 停在并行进程持久化阶段，保留其隔离目录和输出，不计作通过。
- 该阶段仍未将楼层数据接入在线副本。塔运行还需 NPC/玩家死亡状态、专用死亡和掉落协议、CMD159 的楼层完成及换层、回城、PVF 权重经验、塔掉落物、塔结算与超时恢复。参考包括 CDeathTower::handleStartGame/handleFinishLoading/handleDieUser/handleKillMonster/handleStageCommand/handleMoveMap/_onClear、DeathTower packet handler 与 getTowerScript。普通副本结算不能代替塔结算。
- DeathTowerStages 再按原生 CDeathTower::CStage::consistMap 和 CAICharacterList::getAPCount / getByAP 构造逐层怪物快照。静态单测覆盖 60 个 PVF 楼层，每个楼层生成至少一只原生地图怪或 APC，包里的地图、怪物编号、等级、类型和序号与快照一致；APC 根据 [appearance point] 预算抽取并逐层去重，首个固定楼层保留原三只等级 50 的 55001。源里当前两种塔地图均使用 normal specific AI，当前快照对其他 specific-AI 类型没有实现。该层数据还没有挂入在线游戏状态机。

### 11 月 28 日　单人死亡之塔选图、扣票、装载与手动回城

- NativeDeathTowerRun、NativeDeathTowerStore、ServerHost 通过 CMD16 接上专用塔实例，沿用已选择副本的 PVF 快照。先准备首层记录，再由角色事务复核当前城镇的入口归属、原生入场等级和票数，扣票后发送 NOTI142、143。CMD37 确认首层加载，CMD42 复用城镇恢复入口。核对 CDeathTower::handleStartGame、handleFinishLoading，以及 EXE 0x584840、0x58C410。
- --selftest-death-tower 使用隔离 70 级女鬼剑士，PVF 门票由一张改为两张。有三张时通过，重复选图后存档仍余一张，加载完成并手动回城，疲劳一致。初测一级夹具被城镇原生等级门槛挡在入口前，正确收到错误 8；调整隔离角色等级后通过。标识 a9c5331cc43d43358857becfe6e9d9a8，日志 _tmp/death-tower-build.log、_tmp/death-tower-wire.log，正式端未部署。
- 当前线上分派已到首层加载和主动回城。击杀、跨层、角色死亡、专用排行与奖励尚未完成。etc/TowerList.lst 在原包只含 3505，而 data_manager_init 又独立加载 etc/DeathTower.etc；应依据 VM 对两套配置的实际调用核对塔经验归属。迷妄之塔的首层装载尚未走单独的加密连接。本阶段各专项的身份、角色、PVF 与数据库均使用隔离数据。

### 11 月 28 日　师徒申请、关系名单和解除

- CMD76–79 接入 ServerHost、NativeMentorInvitations、NativeMemberRelations、NativeMemberRules、LocalStore 与 NativeWorldSessions。选择角色后的游戏会话管理待确认请求，持久层记录师徒双方、收徒/解除时间和关系经验。建立关系在同一事务中复核双方当前等级、已有关系、名额与登记限制；软删除角色一并清理关系。成员列表从当前角色名和本大区在线频道构建。
- 导入 85A VM /home/neople/monitor/script/member_cnt_config.tbl 与 member_exp.tbl，两份表与 opednf 同名文件逐字节一致。名额表 SHA-256 为 b21733a1b5f71fe98d40fcbdb56fbebb4fbac15c12c3c2d43a6cea91aa12d3bc，经验表为 c3fb719c59accda8968f5c087450cfdcabe2cf04f1ba2697c9d91017ac93bf33。原端向 Monitor 转发请求，VM 的 OnRequestMemberEnter、OnMemberEnterReply、GetLowerMemberEnterLimit 在 0x8080846、0x8080FB0、0x809AF94。EXE 的申请、确认、名单应答入口为 0x5726E0、0x569740、0x5633A0。Windows 移植的 DNFMemberManager、DNFMemberConfig 和 Scheduler 对照了等级分档和日切。
- 独立 --selftest-member-relations 用两个账号的鬼剑士和女鬼剑士，预置高等级角色为 25 级，通过正常加密入口申请并确认，重登后读取师傅等级、频道、关系经验与下级人数，解除后对方收到通知，数据库读回无关系。Release 构建通过，专项 aeaf77d161e34682acc451960b987fb5。证据在 _tmp/member-relations-build.log、_tmp/member-relations-wire.log。本批未部署。师徒税收、经验和疲劳收益，以及超过一个日切的实际表现另待接入或验证。

### 11 月 28 日　时装打孔

- CMD206 接入 NativeAvatarSockets、NativeAvatar、NativeItemCatalog 与 ServerHost。按当前 PVF 的打孔器动作、物品等级、适用时装名单和时装可选孔型校验。开孔和扣除一件材料在同一角色事务中提交，先用 NOTI14 更新时装的 30 字节孔位，再应答两个槽号。原端依据 Dispatcher_AddSocketToAvatar、CEquipItem::getAvatarSocket、CAvatarItemMgr::isSocketAvatar。EXE 应答注册在 0x567D60。
- Program 和 NativeAvatarSocketSelfTest 提供独立 --selftest-avatar-sockets。使用打孔器 10014841 和其名单中的鬼剑上衣 101500533，将隔离 PVF 的第一个 C 孔改成 A 孔，客户端连接收到 A/C 两孔。核对目标编号错误、存档故障全量回滚、同帧重试、重复操作拒绝及材料净扣一件。标识 4f15cd3d3b564ff8a159d69701db00c4，日志 _tmp/avatar-sockets-build.log、_tmp/avatar-sockets-wire.log。本批仅在隔离环境验证。实际徽章镶嵌与合成另有独立指令。

### 11 月 28 日　时装徽章镶嵌

- NativeAvatarEmblems、NativeItemCatalog、NativeAvatar 和 ServerHost 接通 CMD201。按当前资源的 [avatar emblem target type] 读取可用孔型，以已有时装实例的孔位记录校验目标。一次请求覆盖 1 至 5 个孔，按背包槽合计消耗量；扣料和替换孔内物品在同一 SQLite 事务中提交。依次发送材料槽、时装槽的 NOTI14 与含各槽余数的 CMD201。依据 85A Dispatcher_UseJewel::dispatch_sig、getAvatarEmblemType 和目标 EXE 的 CMD201 reader 0x571770。
- Release 构建与独立 --selftest-avatar-emblems 通过，标识 876f5bcd3ed94fba9bb61acb1630e162。测试预置时装 101500533，按隔离 PVF 把第一个 C 孔改为 A 孔，经加密会话镶入 2050，核对存档孔型、徽章编号、剩余数量、时装通知、同帧重放与重复目标拒绝。记录在 _tmp/avatar-emblems-build.log、_tmp/avatar-emblems-wire.log。未部署。多孔成功、断线重登界面、穿戴后的属性加成与徽章合成不在这次专项覆盖范围。

### 11 月 28 日　单人死亡之塔首层击杀、拾取和换层

- ServerHost、NativeDeathTowerStages、NativeDeathTowerRun、NativeDeathTowerStore、WorldState、NativeTownStore 与 NativeDeathTowerWireSelfTest。CMD39 根据当前楼层的怪物 UID 和阶段状态确认击杀。角色经验、胜点和任务材料随角色事务提交，再发布该层的地面物品和 NOTI38。楼层分派复用已存在的 CMD159、45。场景持有当次 PVF，普通怪按累计权重择一，APC 按每一条 [death tower item] 分别抽取。参考 death_tower_die_mob_runtime、death_tower_stage_runtime、death_tower_pickup_runtime 及 CInventory::RemoveFPItem。楼层内可拾取 FP 道具，回城或再次选角时按已入塔标志清理背包和装备中的 FP 物品。本机采用带入塔标志的存档和离塔清理，原版在生成存档副本时过滤 FP 物品。
- --selftest-death-tower 使用隔离女鬼剑士，首层三只 55001 分别触发死亡和经验，一只怪对应一次，重放不增加角色经验。隔离 PVF 将首层普通怪掉落改为道具 6500，三次实际拾取后取得三件；确认换到地图 30002 后主动回城，三件道具已清除。最终标识 d0cf7104d31e4875b5becfbe51c9ca3e；日志 _tmp/death-tower-combat-build.log 和 _tmp/death-tower-combat-wire.log。改动未部署。原生 VM 的 GetTowerScript 在缺少 TowerList 对应项时返回靠近内嵌 DeathTower 结构的位置；当前按专用表优先、普通塔用 etc/deathtower.etc 读取击杀经验倍率。持久化故障、重登清理、APC 胜点及组队、死亡与末层结算尚未在本专项覆盖。

### 11 月 28 日　死亡之塔怪物击杀、任务经验、掉落拾取和换层

- NativeDeathTowerRun 在每个楼层维护怪物 UID、战斗阶段、首次加载期限和地面物品注册表。ServerHost 使用 CMD39 仅处理当前楼层存在的 UID；角色经验使用原生经验表、普通任务怪物条件使用现有任务入口、塔掉落按对应怪物的 [death tower item] 权重决定。拾取复用 CMD43 的背包事务。CMD159 阶段状态和 CMD45 换层检查先后顺序、死亡广播与地面 UID 均在原有塔状态及地图协议上。
- --selftest-death-tower 扩展为首层三个固定 55001 实际击杀、各结算一次角色经验、重放不加经验；隔离塔怪物配置在击杀时掉落 6500，通过 CMD43 拾取三次。随后依 CMD159、CMD45 进入 PVF 的第二层地图。回城前检查疲劳，回城后确认副本期间的 FP 道具从背包及世界状态清除。最终隔离专项通过，Release 0 警告、0 错误。日志 _tmp/death-tower-combat-build.log、_tmp/death-tower-combat-wire.log。
- 塔击杀奖励权重和普通/迷妄塔结算目前仍是明显缺口。应静态接入 etc/DeathTower.etc 的 stage base experience、不同类型经验权重、奖励物品概率及卡牌数；结算参考 _beginTowerClearProcess、generateRewardItem、generateRewardExp、CMD144/145/146 和 TIMER74–78。APC 胜点事件、多成员倒地复活、排行榜数据库和跨重登的塔实例仍未实现或未专项验证。本批未部署。

### 11 月 28 日　死亡之塔结算 PVF 规则

- NativeDeathTowerRules now parses etc/deathtower.etc probability thresholds, gold multiplier, 99-step normal and 15-step illusion reward experience and card-count curves, plus APC and normal monster experience multipliers. Per-floor lookup preserves the source's 1-based table indexing, clamps item probability scale at ten, selects normal/illusion curves via the PVF dungeon flag and clamps card count using that dungeon's [tower max clear item num].
- NativeDungeonMetadataSelfTest confirms the actual cumulative probability thresholds (50, 99, 199), first-stage card counts, experience weights and dynamic archive replacement. An isolated rules PVF changes the APC experience multiplier from 3 to 5 while the previous generation still reports 3. Release build and focused self-test pass, logs _tmp/death-tower-rules-build.log and _tmp/death-tower-rules-wire.log. Normal/illusion grant calculations, randomized card content and delayed EPLP settlement still await their corresponding transactional runtime owners.

### 11 月 28 日　单人塔结算、倒地与预览后断线补发

- DeathTowerReward、NativeDeathTowerSettlement、NativeDeathTowerRun、NativeDeathTowerStore、LocalStore、WorldState、ServerHost、Program 和 NativeDeathTowerWireSelfTest 接通终层击杀与单人倒地。结算与最后一只怪或倒地状态一起写入 SQLite，保存本次抽取、经验、个人最佳记录、排行包及 PVF 哈希，金币、物品和经验发放与清除待发凭据同事务。会话按原端 5 秒、1 秒、5 秒依次显示排行、奖励和退出选择。重选角色时从对应资源版本恢复待发奖励。单机排行榜按库内同副本实际单人成绩排序，跨服 Monitor 的虚拟排名插值尚未实现。
- IDA MCP 核对目标 EXE。NOTI144 在 0x587050 对个人和五条榜单记录各读取八组名字、职业和转职。NOTI145 在 0x5818C0 读取经验和四组卡牌，NOTI146 在 0x5807C0 读取一个是否持有入场材料的字节。参考 CDeathTower::_beginTowerClearProcess、CPlayData::generateRewardItem/generateRewardExp、CDeathTowerRanking 和 onTimer。
- 独立 --selftest-tower-settlement 缩短隔离地下城到一层，强制金币卡。终层评级后收到预览，关闭连接，两次重新登录只收到一次金币和经验。第二次入塔触发首层角色死亡，验证延时到账、CMD72 和返回城镇。最终标识 6618b9b2f3e845e18bb1794200e5a681。Release 构建 0 警告、0 错误。日志 _tmp/tower-settlement-build.log 和 _tmp/tower-settlement-wire.log。正式环境未部署。随机装备卡、迷妄之塔完整实机表现及多人塔尚待核对。

### 11 月 28 日　宠物改名卡购买和命名

- 原包商城商品 20010 发放宠物改名卡 25，卡片来自 stackable/cash/creature/rename_card.stk。NativeCeraStore、NativeItemFactory、NativeInventoryStore 及对应邮件提取入口支持该卡进入宠物用品背包。NativeCreatureCatalog、ServerHost 的 CMD100 校验当前穿戴宠物、卡片、名称，然后将新名和扣卡一起写入角色库。WorldPackets 和 TowerApcProfile 从宠物实例读取名字。目标 EXE 的发送入口 0x12538E0 写入材料槽、背包类型 7 和字符串；应答 0x56D810 处理扣卡，通知 0x5AADC0 按世界 UID 更新外观。原端 Dispatcher_RenameCreature 和 CCreatureMgr::RenameCreature 提供校验及广播顺序。
- --selftest-creature-name 预置一只已穿戴宠物，把隔离商城每次发卡数从 3 改为 2，实际购买后验证非法名字被拒、写库失败未扣卡、同帧重试只扣一张、成功通知和重登后 NOTI105 中的名字。宠物编号、经验和饱食度保持一致。标识 475145539bd34e54ad0c1fc4dcc561eb。Release 0 警告、0 错误。日志 _tmp/creature-name-build.log、_tmp/creature-name-wire.log。该版用卡片的 PVF 资源路径识别改名卡；同类 26 是另一种道具。商城赠礼、同区域其他客户端的名字显示与界面尚待实机验收。未部署。

### 11 月 28 日　宠物背包喂食

- NativeInventoryStore 与 ServerHost 的 CMD44 支持从宠物背包使用饲料 24。复用已有消耗品使用场所、冷却、扣量与存档逻辑。参考 CInventory::use_item、CCreatureMgr::UseItem/UseFeed、CCreature::SetItemId/UseFeed 及 CStomach::IncrementValue。普通成长宠物每次增加 30 点饱食度，上限 100；道具成长型不接受此饲料。零饱食度时发 NOTI107 复苏，NOTI103 更新实例的饱食度，再发原版使用应答。
- Program 和 NativeCreatureNameSelfTest 新增单独入口 --selftest-creature-feed。隔离商城将每组饲料数改为 2，原生请求购买、零饱食度宠物进食至 30、重放后背包余 1 及重登 NOTI105 的 30 点均通过。标识 27417463723f4055a0181b0383cc3b2f。日志 _tmp/creature-feed-build.log、_tmp/creature-feed-wire.log。尚未部署；时间流逝的饥饿、成长与进化另有原生业务入口。

### 11 月 28 日　普通副本主动丢弃与跨角色拾取

- ServerHost、NativePlayerDrop、PlayerDropRequest、NativePartyPickup、NativeGroundItemRegistry、MonsterDropPackets 和 NativeDungeonCatalog 接入 CMD47、NOTI40 及 CMD43。单人房间串行处理，组队持共享房间锁。先生成可发布的地面记录，提交角色库后分配预留 UID。队员拾取玩家物品时跳过掷骰，保留装备实例号、附魔、强化与封装字段。普通副本按当次 PVF 的 [blood dungeon] 值限制丢弃。依据 DisPatcher_DropItem、CParty::drop_item/get_item、PacketBuf::put_packet 和 EXE 0x5A1350、0x572460。原端的安全策略依赖所在大区，当前测试覆盖本地希罗克普通频道。源库存的统计计数与特殊装备的可变随机属性尾部尚未实现。
- Program、NativeRecruitmentSelfTest。Release 构建 0 警告、0 错误。--selftest-player-drop 隔离双人进洛兰，发起者丢出三份材料、另一人拾取。写库失败后同帧可重试，成功后重放不能重复扣除，地面 UID 只能领取一次。1000 金币拒绝，1001 金币由两人分得 500 和 501。锁定装备被拒，解锁后另一职业拾取并读回同一双带附魔的强化鞋。标识 58550ddc34004236afdc450bf7fed502，日志 _tmp/player-drop-build.log、_tmp/player-drop-wire.log。单人线路已接入，尚无该线路独立实机验收。未部署，正式存档未改动。

### 11 月 28 日　公会升级及公会成长配置

- NativeGuildGrowth、NativePvfResources、LocalStore、ServerHost、Program、NativeGuildCommunitySelfTest。CMD73 的目标 EXE 应答注册于 0x57EDE1，reader 0x5692C0 处理资格、资金、经验不足及成功升一级。85A Dispatcher_CallGuildLevelUp、CUser::CheckGuildLevelUp 与 GuildParameterScript::getLevelupPrice 按下一等级及现有成员数倒序选取价格行，再以一万为单位换算。Windows 公会服务的 CGuild::GuildLevelUp 另增加一个公会技能点。角色库中按公会保存累计经验及技能点，会长请求时共同提交扣款、升级和加点。成员名单按现有有效角色计算。
- --selftest-guild-growth 从原包开服。在两账号隔离公会验证普通会员、资金不足及经验不足分别被拒；在线替换隔离 PVF 后，下一级经验由 4894 调至 4893，费用由 350000 调至 310000。写库故障使整个升级撤回，同一帧重试成功，只扣一次，保留经验并加一点。Release 零警告零错误，日志 _tmp/guild-growth-build.log、_tmp/guild-growth-wire.log，标识 492880bc6c084dc8a54186b96af46e4a。尚未部署。
- 此次经验由隔离夹具预置。成员获取公会经验、经验书、设置副会长、成员端公会完整信息广播尚待接入。85A 的 CUser::increase_status 区分会长专用的 690000220（etc/guild.etc 的 [guild exp book]）与从物品 [guild power war point] 取值的普通书；Guild 进程对经验类别另设累计上限，70 移植版的静态上限不足以确定 85A 规则。公会仓库 247/248/249/261/262/265 已在目标 EXE 的应答注册表 sub_57EA40 中找到相应 reader，该表的显式条目中没有 227/228/229/231，其他注册和实际请求入口仍须核实。

### 11 月 28 日　装备随机词条实例与品级调整

- WorldItem、NativeEquipmentOptions、WorldPackets、InventoryPackets、NativeTradePackets、NativePrivateStore 和 PlayerDropRequest 保存并下发三个原词条、随机种子与一个覆盖词条。原版 RandomOption::put_packet_random_option 对非空条目写三个字节，并按是否存在覆盖条目决定后面的长度。IDA 核对 EXE 的共用读取器 0x9B5320 和 NOTI40 调用者 0x5A1350。旧存档缺省按空词条处理。普通副本再次进房保留主动丢弃的封装与带属性装备，NOTI29 只传其原生定长预览字段，CMD43 拾取保留服务器端完整实例。
- ServerHost、NativeOptionReset、NativePvfResources、NativeRandomOptionCatalog、Program 与 NativeOptionResetSelfTest 接入 CMD453。参考 DispatcherResetRandomOption、CRandomOptionItemHandle::reset_option 及 RandomOption::set_first_value/set_second_value。当前 PVF 的七份原生词条规则文件提供重置等级权重和不可调品级的词条。两个独立 MT 流分别选取区间及品级。选中覆盖条目时同时更新对应原条目和覆盖条目。材料扣除与属性更新同事务，角色职业不限。没有词条的旧装备仍按原端返回错误。
- --selftest-option-reset 在隔离存档给原包魔法封印左轮 2200103 预置两条原词条及一个覆盖词条，将本次隔离 PVF 的稀有度 2 区间统一改为 [77,78)。不可调整的第 41 号词条被拒。实际 CMD453 后收到新数值 77、覆盖关系和种子，重放只消耗一个品级调整箱。读库、全量背包、交易预览均保留这些值。标识 4593380d19484c1d8921ac165dc4f482；Release 零警告零错误，日志 _tmp/option-reset-build.log 和 _tmp/option-reset-wire.log。随机词条首次生成、解封、变换、拍卖搜索及城镇界面尚待完成或实测。正式服务端未部署，正式存档未动。

### 11 月 28 日　玩家之间邮寄永久时装

- NativeMailStore、NativeMailPackets、WorldPackets、ServerHost、Program、NativeAvatarSelfTest。单寄和批寄共用 SendMailPackage，允许从时装页寄出当前 PVF 可邮寄的永久时装。CMailBoxHelper 先检查包装、绑定、时装实例编号及期限，再由 DB_AvatarChangeOwner 转移所有权。模拟端将编号归属、附件、邮费及发件背包改动放在同一事务。收件端核对归属、占用一个独立时装格，同时提交领取标志。NOTI97 依 CMail::MakePacket 及目标 EXE 0x5AEDA0 使用剩余期限，物品尾部之后发送 30 字节徽章孔及 4 字节扩展值。到期限制按原端，玩家邮寄不接受限时时装。
- --selftest-avatar-mail 通过。隔离 PVF 把商城商品 4800010 对应时装改为可交易、无期限，实际购买，再跨账号邮寄并重放。发件方扣一次 1000 邮费，收件方可从邮件列表读取徽章孔与扩展数据，领取后原时装编号、能力及期限一致，再领拒绝。Release 0 警告、0 错误。日志 _tmp/avatar-mail-build.log、_tmp/avatar-mail-wire.log，标识 91b7b7452a4d41208fc398843acca676。该专项没有验证混合批寄、满时装栏或两份实机界面。未部署。

### 11 月 28 日　决斗场手动建房、加房与开战

- ServerHost、NativeManualPvpRooms、NativeMatchingQueue、NativePvpRoomPackets、NativePvpArenaMaps、Program、NativeManualPvpSelfTest。对照 DisPatcher_MakePVP/EnterPVP、MakePVPRoom、EnterPVPRoom、PvP_Room::create_room/join_room/check_joinable/make_room_info/start_pvp 和 GameWorld::goto_pvp；既有 EXE 应答表的 CMD50 reader 为 0x5681C0，CMD51 为 0x568350。普通决斗频道通过 CMD50 建房，频道广播带标题、地图和密码标志的房间信息。CMD51 核对房间及密码后，在空位分配队伍，交换选手资料与连接信息，返回八个准备状态。CMD53 沿用已有准备、开战和战斗状态。手动房使用实际席位阵营并保留指定地图。
- --selftest-manual-pvp 用两职业隔离账号进普通决斗频道。带密码的命名房可建立，错密码拒绝，正确密码进第二席，对手未准备时开战被拒，双方准备后收到选定的地图 1。Release 构建 0 警告、0 错误。标识 0b40f6c5bf2f49c9a22b6cc0da2aaceb，日志 _tmp/manual-pvp-build.log 和 _tmp/manual-pvp-wire.log。未部署。快速加入、主动离房、修改席位/地图、特殊频道和观察者房间仍有缺口，本专项未覆盖战后结算与第三名旁观者大厅刷新。
- 另外复查行动点 CMD621/622。85A 参考源码中的 ClearActionAndSendtoUser、GetTodayRewardAndSendPostal 和 SendActionListState 引用重载均为空。对 VM 当前 IDA 名字索引未找到前两个同名符号。没有依据为打开商城时上报的普通行动添加积分或奖励。

### 11 月 28 日　普通礼盒从背包开启

- NativeBooster、ServerHost、Program、NativeBoosterSelfTest。CMD160 普通礼盒从当前物品脚本的 [booster info] 读取各组抽数、累计权重和发放数量；核对 Dispatcher_UseBoosterItem、CStackableItem::getBoosterItem、SpecialItemHandler::respond_special_item_booster 及目标 EXE 0x578FC0。按角色职业、转职、等级、场景、交易与物品冷却检查后，复用商城赠品实际入包、满包邮寄和复活币入账处理。礼盒与奖励共同提交，未支持的特殊奖池在抽取之前拒绝。受限商品记录、持续效果、带选项时装/宠物与选择型礼盒另有原生入口。
- --selftest-booster 用原包 1260 开出 5 份 3313，在同一登录会话替换 PVF 后再开获得 7 份；两次同帧重放后重读角色，礼盒从 3 个降至 1 个，材料净增 12。Release 构建 0 警告、0 错误。日志 _tmp/booster-build.log 和 _tmp/booster-wire.log，标识 188ade816c0146a68376172d20807eaf。实机开箱界面和满包邮寄未在本专项验证。尚未部署。

### 11 月 28 日　索西雅城镇付费恢复虚弱

- NativeTownEconomyRules、TutorialProgress、ServerHost、Program、NativeShusiaSelfTest 接通 CMD9。85A 的 DisPatcher_RecoverStamina 与 CUser::serviceOfShusia 使用当前等级（高于表长时取末行）、剩余体力和 [stamina recovery cost] 计算，价格为基准价乘缺失体力再除 90。费用扣除及恢复到 100 同次提交。目标 EXE 应答注册 0x562180。原始 PVF 有 99 行，最初五级为免费；与已测试的按时间自然恢复是不同入口。
- --selftest-shusia 把隔离 PVF 的一级基准价改为 333，预置体力 55、余额 100。资金不足拒绝，补足后扣 166，实收余额 134；已满再请求返回 18，同帧重放不再扣款。Release 0 警告、0 错误，标识 76b60272234449e0a7ea44b18e3595c0，日志 _tmp/shusia-build.log 与 _tmp/shusia-wire.log。未部署。本专项使用本地希罗克普通角色，统计与外部安全服务不在其中。

### 11 月 28 日　公会公开申请及审批

- NativeGuildApplications、NativeGuildInvitations、LocalStore、ServerHost、Program、NativeGuildCommunitySelfTest 接通 CMD344–349、362 与 NOTI305。查询公会名、提交附言、重读当前申请、查看申请名单、本人取消、会长拒绝或批准共同使用实际成员与申请记录。同角色仅保留一条待审申请，每会最多五十份。批准时持同一事务写入成员关系及角色公会资料，再清理申请；通过邀请或自行建会的角色也清除旧申请。在线申请人可接收资料刷新，离线申请人重登时使用实际成员关系。
- 对照 DB_CheckJoinGuild、DB_RequestJoinGuild、DB_GuildJoinList、guild_join_inter_receivers、Dispatcher_ApproveJoinGuild 及 Windows DBMW 的 GuildJoin/审批事务。隔离 --selftest-guild-applications 覆盖公会名查询、重复申请被拒、普通申请人无法访问会长名单、取消、拒绝、重新申请和离线批准。重登后成员不能再次申请。标识 8bcc71e53bea4ca49a5f292b98c9c0cc，日志 _tmp/guild-applications-build.log 和 _tmp/guild-applications-wire.log。Release 构建 0 警告、0 错误，未部署。副会长职级与在线批准时的客户端界面尚待覆盖。

### 11 月 28 日　活动开放时间与守护者祭坛周末通知

- NativeDailySchedules、NativePvfResources、ServerHost、Program 和 NativeDailyScheduleSelfTest。原生 data_manager_init 将 Etc/Chn_ServerCheckSchedule.etc 交给 importDailyScheduleEtcScript；CDailyScheduleManager 按日期、星期、起止时刻和可选重复活动判定，Timer_DailySchedule 每分钟检查。服务端使用与希罗克其余业务相同的 UTC+8，在选角同步当前开放条目，并在周期检查时通知开始和结束。进入副本时也从当前发布的 PVF 读取服务器活动时间。NOTI554 的目标 reader 为 0x5A89A0。当前原包有类型 4、编号 10 的四段周末时段。选角同步的状态 2 按原生定向发送路径写入剩余时间 0。
- --selftest-daily-schedule 以隔离时钟验证周六 13:59 选角收到开放通知、14:00 收到关闭；同一连接替换 PVF，把午间结束改为 19:59:59 后，14:01 收到开启与剩余 21539 秒。标识 62a2ce9f32ac411fbcb047fc3d4a7117，日志 _tmp/daily-schedule-build.log、_tmp/daily-schedule-wire.log。Release 零警告零错误，未部署。此批仅建立时间表和通知。祭坛 CMD641 入场、角色骑乘档、选关与战斗仍需接入。原数据 checkAndCreateDefaultRidable 从 AdvanceAltarConfig.etc 的 daily refill ticket 及 AdvanceAltarShop.etc 解锁物品初始化六个单位槽、六个技能槽。

### 11 月 28 日　守护者祭坛的选关顺序与关卡资源

- NativeAltarStages、NativePvfResources、Program 和 NativeAltarStageSelfTest 读取 stagemap/stagemap.lst 及其 STM，再按当前 dungeon.lst 解析地下城脚本。顺序沿用 StageMapList::loadList 的区域、地区与该地区内序号生成整数键，生存关排在该区域最后一个地区之后。十二个普通关卡的三种难度独立读取地图号、地图基准等级和奖励。生存关保留原始 99 个地图条目（含重复），区间奖励依据 [round]、[list] 和 normal/event 类型解析。
- --selftest-altar-stages 检查当前原包完整 13 关的后继关系、三难度和生存奖励；隔离 PVF 对调第一地区的两个关卡并替换原首关简单地图，新归档首关改为 3512，3511 的简单地图从 25081 改为 25082。旧归档仍保留 25081。标识 63e2f071b65b4dcea97a9068675e06d1，日志 _tmp/altar-stages-build.log 和 _tmp/altar-stages-wire.log。Release 零警告零错误，未部署。下一步为原版 CMD641 选择界面和首次骑乘档，其后是 CMD16 进入关卡、地图时间轴与奖励结算。CMD641 对应目标 EXE 0x559DA0。

### 11 月 28 日　守护者祭坛首次入场及骑乘存档

- NativeAltarRidable、NativePvfResources、WorldState、ServerHost、NativeWorldSessions、NativeDisjointStore 按 Dispatcher_StartGame、StageControl::gotoStage、CharacAdvanceAltarManager::checkAndCreateDefaultRidable 和 putRidableInfoToPacket 接入 CMD641。按当前日程、角色等级、队伍、交易、个人商店、分解机、派遣与频道状态检查入场。读取独立商店脚本的字段顺序、解锁关卡、最低等级和价格，初始化三类已解锁项目、六个单位槽及六个技能槽。数据库保存角色自己的初始骑乘档，同日重登保留现有次数，跨游戏日首入采用本代免费票数。CMD132 从祭坛选关返回城镇。首入成功后正式战斗目前仍待 CMD16/NOTI583 入图。
- Program、NativeAltarEntrySelfTest。--selftest-altar-entry 用隔离周六时钟及女鬼剑角色验证关闭时段、低等级、50 级入场、再次入场拒绝、首关 3511、三类商店与十二槽、CMD132 回城；将隔离 PVF 的票数从 5 改成 7 后，同日重登仍为 5，次日恢复为 7。Release 0 警告、0 错误，标识 b2bef9d582b0470d812bb42a9ddc8217。日志 _tmp/altar-entry-build.log 与 _tmp/altar-entry-wire.log。未部署或实机验收。

### 11 月 28 日　守护者祭坛选关、首房地图与装载完成

- NativeAltarRun、NativeAltarRidable、ServerHost、Program 与 NativeAltarEntrySelfTest 接入祭坛状态下的 CMD16 模式 4。核对 Manager::selectStage、StageControl::selectStage/sendStageInfo/sendMapInfo、ProcStage::startStage/addCreatedMapMonster、getTowerInfo、Manager::finishLoad 与 Back2Village。首关根据当前难度读取地图号、基准等级、地图怪物和各阶段持续时间，守卫根据角色已拥有的塔等级取本代商店 index；选中后持有该资源版本。发 NOTI582、583，CMD37 完成时发 NOTI30，CMD132 可从房内直接返回城镇。
- --selftest-altar-room 验证未解锁的 3512 被拒、首关 3511 的简单地图 25081、两段总计 145000 毫秒及第二段开始于 125000 毫秒、非空守卫记录，重复装载仅响应一次，回城不扣票。标识 fdb298e7c58640b8afa3196acad64b1e，日志 _tmp/altar-room-build.log、_tmp/altar-room-wire.log。Release 零警告零错误。尚未部署。当前已到首次装载；持续刷怪、战斗状态、击杀、通关发奖及后续解锁仍待接入。

### 11 月 28 日　守护者祭坛按波刷怪、暂停与击杀

- NativeAltarSummons、NativeAltarRun、NativePvfResources 和 ServerHost 读取 AdvanceAltarSummonData.etc 的怪物、召唤属性与动作定义，并关联地图各波 [action assign]。按存活数量筛选动作、保留默认动作、按怪物计重复次数，定时发 NOTI584。CMD647 恢复后开始计时，暂停停止推进。CMD39 只确认已经生成且未死亡的 UID。对照 StageTimeLineParameter::importActionDefine/checkAndSetActionDefine、ProcStage::procTimeLine/makeCurrentPhaseSummonObject/pause、ProcSummonObjectMs::dieMob 与 Dispatcher_Pause。
- --selftest-altar-waves 使用原包首关配置验证先过 9 秒，再暂停 20 秒，恢复后 1 秒出现实际首只怪 64599；其 UID 承接守卫编号。重复击杀只有一次死亡通知。Release 0 警告、0 错误；日志 _tmp/altar-waves-build.log 和 _tmp/altar-waves-wire.log，标识 95c2b209c3424e9bace0ea8b9c82e5e3。未部署或实机验收。剩余主线是守住/失守中心后的结算、奖励邮件、后继关解锁与生存关。

### 11 月 28 日　守护者祭坛普通关结算与后继关卡

- NativeAltarSettlement、NativeAltarRidable、NativeAltarRun、NativePvfResources、ServerHost、Program 和 NativeAltarEntrySelfTest。依 map 的 [center index] 检查实际守卫模板和存活状态，待规定阶段全部出怪且场上敌人清空才结算。按 clearStageAndReward、setNextStage、setUnlockBuyItem 及 sendMailRewardItem 将扣一张票、增加星数、保存最高通关进度、开放后继与商店项目、登记成就和发奖励邮件并入角色事务。普通道具与事件 119 奖励按关卡所绑定 PVF 读取，NOTI588 返回星数、奖励和解锁项目，随后 NOTI587 显示结束选项。中心失守另走失败结果。首次通关后可以重进祭坛选择第二关。
- --selftest-altar-clear 真正走完 3511 简单的两波十二只敌人。最后一次死亡触发隔离写库故障，没有扣票、增加星数或写信；同一帧重试获得三颗星、扣一张票、一封四件 2749211 的奖励邮件，重复死亡不再结算。回城实际领取邮件后进入 3512。Release 0 警告、0 错误。标识 318e973e999f4fe7aa6f218c6ae1043e，日志 _tmp/altar-clear-build.log 和 _tmp/altar-clear-wire.log。未部署。生存模式、成就主动领奖、法力槽、友军召唤、角色死亡和实机操作仍待补齐。

### 11 月 28 日　祭坛能量升级与友军召唤

- NativeAltarShop、NativeAltarRun、NativeItemCatalog、ServerHost、Program、NativeAltarEntrySelfTest。绑定本场 PVF 的四档 [gage up rate]、[gage upgrade cost percent] 与召唤道具 [advance altar need gage]。每秒按实际等级增加能量；按已装备单位槽及已购等级把商店条目映射到召唤道具。CMD644 升级扣费，CMD645 核对槽位、道具及客户端所见能量等级。对照 CharacData::upGage/upgreadGage/summonSlotUnit、CharacAdvanceAltarManager::getSlotItem 与原生两个分派的响应结构。
- --selftest-altar-gauge 验证起始能量不足、积攒五秒召唤 2749171、再积攒八秒升级、重复帧未重复扣费、升级后每秒 1100 与消耗 5000。Release 0 警告、0 错误，标识 2907ee28da7b4d6f947548de28b1e965，日志 _tmp/altar-gauge-build.log 与 _tmp/altar-gauge-wire.log。未部署，友军在真实客户端的动画和作战仍待实测。

### 11 月 28 日　双人委托附魔、材料归属与双方确认

- NativeEnchantmentMission、NativeCommissionEnchant、NativeRecipe、NativeItemCatalog、NativeWorldSessions、NativeTownTrade 和 ServerHost 接入 CMD10/11 的 5–8 类委托、CMD170 的装备/卡片/费用、CMD169 报价和 CMD168 确认。参考 CExpertJobMgr::OnRequestPeer/OnResponsePeer、CEnchanter::_PutItemForEnchant/_TryEnchantOther/_DoEnchant、FindMonsterCard 与客户端应答表 0x564400/0x5642A0/0x5644C0。材料从图纸基础输入取，制作宝珠的额外 [bead item] 项另归合成。接受时在双方共同事务内重新核对原装备、卡片、配方资格、报酬及背包，并按报价绑定的资源代际结算。离区、退角或任一方主动取消清理委托。CMD169 动作 0 也已接个人附魔；同号的成长装备分支有独立请求含义，尚待实现。
- Program、NativeCommissionEnchantSelfTest 与 --selftest-commission-enchant。隔离两账号由客人提供武器、3600 卡和 20 金币，附魔师使用图纸 2600222 及三种其他材料。验证取消、把隔离 PVF 对应成功率改为 100、收费方和付款方的共同提交、写库故障可用同一确认帧重试、重放不再扣款，最终武器附魔为 3600 并增加专业经验。标识 b3794aebdc6a48cea3ed5fb1efd27942，日志 _tmp/commission-enchant-build.log 和 _tmp/commission-enchant-wire.log。Release 0 警告、0 错误，未部署。装备带来的专业成功率、耗材和经验修正需要核对共同的副职业入口；个人附魔、由附魔师供卡的委托及实机界面尚未专项验证。

### 11 月 28 日　副职业装备的耗材、成功率与额外经验

- NativeExpertEquipment、NativeItemCatalog、NativeCommissionEnchant 与 NativeRecipe 按原生普通穿戴槽 11–22 累加当前 PVF 的 [prof material variation]、[prof compound rate]、[prof additional gain exp]。按 [expertjob only] 的第一条匹配资格筛选。专业合成先逐项取整调整单次材料，再按制作次数相乘；委托附魔与个人附魔共用相同成本、成功率与经验抽取。依据 CInventory::GetExpertJobCompoundMaterialVariation/GetExpertJobCompoundRateVariation/GetExpertJobAddtionalExp、CUser::CalculateExpertJobMaterials、CExpertJob::IsSuccess 和 cuser_compound_item_runtime。
- --selftest-expert-modifiers 在隔离 PVF 给已穿防具加 -50% 耗材、+30 成功率、100% 额外 19 经验；同一委托的基础成功率 70，客户端读出 100。图纸基础 5/10/10 三种材料实际只交 3/5/5，附魔后专业经验 24–26。Release 零警告零错误，标识 d8936eb2c9644e09bbf9960c6a8f46fd，日志 _tmp/expert-modifiers-build.log 和 _tmp/expert-modifiers-wire.log。未部署。产量变更和自用分解机大成功属性有不同原生所有者。

### 11 月 28 日　成长装备击杀经验、满阶转换与共用请求

- NativeGrowthEquipmentRules、NativeItemCatalog、NativePvfResources、WorldState、TutorialProgress、NativePartyDungeon、ServerHost、WorldPackets、NativeCargoTransport。读取 etc/equipment_grow.etc 的成长分组、各阶段上限、普通怪和难度修正、疲劳阈值及比例，物品自身 [equipment grow]、[emancipate]/[input]/[output] 决定类型、阶段和转换条件。普通副本击杀按实际穿戴的装备实例写入进度；单人和组队奖励事务共用，抑制奖励的死亡报告跳过成长。切换阶段保留 GUID 和附魔、同槽替换模板，扣材料及清零成长进度同次写库。CMD169 依客户端所指物品原型、动作和槽位数量分派至成长界面或附魔。货物传送仅在原生资格及独立 GUID 成立时随转移清零成长。直接扫描当前原包，238 个 equipment.lst 条目带有该成长标签。
- NativeGrowthEquipmentSelfTest、Program。隔离将首阶段上限改为 9，装备 101000042 通过实际击杀奖励函数分别累计至 5、9，经 CMD19 卸下。打开成长界面后缺少材料被拒，补充 10000224 再发同一帧成功，转换为 101000043，保留原 GUID 和附魔，重放不重复扣料。Release 零警告零错误，标识 f2464ef4c7ae4948aebe5b364ed8a7b8，日志 _tmp/growth-equipment-build.log、_tmp/growth-equipment-wire.log。未部署。击杀经验公式沿用 85A 参考模拟实现；该源码自身明确没有证据解释 [level correction] 六列的官方插值，当前读取六项但未用于计算等级差。实际客户端、组队刷新和成长装备传送未在本专项验收。

### 11 月 28 日　普通队伍特殊掉落选择与超时分配

- NativePartyRouting、NativePartyPickup、NativePartyDungeon、NativeItemCatalog、ServerHost。稀有度 4 或当前 PVF 标有 [routing priority] 的队伍掉落，从 CMD43 拾取打开 NOTI281，通过 CMD297 选择参与或放弃，NOTI282 确认结果。依 CSpecialItemRoutingManager 和 CParty::GetRoutingDiceMemberList，优先候选按 PVF 职业/转职、可用职业、其余参与人依次选取。35 秒后未答复视为放弃，全员放弃保留物品。组队移动取消正在显示的选择。领取成功以后通知赢家背包，删除唯一的地面记录。目标 EXE 注册表中 NOTI281/282 对应 0x591F60/0x581DA0。
- NativeRecruitmentSelfTest、Program 与 --selftest-party-routing 用双账号洛兰按隔离 PVF 新增的特殊分配标志验证全员放弃后能再拾起、一人选择领取另一人超时、最后只有实际赢家入库并且地面 UID 已消费。标识 7c91b8604ba54a6aa6026e194c937ddd，日志 _tmp/party-routing-build.log、_tmp/party-routing-wire.log。Release 零警告零错误，未部署。多个候选者的职业优先和投骰并列、换房取消的界面尚待独立覆盖。
- 竞速活动分支另有基线差异。当前原包 Event/RacingDungeon/RacingDungeon.info 中人数 3、等级 10–85、疲劳 4、奖励 10000374，缺少 [enter condition]；3055 未列在 dungeon.lst，存在未索引的 dungeon/event/race/dnfrider.dgn。参考 racing_dungeon.cpp 明确要求另一套奖励、疲劳、邀请材料和 20 条入场配置。沿当前安装不具备直接开通完整比赛的静态依据，已记录以避免重复查找。

### 11 月 28 日　公会退出、移除与最后一位成员解散

- NativeGuildDeparture、NativeGuild、NativeGuildApplications、NativeGuildInvitations、LocalStore、ServerHost、NativeGuildCommunitySelfTest 和 Program 接入 CMD153。根据 Dispatcher_RequestGuildSecede、Inter_ReplyGuildSecede、Inter_MonitorNoticeGuildSecede、Windows DBMW::GuildSecede/GuildJoin 和 isDayTimeOver，空名字表示本人退出，具名请求从本会成员中查找。会长仍有成员时不能自行离开。主动离开和移除在事务内同步角色公会信息、成员关系及退出时间；原版特定的公会经验书 1200 从持有物中清除。会长为最后成员时保留本地公会历史快照、解散公会并清理待审申请，后续新会不会复用旧编号。三天重入限制沿用本地大区时间。
- --selftest-guild-departure 验证普通成员越权、会长带成员退出、具名移除会长均拒绝；移除普通成员后通知已在线的对方，三天内重加被拒，超过三天可重新加入。成员再自行退出，末位会长退出后核验角色及公会归档。标识 10819af744684481a78791d7f61b6bfb，日志 _tmp/guild-departure-build.log 与 _tmp/guild-departure-wire.log。Release 0 警告、0 错误，未部署。副会长职级还需单独处理。

### 11 月 28 日　副会长权限、成员职级与会长交接

- NativeGuildRoles、LocalStore、NativeGuild、NativeGuildApplications、NativeGuildGrowth、NativeGuildDeparture、NativeGuildRoster、NativeGuildInvitations 和 ServerHost 共用持久化职级，旧公会沿用已有会长，既有普通成员默认为 0。CMD126 设置成员职级并限制副会长人数，CMD155 仅会长可向本会副会长交接；交接事务更新会长并将原会长设为 3。申请审批、邀请、升级、移除成员与名单查询同步使用实际职权。依据 Dispatcher_SetSubGuildMaster/GuildMasterDelegate、Inter_MonitorSetSubGuildMasterReply、Windows Guild 的 OnSetGuildMemberGrade 与 DBMW 的 GuildMasterDelegate。目标 EXE 应答注册为 0x56A360/0x563080。
- NativeGuildCommunitySelfTest 与 Program 的 --selftest-guild-roles 核对普通成员无法接任、非会长无法转让、委任副会长后可访问审批名单、成功交接、原会长权限撤销、新会长可重新委任原会长。持久化视图读回新会长 1、重新委任的旧会长 2。标识 62bdfa9cce3243e5b0e89e4913eaa7ba，日志 _tmp/guild-roles-build.log 和 _tmp/guild-roles-wire.log，Release 0 警告、0 错误。未部署，五人上限、离线改职级及实机通知尚未专项验证。

### 11 月 28 日　遗产罐抽取、金币与物品奖励

- NativeLotteryPot、NativeItemCatalog、NativePvfResources、NativeWorldSessions、ServerHost、Program 与 NativeLotteryPotSelfTest。CMD27 由背包槽定位，按 [legacy]、[stackable legacy]、[upgradable legacy] 的 [int data] 读取缺省奖和累计权重，MT 包含 100000 的边界。原端以源物品编号低字节查开罐费用；金币分支先验余额上限，物品分支在入库后扣取费用。普通装备可按 [upgrade with legacy] 赋予强化。原生出处 CUser::lottery_item、CStackableItem::get_lotto_item、createLotteryInfo 与 CreateStackableLotteryInfo。
- --selftest-lottery-pot 用原包 7106 的隔离奖池测试开出 4 件 3055，同一登录会话换版 PVF 后开出 135 金币，两次重放只消耗两个罐子。Release 0 警告、0 错误，标识 6ce5bc0a9ed54f93ae2c83065bccd886，日志 _tmp/lottery-pot-build.log、_tmp/lottery-pot-wire.log。未部署。可穿时装、宠物个体及首次随机词条装备的专用创建仍未接入该开罐入口。
- 练习模式调查。85A 的 SelectDungeon 接收两个独立字段。dungeon_mode=1 是用于地下城类型的字段，练习状态实际取自 request_flag。虽然内部有免疲劳、停止怪物经验/任务和 NOTI254 的练习分支，同一参考端在入口对 request_flag=1 先执行退队、断开连接并返回；未发现当前安装正常开放该入口的证据。没有将普通模式或深渊模式误接为练习。下一批优先推进已存在发送入口与资源的功能。

### 11 月 28 日　限量兑换宝箱 CMD335

- NativeLimitCube、ServerHost、Program、NativeLimitCubeSelfTest 接入城镇兑换。按当前物品脚本的 [upgrade limit cube info] 读取可选主材、指定辅材及结果权重。原端 Dispatcher_UseLimitCube 指定主材槽和宝箱槽，CStackableItem::get_limit_cube_item 使用包含端点的累计概率比较。装备结果复制主材的封装状态、重封次数、附魔和 add_info，强化值按新实例处理。现有原包直接声明此类型的堆叠物共 46 项。原端此入口没有每日次数计数器。
- Release 构建 0 警告、0 错误。--selftest-limit-cube 修改隔离 PVF 中 7942 的辅材数量与权重，检验锁定拒绝、辅材不足、写库失败回滚、同帧重试、结果继承和重复请求只扣一份。标识 8dd8e2f0c1684f0488fa30abe1050671，日志 _tmp/limit-cube-build.log、_tmp/limit-cube-wire.log。未部署，正式存档未动。专项覆盖装备变换，其他结果类型和实机界面尚待覆盖。

### 11 月 28 日　账号契约、晶体选择与拍卖准入

- NativeCeraCatalog、NativePremiumContract、NativeCeraStore、NativeAuctionStore、LobbyPackets、ServerHost。商城从当前 premiumlist_new.etc 关联显式物品及类型默认，读取期限、限制标志、目标物品、大区作用域和固定截止时间。31000→193 是拍卖行契约（类型 29），30045→10000390 是晶体契约（92）。结账按商品数量和有效时长在钱包与回执的同一事务写入权益。NOTI66 通知剩余秒数，重新选角由 CMD4 装入当前有效权益。参考 CUserPremium::LoadPremiumInfo、respond_special_item_premium、PremiumStartTime/EndTime、Inter_LoadEtc::SendResult。
- 金币拍卖登记根据有效的类型 29 将上限从 10 调整为 30，同时执行原生对商城物品的准入规则。依据 Inter_AuctionResultAskRegistedItemNum。晶体契约 CMD529 按账号权益校验并分角色保存选择，重选从 NOTI598 载入。依据 Dispatcher_UpdateContractOfCubeInfo、cuser_load_etc_postload_packets 和 Inter_GetPremiumSelectedCubeInfo。
- Program、NativeCeraSelfTest 的 --selftest-premium-contract 通过。隔离将 15 天改为 2 天，原到期时间、续期、同一回执重放、过期重购、跨职业角色选择和其他账号拒绝均已核对。构建 0 警告 0 错误，标识 c45f39953f1a442cb09f60e8d242739b，日志 _tmp/premium-contract-build.log 和 _tmp/premium-contract-test.log。尚未部署或实机验收。拍卖登记边界、佣金快照、晶体在战斗中消耗及其他会员类型和赠礼仍需处理。本次未改正式存档。

### 11 月 28 日　宠物任务进化

- NativeCreatureCatalog、NativeQuestStore、QuestPackets、ServerHost。165 个已索引宠物脚本里，120 个含 evolution quest 标签，12 条原包任务配置 creature evolution 奖励。按宠物装备原型建立种类到道具的映射，角色与宠物职业无关；任务按当前装备的宠物等级和单线或多线进化目标校验。材料、宠物装备实例和任务提交同事务保存，并发 NOTI106、装备槽更新和 CMD34 奖励类型 10。CMD477 依原生条件刷新可接任务列表。依据 CCreatureScriptMgr::RegisterCreatureIdAndItemId、CCreatureMgr::Evolute、CCreature::EvoluteMulty、Dispatcher_VerifyCreatureQuest、CUser::quest_reward。
- NativeCreatureNameSelfTest 与 Program 的 --selftest-creature-evolution 使用隔离存档预置已接任务 9569。宠物 2750001 变为 2750002，名字、实例号、经验、饱食度保留。扣料与任务完成记录读回通过，重交拒绝，等级不足及错误目标拒绝。树宠种类 152 的四条 PVF 分支逐一验证。标识 0de0b93bbed14a7abe660a78685287f5，日志 _tmp/creature-evolution-build.log、_tmp/creature-evolution-test.log，Release 0 警告、0 错误。专项覆盖提交，尚未验证通过 NPC 接取及实机表现。宠物自然经验、活动特殊进化、道具进化仍有独立入口。对当前原包全部已索引宠物脚本扫描，item evolution 段为零。未部署，正式存档未动。

### 11 月 28 日　装扮合成 CMD99

- NativeAvatarCompoundCatalog、NativeAvatarCompound、NativeAvatar、NativePvfResources、ServerHost。按 etc/compoundavatar.etc 实际指向的 12 份职业表读取材料、部位、品级、候选结果、权重和成功率修正。输入装扮核对双方所属职业、部位、品级、合成标志、锁定、时限和交易限制，结果按实际 [avatar select ability] 的稀疏键检查。两个实例、耗材和新装扮同事务提交，继承两件剩余时间之和，按结果原型建立徽章孔。依据 Dispatcher_Compound_Avatar、CCompoundAvatar::_MakeCompoundInfo/_CheckCondition/_ProcCompoundCore/_SendResult、importCompoundAvatarTable、CEquipItem::getAvatarSocket。
- NativeAvatarSelfTest 和 Program 的 --selftest-avatar-compound 用隔离 PVF 将结果首个能力键改成 197，以加密 CMD99 测试过期的旧键被拒、事务中断回滚、原帧重试后扣两件装扮和一个材料，检查结果能力、徽章孔以及数据库。标识 7ffd02fe5a0a4da3871f4606f3fa94b9，日志 _tmp/avatar-compound-build.log、_tmp/avatar-compound-test.log。12 职业表均读取了普通材料配置，本次实际结账为鬼剑士普通指定结果。高级随机结果和远古合成的各分支未单独验收。未部署。
- 势力入退的对照。etc/power.etc 有入会、再入、战场与胜负配置，但 85A 的 CMD177、178 在 power_membership_dispatchers.cpp 的实际 dispatch_sig 直接返回 LineFunc，未执行入退。EXE 注册应答 0x564510 / 0x564610。不能仅凭存在 PVF 和应答认定正常开放，后续优先有真实业务入口的模块。

### 11 月 28 日　聊天物品链接 CMD422

- NativeWorldChat、ServerHost、NativeRecruitmentSelfTest、Program。接入至多三条 104 字节链接的聊天消息，队伍和城镇使用 NOTI370，私聊和本地公会使用 NOTI371。复用当前 PVF 的城镇发言限制、表情改写及既有词语过滤、队伍、公会和屏蔽关系。参考 Dispatcher_ItemHyperLinkMessage、GameWorld::send_chat_msg_hyper_link；当前 EXE 的 CMD422 应答 reader 为 0x564170。
- --selftest-item-links 双账号通过加密连接测试队伍、私聊转发全部三条记录及受限聊天类型拒绝。标识 80aabfa0c8864819a83035415de59c42，日志 _tmp/item-links-build.log 和 _tmp/item-links-test.log。Release 0 警告、0 错误。未部署或实机验收。特殊扩音器、师徒链接、跨大区 Monitor 投递尚待单独接入。

### 11 月 28 日　原生活动日历与疲劳签到

- NativeInGameEvents、NativeFatigueRules、NativeAttendance、LocalStore、TutorialProgress、ServerHost。按 event/ingameeventlist.evt 的活动编号、记录号、脚本、起止日和启用状态读取签到。类型 86 还要有本大区的有效重复活动记录；原包日期为 20140123 至 20140212。普通换房扣疲劳与账号当日进度一同写库，活动日使用频道疲劳重置时间。CMD426 核对城镇状态、活动、当日位与阈值，按开始日偏移取每日奖励。签到位与奖励邮件或库存写入共用事务。参考 importInGameEventInfoList、CAttendance::is_eventing/send_attend_reward_item、Dispatcher_FatigueAttendance、process_add_fatigue_count、CUser::set_server_fatigue_count。
- Program、NativeDailyScheduleSelfTest 的 --selftest-attendance 使用 2014 年测试时钟、原生首日奖励和独立账号库，将隔离 PVF 的疲劳要求改为 2。未打开重复活动被拒，第一间后疲劳不足，第二间达到条件。强制签到位写库失败无残留邮件，重试收到 690001110 并置当月 23 日位。当天重领、次日疲劳和超期校验均符合预期。标识 36bac5413d044b98b2c1f121db9c2c74，日志 _tmp/attendance-build.log 和 _tmp/attendance-test.log。Release 0 警告、0 错误，未部署。尚缺活动面板初始化、满勤奖励与直发库存的独立联调，正式配置没有开启历史活动。

- 活动面板补充。NativeAttendance、NativeInGameEvents、ServerHost 在选角及在线跨活动日时发 NOTI374，重选用 NOTI375 恢复配置内的通用历史。原生 Inter_LoadEtc 对接 CEventScriptMng，彩虹蛇记录 15 和凯丽仓库记录 16 各有专用入口。目标 EXE 的 0x5A8700 读日期和活动类型，经 0xB763C0 查活动实例并调用实例数据 reader；0x5A87B0 按记录号查历史 reader。原端两套编号用途不同，本批签到初始化发 86，历史发 PVF 定义的 1。--selftest-attendance-panel 经加密选角、CMD426、断开和重登，验证 20 疲劳、实际领奖成功、恢复签到位及排除两类专用记录。标识 163367ed3dd149ccb735ac6ae960be7b，日志 _tmp/attendance-panel-build.log、_tmp/attendance-panel-test.log，Release 0 警告、0 错误。当前 NOTI374 的具体活动数据仅接入疲劳签到。

### 11 月 28 日　综合决斗频道好友

- NativePvpBuddies、NativePvpBuddySessions、NativeWorldSessions、ChannelCatalog、NativePvpChannelRules、LocalStore、ServerHost。接通 CMD285–288，综合决斗频道内按大区和角色名申请，收到对方接受后同事务建立双向关系。离开当前选角释放待处理申请。NOTI268 发邀请，NOTI269/270 更新上线和离线，NOTI271 返回包括离线成员的 41 字节行，删除时解除双方关系。依据 85A 的 Dispatcher_RequestAddPvPBuddy/ResponseAddPvPBuddy/RemovePvPBuddy、Inter_PvPBuddyConnList/NoticePvPBuddyInOut 及 Windows 移植的 Community PacketProc、User、PvPBuddyInfo。原生频道条件 0x1E700 与强化外观修正复用同一判断。仅接入本地希罗克大区。
- --selftest-pvp-buddies 通过两个不同职业的加密客户端测试未申请直接接受被拒、申请及双端成功通知、重复申请、下线列表、重登、双向删除。标识 7333d8f61f8842dfb27a4416d469a831，日志 _tmp/pvp-buddies-build.log、_tmp/pvp-buddies-test.log。Release 0 警告、0 错误，未部署。32 个好友的满额分支和真实客户端窗口尚未专项验证。

### 11 月 28 日　装备解放券与品质采样

- NativeChronicleUpgrade、NativeGrowthEquipmentRules、NativePvfResources、ServerHost。CMD270 使用票据脚本的 [emancipate ticket] 和可用成长分组、目标装备 [emancipate] 的输入输出、etc/equipmentgradesample.etc 的五组品质采样。复用已有成长进阶的材料表解析。按原生低级/高级票据模式生成新实例，高级券保留规定范围的强化、增幅与附魔；同槽替换、票据和材料扣除一同提交。原端禁止从快捷栏解放目标装备，未鉴定或耐久不足按对应错误处理。依据 Dispatcher_UpgradeChronicle、ProcUpgradeChronicle、CInventory::CheckEquipmentItemCondition 与 CSlotBoundChecker 的类型 0 范围 3–8；目标 EXE CMD270 应答 reader 0x563540。
- NativeGrowthEquipmentSelfTest、Program 的 --selftest-chronicle-ticket 变更隔离 PVF 的高级成长票适用阶段，测试锁定拒绝、同一帧解除锁定后成功、票据和材料各扣一次、新实例与继承属性、重放。标识 c899e50036154580a120fa796e6aeb52，日志 _tmp/chronicle-ticket-build.log、_tmp/chronicle-ticket-test.log，Release 0 警告、0 错误。低级票重置属性及五种品质分布未逐项验收。未部署。

### 11 月 28 日　素喃武斗大会赛程与奖励表

- NativeTournamentRun、NativeTournamentRules、NativeDungeonCatalog、NativeTournamentSelfTest 和 Program。按 DGN 迷宫格和 MAP 归属查对应赛场，按地图 [tournament enemies] 的人数、敌人种类、权重及显示名读满十五组。分出与玩家首轮相对的最低权重组，保存 16/8/4/2 席的四轮赛程和玩家每轮对手。按各自的 DGN 读取经验、轮次疲劳、两组奖励卡及金币倍率。原端依据 CBattle_Field::ConsistTournament/MakeRoundInfo、MakePacket(386/387)、CParty::MakeTournamentReward、CTournamentDungeonReward。IDA MCP 核对当前 EXE 0x5897E0 和 0x58CDA0 的字段宽度与循环。
- --selftest-tournament-bracket 用黄龙、青龙、黑龙全部三个副本验证 4 轮席位、敌人实例与首领角色，以及每种 DGN 的胜利奖励组。将隔离黄龙地图首行对手权重改大 50，赛程发送的数据同步反映变更。首次发现本地化名称 reader 返回后尚未越过末 token，已纠正并验证。标识 c6817d93dcb54e62bbd05273a5f23a61，Release 0 警告、0 错误。日志 _tmp/tournament-bracket-build.log 和 _tmp/tournament-bracket-test.log。此检查点仅验证赛程和奖表；继续接 CMD16 入场、逐轮击杀、结算及翻牌和重选恢复。正式服务和存档未动。

### 11 月 28 日　武斗大会入场、四轮击杀与翻牌结算

- NativeTournamentStore、ServerHost、NativeTournamentRun/Rules、WorldState、TutorialProgress。CMD16 走独立武斗大会入场，校验地区、等级、难度和门票，入场扣票及疲劳同事务保存。CMD37 后仅接受当前轮的实际敌人 UID。前三轮依本场 DGN 扣取轮次疲劳，第四轮发 NOTI388，参与经验与奖励卡内容写入角色结算凭据。CMD455/456 选择后结算，超时或重选可使用凭据绑定的归档。依据 CBattle_Field::kill_monster、CParty::MakeTournamentReward/TournamentDungeonClear、Dispatcher_TournamentRewardSelectState/Select 及相应计时器。
- --selftest-tournament-wire 由隔离 75 级女鬼剑通过普通城镇门口与 CMD15/16 入黄龙，四个 CMD39 由隔离客户端发送，无 GM 或自动换房。入场消耗 4726 一张，第一到第三轮各扣 2 疲劳，总计 7。第四轮结算经验落库，两组各选一张后核对金币及堆叠物品的实际增量。测试首次用空的加载帧导致超时，改为原生双 DWORD 后通过。标识 428a88721a6c4ea48a77089e7819a727，日志 _tmp/tournament-wire-build.log、_tmp/tournament-wire-test.log。Release 0 警告、0 错误。已覆盖正常单人通关；落败、超时及跨版本重选恢复没有单列实机验收，NPC 战斗难度系数的 16873 个值仍需对照其实际使用方。未部署。

### 11 月 28 日　魔法封印装备首次词条、解封和遗产罐

- NativeRandomOptionGive、NativeItemFactory、NativeItemCatalog、NativeLotteryPot、NativeUnsealOptions、NativeExpertJobCatalog、NativePvfResources 和 ServerHost。按当前七份随机词条设置读入词条类型、数量、分组、同组无放回选择、两项属性值和种子。依据 CRandomOptionItemHandle::give_option、各个独立 MT 流、Dispatcher_UnsealRandomOption 和 CUser::lottery_item。普通装备原型创建单独生成实例；带词条的开罐结果在入库前生成，已存在的未解封实例按自身稀有度、等级、词条等级查金币费用或鉴定卷轴等级。费用、道具消耗与属性写入在同一事务内。
- Program、NativeOptionResetSelfTest 的 --selftest-option-give 使用隔离 PVF 将左轮 2200103 的解封费改为 37，验证余额 36 被拒、充值后同一帧成功、重放拒绝重复解封；用加密 CMD27 从遗产罐再次取得该左轮并读库确认两个实例均有独立生成的词条。标识 2497e0387c2e4a59b52c6b2310a4cf43，日志 _tmp/option-give-build.log 与 _tmp/option-give-test.log，Release 0 警告、0 错误。怪物首次掉落的封印装备、属性变换和拍卖搜索仍有各自入口，卷轴分支尚未独立测试。未部署。

### 11 月 28 日　光环队伍传送

- NativeAvatar、NativePartyTeleport、NativePartyTravel、NativePartyRecruitment、WorldState 和 ServerHost。按装备栏 9 的光环 [aura ability]/[party teleport] 读取冷却秒数。CMD432 核验队长、频道、队员状态及目的地区资格，CMD433 按成员确认、同意或取消。全员通过后同事务移动并保存队长冷却，分别向成员连接发布城镇到达、状态、特效与冷却通知。参考 GameWorld::check_move_area、Dispatcher_PartyTeleport/Confirm、CPartyTelePort::process_teleport、GetAuraAvatarOption。当前 PVF 的光环条目中至少 44 个含组队传送标签。
- --selftest-party-teleport 以不同职业双账号经加密连接验证普通队员发起失败、队长佩戴 42700 发起、拒绝不消耗冷却、再次同意后二人到达同一区域和坐标，只有队长冷却落库，重复发起返回剩余秒数。标识 916342c013e942db8cee1734176c76e7，日志 _tmp/party-teleport-build.log 和 _tmp/party-teleport-test.log。Release 0 警告、0 错误。实机特效、传送中途离队及更多城镇未逐项验收。未部署。

### 11 月 28 日　凯丽仓库定期奖励

- NativeKiriCargo、NativePvfResources、LocalStore、ServerHost。CMD542 以激活的 etc/kiricargo.evt 的价格扣金币，按期限写入账号 event_ingame_history 的 16 号记录，并保存已承诺奖励的 PVF 版本。CMD543 到期后由该账号当前角色领取，入库和清状态在同一事务完成。选角及交易后 NOTI602 发剩余秒数；尚未购买为 0xFFFFFFFF，到期可领为 0。读取缺少版本记录的旧购买时沿用当前有效 PVF。依据 85A 的 Dispatcher_KiriCargoPurchase/GetBonus、KiriCargo::SendInfo 和 Inter_LoadEtc。
- --selftest-kiri-cargo 用两个职业验证首角购买、重购拒绝、另一角色提前领取拒绝，以及会话换版后按原版发 3055、二次领取拒绝。下一笔的价格由 30 改 41，期限由 1 天改 2 天，余额和通知读回符合新配置。标识 9984072fff8f42d2a1b5a1ec4d9d1ddd，日志 _tmp/kiri-cargo-build.log、_tmp/kiri-cargo-test.log。Release 0 警告、0 错误，未部署。宠物、时装等特殊背包奖励及界面尚未送验，原包奖励为 10000890。

- 城镇攻防新增静态证据。当前 etc/villageattacked.etc 定义赫顿玛尔三个区域、西海岸两个区域，每处 50 和 2 两个参数；五个区域的 MAP 均包含 [attacked monster info] 七列，对手、生成点、权重、地下城编号及额外参数由各地图提供。25 个攻防地下城在 dungeon.lst 内。85A VM 的 df_monitor_r 函数 0x80A80F0 设置周二和周六 21:30–22:30，0x80A8656 计算下次窗口，0x80A88C6 注册倒数、开始与结束；只发现 OnEndVillageAttacked 对 OnSchedule 的直接调用。VM 的 OnVillageAttackedGMCommand 0x808C90C 只查找角色，OnGameMonitorGMVillageAttacked 0x808E168 只切日程参数。尚未确认初次触发的实际调用，暂未自动开活动。CMD272 DungeonNPCBuffInfo 的服务器 dispatch_sig 空返，也未增设无依据的增益。

### 11 月 28 日　普通击杀的魔法封印掉落与幸运消耗

- NativeTutorialMonsterDropGenerator、NativeItemFactory、NativeLuckRules、TutorialRun、TutorialProgress、NativePartyDungeon、ServerHost、WorldState、MonsterDropPackets 和 NativeInventoryStore。怪物及物件的随机装备池采用随机词条选择器返回的实际物品；按 85A create_item(type 1) 依次处理原型、增幅、耐久、品质及无增幅时的强化。首次怪物掉落保留未解封状态。封装位和 GUID 带入背包。普通击杀的稀有装备按当次成员幸运点择最高者，按 PVF 等级差扣减后供本次后续抽取使用，最终扣减随击杀奖励一同提交。依据 CItemGenRateTable::chooseItem、CMonsterDrop::_generateRandomItem、CItemList::create_item、CLuckPoint::_GetMaxLuckPointUserIndex/UseLuckPoint 和 AppendMonsterDrop。
- --selftest-sealed-drop 在隔离 PVF 修改普通怪的装备概率与稀有度阈值，实际抽出 2201102，检查 NOTI38 行、可拾取地面 UID、入库存档和未解封状态。队伍例中幸运较高成员从 90000 到 54000，另一成员仍为 20000。标识 e5bdf46076ad4d058599bb2203908e30，日志 _tmp/sealed-drop-build.log 和 _tmp/sealed-drop-test.log。Release 0 警告、0 错误。专项通过真实生成器和库存入口，未以完整双客户端跑图；特殊指定掉落及宠物、时装生成还有独立路径。未部署。

### 11 月 28 日　城镇自动售货机

- NativeVendingMachines、NativePvfResources、ServerHost。CMD215 按 etc/vendingmachine.lst 识别机器，再按所选 .vm 的 [group num]、[material]、[output] 和 [bonus output] 处理。普通奖及重复活动 35 的额外奖按累计权重抽取，核对背包余量与支付槽，发奖和扣款同一事务。应答带剩余支付物、两项奖励以及已入库物品行，指定结果在五秒后广播。依据 Dispatcher_UseVendingMachine、importVendingMachineScript、TimerVendingMachineItemNotify 和 IDA MCP 实读目标 EXE 0x57E350。原包有 3 台机器。
- --selftest-vending 改隔离首台机器奖池为 7 个 3055，检查错误材料、强制写库失败回滚、原帧重试、返回背包行和重放后总共只消费一份材料。标识 eeb47d58393a4259b9198b3540960e1f，日志 _tmp/vending-build.log、_tmp/vending-test.log。Release 0 警告、0 错误。全局效果和专用商城权益尚未作为机台奖品发放，宠物/装扮及额外奖没有单独联调。未部署。
- 另核实日服角色直升券 CMD656 要求两件特定物品 2675816、2675817；当前 85A stackable.lst 都未收录。event/jumpingcharacter.evt 是另一条活动建角规则，不将其中 15 级套到直升券分派。

### 11 月 28 日　决斗场快速加入、主动退房与大厅席位

- NativeManualPvpRooms、NativeMatchingQueue、NativeWorldSessions、NativePvpRoomPackets、LocalStore、ServerHost、NativeManualPvpSelfTest、Program。CMD98 在普通决斗频道按房号查可加入的公开房，跳过已经踢出自己的房主，无合适房间时按原端建图号 1 的公开组队房。CMD52 接入队员主动退出、房主踢人及开关空位。释放席位、房主移交、末人离开的房态同步给大厅，普通匹配房仍使用既有选座逻辑。依据 Dispatcher_QuickJoinRoom、FindQuickJoinablePvPRoom、IsQuickJoinablePVPRoom、OnSetPVPSeatState、is_closeable_seat_state、make_state_info。
- --selftest-quick-pvp 使用三个隔离连接。两位不同职业角色先后快速加入，第三人停在大厅；验证关闭的席位被跳过、非房主移除他人被拒、房主踢人后快速加入不会回到原房、重新开放席位及末人离房发布空房状态。标识 182f04638f5047148e680999d323a693，日志 _tmp/quick-pvp-build.log 与 _tmp/quick-pvp-test.log。Release 0 警告、0 错误。蓝色大富翁房间、特殊决斗频道与观看席仍有独立处理。未部署，正式客户端和存档未动。

- 普通房间设置。NativeManualPvpRooms、NativePvpArenaMaps、NativeMatchingQueue、NativePvpRoomPackets、ServerHost、NativeManualPvpSelfTest、Program 接入 CMD54 和 CMD59，按当前地图属性处理普通/死亡竞赛模式转换。房主调整队伍后 NOTI43 发所有占用席位；换图、移交房主和战斗开始使用同一地图编号。参考 set_pvp_mode、CheckPvPMapMode、DisPatcher_SetPVPMapIndex、DisPatcher_SetPVPTeam、make_seat_info。当前原包的轮换表没有开启死亡竞赛的地图，隔离时只修改一个地图属性以覆盖转换。--selftest-pvp-room-settings 验证非房主改模式被拒、个人/团队布局、换图、房主主动离开后的权限移交以及新进队员收到的开战地图。标识 e32e8c13d46d464bb5149119d7d2b1ca，Release 0 警告 0 错误；日志 _tmp/pvp-room-settings-build.log 和 _tmp/pvp-room-settings-test.log。高级模式战斗积分和观察者规则仍待补齐。

### 11 月 28 日　频道全局效果的预约、生效与到期

- NativeChannelEffects、NativeWorldSessions、NativeVendingMachines、NativeSoloClearPlan、NativePartyDungeon、ServerHost。自动售货机的 [global effect] 奖品读取实际物品 [int data] 三元组，按一万分比和秒数设置效果。材料写库成功后才预约，延迟 5 秒开始，NOTI181 带当前效果、来源角色和绝对截止时间，到期广播删除。原版为本频道游戏进程的内存状态，本地按服务器组和频道隔离。已有或待激活效果时按原端上限重抽机台普通奖。单人及队伍普通通关按结算时该频道有效的类型 2 提供经验加成。依据 CreateGlobalEffectInfo、Dispatcher_UseVendingMachine::_putItemIntoUser、CGlobalEffectManager、CParty 的原生奖励参数。
- --selftest-global-effects 以三名角色、两个频道验证 7451 的隔离效果值 12500、期限 3 秒，同频道收到激活及到期通知，另一频道没有串包；等待期内重抽失败没有消耗第二份材料。标识 7dac1d50d5134a5791e37217cff28090，日志 _tmp/global-effects-build.log、_tmp/global-effects-test.log。Release 0 警告、0 错误，未部署。原包全局效果物品 4 件，本轮尚未单独核验结算经验数值、类型 1/4 掉落及类型 3 强化。

- 全局效果业务读取补充。NativeChannelEffects、NativeLootLuck 所在的单人及组队击杀调用、NativeMonsterDropThresholds 和 NativeTownEconomyStore 读取结算时的生效值。类型 1、4 按原端次序修正怪物标准掉落率，考虑重复活动 7 的基础倍率；类型 3 在称号修正前作用于强化失败阈值。队伍结算对所有成员读取同一次类型 2 数值。依据 ApplyGlobalDropEffect、CMonsterDrop::setDropRatio、CDataManager::SetItemDropRate、CItemUpgrade::_DoProcUpgrade。--selftest-effect-bonuses 以实际洛兰通关数据生成经验计划，原包 7451 使此次应得经验从 323 变 863；类型 1 与 4 同时生效的测试将掉落率从 100 改为 300，同倍率不叠加。类型 3 的隔离强化阈值由 10000 变为 3750，在该边界完成实际装备强化。标识 fd055d99158d41989c13578e914c01df，日志 _tmp/effect-bonuses-build.log 与 _tmp/effect-bonuses-test.log，Release 0 警告、0 错误。通关专项检查了待发经验计划，未以实机角色复打副本。

### 11 月 28 日　黑暗武士组合技能栏

- NativeComboSkills、NativeSkillStore、WorldState、ServerHost 和 Program。按职业 9 的当前 PVF 初始技能表取前六个组合栏。CMD506 保存选定树的六栏内容，并清除会递归调用组合栏的技能。重选由 NOTI445 分别发两棵树，CMD508 将指定树的扩展槽技能返回技能列表。依据 ComboSkill::setComboSkill、SkillSlot::verifyComboSkillTree、pullComboSkillExtensionQuickSlot、CUser::sendComboSkillList。目标 EXE 经 IDA MCP 核对 NOTI445 的 0x58E300 和 CMD508 的 0x556FD0。
- --selftest-combo-skills 通过加密请求验证空栏、双树独立保存、递归项移除、非法树拒绝及重登恢复。从实际已学技能中选取一项，经正常拖动移至槽 198 后重置，核对入库位置和原等级。初次用人工放入的技能被一级角色重登校验移除，已改用原版初始技能。标识 59f4c157dfc64b3f8b59a181cad44312，日志 _tmp/combo-skills-build.log 与 _tmp/combo-skills-test.log。Release 0 警告、0 错误。未部署或实机验收。

### 11 月 28 日　守护者祭坛星星商店与金币重置

- NativeAltarUpgrades、NativeAltarRidable、ServerHost、NativeAltarEntrySelfTest、Program。CMD642 按当前骑乘档中已开放的升级项与 PVF 逐级价格扣星。CMD649 按已重置次数从 [star reset fee gold] 取费用，超过表内次数时取最大键对应价格；清理已购等级、恢复默认槽及通关解锁项、退星、加重置次数和扣金币在同一事务保存。更新骑乘通知和重新入场均包含真实重置次数。依据 Dispatcher_BuyItem、CharacAdvanceAltarManager::buyItem/resetStar、getMaxStarResetGoldFee 和 putRidableInfoToPacket。
- --selftest-altar-upgrades 测试已解锁项从 1 级连购至 3 级共扣 3 星，将隔离 PVF 首次重置费设为 73，核对刚好足够时成功、重置后星数及初始配置、再次没钱时拒绝。标识 a53c0e8df9fa4f728e6976c8991df652，日志 _tmp/altar-upgrades-build.log 与 _tmp/altar-upgrades-test.log。Release 0 警告、0 错误，未部署。

- 祭坛技能与召唤槽。NativeAltarSlots、ServerHost、NativeAltarEntrySelfTest、Program 接通 CMD643/646，按同类槽、已购买项目、PVF 可装备标记、锁定状态和旧物品号校验。设置、清空及交换写回角色骑乘档，应答保留请求的关联编号。--selftest-altar-slots 验证双槽交换、旧快照拒绝、重复安装、清空及重新装入。标识 b5f6e4890dd6417ab77390e9f3062da6，日志 _tmp/altar-slots-build.log 与 _tmp/altar-slots-test.log，Release 0 警告、0 错误。正式角色未修改。

### 11 月 28 日　守护者祭坛成就领取

- NativeAltarSettlement、ServerHost、NativeAltarEntrySelfTest、Program 接入 CMD648。目标 EXE 的 0x7B7297 发出 20 字节结构，成就编号在末尾四字节，响应由 0x5580D0 消费。Windows 移植的 dispatch_sig_7.inc 补全 85A 还原源码漏掉的 req+16 到 res+8 赋值。依据 sendAchievementReward 和 sendMailRewardItem，从当前 PVF 的奖励、邮寄标题和正文生成附件。普通奖励与事件 119 奖励分别成信。发件和领取位共用一个写事务。
- 隔离专项 --selftest-altar-reward 使用两个成就，覆盖未达成、写信失败回滚、失败后重试、重复领取、事件关闭和开启、应答含完整奖品表。把首个普通奖数量改为 17，核实实际邮件数量。Release 0 警告、0 错误。标识 a6bcf84144b044378dd3c7b58ea0745d，日志 _tmp/altar-reward-build.log 与 _tmp/altar-reward-test.log。本批在工作树，未部署，正式存档未动。

### 11 月 28 日　城镇抓取机

- NativeCraneGame、NativeCraneRound、NativePvfResources、ServerHost、NativeVendingSelfTest 和 Program 接通 CMD483/484。客户端 0x7013E3、0x7014D5 提交材料槽，0x737B70 提交奖品序号和物品 ID。参考 Dispatcher_UseCraneStart、Dispatcher_CranePickUp、CraneMinigameManager 与 process_action_send_mail。每次付费绑定当时的 PVF，按 etc/craneminigameitem.etc 的材料数量、奖品表、成功率、发放方式处理。重选及断开释放付费会话。
- 隔离专项 --selftest-crane 将每次费用改为 2、首项改成 6 个 3055。覆盖未启动、错误奖品与消费尝试、正常获奖入包及重复请求。标识 3ef62f4c111f4ba08a76765c90391f7c，日志 _tmp/crane-build.log 和 _tmp/crane-test.log。Release 0 警告、0 错误。背包已满的邮件分支和付费后换版尚未单独验证，特殊时装及宠物奖励的创建仍有独立路径。未部署。

### 11 月 28 日　角色副本次数表与黑龙大会入场

- NativeDungeonEntryCounts、NativeDungeonCatalog、NativePvfResources、WorldState、WorldPackets、NativeTournamentStore、ServerHost、NativeTournamentSelfTest、Program。角色详情按当前 etc/dungeonetc/dungeonincountinfo.etc 的行序下发副本、上限和余量。黑龙大会（122）的次数、门票和疲劳同事务扣取，额度耗尽按原端回 245 及成员座位。使用角色已消费次数计算余量，新请求可读取更新的 PVF 上限。已支持的正常入场模式为 0。依据 BuildActorInOutStateRows、DB_LoadDimension、Inter_LoadDimensionInout、DimensionInoutUpdate、CParty 的入场与开场检查。
- --selftest-entry-counts 将隔离黑龙上限从 9 改为 1，从实际 EnterTournament 验证首次扣除及第二次被拒；从数据库重读角色详情逐行核对 12 条数据，检查角色日切恢复。标识 951c8d7a53e04222b0c62a15a2d319e5，日志 _tmp/entry-counts-build.log 与 _tmp/entry-counts-test.log。Release 0 警告、0 错误，未部署。异界、黄金商队和其他受限玩法仍各有独立的入场与扣次入口。
- 黄金商队的目标 EXE 在 0x64425C、0x64479A、0x5F5D0A 发出装货、开始和领奖请求。当前 PVF 的 GoldenCommerce.info 有六件货物、三个护送本，第三条 [dungeon each condition] 由闭合标签收尾。三个 DGN 的 [map move monster] 与 [rank type] 提供真实车怪，[boss map] 提供终点。golden_commerce.cpp 的移植校验把费用、限时和档数写死，不能将这些校验移到主线。下一项从跨房实体注册、载入和同步接入。

- 护送车实体与跨房载入。NativeEscortCart、NativeDungeonSceneLoader、NativeDungeonCatalog、NativeTutorial、TutorialRun、NativePartyDungeon、ServerHost 从 DGN 的 [map move monster] 取第 0 组有效投影，在本局预留独立 UID。单人和队伍共用载入包生成顺序，NOTI476 在 NOTI30 前发送。--selftest-escort-rooms 覆盖原包三个护送本，各在两个实际房间检查同一个车 UID、阵营、位置和包序；隔离改第一个副本的 X 为 344。标识 1a0ff9d4109b4a31b7a882cc8663f50c，日志 _tmp/escort-rooms-build.log 与 _tmp/escort-rooms-test.log。专项从副本定义进入场景装配，尚未开放正常选图入场。装货、起运、扣次、移动车辆及回报结算为后续工作。

### 11 月 28 日　克隆称号与同频道外观

- NativeTitleBook、WorldState、WorldPackets、NativeWorldSessions、ServerHost、NativeTitleBookSelfTest、Program 接入 CMD562。IDA MCP 实读目标 EXE 的 0x128B360/0x128BF15 与成功 reader 0x128BC70。参考 SetForCurrentCharacter、GetForInventory 和 Inter_CloneTitle。零清除外观，非零要求角色真实持有当前 PVF 确认为称号的物品，检查背包、已装备称号与称号簿。本人详情、同频道广播和支援兵资料按各角色自己的库存输出。
- --selftest-clone-title 有两个隔离账号。核对称号簿中的称号可选，另一账号不能借用，本人及同频道角色收到的完整外观内有同一称号 ID。重登后可清除，失去持有条件后详情隐藏该外观。标识 45d6c64b39b849bd87590c6822314bd3，日志 _tmp/clone-title-build.log 和 _tmp/clone-title-test.log。Release 0 警告、0 错误。未部署。
- 续做顺序沿用用户本次纠偏，先看已验证清单与尚无功能入口的系统。已有专项结果仅在共享代码变动可能引入具体回归时重跑。黄金商队的跨房装配与入场次数已验证，装货事务、发车同步及终点奖励尚未接通。

### 11 月 28 日　黄金商队装货、移动和结算

- NativeGoldenCommerce、NativeEscortRun、NativeSoloDungeon、NativePartyDungeon、TutorialRun、TutorialProgress、NativeSoloClearPlan、WorldState、ServerHost、NativeTournamentSelfTest 与 Program 按生效的 GoldenCommerce.info 读取每条路线可装货物、费用、经验倍率、评级、起运时间和货值。入场扣次数，CMD546 装货以同一事务扣道具与金币，重复选择已选货物恢复界面。CMD547 起运和超时选择使用本局配置。CMD541 由队长控制本局护送车。以有效方向抵达终点、终房完成载入及 CMD548 车况三项汇合后写入奖励邮件、通关经验和领取记录，再下发 NOTI481、34、35。依据 golden_commerce.cpp、monster_move_system.cpp、DB_GoldenCommerce 与目标 EXE 的三个护送请求。
- 活跃 worldmap.lst 的 101 指向 golden_road.wdm，内有 3101（僵尸活动）。原包另有 golden_load.wdm，含 3054。专项只在隔离 PVF 中将 101 的地图内容换为原包配套护送地图。最初测试找不到护送入口，随后请求难度 0 被 DGN 固定难度 1 拒绝，已纠正测试并保留两项正式规则。没有编辑正式 PVF 或城镇通路。
- --selftest-escort-cargo 标识 b4562c67fc044bbaa8fb099794af9fb3，验证从城镇选图、变更运费为 71、扣票扣费、重复选货及发车。--selftest-escort-settlement 标识 11eea24beeeb40c0af80cf390ca6a3d6，经实际协议沿迷宫走至终点，每房复用同一货车。提前上报无效，终房加载前的合法 73% 报告被保留，强制写信失败后重试成功，8765 的隔离货值只发一封 6398 金币邮件，核对评分和奖励包。日志 _tmp/escort-cargo-{build,test}.log 和 _tmp/escort-settlement-{build,test}.log，Release 0 警告、0 错误。单连接隔离实测。多成员最终积分、排名和离线恢复仍有扩展空间。未部署。

### 11 月 28 日　城镇徽章合成

- NativeEmblemCompound、NativeBooster、NativePvfResources、ServerHost、NativeAvatarEmblemSelfTest、Program。CMD256 读两组物品编号和槽位，按两件徽章的品级和插槽色掩码，从 etc/serverparameter.etc 的 [emblem compound info] 取得费用和对应的实际礼包。复用普通礼包奖池抽取，结果、余额和库存变更同事务，满包进入系统邮件。参考 Dispatcher_CompoundEmblem、getAvatarEmblemTypeIdxForCompountEmblem、CStackableItem::getBoosterItem；IDA MCP 核对当前 EXE 0x575610 的应答数量及连续两项整数读取。
- --selftest-emblem-compound 将实际原包配方费用改为 89，调整其礼包奖池为指定徽章 3 件。隔离会话用同一格里的 3 件材料合成，写库故障后原请求可重试，成功只扣 2 件和 89 金币，剩余一件时拒绝再次合成。标识 2298487dc7824134b17b5f2fafddcbc0，日志 _tmp/emblem-compound-build.log、_tmp/emblem-compound-test.log。Release 0 警告、0 错误，未部署。独立的日服合成指令 CMD661 使用其他资源和规则。

### 11 月 28 日　公会每日出勤与经验阶段

- 通过已有 _tmp/extract_vm_selected_files.py，只读抽取 VM /home/neople/guild/df_guild_r 到 _tmp/lorien-20261121/vm-reference/home/neople/guild（2254651 字节，SHA-256 51eae69e23a92df3a429881436d8ee41dad28450094a60b649f08f93f6084069）。IDA 用现有 D:/DNF85A 工作区别名打开同一份文件。0x80974CB、0x8097652 实际引用 0x8131E20 人数表、0x8131E60 的 9×17 公会等级经验表，按原值导出 cfg/guild_attendance.tbl。用户变更该服务端配置文件后，下一次出勤或查询重新读取。原版此表在公会二进制内。游戏 EXE 0x56B550 读取请求类型及七个整数。
- LocalStore、NativeGuildAttendance、NativeGuildInvitations、ServerHost、NativeGuildCommunitySelfTest、Program、csproj。上线、加入和日切记录角色，达到阶段在同一事务内增加公会经验，向本大区的在线公会成员广播 NOTI308，CMD352 返回当前/下一阶段。五个账号，首档 5 人、公会 1 级增加 3 经验，重登保持一次；下一档为 10 人、4 经验。--selftest-guild-attendance 标识 73d72863f04a452dbf6dcceb18a9d361，日志 _tmp/guild-attendance-build.log、_tmp/guild-attendance-test.log；首次运行意外也运行了公会社区旧专项，已合并 CLI 分发，使此参数仅运行出勤专项。未部署。
- 城镇攻防资料。etc/villageattacked.etc 有五个区域；区域地图 [attacked monster info] 按七列导入，四列区域表最后两项实际传入 InsertVillageMonster 的上限与再生秒数。VM Monitor 0x80A80F0 给出两组星期及时间，0x80A8656 选择最近活动，0x80A88C6 安排倒计时；当前 VM 仅找到活动结束回调到 OnSchedule，GM 指令 0x808C90C 仅查询用户。完整开服触发源与攻城场景入口仍待核实。
- 新证据：VM df_guild_r 的 OnIncreaseGuildExp 0x80743E8 使用两档上限，0x81893E4 与 0x81893E8 在镜像中分别为 313498、3478433。与 70 参考端的初始值不同。后续取游戏端的实际发送类型与公会等级阈值后接入 CMD30 经验书事务。

### 11 月 28 日　公会经验书与新公会起始等级

- NativeGuildGrowth、NativeGuild、NativeInventoryStore、NativeGuildCommunitySelfTest、Program。CMD30 的普通公会书读取该 stackable 的 [guild power war point]，会长书按 690000220 从 etc/guild.etc 的 [guild exp book] 取值。下一次升级阈值和经验书总上限都来自 [guild levelup cost]。VM 的 df_guild_r 0x80743E8/0x808D9FE 对来源类型 1 采用第二上限；0x81893A0 的 17 项与原包 PVF 的逐级经验逐一相符，两档上限也与 CGuildServerProxy::SendGuildExpLimit 选择的第 9 与第 17 项相符。保留事务扣书、身份和下一等级资格检查。旧模拟端把经验为零的公会初建为 1 级，允许这些旧档继续积累经验，避免卡死。
- VM 内 guild_info.frm 只读抽取在 _tmp/lorien-20261121/vm-reference/var/lib/mysql/d_guild，SHA-256 54f388d508b4fbc9d4e2c5236e0a1705a175910e28deccd34dbeb73c181aa9e3。33 个字段的 FRM 列定义给出 lev/guild_exp 的默认记录偏移分别为 322、373，原值均 0。DBMW 建会语句不写这两列，GuildLevelUp 专门在升至 1 级时加状态位。因此新建公会显式以 0 级开始；已有公会保存的等级照常读取。上批出勤专项中 1 级的首档奖励为 3；纠正初建等级后，新公会首次五人出勤发 1 经验。
- --selftest-guild-books 的普通书与会长书分别改到 57/3000，校验资格、经验实际增加 3057、过升级线后拒绝继续耗书。标识 165de7cd50ab4ecbb4dc16370fa0d132；出勤、搜索申请与升级是起始等级直接影响的三处，专项各过一次（9dcc2487857f4a5698c958cde20334b2、3167d219b12d4964a799d2a3cebcb062、d6a7e802adbd41fd8e3580152ef1ca38）。日志 _tmp/guild-books-{build,test}.log、_tmp/guild-{attendance,applications,growth}-guild-level-test.log。Release 0 警告、0 错误。未部署。

### 11 月 28 日　普通频道主动重置技能

- NativeCharacterSkillGrants、NativeSkillStore、ServerHost、NativeComboSkillSelfTest、Program。CMD489 按选定技能树恢复职业初始、转职、觉醒和专业技能，从当前 PVF 的各等级 SP 表重新计算点数，清除对应黑暗武士组合。发送 CMD489 后同步 NOTI19。来源为 Dispatcher_SkillInit、SkillSlot::InitSkill/clear_all_skills、CSkillChanger::SkillInitialize，目标 EXE 0x90779C 发送重置请求。
- --selftest-skill-reset 标识 193c14f4c7394bcaae45a4692a32306b，12 个职业、55 级，主副树交替测试，检查未选树、SP/TP 和职业技能；黑暗武士另走普通频道加密请求。日志 _tmp/skill-reset-build.log、_tmp/skill-reset-test.log。原测试的空技能表是无效旧档，已换合法的一项技能。Release 0 警告、0 错误。当前仅普通频道重置通过。公平决斗频道单独存 skill_fair_pvp（get_skill_table_name），不应写入普通 skill。公平频道依赖 etc/pvpskilltree.lst、static basic skill、etc/pvpskillpoint.etc 和 initFairPVPSkillPoint。

- 公平决斗独立技能存档。NativeFairSkillSession/NativeFairSkillStore、NativeFairSkillRules、WorldState、NativeInventoryStore、NativeSkillStore、NativePvfResources、LocalStore、ServerHost 和 NativeComboSkillSelfTest 实现 skill_fair_pvp 对应的独立数据。按实际频道类型选取角色视图，公平技能写入时从同一事务读取普通技能树，防止把公平 SP 和快捷栏覆盖到普通角色。公平初始授予与主动重置分别读取 [skill] 和 [static basic skill]，段位 SP 来自 55 列的点数表及该职业技能原始 SP 成本。工作区活动 PVF 的普通希罗克频道不含环境 14–16，隔离包将 11 频道环境改为 15、段位 11 对应职业 SP 改为 7654。
- --selftest-fair-skill-reset 标识 db64bcb7514b4012a5943312e9e7e7aa。通过实际选角与 CMD489 确认独立表写入 7654 SP，重登降至 9 段正确返回 12，普通技能数据原样保留。日志 _tmp/fair-skill-reset-build.log、_tmp/fair-skill-reset-test.log，Release 0 警告、0 错误。未部署或启动正式客户端。PvP 自动配点、积分升段时的逐级授予仍有各自入口。

### 11 月 28 日　城镇变身和取消

- TownDisguise、NativePvpChannelRules、NativeWorldSessions、WorldPackets、ServerHost、NativeTitleBookSelfTest、Program。IDA MCP 从目标 EXE 的 0xBC7555 和 0xBC772C 分别确认 CMD211 的短、长格式：两者均含 kind/u16 外形，后者另发一次 u32 的本地物品号。CMD212 的 0xA049BE 发送空请求。原端 CUser::make_basic_info(mode 0) 把变身种类和外形放在专业经验之后。状态归本次选角，更新本人、同频道其他角色和后来进入者读取的外观，取消后同步清除。
- --selftest-town-disguise 以两个独立连接验证短格式、长格式、重复请求 18、取消及重复取消 3，直接读取双方角色外观字段。首次夹具暴露按 8 字节限制请求无法兼容该命令的加密块，已沿用正常 PacketReader 的尾部规则。标识 cca20da1a33d4055824bdc1faccb62b6，日志 _tmp/town-disguise-build.log、_tmp/town-disguise-test.log。Release 0 警告、0 错误。角色模型和道具效果仍需要对应客户端画面验收，未部署。

### 11 月 28 日　装备租赁的台服与活动入口区分

- 新增目标 EXE 证据，0x50876A 发 CMD491 租赁类型 3，0x861BAA/0x86539A 发类型 2，0x878A5A 发类型 1。用 VM 的 RTTI 定位 Dispatcher_PcRoomRentItem 虚表 0x870B540，其 process 0x84047F0 调用 0x8404610。该 VM 的类型校验确实只接受 1、2，类型 3 回 8；不能把 70 版日常网吧租赁的成功包当成台服武器领取行为。
- 异界活动类型 2 可独立推进。VM 的 RentalMachineDimension::Rent 0x8086010 检查环境、等级超过 64 和非零转职，0x8085D10 接续 0x8402060 选择分组。正式数据在 event/dimensionactivationevent.evt，含按职业的自选装备及按转职的赠送装备。后续需核对 VM 的选择值来源、绑定物品实例、替换/归还时机。此断点仅静态核实，尚未实现或实机验收。

- 异界活动租赁现已接入 CMD491 类型 2。NativeDimensionRental、NativePvfResources、WorldState、ServerHost、NativeRentalSelfTest、Program 按 event/dimensionactivationevent.evt 的 section、select group、give group 与 grow type 生成自选装备和职业赠装。VM 的 0x8402060 选档，与 85A pc_room::GetSelectionIndex 同序；租借先校验容量，替换只回收同类租借标记的实例，原有装备保留，替换和入库同事务。
- --selftest-dimension-rental 标识 943169110e004ff0a5abad50eb097504，在隔离库启用事件 94，把第一档选择下限调至 0，将武器强化改为 +7。正常频道协议验证活动关闭拒绝、一次下发一武器五件职业赠装、非法选项不动库存、再次选择替换六件旧租借品。日志 _tmp/dimension-rental-build.log 与 _tmp/dimension-rental-test.log，Release 0 警告、0 错误。正式客户端、PVF、存档均未操作。网吧资格供应、台服类型 3、到期及活动结束回收仍有独立生命周期。

### 11 月 28 日　限量商城的在售目录、跨账号库存与结账

- NativeLimitedShop、LocalStore、NativeCeraStore、NativeCeraPackets、ServerHost、NativeLimitedShopSelfTest、Program。VM DBMW 的 0x808171A 对 limited_shop_manager 按大区、起止时间、启用状态和 28 条上限查询，原始库存来自数据库。物品定义、入包和商城奖励沿用生效 PVF。NOTI225 在选角及目录变更时发送上架/更新/下架。CMD252 校验资格及库存，普通商品复用商城扣费、回执和余额流水，在同一事务更新销量。原版 group 10 的非礼包成功由 CMD64 应答，售罄等前置错误由 CMD252 应答。
- --selftest-limited-shop 标识 8736ea796e3240e9a4ace2691fc67153，隔离两个账号，商品四件、库存一单，扣 23 点券与 13 金币。故意阻断库存写入，验证钱包回滚及原帧重试；第二账号购买已售罄商品返回 95。日志 _tmp/limited-shop-build.log、_tmp/limited-shop-test.log，Release 0 警告、0 错误。已验证普通商品，限量时装和礼包的选择项与发货仍待接入，未部署。

### 11 月 28 日　蓝色大富翁组房、入场次数和棋盘

- NativeMarbleBoard、NativeMarbleRooms、NativeWorldSessions、NativePvfResources、LocalStore、ServerHost、NativeMarbleSelfTest、Program。CMD98 类型 2 可以从普通城镇加入活动房间。每间房绑定当前 PVF 的座位、年龄段（角色等级）、次数、骰子、棋盘、格子与副本池；按角色记录当日已开局次数。满员开始、多人座位同步、骰子广播、按职业角色的实际等级选择可用格子副本及退出释放。依据 Dispatcher_QuickJoinRoom、BlueMarble::enterBlueMarble/startBlueMarble/userThrowDice，当前 EXE 的 CMD493 发包调用 0x6B1D8A 等。
- --selftest-marble-room 标识 53d3daf2a39247379d42565c40f3e54d。两名不同职业在普通频道参加，隔离包改为两人、1 级准入、当日一次、骰值固定为 1；验证关闭时错误 8、入场时座位、开始后计数、棋盘和掷骰以及离开后超限拒绝。日志 _tmp/marble-room-build.log、_tmp/marble-room-test.log。Release 0 警告、0 错误。棋盘上的副本实际进图、通关回棋盘和排名/奖励待接。

- 蓝色大富翁的格子副本与终点发奖。当前 EXE 0x6B1DF0 先发 CMD493 动作 2，接着发 CMD15 与带难度的 CMD16。进图检查本房绑定的 PVF 和该成员实际所掷格子的地下城及难度。已接入给奖格、放弃格、进副本、通关确认和回棋盘。末格通关后按胜者及其他席位的实际位置排序，同一事务发放当前 PVF 的排名奖。NativeDungeonMaze 接受起点与首领同格的 1×1 AA 迷宫，仍要求合法坐标与真实起始地图。隔离专项 --selftest-marble-finish 将棋盘缩短为两格，用正常 CMD493/15/16 进入原包 3001 并实际报出首房击杀，确认两角色各得对应奖励，重复提交没有多发，动作 5 返回原棋盘。标识 a39d94e12e5c498ea4b157229bf388e2，日志 _tmp/marble-finish-build.log、_tmp/marble-finish-test.log。未实机验收；44 份活动副本各自的怪物、异常道具与棋盘增益尚未逐图覆盖。

### 11 月 28 日　组队副本成员死亡、代用复活币与全灭回城

- NativePartyDungeon、TutorialRun、ServerHost、NativeRecruitmentSelfTest、Program 接通队伍的 CMD40/41。按队员分别保存生死状态，队友可向目标 UID 使用自己的复活币。复用单人扣币事务和 PVF 难度规则，按入场人数换算队伍成员配额，向双方广播 NOTI32。只有全员阵亡才启动十秒失败计时，复活或胜利撤销失败。依据 CParty::die_user/ReviveUser、usedCoinDungeonCheck、checkLimitUsedCoinCondition 与 dungeon_start 的人数乘数。
- --selftest-party-revival 标识 c54e6376f8dd46e2a8647b677dfcd1a8。不同账号分别充当付款人和目标，零余额拒绝，数据库故障不复活也不扣费，原帧成功重试后付款人余额由 3 到 2，重复帧不多扣。最后全员死亡后推进隔离时钟，两名角色各自收到回城通知。Release 0 警告、0 错误，日志 _tmp/party-revival-build.log、_tmp/party-revival-test.log。未部署。

### 11 月 28 日　任务 NPC 专用地下城的普通选图流程

- NativeDungeonCatalog、NativeSoloDungeon、NativeQuickPartyRules、NativeQuestDungeonSelfTest、Program。读取 [quest npc dungeon] 设置，允许普通地下城通过已有世界地图及 DGN 校验，快速组队只注册普通难度。VM 0x846EB50 的直接使用者是快速组队，完成载入走 0x8519F30 下发 NOTI30。
- --selftest-quest-dungeons 标识 f657b6c61cb54aaf8ab5ff398c1b41f9。三名不同职业角色分别从原包世界图进入 501、520、522，完成起始房载入与前进，核对首领房地图 [NPC] 包含本任务目标，经 CMD33/34 将任务 149、4244、4600 实际提交并读回完成位。夹具预置已接任务及其前置条件，未替换地图或任务脚本。日志 _tmp/quest-dungeons-build.log 和 _tmp/quest-dungeons-test.log。Release 0 警告、0 错误。此为隔离协议验收，未操作正式客户端。

### 11 月 28 日　宠物合成

- NativeCreatureCompound、NativeItemCatalog、NativePvfResources、ServerHost、NativeCreatureCompoundSelfTest、Program。目标 EXE 在 0x1209900 顺次写入合成器槽、第一宠物槽及第二宠物槽。CMD226 按当前 etc/compoundcreaturejpn.etc 的普通/稀有奖池、稀有率与蛋数加成抽取结果。两只宠物的实际实例、所属角色、库存、有效期、锁和装备原型 [Uncompoundable] 都参与校验。耗材、删除原实例及创建新蛋在一笔事务中完成。依据 Dispatcher_CompoundCreature、IsLiveCreatureRecord、compound_creature::SelectResult。
- --selftest-pet-compound 标识 7cf4fa9faff8462e92cefa46f6fd5ba6。隔离调整稀有概率及奖池，用两个已登记宠物 UID 与实际合成器验证写库失败回滚、原帧重试、物品回执、结果回到第一槽、新实例及重放拒绝。日志 _tmp/pet-compound-build.log、_tmp/pet-compound-test.log。Release 0 警告、0 错误。未部署。

### 11 月 28 日　亡者峡谷的塔层、入场费与个人次数显示

- 普通和组队 CMD15 共享 NativeBloodAdmission、NativeDespairTower 与 WorldPackets。按所在世界图是否包含死亡之塔区分，NOTI27 带各队员、每个血之祭坛副本的入场费与自己进入次数、奖池及队长绝望之塔下一层。入场费从 etc/serverparameter.etc 的 [price average]、[admission increase] 和 [lotto cost] 计算；活动 46/45 的实际参数依原优先级覆盖 [jackpot]。参考 CWorldMap::set_world_map、CParty::make_blood_dungeon_info/get_blood_dungeon_admission_fee、GetTowerOfDespairSelectFloor。
- --selftest-tower-picker 标识 42620839ce724212b9dd3d22f7b8f4fd。使用原生塔入口，把隔离 PVF 的抽奖费改为 4567，45 级角色已进一次，选图显示 17367、次数 1、奖池 9400、下一层 5。日志 _tmp/tower-picker-build.log 与 _tmp/tower-picker-test.log，Release 0 警告、0 错误。血之祭坛、极限祭坛的实际开场、轮次和结算仍待处理。

### 11 月 28 日　普通单人地下城与深渊地图共用的入场判断

- 对生效 PVF 的 dungeon.lst 及 DGN 分组，24 份定义在普通入口仅多出 [hell dungeon]、[hit count]、[seal door appear rate]、[seal door map index]、[seal door pos] 这组标签。85A 的 CBattle_Field::SelectDungeon（0x82FF486）明确单人普通模式不会开启随机深渊，get_candidator_map 只在启用深渊时选择封印门地图。NativeSoloDungeon、TutorialProgress 和 NativeQuickParty 区分单人普通入场和多人匹配，地图和等级继续从本局 PVF 读取。主动深渊入场和多人随机深渊仍待接入。
- Program 与 NativeOrdinaryHellMapSelfTest 增加 --selftest-normal-hell-maps。从城镇世界图经 CMD15、16、37，以两名不同职业实际载入原包 Underfoot（36，首房 6601）与 IcePalace（44，首房 9100）。标识 43a8b00df94f4e429ce3c94be8717789。Release 构建零警告零错误，日志 _tmp/normal-hell-maps-build.log、_tmp/normal-hell-maps-test.log。此次覆盖选图和首房加载，未做逐图通关或部署。正式客户端及存档未操作。
- 两座祭坛的续做入口已定位。11006、11007 的 DGN 各有 [blood dungeon] 和 [blood max round]。cparty_dungeon_admission.cpp 的 check_dungeon_start 分别检查费用、等级、次数和限时。cparty_after_dungeon_start_runtime.cpp 的 do_after_dungeon_start 分别更新血之祭坛消费/抽奖点和极限祭坛次数。CBattle_Field::add_blood_monster（0x8304804）从每个地图载入刷怪和阶段数据，Dispatcher_BloodRoundUiPrepareFinish（0x8222270，CMD258）在首次访问房间启动计时，BloodSpawnTimerManager（0x8304DD2）安排轮次，cparty_blood_clear_reward_runtime.cpp 负责结算。这些业务尚未接入，原先的选图自测无需重复。

### 11 月 28 日　公会成员登录和主动刷新资料

- LocalStore、NativeGuildRoster、ServerHost、NativeGuildCommunitySelfTest、Program。选角入城及 CMD336 使用同一公会资料读取，NOTI70 按请求角色身份和同一数据库快照返回会名、会长、等级、人数、经验、技能、资金和公告。公会积分与资金分开，名单也读同一份积分。公会技能购买和阵营变更另有独立业务，本批支持读取对应记录。
- IDA MCP 目标 EXE reader 0x5ADB10 与 85A Inter_MonitorNoticeGuildInfo 的读取顺序一致，按原始等级加一显示，首次接收后请求 CMD352。VM df_guild_r 的 OnRefreshGuildInfo（0x80886DA）调用 SendGuildInfoToMemberOnly。隔离测试 --selftest-guild-info 核对会长在线刷新、另一名普通成员登录、技能号及身份过滤、资金、公告、会长名称。标识 dd0a25facc084e7ba31e45f00c9a86dd，Release 零警告零错误，日志 _tmp/guild-info-build.log 和 _tmp/guild-info-test.log。未部署。
- 公会基地另有新证据。目标 EXE 0x9A8E1A、0x9A907A 分别发送 CMD247 和 CMD248，存物带来源空间、格、物品号、数量、目标格，取物带仓库格、物品号、数量和目标空间。VM 公会进程 CGuild::CreateGuildAgit（0x8091C16）扣公会资金和战争点再通知数据库。当前对主程序常用发包函数 0x13C78B0 的直接调用检查没有找到 CMD227/228/229/231 的常量调用，基地建设的对应 UI 或其它调用方式待定位。未开放仓库或预置基地。

- 行动点 CMD621/622 的原版行为现已定案。用 VM df_game_r 的 RTTI 0x86659E0、0x8665A20 找到实际分派。0x8060060 校验选角状态并读取 11 字节，0x80600F0 校验后读取 5 字节；成功分支均直接返回 0，无网络应答、积分或邮件写入。对应 Windows 移植 CUserProc/ClearActionAndSendtoUser.inc、GetTodayRewardAndSendPostal.inc 为原版空函数，吻合 85A 源码。当前 PVF 的 etc/actionpointsystem.etc 只有 UI 和 Properties 引用，另存中国区表。既有商城打开上报无须补发奖励。此项为静态排除，无源码或存档改动。

### 11 月 28 日　战场分房与城镇入场列表

- NativeWarRoomSchedule、NativePvfResources、ServerHost、NativeWarRoomSelfTest、Program。每个 PVF 版本从 etc/wararea.etc 读取时段、各时段房数和等级组地下城，结合 etc/channel_info.etc 的十列频道比例确定高峰房间编号和当前可见状态。选角入城时下发压缩 NOTI87。原包全部频道比例为零。EXE reader 0x583870 逐项读取编号、类型、等级组、组内编号、状态、地下城以及六个席位。对应 WarRoomAlloc、WarRoomCountAdjustByChannelInfo、WarRoom::Prepare、MakeRoomInfo、CGameManager::SendWarRoomList。
- --selftest-war-rooms 标识 42fa176ed65846c1a513285ba640f8d3。隔离更改希罗克 11 频道等级组 2 的比例为 0.5，将首时段房数调为 2；从登录线路解出三间房，其中一间开放，凌晨零点按前日晚间段开放三间。Release 零警告零错误，日志 _tmp/war-rooms-build.log、_tmp/war-rooms-test.log。未部署。入座、三人开赛和扫尾各有独立入口：war_room_peer_join_runtime.cpp 的 IsJoinable/Join/Start、war_room_seat_state_runtime.cpp 的 HandleSetSeatState。该列表专项不验证战斗。
- 时装分解 CMD202 的运行版证据已留存：VM 0x83904A0 的资格、时效、物品锁、角色及分解通知，与 85A 的 Dispatcher_DisJointAvatar 对应。0x83902C0 的职业表遍历 12 个职业，部位表访问使用品级乘 10；生效 etc/disjoint.etc 的部位表有 33 个整数。应核对 VM 导入循环和三个品级的实际映射后再接发放，避免把十列与十一列布局混用。

- 战场 CMD90、91 已接入 NativeWarRooms、NativeWarRoomSchedule、NativeWorldSessions、NativeMarbleRooms、ServerHost。正常城镇依实际房号、开放时段、角色等级、疲劳、金币及佣兵状态检查入座。席位共用同一房间绑定的 PVF，交换成员详情和网络资料，第三位玩家入座触发开始通知，退出或断开释放席位，后进城的玩家取得当前成员状态。VM 的 0x8464550、0x8477090 和 0x8477210 对应 EnterWarRoom、IsJoinable 和 Join。
- --selftest-war-seats 标识 6f6de2bcf6c047599ef500249f3fc606。三名不同职业角色使用三条连接实际入座，已验证关闭房间拒绝、第三人开始通知、席位状态和离开广播。Release 零警告零错误，日志 _tmp/war-seats-build.log 和 _tmp/war-seats-test.log。未部署。开赛通知之后的准备计时、战斗地图、刷怪、积分和结算仍需实现。后续战斗数据来自每份 DGN 的 [warroom map index] 等战场专用段。

- 两座祭坛的地图阶段已接入 NativeMapCatalog、NativeBloodWaves、NativeDungeonMetadataSelfTest 和 Program。读取 [blood monster]/[ultimate monster] 的十列怪物配置及各自的 [phase time]，检查怪物引用、出生数量、间隔、时序及极限祭坛难度分组。数据随地图所在的 PVF 快照加载。依据 ImportMapScript、add_blood_monster、get_blood_spawn_cnt_of_phase 和原生两类 MAP。目标 EXE 0x5957A0、0x58C7A0、0x580B40 分别消费 NOTI212 地下城信息、NOTI211 房间和 NOTI210 刷怪。
- --selftest-blood-waves 标识 dbae554e335d460bbef926ac6d3f27d7。读取地图 16350 的 106 条阶段和 17030 的 20 条难度阶段。在隔离包修改极限祭坛首档怪物数，原包读取 1，隔离包读取 3。Release 零警告零错误，日志 _tmp/blood-waves-build.log 和 _tmp/blood-waves-test.log。此批验证资源装载，正常入场与通关仍待接通。

- 单人祭坛的正常选图与首房加载已接入 NativeBloodAdmission、NativeBloodRun、WorldState、ServerHost 和 NativeOrdinaryHellMapSelfTest。CMD16 校验地图、难度、等级、费用和次数；按角色及 PVF 准备首房后发 NOTI212、211。首次 CMD37 重新核对再扣费、记次和保存血之祭坛周积分，同一连接重复载入不会重扣。血之祭坛只收本次应付费用，两座祭坛均免普通副本疲劳。极限祭坛读取 [dungeon inout time]，当前原包此表为空，势力战事件 30 另行检查。城镇攻防活动、队伍祭坛仍待接入。
- --selftest-blood-entry 标识 3bfe950f0be24f4fbd44e9c718f27985。不同职业分别从正常世界图选中 11006 和 11007 并进入真实地图，载入前零消耗，首次载入分别扣 18000 和 0 金币，两角色各记一次，重发不增次，疲劳不变。Release 零警告零错误，日志 _tmp/blood-entry-build.log 和 _tmp/blood-entry-test.log，未部署。

- NativeBloodRun、NativeBloodWaves、NativeDungeonCatalog、ServerHost 接入 CMD258、255、314。刷怪定时器按 MAP 阶段分组启动，使用当前行的怪物、位置、倍率、数量与间隔，击杀只移除已刷出的 UID。极限祭坛按本局 DGN 的 [blood max round] 识别终轮，普通选难度时限十秒，按实际所选分组进入下一轮。依据 BloodPhaseSpawn、BloodPhaseSpawnTimerResgister、kill_blood_monster、TimerUltimateNextRoundStart 和目标客户端 NOTI210 reader。
- --selftest-blood-battle 标识 8f86e0f3b9c0469c98f9a70c0a5dfe3c。原包两座祭坛通过城镇入口进入，协议验证首组怪物身份及坐标、重复准备请求、上报实际 UID。极限祭坛击杀首轮后收到十秒选择，选择困难并验证下一轮怪物来自对应 B 组。Release 零警告零错误，日志 _tmp/blood-battle-build.log 和 _tmp/blood-battle-test.log。血之祭坛换房、组队、上报最终结算和奖励入库未覆盖。

### 11 月 28 日　城镇任务的自定义动作与分解动作

- 对活动 PVF 的 3429 条任务按 [type]、[reward type] 归组，48 条 [custom quest]、4 条 [disjoint item]。85A 的 UserQuest::check_quest_type_condition 接受这两类客户端进度上报，Quest::get_init_trigger 初值为 1，EXE 0x57C580 的提交回执只给类型 0/25 读取额外的交物段。NativeQuestStore 和 QuestPackets 接入两类进度与领奖，沿用已接任务、版本条件、完成位、资格与奖励事务。CMD454 的真实处理器是限 GM 的 Debug_Clear_Quest，与普通任务上报分别处理。
- NativeQuestDungeonSelfTest、Program 的 --selftest-town-quest-actions 从不同职业角色实际接取 211、4723，发送任务动作、提交、检查回执类型 19/16 和数据库完成位，重复提交无二次金币。标识 eaeb8ec8ee1e44ceaa3c0199b44dc975，Release 零警告零错误，日志 _tmp/town-quest-actions-build.log、_tmp/town-quest-actions-test.log。未部署。本批覆盖两个实际任务的协议流程。

### 11 月 28 日　限量商城时装与满栏邮件

- NativeCeraStore、NativeLimitedShopSelfTest、Program。在已开售的限量记录中识别时装，DB 的限量售价、数量和档位与当前 PVF 的时长和插槽共同决定交易结果。档位 255 按原端查首个额外插槽档。逐件创建独立时装实例，空位用完后余件进入本人邮件。库存、点券、实例、邮件和购买流水仍在同一事务内，失败可重试。依据 Dispatcher_BuyCeraShopLimitItem、_CheckBuyingCondition、ProcessBuyRequestEx 的 group 10 及 _processAdditionalItem。
- --selftest-limited-avatar 标识 fb86a61787f24939ac3ecee58d78169b。将原包时装的第三档改为两天、限量价设 27、每单两件，角色时装栏只剩一格。强制销量更新失败后检查实例和邮件回滚，重发后两件分别入栏和入信、到期一致、实例号不同，点券扣一次。Release 零警告零错误，日志 _tmp/limited-avatar-build.log、_tmp/limited-avatar-test.log。未部署。此次覆盖独立时装商品，带多项选择的礼包另有发货规则。

- NativeCeraPackage、NativeCeraStore、NativeLimitedShopSelfTest、Program 接入本人购买礼包时的 [package data]、[package data selection] 及子时装属性选择。固定组件与已选组件在原购买事务内依次发放，生成第 7 组结果明细；当前支持时装、普通堆叠/装备和直接发放的原生类型 16/34 礼盒。需独立处理的契约、宠物、特殊业务道具和嵌套礼包会阻止该单扣款。参考 respond_special_item_package、_processAdditionalItem、CEquipItem::getAvatarPeriod/getAvatarSocket 和 85A 购买回执。
- --selftest-cera-package 标识 912a4365967340969b87a4cbf638b7c5，在生效 newcashshop 的隔离上架项中装入原包两件时装礼包，把固定材料改成 5 个、增加二选一。验证越界选项不扣费、选第二项得 7 个、两件时装独立入栏，重放回执逐项一致。首次夹具曾引用旧 etc/cerashop.etc 的上架编号，改用活动目录的真实条目后通过，未更改生产目录选择。Release 零警告零错误，日志 _tmp/cera-package-build.log、_tmp/cera-package-test.log。未部署。

- 当前正式 PVF 的商城商品 100498 使用 [usable cera package]。NativeCeraStore、NativeCeraPackage、ServerHost、NativeLimitedShopSelfTest、Program 接入买后入包、城镇 CMD516 打开，以及按生效组件表分发道具和复活币。参考 Dispatcher_CeraPackageOpen::read/process、respond_special_item_package 与 _processAdditionalItem。角色确实持有的包、锁、物品类型、时装选项、组件、邮件、消耗和持久化同事务处理。
- --selftest-open-cera-package 标识 a8fa56867d114b8fafc40cabf45cc8a5。直接使用原包上架信息和组件表，通过 CMD64 以 500000 金币购买 SAO 包 10088922，再以 CMD516 打开。写入失败后原帧重试，只消耗一包，核对 20 个付费复活币、25 把钥匙及自选盒已到账。重复请求无二次奖励。Release 零警告零错误，日志 _tmp/open-cera-package-build.log 与 _tmp/open-cera-package-test.log。此次使用隔离角色库，正式存档和客户端未操作。

- SAO 套餐内的光环自选盒已沿同一实物继续接通。NativeBoosterSelection、NativeBooster、ServerHost 依类型 34 的分类、选择数量、候选物品和时装选项解析 CMD160。根据 85A Dispatcher_UseBoosterItem 与 _processBoosterSelectWithAvatarOptions，只从玩家选择的档位发放，保留职业和冷却校验，事务内发放时装或普通奖励。带随机强化装备、宠物及特殊业务奖励的分支仍有独立发放入口。
- --selftest-selection-booster 标识 2e6df3348add49f7a6fd65f5fc5c4502，从正式 PVF 的 100498 购买、开包取得真实 10088940，自选时先传另一分类的物品，被拒且保留盒子，随后选择原表的 2785023，收到 CMD160 发货回执并读到独立时装实例。Release 零警告零错误，日志 _tmp/selection-booster-build.log 与 _tmp/selection-booster-test.log。未部署。

- 拍卖历史 CMD190 的 85A 游戏进程在代理在线时转发角色、账号；Windows 参考拍卖进程 HandlerFor_GA_::onAUCTION_MY_AUCTION_HISTORY_GA 在金币服务收到请求后直接返回，无查询和客户端包。当前目标 EXE 已导出的应答注册表没有 190；现有本地成交、出价、退拍、流拍表由交易写入。已纠正 ServerHost 对静默原因的旧注释，未增加无依据的历史页面回包。

- 血之祭坛 CMD45 换房。NativeBloodRun、NativeMapCatalog、ServerHost 依绑定的 DGN 和 MAP 入口方向选择中房和首领房，接续本局轮数，第一次加载以后不再扣费或扣次。重访复用种子并发送 NOTI211 的已访问短格式，已清房间不再刷怪。依据 CParty::move_map、CBattle_Field::MakePacket(211) 及 get_candidator_map。--selftest-blood-route 标识 5db3d28c2cc6483fba675c8ebc9a76b6，隔离时钟在 16348、16353、16354 走完 15 轮、拒绝未清房间移动、回到已清中房。Release 零警告零错误，日志 _tmp/blood-route-build.log 和 _tmp/blood-route-test.log。本项直接验证服务端副本实例，尚未覆盖客户端画面和正式通关入账。

- 单人祭坛胜利结算。NativeBloodSettlement、NativeBloodRun、DeathTowerReward、NativeDungeonCatalog、NativePvfResources、WorldState、ServerHost 增加成绩、十格奖励、PVF 经验/金币权重及延迟通知，通关先持久化随机结果和资源版本，后续入账或重登恢复使用同一凭据。VM 0x8157140、0x816E864–0x816E878 和 0x85112E0 确认战斗类型来自 CDungeon+0x89F，额外奖励条件单独读 +0x89E（由 [powerwar dungeon] 投影）；不按玩法名称强发终极道具。血图最后一波的 -1 间隔由实际地图类型决定。参考 generateBloodRewardItem、generateBloodRewardExp、setBloodBestRecord 和 onBloodRewardTimer。计时结算期间禁换房。
- --selftest-blood-settlement 标识 873832f85de14bbdba274af6a61212c7，原包三房十五轮、十格随机结果、第一次个人最佳成绩、经验和独立 LocalStore 重开后一次入账；重复取凭据无二次发放。Release 零警告零错误，日志 _tmp/blood-settlement-build.log、_tmp/blood-settlement-test.log。本专项直接驱动副本、存储和协议编码；最终结算画面、组队和死亡后的部分奖励仍待验收。未部署。

- 决斗等级和部分决斗日常任务。VM 0x85B7480 → 0x85B7260 → 0x85B7050，类型 5 读取角色实际决斗字段 +20；类型 24 经子类 1/2/3/6 判定。NativeQuestCatalog、NativeQuestStore 和 QuestPackets 接入相应进度和提交回执。--selftest-pvp-quest-actions 以 349 和 6694 走完整接取、触发和提交。349 在隔离角色段位不足时拒绝，达到 PVF 要求后成功，重放无二次奖励。标识 489e12c4d21049ecb40a5b3b3f1011f1，Release 零警告零错误，日志 _tmp/pvp-quest-actions-build.log、_tmp/pvp-quest-actions-test.log。训练场 [combo success] 的三个原包任务均为子类 -1，当前 VM 通用触发函数对该值返回 0，需要查训练场专用完成入口。

- 战场开战计时与分阶段刷怪。NativeWarField、NativeWarRoomSchedule、NativeWarRooms、ServerHost 和 NativeWarRoomSelfTest。三人入座后按 [ready count] 锁房，原端 11 秒准备结束后按 [door fee] 中等级组扣费，并按 DGN 的 [fatigue] 扣疲劳。各批敌人读取 DGN 的生成预算、分类比例、分组怪物列表、消耗和间隔，从 MOB 的 [spawn prob] 和 MAP 的 [monster spawn pos] 选取怪物及其位置，房内成员共用怪物实例及 NOTI91。定时结束按配置推进波次，开战写库失败可重试。依据 WarRoom::OnLeaveState/OnEnterState、WarField::ConsistMap、TimerWarRoomWaitCount 和 TimerWarRoomReadyLockCount。轻量服务器组按原版跳过分房。
- --selftest-war-battle 标识 2d8cd20eab3f40ff8b7d31dfa9316435。在隔离频道分房配置下，三名职业分别就座，推进时钟，检查首批同一份怪物、费用和 4 点疲劳。Release 零警告零错误，日志 _tmp/war-battle-build.log 和 _tmp/war-battle-test.log。未部署。伤害计分、击杀缩短波次及阶段奖励未接入。

- 战场伤害积分。NativeWarRoomSchedule、NativeWarField、NativeWarRooms、NativeItemCatalog 和 ServerHost 接通 CMD374 与 NOTI337。战场实例记录各怪物真实剩余血量，按 [wp per monster hp] 各列累计穿过的血量档位，按目标队员装备 [war room point bonus] 的加值/百分比计分，再广播。三连接专项 --selftest-war-points（93d594dc09ac4067bdded69f7a4d3ac3）验证跨席位上报、一次跨两档、同档重报与反向报血不加分。Release 零警告零错误，日志 _tmp/war-points-build.log 和 _tmp/war-points-test.log。此项未部署，击杀及最终发奖另行处理。

- 公会资料的写入入口。NativeGuildCommunity、NativeGuildRoster、NativeGuildInvitations、LocalStore、ServerHost。CMD154 会长或副会长可以持久化公告并向在线公会成员发送 NOTI141，之后选角或刷新公会信息读取同一份文本。CMD224 成员填写本人备注，写入后 NOTI197 按姓名、备注两段回给写入人，成员名册也读取该记录，退会随成员关系清理。依据 85A 两个 dispatcher、移植公会进程 OnNotifyMessageToGuild、WriteGuildMemberMemo 与 NotifyMemoToGuildMember，IDA MCP 对照目标 EXE 0x5AB260、0x5AB600。
- --selftest-guild-messages 标识 9bf2818a2af14ed181efe1436f3d6411。两条隔离连接验证普通成员无权发公告、会长广播送达成员、本人备注通知及名单和公会资料回读。Release 零警告零错误，日志 _tmp/guild-messages-build.log 与 _tmp/guild-messages-test.log。未部署。

- 战场七波胜利与结算。NativeWarField、NativeWarRooms、NativeWarRoomSchedule、NativeTutorialMonsterDropGenerator、ServerHost、NativeWarRoomSelfTest。战场 CMD39 处理本波真实 UID，关联击杀者、战场世界掉落表、地面掉落、全员击杀经验和波次进度；CMD42 拾取按前十秒归属和实际入库结果处理。完成最终波按 DGN 怪物经验、人数倍率、终结点倍率计算各人奖励并下发 NOTI92，NOTI96 发送实际名次。隔离 --selftest-war-finish 三条连接用真实击杀请求走完 7 波，核对各人的经验入库和积分排名。标识 185181f5e85d4ceaa18253c25baccd87，Release 零警告零错误，日志 _tmp/war-finish-build.log 和 _tmp/war-finish-test.log。原版频道分房比例为零，未部署。特殊装备与会员经验加成、玩家死亡/复活及拾取提示仍有未覆盖分支。

- 时装分解 CMD202。VM 0x827ADD0 的 [avatar disjoint for parts info] 导入循环每档恰读取 10 项，共 3 档；随后多读一次标记，与其 0x83902C0 的部位索引一致。NativeAvatarDisassembly、NativePvfResources、ServerHost、NativeAvatarEmblemSelfTest、Program 依当前 PVF 读取各职业、套装品级、孔色及部位奖池，沿用礼包抽取。永久时装、分解许可、交易约束、实例归属、空徽章格和物品锁共同校验。--selftest-disjoint-avatar 将原包皮肤的部位奖池指向另一徽章池，改为每次 4 个，故意让删除实例失败后重发，确认时装只消耗一次并取得 4 个徽章。标识 67af6252a60c4d9eabc15a10f2f822bb，Release 零警告零错误，日志 _tmp/disjoint-avatar-build.log 和 _tmp/disjoint-avatar-test.log。未部署。

- 异界入场与次数。NativeDungeonEntryCounts、NativeDungeonCatalog、NativeSoloDungeon、NativeDungeonSceneLoader、TutorialProgress、NativePartyDungeon、NativeQuickParty 和 ServerHost。当前版本按 dungeonincountinfo.etc 的 [impossible] 列表顺序、次数表和各 DGN 世界地图图标帧确定次数归属，替换原先固定的 62–67 判断。CheckEnterDimensionDungeon 依人数、等级、个人剩余次数返回 171/172/173。setStandardDimensionLevel 用队员平均等级；怪物和 APC 使用本局等级。首房载入按成员在事务内扣次，已有门票的扣除也统一从首房事务执行，明细反映剩余次数。
- --selftest-otherverse 标识 77975d237cbe4c12b6ba9f2653a525b8。隔离把哥布林王国上限改为一次，两个角色人数不足，三名不同职业以各自不同等级入场，核对实际地图数据和怪物等级，三人各扣一次，重入正确提示耗尽席位。Release 零警告零错误，日志 _tmp/otherverse-build.log 与 _tmp/otherverse-test.log。此批直接验证入场事务和场景装配，六图各自机制及抗魔数值仍待审查。未部署。

- 组队怪物生成。NativeDungeonSceneLoader、NativeSoloDungeon 和 NativeTutorial 现在保留 MAP 源行的 [fixed]/[half]/[ratio]，先按原行应用阵营和 AI，再依入场人数生成独立 UID，复制实例保留原行序号。依据 CBattle_Field::add_monsters_current_map，half 在三至四人时生成两只，ratio 等于入场人数。--selftest-party-spawns 在隔离包的洛兰真实入口地图 s2 上放入三种规则，逐一验证一至四人 START_MAP。标识 1548c71e31594a928cdf07e072060f1a，Release 零警告零错误，日志 _tmp/party-spawns-build.log、_tmp/party-spawns-test.log。最初使用 s0 因该迷宫入口方向不匹配，已改用真实入口 s2。未部署。

- 深渊资格显示。WorldPackets 的 NOTI27 读取实际世界图的 [hell quest]，按 CParty::CheckClearQuestHellParty 下发缺少前置任务的真实座号。NativePartyDungeon 在队长打开选图时读取队员最新存档。--selftest-hell-picker 在隔离世界图更改一个前置任务，用 0、3 两个非连续座号核对原版与改版分别报告 3、0。标识 a4c8a23a7e4b4739967fa3de0f8863c9，Release 零警告零错误，日志 _tmp/hell-picker-build.log 与 _tmp/hell-picker-test.log。未部署。主动深渊的入场材料、封印门专属地图和怪物组合仍是后续入口。

- 单人主动深渊。NativeHellParty、NativeDungeonCatalog、NativeDungeonSceneLoader、NativeSoloDungeon、NativeTutorial、TutorialProgress、TutorialRun、WorldPackets 和 ServerHost 接通普通角色 CMD16 模式 1。按生效世界图的任务、免费通行券和入场材料校验，扣票和入场同事务，难度、封印坐标、封印房专用地图及出怪组合取自绑定的 PVF。依据 CheckDestroyConditionSealDoor/UseSealDoorItems、CBattle_Field::SelectDungeon、get_candidator_map 和 add_hell_party_monster。首轮发现地图 [／hellparty] 结束符是动作字符串，已按数值三元组直到结束字符串读取。
- --selftest-active-hell 标识 b176cb3adc184847b116aa142847c28f。真实 CMD16 从城镇进入 36 的主动深渊，核对扣券、NOTI28 的封印坐标 (3,2) 与 NOTI29 难度；单独检查这一原包地图 60020 的深渊怪组被装配。Release 零警告零错误，日志 _tmp/active-hell-build.log 与 _tmp/active-hell-test.log。实践范围为隔离协议和场景装配，尚未从客户端打到封印房。组队深渊、击杀后专属掉落和随机深渊积累另行推进，未部署。

- 组队主动深渊接入 NativePartyDungeon、ServerHost 及 TutorialProgress。所有成员按同一 PVF 分别核对任务、通行券或所需邀请材料，扣取、房间准备及入场疲劳在一笔事务内处理。CMD16 错误 27 带全部缺票席位。--selftest-party-hell 使用 0、2、3 三个席位，缺票返回 2、3，已有票的队长余额保持；补齐两种材料后共同进图并分别扣取。隔离标识 7f92f5b36cab416dba912e9ff3d53d5d，Release 零警告零错误，日志 _tmp/party-hell-build.log、_tmp/party-hell-test.log，未部署。

- 随机深渊队伍积累。NativePartyRecruitment 保存队伍 gauge，NativeHellParty 从 etc/hellparty.etc 读取上限、初始值、低值、扣减率、门槛、等级差/难度/人数倍率、随机和基础难度权重。选图时以实际清档前置按队员席位排序报告，且加载最新角色库；进主动深渊后按 PVF 扣减，普通副本通关后累计，随角色保留的队伍离队或关闭即重置。两名以上成员只有通过门槛、世界图与 DGN 均允许、队内最高疲劳与副本基准等级之差、队员疲劳差均符合 85A 服务端条件 时才掷随机深渊，使用对应封印门图、怪群和难度，不混用主动门票。依据 CParty::cal_hellparty_value/sub_hellparty_value、CheckClearQuestHellParty、CBattle_Field::check_random_appear_hell_dungeon、GetHellPartyDifficulty。普通队伍回归 --selftest-party-dungeon 修改累加率为 20，走三个实际房间后两成员和后续选图均收到 28%。标识 bae2b714d76b4f8e8e0c8c552fc9b90b。Release 零警告零错误，日志 _tmp/party-dungeon-build.log、_tmp/party-dungeon-test.log。轻小型迷宫不触发随机门。本批未部署。

### 11 月 28 日暂停检查点

用户要求完成组队随机深渊值后暂停。目标工具已返回 paused。最终 Release 构建为 0 警告、0 错误。收尾专项使用隔离 PVF 和角色库，未启动正式客户端或部署运行目录。先前一次双人测试走向相邻但不连通的房间并超时，测试现按迷宫双方入口掩码寻路；修正后通过。28% 是隔离配置结果。随机遇敌本身、快速组队的附加难度权重及深渊专属掉落仍需专项或实机核验。

本地提交范围为上次提交 36b4da6 以来工作区的累计主线改动。包括 Native85Server 的数据读取、协议、运行时、配置与隔离回归，以及启动脚本、资源检查工具和进度记录。已验证的代表性流程包括血之祭坛三房十五轮和结算、三人战场七波、异界组队入场、商城下单开包与光环自选、公会资料和任务提交。各批条目列有实际覆盖范围、日志位置和待办。恢复工作先查看此处及 git log，再按用户新指令选择模块。

### 11 月 28 日　实机反馈后的副本商人出售和击杀经验核验

- 正式运行进程从 11 月 25 日起一直使用旧 DLL（SHA-256 前缀 7EB4B884）。此次实机日志在两次翻牌结束后收到共四次 CMD22，均回复两字节错误。回城后售出两件物品，分别入账 28 和 97 金币。普通怪物死亡时旧端没有下发 NOTI37。服务端和指定客户端的生效 PVF 摘要一致。
- ServerHost.cs、NativePartyDungeon.cs。修正普通地下城通关后仍被出售入口一律拒绝的问题，组队按当前成员和本次副本判断。复用库存、锁定、价格、金币上限和回购事务。参考 DisPatcher_SellItem 的副本状态，以及 Store::user_sell_item 与 GetSellItemPrice 的交易和价格处理。
- NativeNetworkDungeonReturnSelfTest.cs 在原包洛兰的加密连接逐怪核对经验和写库，首只怪在通关前从 1000 到 1018，复用 11 月 26 日已有的经验实现。翻牌后售出一件物品，背包扣除，金币从 1438 到 1598，重放不会再次入账。也验证开场无法使用结算商人。本专项实际走了单人路线。首次测试用整段比较错误回执，把加密填充一并计入，改为读取两字节有效字段后通过。
- Release 构建命令为 dotnet build src/Native85Server/Native85Server.csproj -c Release，零警告零错误。协议回归使用 --selftest-wire runtime85/Data/Pvf/Script.pvf，日志在 _tmp/dungeon-merchant-build-2.log 和 _tmp/dungeon-merchant-wire-2.log。用户已结束旧版人工测试。_tmp/pre-dungeon-merchant-20261128-202310 中的 SQLite 备份已通过完整性检查，含一个账号、两个角色，另有旧产物、日志和会话记录。
- 完整 --selftest-wire 退出 0，隔离工作区 83a3e22a03414aeda86998e2d630b566 已由测试清理。20:24 已部署，运行 DLL 与本次 Release 的 SHA-256 同为 9134B852DE980AD97F529349A76F614A8AF556C8F11AE2457F2E271C8859659D。服务 PID 27280 监听 7001。重开游戏前已对照备份逐行核实账号、角色、角色状态及 23 条物品记录。通过无参数 start-client.cmd 打开指定客户端 PID 32100。启动器报告兼容层未就绪，随后正式日志记录角色 2 已选角进城，客户端也消费了选角成功应答。两项副本操作的数值来自隔离协议回归，正式客户端界面仍待实测。

### 11 月 28 日　快速组队随机深渊难度

- NativeQuickPartyRules、NativeHellParty、NativeSoloDungeon、NativeDungeonSceneLoader、NativeQuickParty、NativePartyRecruitment 和 NativePartyDungeon 接入快速匹配队伍的随机深渊难度。依据 85A 的 GetHellPartyDifficulty（0x82FFA2E）、increase_hell_party_ratio（0x859BBA8）、set_basic_reward 和 HellPartyDifficulty::process（0x826D116）。平均等级取有效队员整数均值，达到 60 级时按成员数从本局 quickparty.etc 的 [hell ratio] 选行，依原顺序覆盖随机表 A/B 权重。主动深渊继续读取 hellparty.etc 的主动表。退至一人清除快速匹配标记。
- NativeRecruitmentSelfTest 使用原包和隔离 PVF，在原包确认双人权重 A/B 为 20/80，平均等级 59 不覆盖。隔离包将双人权重改成 100/0，初始深渊积累改为 100。两名 60 级角色（职业 0、11）经过 CMD441、443 匹配进入地下城 36，均收到相同的 NOTI29，难度字段为 A。Release 零警告零错误，--selftest-quick-party 通过，标识 b417047534f94e85bfe74ef52915da98。日志 _tmp/quick-hell-build.log、_tmp/quick-hell-wire.log。本批为隔离验证，未部署，未操作正式客户端或角色。深渊击杀专属奖励及快速组队其他奖励仍待处理。
- 快速组队通关金币。NativeQuickPartyRules、NativePartyDungeon、NativeRecruitmentSelfTest 按 RewardCardGold::process（0x826D070）和 increase_result_card_gold（0x859BA98）将 [increase gold card] 的实际人数倍率应用到普通翻牌金币预备值，沿用既有结算入库事务。原包 2、3、4 人分别配置 10%、15%、20%；按原生 float 倍率再扩宽乘积、截断，基础 100 金币得到 110、114、120。隔离包把双人加成改为 125%，得到 225。--selftest-quick-party 成功，标识 01f0238c66014b3bbc1631e13391ac92，日志 _tmp/quick-card-build.log、_tmp/quick-card-wire.log。已验倍率与匹配入场，快速队伍完成翻牌入库还需专门覆盖。未部署。

### 11 月 28 日　四人普通副本的翻牌结算

- IDA MCP 核对可运行 VM 的 df_game_r。通过 CClearReward RTTI 定位虚表，普通金币生成函数为 0x810E0B0。0x810E100 取实际成员数，0x810E11B 直接据此寻址。导入器 0x810F563 至 0x810F58B 写四项人数配置，0x810F45A 至 0x810F483 将 [basis of rarity dicision] 第一项写入同一布局中的下一字。四人时实际读取该项的单精度位模式。Windows 70 移植的 generateSpecificItem.inc 使用人数减一，与运行版 85A 有实际差异。NativeDungeonEconomyRules 按本局已验证类型的 PVF 数据安全复现该读取；原包四人普通卡金币为零，经验、卡牌和掉落沿既有流程计算。
- NativeDungeonEconomySelfTest 核对四人各自产生金币项和随机数消耗。完整 --selftest 通过，标识 1fc5d4e920bc4261991bdb5219f0e4af，日志 _tmp/four-seat-economy-build.log、_tmp/four-seat-economy-wire.log。
- NativeRecruitmentSelfTest 新增四条独立连接，职业 0、3、7、11，经匹配、逐房击杀、评分、四份奖励预览、选取不同卡牌，确认本轮结算完成且四名角色各有经验记录。第一次测试顺序等待单人 CMD69/70 回执超时；服务端按全队到齐广播，改为全员发送后再收包。最终 Release 零警告零错误，--selftest-quick-party 通过，标识 73f3b87db42f42748f7652909a15e624，日志 _tmp/full-quick-clear-build.log、_tmp/full-quick-clear-wire.log。未部署，未实机操作。下一处可核对的业务为深渊队伍击杀专属掉落、按组次序的击杀触发与地面物品归属。
- 封印房清图。NativeTutorial、TutorialRun、WorldPackets 统一使用 START_MAP 的特殊角色标记。依据 CBattle_Field::check_grid_clear 与 add_hell_party_monster，未触发的深渊怪物不会挡住房门，普通敌人仍须清理。--selftest-active-hell 在地下城 36 完成真实入场和扣券；另用该局原生地图检查离开 60020 时保留四个深渊角色。标识 3910402de032416ba51ed588e9734dee，Release 零警告零错误，日志 _tmp/seal-room-exit-build.log、_tmp/seal-room-exit-wire.log。

### 11 月 28 日　深渊组击杀与宠物装备拾取

- NativeHellParty、NativeTutorial、TutorialRun 保留地图配置的组编号，按原生 add_hell_party_monster、KillHellPartyGroupMonsterCnt 的时点在成功死亡时消耗组计数。NativeTutorialMonsterDropGenerator、NativeMonsterDropScriptCatalog、NativeMonsterDropRandom、NativeItemFactory 按 hellPartySpecificItem、generateSpecificItem 区分 APC 与怪物、独立掉落、组末抽取、深渊难度的稀有度及本局资源。怪物时装附加掉落仍有专用业务缺口。
- 首轮 --selftest-active-hell 在生成物品 64019 时发现缺少蓝色宠物装备分类（_tmp/hell-group-loot-wire.log）。NativeItemCatalog、NativeInventoryStore、WorldState、NativePlayerDrop、NativePartyPickup、ServerHost、MonsterDropPackets 已按 85A CEquipItem::make_item、CSlotBoundChecker 和 CParty::get_item 接通红蓝绿装备分类、地面通知、领取及宠物栏 140–188。NativeOrdinaryHellMapSelfTest 将隔离 PVF 深渊判定提高到必出，首个组员未产生装备，最后一只产生八件，重放拒绝。序列化落地、领取入库、重载角色及背包通知确认 64019 和 64505 分别在 140、141。这些掉率、尝试数和抽中的物品是隔离测试结果。Release 零警告零错误，标识 ae7b08524731471a9b0fe376697c0e25，日志 _tmp/seal-inventory-build.log、_tmp/seal-inventory-wire.log。未部署，未操作正式客户端和存档。尚待接通宠物装备的背包移动与穿脱。
- 宠物装备穿脱入口也已接通。NativeCreatureCatalog、NativeInventoryStore、NativePetEquipmentSelfTest。CMD19 对双方物品和槽位做校验，佩戴按当前宠物原型的 [artifact slot] 逐色读取，佩戴成功清除装备封装标记，交换与保存同事务。对照 85A CCreatureMgr::SwapCreatureItem/SwapArtifact、CCreatureScript::IsAvailableArtifactSlot 和当前装备详情 reader（0x5A3610）。隔离改变宠物脚本后，红槽装备被拒、蓝槽成功，重登后仍佩戴，卸到宠物栏 150 保留原实例。--selftest-pet-equipment 通过，标识 e36e3fafdada42209159872167864eef，Release 零警告零错误，日志 _tmp/pet-artifact-equip-build.log 和 _tmp/pet-artifact-equip-wire.log。本次未部署。

### 公会基地与仓库入口定位

- 当前正式 PVF 的 npc/npc.lst 将 18 映射到 Birken.npc，含 [create guild agit] 和 [delete guild agit]，99 映射到 GuildStorage.npc，含 [guild storage]。85A npc_script_runtime.cpp 将建基地与仓库服务分别解释为菜单 25 和 31。客户端下一处按菜单 25 的点击分支追踪；此前对固定 CMD227 调用的搜索不足以排除该入口。
- guild_cargo_history_dispatcher.cpp 确认 CMD261 和 CMD262 无请求字段，城镇已选角色无公会返回 100，有公会无基地返回 181。Inter_GuildCargo 成功时在 CMD261 应答内携带容量、实际非空格数、格号和 53 字节物品记录，内部按 120 格扫描。这个模块尚未部署或宣称可用，待接基地状态、持久化和存取事务。
- LocalStore、NativeGuildCargo、ServerHost、NativeGuildCommunitySelfTest 已接 CMD261。按已选角色的实际公会、基地和仓库读取同一份 SQLite 快照，保留空格位置和完整物品内容。IDA MCP 在原 EXE 0x5794F0 确认容量为 32 位、条目数和格号为 16 位、物品字段读取 0x35 字节。带已建基地记录的隔离库通过 CMD261 返回 8 格仓库的第 6 格，未建基地返回 181；--selftest-guild-info 标识 d03fe38297d049b6a05c8128b698178e，Release 零警告零错误，日志 _tmp/guild-cargo-open-build.log 和 _tmp/guild-cargo-open-wire.log。建基地和向仓库存入物品仍未通过游戏路径覆盖。CMD262 客户端 0x57D970 每条读取 0x39 字节，和参考源码 Inter_GuildCargoHistory 的 48 字节不一致，不能直接复用其布局。
- 公会仓库内移位 CMD249。NativeGuildCargo、ServerHost、NativeGuildCommunitySelfTest 按 Dispatcher_GuildCargoMoveItem、CGuildCargo::MoveItem 和目标 EXE 0x564FC0 的结果分支接入。按成员权限、实际容量和起止物品号校验，在一笔立即写事务内交换完整槽记录。隔离角色将 6 格移至 1 格，再发过期请求得到 202，复读原 53 字节相同。--selftest-guild-info 标识 36492562cf86463495e4914765434985，日志 _tmp/guild-cargo-move-build.log、_tmp/guild-cargo-move-wire.log。未部署。
- CMD247 存入与 CMD248 取出接入 NativeGuildCargo、LocalStore、ServerHost。原库存、仓库槽与历史行同事务提交，校验公会职级、容量、锁、可交易性和叠加上限，已有槽的实例文档与显示记录一起移动。依据 85A Inter_GuildCargoCheckPushItem、Inter_GuildCargoPushItem/PopItem，及移植端 CGuildCargo::InsertItem/DeleteItem。NativeGuildCommunitySelfTest 通过加密请求将背包四件中的两件叠入已有三件的仓库格，重放被拒，从五件中取四件回原背包后共六件。最初夹具把仓库记录第 0 字节误当作物品分类，按 DnfItemInfo 的封装字节修正后通过。Release 零警告零错误，日志 _tmp/guild-cargo-transfer-build.log、_tmp/guild-cargo-transfer-wire.log，标识 1177beb8c1594f31ba134b47c8768eb8，未部署。未验证线上基地建设。
- CMD262 历史。以 VM 公会进程 InsertHistory（0x80A0140）核实生成时间、行为、名字、物品号、数量和 14 字节词条及 50 条上限。目标 EXE 0x57D970 以 57 字节为步长，物品号位于 +35，词条位于 +43，时间降序。服务端按本次协议布局生成历史，只记录成功事务。单次存取专项核对两行行为和数量，标识 160c2d709ca44d2aa98cdb31b8ca1f5f，日志 _tmp/guild-cargo-history-wire.log。
- CMD265 扩容。NativeGuildGrowth、NativeGuildCargo、LocalStore、ServerHost 读本代 guild.etc 的五列，按会长身份、已打开容量、独立公会战争点、道具 3261、资金校验并同事务扣除。依据 Dispatcher_UpgradeGuildCargo::dispatch_sig、GuildParameterScript::getGuildCargoUpradeInfo 和 OnGuildCargoUpgrade。修改隔离 PVF 后从 8 格升到 11 格，资金 304→294，战争点 9→2，材料 3→1；核对不足提示及同帧重放。--selftest-guild-info 标识 815602d8b8ff46a4a7a74784e568a1ce，Release 0 警告、0 错误，日志 _tmp/guild-cargo-upgrade-build.log 和 _tmp/guild-cargo-upgrade-wire.log。基地、战争点来自隔离记录，未预置到正式库。消费公会资金对其他在线成员的主动刷新和建基地普通客户端入口仍待核对。未部署。

### 公会技能购买

- NativeSkillLearning、NativeSkillStore、NativeGuildGrowth、NativeGuildInvitations、ServerHost。CMD29 的 200–208 分支按职业技能脚本取等级上限、逐级金币、公会技能点和公会等级条件。资金与技能点来自公会，混合买单和个人技能变更同事务提交，技能返还的槽号为 255。成员资格、升级结果与在线公会资料刷新由真实成员表和公会技能表决定。依据 85A DisPatcher_BuySkill、SkillSlot::master_new_guild_skill、CSkill::get_guildSkillNeedGold/GSP、get_needGuildLevel。也将仓库升级后的资料刷新发布给同大区在线成员。原包十二职业均有各自的 200/201 技能索引，未使用职业默认替代。
- NativeGuildCommunitySelfTest 改写隔离技能 201 的金币与 GSP，验证会长经 CMD29 购买升为 1 级，资金扣 12，GSP 扣 2，个人技能与 SP 保留，普通成员和同帧重放拒绝。--selftest-guild-info 通过，Release 0 警告、0 错误。标识 77117a1d9f604fff89426b2cc80d584f，日志 _tmp/guild-skill-purchase-build.log、_tmp/guild-skill-purchase-wire.log。公会技能在战斗属性、复活、经验结算的具体效果需另外核对。未部署。
- 购买后的技能 201，角色加载同一事务读取成员职级和公会已学等级，NativeSkillCatalog 按本职业技能的 [level info] 逐列还原原生数值。普通击杀、普通通关、塔结算和战场经验各使用其基础经验。依据 CUser::gainGuildSkillExp（0x864FB3A）、sumGainedEachExp、getClearRewardBonusExp、战场击杀/结算。改动涉及 LocalStore、WorldState、TutorialProgress、NativeDungeonEconomyRules、NativeSoloClearPlan、DeathTowerReward 与 NativeWarField。--selftest-guild-info 在隔离 PVF 改为 40% 后击杀应得 18，实际到账 25，普通未授级成员倍率为零。标识 43121a290bce4ddeaff575ce68b013ce，日志 _tmp/guild-skill-exp-build.log、_tmp/guild-skill-exp-wire.log。塔及战场的公会倍率尚未专项复验。

### 决斗场死亡竞赛

- NativeMatchingQueue、NativePvpRoomPackets 和 NativeManualPvpSelfTest。参考 PvP_Room::die_charac、check_winner、HandleTimerUserRevive，CDeathMatchBattleMgr::InsertTimerKilledUserForRevive/checkGameOverForSinglePlay/checkGameOverForTeamPlay，以及 pvp_reward。模式 4/5 的击杀与死亡由服务端按席位累计，三秒复活、超时按击杀判胜、终局停止复活、排名与 NOTI47 击杀/死亡字段已接入。使用本局选定的 PVF 决斗地图属性。
- --selftest-pvp-room-settings 使用隔离 PVF 开启一张死亡竞赛地图，两条连接组队模式 5，第一杀后三秒双方收到 NOTI120，死者在复活前重报被拒，第二杀后双方收到排名请求并领取结算。零击杀的客户端上报仍得到服务端核实的胜方 2 杀 0 死，负方 0 杀 2 死。标识 cb0e250fe63a498f9ff0cf4412ed3e48，Release 零警告零错误，日志 _tmp/pvp-deathmatch-build.log、_tmp/pvp-deathmatch-wire.log。个人死亡竞赛、多人队伍超时、接力及旁观者仍需专项。正式端未部署。
- 此批之前的公会、宠物和副本共用改动已完成完整 --selftest，标识 6334209664a54bb18db238d6ef739240，日志 _tmp/guild-pet-foundation-build.log、_tmp/guild-pet-foundation-wire.log。

### 11 月 29 日　决斗场接力赛

- CMD112 请求出战、开场七秒选人、阵亡三秒换人、两队终局、队员个人接力击杀数和全灭标记通过 NativePvpRelay、NativeMatchingQueue、NativePvpResult、NativePvpRoomPackets 和 ServerHost 接通。依据 CRelayBattleMgr::OnRequestFight/OnStart/OnFight/TurnPlayer/GetAllKillUserIndex、PvP_Room::die_charac、pvp_reward 和 ResolveMatchMode。接力战绩写入 leader_battle 项。NativeManualPvpSelfTest 使用四个职业经正常房间入口验证报名者先上、获胜者留场、换人、连续击杀和全队结算。首轮断言误把三号席位归入另一队，按普通房间人数相等时的分队顺序修正后通过。Release 零警告零错误，--selftest-manual-pvp 标识 34d57b32b6e247a7ad6235e63f3c97ac，日志 _tmp/relay-round-seats-build.log、_tmp/relay-round-seats-wire.log。未实机操作或部署。观战、多人离场和赛后接力重赛仍需分别核验。

### 11 月 29 日　单机优先与当前检查点

- 用户调整顺序，单机玩法基本完善后再恢复多人系统。此前强化观摩房的建房、观众进出、留言与销毁已通过 --selftest-private-store，标识 0a1b9a65b6954789aa58234be0d2c177，日志 _tmp/upgrade-room-order-wire.log；捐赠与房内强化留到多人阶段。
- 单人普通地下城此前始终传入零时装加成。WorldState、NativeSoloClearPlan 和 DeathTowerReward 根据实际穿戴的 0–10 号时装槽启用结算倍率，基础经验继续使用本局 PVF。2% 是 85A CParty::CalcAvatarBonus（0x85ACFDE）的单人规则，CInventory::IsEquipAvatar 按已装备槽判断。NativeAvatarSelfTest 通过商城购买、CMD19 穿戴和卸下检查洛兰结算的时装明细与总经验。Release 零警告零错误，--selftest-avatar 标识 380085af0f664897b7a5bc442d436a56，日志 _tmp/solo-avatar-clear-build.log、_tmp/solo-avatar-clear-wire.log。未部署，未进行客户端测试。死亡之塔单独验收待续。
- 单人副本内修理。ServerHost 的 CMD23 原先一律拒绝副本状态，按 85A DisPatcher_RepairEquip::check_error（0x81C619C）允许已加载的普通单人地下城，沿用现有按本局 PVF 和装备耐久计费的事务。NativeNetworkDungeonReturnSelfTest 经单人洛兰首领死亡、翻牌、出售后在原房修理已装备武器，扣 25 金币，数据库耐久恢复至原型上限，再正常回城交付任务。首轮完整回归捕获普通回城多发强化房列表，核对原端 OnEnterWorld 后修正 NativeWorldSessions.UpdateLocation，列表仅由进世界入口发送。最终 --selftest-wire 通过，标识 ad74b2419640475b98541272e46485e2，Release 零警告零错误，日志 _tmp/solo-post-clear-repair-final-build.log、_tmp/solo-post-clear-repair-final-wire.log。未部署，未操作正式客户端。另核实 85A 的 SelectEPLPCommand 通过 TimerEPLPReturnVillage 回城，现有计时行为与参考相符。

### 11 月 29 日　商城时效契约和亚丝娜、直叶任务礼包

- 对照上一次实机备份 _tmp/pre-dungeon-merchant-20261128-202310/server.log 和同目录 SQLite 回执，任务 8317、8318 均已发奖，旧服务端把开包 CMD160 记为未支持。对应当前 PVF 的 NPC 为 165、166，两只随机礼包为 10086551、10086552。新增专项又在当前源码上复现了最后一只礼包奖励占用原背包格时，开包回执把刚放进去的人偶数量当作礼包剩余数的问题。
- NativeBooster、ServerHost、NativeBoosterSelfTest。开包成功回执按消耗前的礼包数量计算，随后同步已提交的背包格。隔离加密连接分别接取两名 NPC 的任务，完成对话、提交、开包，检查各消耗一个礼包，各从本局 PVF 奖池抽出一只人偶，角色库重新读取一致。该次实际抽中 10086525、10086536；普通礼包换版与重放同专项通过。--selftest-booster 标识 12f62902895f46d2afd0dde155c0e9be，日志 _tmp/sao-quest-to-box-build.log、_tmp/sao-quest-to-box-wire.log。
- 旧订单 445、446 部分商品返回错误 17。按当前 newcashshop.etc 查明 30050 为台服综合契约礼包，位于 premium 商品组，仍从实际 [package data] 读取组成。NativeCeraCatalog、NativeCeraStore、NativePremiumContract、LocalStore、WorldState、NativeItemCatalog、NativeSkillStore、NativeCharacterSkillGrants 和 NativeCeraSelfTest 接通综合包内装备契约、技能契约、付费复活币、时装币，及类型 8 的经营许可证购买登记。依据 respond_special_item_package/_processAdditionalItem、respond_special_item_premium、GetOverEquipableLevel、getOverSkillLevel。时效和大区取 premiumlist_new.etc，超等级穿衣与学技读 [overequip list]、[over equipinfo]、[over skill]。登录和每次存档业务读取时按到期时间匹配，不重复写死等级或天数。
- --selftest-premium-contract 标识 58d9cdff19364b829e3104b3164f746b。验证 30050 一次扣款、两份各 30 天权益、10 枚复活币、1 枚时装币，交易重放不重复发放，同账号另一职业可以学习原等级以上技能，装备最低等级资格在到期后恢复。原有拍卖和晶体契约的续期、改版和跨角色检查也通过。日志 _tmp/master-contract-effects-build.log、_tmp/master-contract-effects-wire.log。经营许可证只验证购买登记；原有经营许可证摆摊专属业务仍待对应模块处理。其余会员类型及选项装备礼包分别跟踪。本批未部署，未启动或操作游戏客户端。

### 11 月 29 日　亚丝娜单人活动的自选装备套装

- 任务 8310–8315 的物品 10086241–10086246 每只分十二类，第一次 CMD160 选择子礼包，第二次按该包多个 [booster info] 池逐件生成装备。此前副本以外的礼包通用发放会拒绝随机词条装备，普通装备回执也使用数量代替实例的 add_info。NativeItemCatalog 读取父礼包的 [random option unseal]，NativeBooster 按实际物品原型创建装备实例并复用本资源版本的 OptionGive，回执返回同一个实例值。背包满时沿原有邮件交付。参考 CCeraShop::_processAdditionalItem、autoUnsealItem 及 Dispatcher_UseBoosterItem。
- NativeBoosterSelfTest 使用六个独立角色按六档分别选择第一类中的一个子礼包。每档得到九件原包定义的装备，本轮共 54 个带词条实例；核对来源格、库内实例、回执和重放。其余类别使用共用逻辑，本轮未逐项打开。Release 零警告零错误，--selftest-booster 标识 192b8e9b1c504a41b65321bc7270cd8c，日志 _tmp/asuna-equipment-build.log、_tmp/asuna-equipment-wire.log。未部署，未进行实机操作。
- 满包交付另发现邮件领取把所有随机词条装备一律拒绝。NativeMailStore 现在依据附件实例和当前物品原型的堆叠、库存、数量与词条类型校验，用已有成品入包事务保留属性。隔离测试填满装备格与快捷格后开最后一档套装，腾出空间后成功领取八封附件；逐件核对实例号、词条、add_info，并拒绝重复领取。--selftest-booster 标识 0fefe349eb2f4658adb455ea50159506，日志 _tmp/asuna-overflow-build.log、_tmp/asuna-overflow-wire.log。
- 人偶使用链。NativeBoosterSelfTest 继续使用两项任务实际抽中的人偶，经 CMD15、16、37 进入并加载当前职业单人副本，再发原生 CMD44。两次成功回执的格位和参数均与请求相符，各消耗一件，读取到由 PVF [cool time]、[cooltime maintenance] 决定的 72000 秒冷却。标识 34ee2170ffb44dc9b63f9da1faea083d，日志 _tmp/sao-doll-use-wire.log、_tmp/sao-doll-use-build.log。参考 CUser::use_stackable、_processCoolTimeItem、CInventory::use_item 和目标客户端 0x571DF0。本次没有验证客户端地图中人偶的显示、持续时间或 AI。
- PVF 热更新隔离验证。角色第一次开装备子礼包后原设备带有词条；同一连接替换隔离包，将子礼包 [random option unseal] 改为 0，下一只同编号礼包的九件装备保留封印，旧实例的词条逐个核对一致。--selftest-booster 标识 b31abeafcc544f0db5afb9fec3eda151，日志 _tmp/asuna-pvf-reload-build.log、_tmp/asuna-pvf-reload-wire.log。

### 11 月 29 日　单人经验药和角色重登

- 续做顺序以单人流程、单人道具和城镇功能为先。上一批联查邮件的 --selftest-services 在重复决斗死亡返回码上失败，NativeMatchingQueue 恢复重复事件的优先检查，仍拒绝结算阶段的新死亡。既有专项已通过，日志 _tmp/solo-services-restore-build.log、_tmp/solo-services-restore-wire.log，标识 d68582da69e24b2996f01ebcb3542fcd。多人功能排在单机明显缺陷之后。
- 遍历当前 PVF 全部 stackable.lst 指向的脚本，190 项启用 [effect maintenance]，其中 137 项另配 [exp bonus rate]。85A stackable_script.cpp、item_prototype_lifecycle.cpp、CUser::_processEffectItem 与 LoadEffectItemInfo 确定效果时长、维持开关、到期绝对秒数，CParty::getClearRewardBonusExp 相关流程把经验倍率计入通关明细。IDA 目标 EXE 0x5A6A22 注册 NOTI174 的 reader 0x5A29C0，先读一字节数量，再循环读取物品号和剩余秒数两项 int32，交给客户端对应物品处理。
- NativeStackableUseCatalog、NativeInventoryStore、WorldState、NativeTownStore、StackableUsePackets、ServerHost、NativeSoloClearPlan、TutorialRun、DeathTowerReward 和相应调用处接通限时经验药的使用、扣量、持久化、选角恢复、结算及到期。效果和冷却分别存储，旧角色缺少效果字段时按空表加载。按本局绑定的 PVF 读取倍率。死亡之塔和祭坛共用的奖励公式已接入，专项奖励目前仅验证普通洛兰。独立的非经验效果仍需核对具体行为，物品 1148 的第四个维护开关对应原端定时器 118。
- Program、NativePeriodExperienceSelfTest 和 NativeNetworkRecoverySelfTest。--selftest-inventory 经隔离加密连接使用物品 7544，修改隔离 PVF 时长为 11 秒、倍率为 0.5，重用被冷却拒绝且保留一瓶。4 秒后重登收到 7 秒有效期，洛兰通关增加 135 点经验，到期等值时恢复原值，再重登从角色库清理效果，原冷却仍有效。Release 零警告零错误。日志 _tmp/solo-period-potion-build.log、_tmp/solo-period-potion-wire.log，标识 357cf2f5d321467dbba65576723a740a。本批只在工作区和临时库验证，未部署、未进行游戏客户端实测。
- 后续核对 Windows 移植 TimerDispatcher 表第 118 槽实际为 TimerFinishItemEffect，0x8637AAC 到期发送 NOTI174 单条物品号和零秒。按 PVF [stat change]、[effect maintenance] 处理属性药的扣量、期限、重登与在线到期。隔离验证 1148 消耗一件，60 秒效果与 600 秒冷却分别保存，在线到期无需客户端发命令即可收到零秒通知。首轮夹具误等副本中没有应答的退队命令，移除该步骤后通过。--selftest-inventory 也遍历了原包全部堆叠物品定义。Release 零警告零错误，最终标识 498e8741445247e38fc639fb30706080，日志 _tmp/solo-potion-timer-final-build.log、_tmp/solo-potion-timer-final-wire.log。未确认客户端实际面板增减值、仅含其他脚本动作的药品及 50 条持久条目以外的效果。本批未部署。

### 11 月 29 日　台服区域频道通关经验与两服原文对照

- 基于“职业与同目录译名版”另存 Script.pvf，仅修改 etc/channel_info.etc。用户指定的国服原包有 7 个经验组，缺少时空之门与发电厂。台服的两个组分别只有无索引的 94、95。对照原生 channel_script_t.cpp 的名单查找、台服世界地图选图表、地下城索引及远古标记，在 11 个组追加 51 条成员关系。时空之门 15 项，发电厂 6 项。镇魂七图属于远古组。保留所有原有成员和各频道倍率。
- 入口是对应区域频道通关时的 ChannelDefinition.ClearExperienceRate。推荐等级表不能作为加成名单；“龙之路”无启用行及可核实入口。亡者峡谷原率 0%，艾尔文防线组在台服无启用频道。此次不创建新频道。成品及材料位于 artifacts/台服PVF国服译名-20261129/频道区域经验补全版，含两服原始条目、可读原文、两份 diff、逐区明细及证据报告。
- 离线命令为 python _tmp/pvf-l10n-1129/channelbuild.py 和 _tmp/pvf-l10n-1129/chtest.ps1。原生全包校验 403,920 项，其他条目逐项密文一致；实际调用当前 DLL 在 98 条频道与 451 个有效副本上交叉验证，共 44,198 项。第一次测试反射参数重载选择错误，显式声明 BindingFlags 后复测通过。日志为成品目录内原生校验.txt 和通关倍率实读.txt。无服务端源码改动、无新构建、无部署、无客户端操作或存档改动。

### 11 月 29 日　背包中的契约礼包

- 检查 newcashshop.etc 的 [premium] 栏。13 条中 5 条的 sticker 不是 99，商品为 30045、30050、31000、31100、31200。另查当前原包，690000799–690000820 为 11 种职业装束分别两款的可开启礼包，均含技能契约 45 与装备契约 33。它们没有直接出现在当前常规和三张突发商城商品表内。原先 CMD516 将这两类奖励交给普通物品发放而整单失败。85A Dispatcher_CeraPackageOpen::process 进入特殊处理 5，respond_special_item_package、_processAdditionalItem、_processItem、respond_special_item_premium 决定发放顺序与类型。
- NativeCeraPackage、NativeBooster、NativePremiumContract、NativeCeraStore 和 ServerHost 现在将礼包消耗、契约和其他奖品同事务保存，提交成功才发送实际期限的 NOTI66。普通 CMD160 奖励同样使用该处理，原版在包内抽到拍卖卡 193 时附送一张 16 号经营许可证。商城结算、背包开包和普通抽奖共用这一包内规则。权益按生效 PVF 和账号读取。
- NativeLimitedShopSelfTest 逐一从背包开 22 个原包，逐项核对时装、子礼盒、消耗品、复活币、两份权益和时长通知。第一包注入 SQLite 写入失败，再发相同请求成功，所有包重放均未重复续期。--selftest-open-cera-package 最终标识 541c27d39cd74416b274e1aad023d5e7，日志 _tmp/parcel-shared-activation-build.log、_tmp/parcel-shared-activation-wire.log。测试对这 22 包采用隔离库存发放。
- NativeBoosterSelfTest 通过加密 CMD160 开 760、762，核对拍卖卡所赠许可证、复活币、装备和技能契约。在同一连接替换隔离 PVF，将 33 号契约改为 3 天，重开 762 仅按新配置增加 3 天，另一份契约按本身设定续期。--selftest-booster 标识 fc5c1287171145f292d56ac9da72d292，日志 _tmp/booster-contract-renewal-build.log、_tmp/booster-contract-renewal-wire.log。--selftest-premium-contract 标识 f3c4114369ab463b8874ddd4c1b24cd3，日志 _tmp/contract-parcel-checkout-build.log、_tmp/contract-parcel-checkout-wire.log。Release 零警告零错误。未部署、未操作客户端或实机存档。
- 后续可推进的两处单机问题：SAO 礼包 10086522 同时发 45、33、917，其中 917 是遗忘契约 33 型，原端 CPremiumLetheManager 在生效时备份两套技能树，需连同主动重置与到期恢复实现。此外 cskill_runtime.cpp 的 NormalizeAutomaticGiveSkillLevels / ReconcileAutomaticGiveSkillLevels 只在 PVF [is apply contract skillmaster] 开关为真时将契约加成计入一觉主动技能的自动等级。当前 FixedGiveLevel 只用角色基础等级，需接入生效和到期刷新。本批不将这两项记为已修复。

### 11 月 29 日　区域频道纠错与连续排线预审

- 在 11 月 29 日区域经验补全包上修正地区归属，按用户最新预排 10–22 普通区域、23 远古、24 异界。检查时正式服务 36 条原线在监听。原海岸 24、25 有实线，GBL 与海岸混组，采用两个世界地图及台服 46/52 级史诗入口证据拆组。原艾尔文无线路，借鉴国服同名组环境 2 和倍率 10%；[Hall] 使用同推荐区间台服普通频道 2%。活动、赛场等暂未开行的字段列入清单。保留原亡者峡谷、拍卖及 PKC 行。
- 仅修改独立成品中的 etc/channel_info.etc；_tmp/pvf-l10n-1129/ch2build.py 复核三组行、无重复编号、区域集合仅 1/2 有允许的重叠、原有特殊行以及全包其余条目密文。_tmp/pvf-l10n-1129/ch2test.ps1 直接使用服务端读成品通过 403,920 项 CRC 和 26,609 次倍率验证。成品、报告、全字段清单与日志在 artifacts/台服PVF国服译名-20261129/频道纠错与排线预审版。用户看完清单再安排，未部署、未重启、未修改存档。

### 11 月 29 日　有效契约角色重登与一觉主动技能

- NativeSkillLearning、NativeCharacterSkillGrants、NativePremiumContract、NativeCeraPackage、NativeCeraStore、NativeBooster、ServerHost。按 85A cskill_runtime.cpp 的 NormalizeAutomaticGiveSkillLevels / ReconcileAutomaticGiveSkillLevels 和 CHandlePremium::handleSetUserPremium 应用 PVF 固定技能的 [is apply contract skillmaster]，按本职业的一觉主动技能、有效技能契约和脚本间隔计算两树等级。在开包、购买、热更新、选角和在线到期处保持槽位，处理固定等级在付费技能退点之前，避免免费等级产生 SP。在线到期使用 85A TimerPremiumServiceOver 的权益到期通知。
- NativeAwakeningContractSelfTest 在普通频道测试 55 级已觉醒女剑持有两份契约时，首次连接、开包和改版通过，但重新选角收到错误 21。日志 _tmp/awakening-contract-wire.log 确认 LobbyPackets.SelectResult 写入了每项 5 字节的契约列表，却只按空表验证长度。修正 CMD4 总长，保留原教程标志的可变段。
- Program、NativeAwakeningContractSelfTest。隔离加密连接验证两树技能 19 由 2 到 3，同连接修改 PVF 开关到 0 后回到 2，再开恢复为 3。重连 CMD4 包内两份契约时长和类型符合角色库，在线空闲到期后收到 NOTI66 的零秒及技能表，原槽均回到 2，SP/SFP 核对相同。--selftest-premium-contract 通过，标识 9d4479825e7641c688ed5496df983ca1，Release 零警告零错误，日志 _tmp/awakening-contract-relogin-build.log、_tmp/awakening-contract-relogin-wire.log。按职业表共用逻辑，现场角色全部为隔离夹具，未部署、未操作客户端。下一项遗忘契约需要区分已确认和试用中的技能树。
- 续期补验：同一角色重登后再次开 762，两份契约均续期，服务端没有重复更新技能表。隔离时钟推进到旧期限时仍为 3 级，推进到续期后的期限才恢复 2 级。最终标识 56219093051a457ebcd5b835ecce8765，日志 _tmp/awakening-contract-renewal-build.log 和 _tmp/awakening-contract-renewal-wire.log。
- 遗忘契约静态定位：目标 EXE 在 0x57F2CB 注册 CMD210 reader 0x56A860，在 0x5A6A6E 注册 NOTI180 reader 0x595380，后者读取通知类型和技能树号两个字节。85A Inter_UpdateOneDayLethe::dispatch_sig 显示试用备份和确认备份不同；购入确认券 195 会结束权益并记录当前树。Inter_LoadEtc::ProcessOneDayLethe 和 2ND 在下次选角按各树备份恢复。BackToPre 先按当前等级初始化可用点数，再按备份技能的实际费用扣 SP/SFP 后恢复技能格。剩余工作需覆盖升级期间的点数、不同树、续期、确认券和角色切换。

### 11 月 29 日　交易单线、月光酒馆与特殊入口核对

- 在“频道纠错与排线预审版”基础上另存“常驻副本与特殊频道核对版”，只改 etc/channel_info.etc。各大区撤 7、10，三区剩 21 条，6 线交易拍卖唯一。月光酒馆 140 归 15 线，剔除 15 个任务限定、SAO 或活动票券副本，包含亡月、时空幻境、能量阻断室和赫拉斯。永久解锁的常规本保留区域经验。条件和入口证据在成品目录“非常驻副本排除依据.txt”。
- 核实台服 EXE 0x18AA110 环境名称表、0x667A50 到 0x45AC70 类型选线页、台服 NPC 角色字段、学校活动 71 线分支、势力战 (3,11)、龙之路棋盘奖励以及僵尸 VM 186 线实例。详见“特殊频道入口与类型.md”。本轮只确认已查到的入口，不将专页存在等同于所有场景只可走该页。
- 隔离命令 _tmp/pvf-l10n-1129/ch3build.py、ch3test.ps1；403,920 项原生 CRC、23,903 次实际倍率读取及 7/10 不在目录的断言均通过。回读日志在成品“原生校验.txt”“通关倍率实读.txt”。未部署或调整实机存档，未新开活动。

### 11 月 29 日　希罗克特殊活动频道排线

- 在“常驻副本与特殊频道核对版”上设置希罗克 7 龙之路、8 黄金大道、9 袭击地、10 感染地区、71 学校大战。势力战在 etc/power.etc 已有 (3,11)，无需增行。当前 EXE 及 NPC 入口的环境 18/19 与第 9/10 线对应，学校目录筛选环境 9。棋盘与护送使用原有分组名、普通环境 0，此为配置选择。学校活动 9 的参数低字节选目标，棋盘另查活动 95。排线不指定活动有效期，不改正式库。
- 只修改独立包内 etc/channel_info.etc。上一版的区域经验及任务／活动副本排除继续验证。ch4build.py、ch4test.ps1 执行原生读取、目录导出、倍率与 CRC 核对。产物和日志在 artifacts/台服PVF国服译名-20261129/希罗克特殊频道排线版。希罗克从 21 到 26 线，其他两组各 16 条。服务端源码未改、无新构建、未部署，专页实机切线与活动结算未验收。

### 11 月 29 日　单机版撤销学校频道并部署两端

- 只删除希罗克频道表内 71 学校大战的 16 个令牌（80 字节），7–10 线和 52–56 原决斗线保留。_tmp/pvf-l10n-1129/ch5build.py、ch5test.ps1 以实际运行版 DLL 导出检查 25 线，原生校验全部 403,920 项通过。首次测试正则把副本 ID 71 的单行误判为频道，修正为检查频道行制表符后通过。
- 独立产品及验证记录存于 artifacts/台服PVF国服译名-20261129/单机部署版。客户端和服务端原包分别备份并验证于该目录下 部署前备份-20261129-032433-019。部署到正式安装 Run/Script.pvf 和 runtime85/Data/Pvf/Script.pvf，SHA-256 同为 146c9a1affa07f6ae215983f290c76118ff9cc6eba76cb1d6e3b1240a45da1e8；沿用原运行 DLL，无源码改动或构建。
- 服务 PID 15652（READY 25 线，目录 7001，30071 未监听），工作区 start-client.cmd 无参数启动配套 DNF.exe，PID 5596。get-client-origin.ps1 确认安装和双端哈希、已加载 dbghelp.dll 与 DNFServer.dll；_tmp/client-origin-5596.json、runtime85/logs/server.log 和兼容层日志供复核。兼容层整体 ready 超时，日志报告 Unsupported 85A client entry；随后记录 7 线登录、三名角色列表及两次选角应答已消费。未操作游戏窗口、未创建角色、未验证副本。部署仅替换 PVF。

### 11 月 29 日　翻译来源全包审计与取消希罗克势力战

- 截图所示赛丽亚头顶文字来自 npc/seria.npc 的 [field name]、npc/npc.kor.str 的 field_name_3540。旧版因相同台服字面值误拿 n_quest/quest.chn.str 的 name_1915。改用同路径 NPC 字段，正文为賽麗亞；[name] 为賽麗亞·克魯敏，任务标题單独回读为與賽麗亞的初次見面。共享键遇到不同 NPC 的冲突时按实际脚本及原名复核。
- _tmp/pvf-l10n-1129/strictowners.py、strictbuild.py 以部署前台服备份、用户的国服原包及前一部署包为基线，对 403,920 个包内条目枚举比对，41 张文本表共 233,614 项及字符串池 460,442 项；对 88,314 处历史翻译逐项核对。70,038 处保留，18,003 处恢复台服原文，273 处修订。按同物理脚本路径及字段或同表同键判断；缺少可靠定位时回退，保留已核对客户端代码的复仇反击四个字段。全量明细及每张表计数在“逐路径全量校正版”。验证为机器结构和内容规则检查，未逐句人工审校或实机复看 NPC 画面。
- 希罗克撤 7–10 四条特殊线，71 继续关闭。etc/power.etc 的 [power war channel] 单独删除 (3,11)，11 线仍为普通格兰之森，洛兰 5%。ch6test.ps1 使用正式运行 DLL，403,920 项 CRC 及 23,903 次倍率检查均通过。ch6deploy.ps1 分别备份两端安装包，部署回读 SHA-256 均为 64efbc1b3a57825854b0d84154999e1eafcd457de174879b8ec68abaafc1d9a2。03:40:45 正式进程 15652 发布 PVF_ACTIVE generation=2 channels=21，已核对实际监听。部署时客户端已关闭，无数据库操作；备份和清单见制品目录“部署前备份-20261129-034028-926”。

### 11 月 29 日　86S4A21 简体参考的逐路径补译

- 输入为“逐路径全量校正版”、部署前的 85A 原始台服备份、85A 国服原包与本次指定的 D:/网单/DNF/86S4A21/S4A21_CN/script.pvf。读取 86 包的 775,799 个条目索引，从缺译候选定位到 13,269 个同路径脚本。独立使用该格式的只读 PvfLib 解析参考文件。国服 86 的显示文字以内联字符串保存，按脚本路径、节、节出现次数、参数位和结构比对。拍卖与辞典按同文件物品记录匹配。仅修改台服 8 张文本表与 stringtable.bin 内的显示文字。
- 成品新增 138 个文本键及 11 个字符串池记录。97 个候选已一致，51,180 个候选保留；包括入口缺失、共享引用不同、数值或字段用途不一致。排除新增守护者职业限制、国服旧版标识、丢失台服宝珠品级等情形。赛丽亚 NPC 名与初次见面任务标题分别验证。NPC、装备和技能业务脚本逐项保持底包字节。
- _tmp/pvf-l10n-1129/more86_index.py、more86_read.ps1、more86_build.py、more86_verify.py、more86_test.ps1。另用 A21 读取器逐项核实源文本，首次校验因 PowerShell Import-Csv 去掉前导空格误报，改从保留原值的 JSON 读取后通过。149 项成品回读及 CP950 检查通过，全包 403,920 项原生 CRC 和服务端 23,903 个频道倍率组合通过。成品、逐项对照、保留原因与日志在 artifacts/台服PVF国服译名-20261129/86国服同路径补译版。本轮仅生成独立包，未部署、未改角色库或操作客户端。

### 11 月 29 日　86 同路径补译版部署并启动

- 备份并替换工作区 runtime85/Data/Pvf/Script.pvf 与指定台服 Run/Script.pvf。以 _tmp/pvf-l10n-1129/more86_deploy.ps1 校验两份备份与两端部署 SHA-256，均从 64efbc1b…d9a2 升级为 9809135d9e610c9f4eebd733b57769f73b1ee2cf5174f8bcfd4cb455a86246fc。备份、部署记录及 get-client-origin.ps1 的进程来源核对存于 artifacts/台服PVF国服译名-20261129/86国服同路径补译版/部署前备份-20261129-094733-637。
- 服务端 15652 已加载更新，21 条频道与目录端口就绪。无参数 start-client.cmd 启动客户端 28060，窗口 DNF Taiwan 响应，两端摘要一致，服务端已有本次频道目录请求和应答。此次只验启动，角色与副本操作不属于本次验收。

### 11 月 29 日　原版 11 频道恢复与 17、18 线对调

- 首次截图普通线路从 12 开始。旧客户端 PID 28060 解析后的三区频道表及运行时频道对象均缺 11；正式服务端有 30011 监听和该行。与台服原始 PVF 比较，11 线仅名字引用从 channel_info_cname_11 变成 party_matching_channel_1。恢复原版整行，再把原 17、18 行的地区、名称、推荐和加成分别随行交换。全部三个大区同步，底包其余资源逐项一致。
- _tmp/pvf-l10n-1129/line11.py、ch11test.ps1、chparsed.py；全包 403,920 个 CRC 和 23,903 个有效频道／副本组合通过。正式替换首次因客户端占用被拒，用户自行退出后部署到两端并重开。备份位于 artifacts/台服PVF国服译名-20261129/格兰之森11线修复版/部署前备份-20261129-095722-614。成品哈希 294837cec7f289a86c9ddea58d7b28bf41653b8517a271bee5afd9e0e4a713be。服务进程 15652；客户端 32592 的解析表回读为 11 新手區 A、17 海岸三番街 A、18 諾斯瑪爾 A。只读窗口观察时角色已在城镇，右上角显示 ch11.新手區 A，未操作窗口。兼容层仍有既有入口报错，频道 11 已实机进入。

### 11 月 29 日　输入法修复版 PVF 的翻译参考价值

- 仅检查指定 PVF。ime_probe.py、ime_compare.py、ime_evidence.py 对照原台服备份、85 国服及前次缺译清单。版本同为 96542，参考包中文样本为 CP950 繁体国服用词。可读且有国服同键的改动记录 92,211 项，统一字形后完全一致 87,839 项。733 个候选中 352 项通过全部已知脚本引用、同路径及字段核对。其余含共享歧义、缺少对象证据及“項煉”疑似误字。未穷尽字符串池，尚未逐项审定语义。清单见 artifacts/台服PVF国服译名-20261129/输入法修复包参考核对。无正式包、服务端或存档修改，无构建与部署。

### 11 月 29 日　同源 85A 中文按路径补译

- 以当前“龙之路10线与国服频道名版”及其 SHA-256 ed205d02…66ea7 为基线，在原生启用表内按完整表路径＋键匹配用户给出的“修复输入法问题”版，排除已单独修过的译文；同路径脚本存在时检查其实际文本引用。跨包字符串池依据同一脚本的字段或同文件内物品记录配对，要求全部消费者一致。扫描 230,894 个表键、402,567 个编译脚本。逐项结果见成品目录的对照与未采用差异清单。
- 成品 7,596 个表键和 35 个字符串池条目更新，覆盖 17 张文本表与 stringtable.bin。筛除参考包占位符、项链/发型等错误字形、不同业务条件或数字控制符。赛丽亚名称与任务标题、弹药专家、11线格兰之森及复仇反击说明分别回读，频道与势力战配置保持底包字节。脚本 _tmp/pvf-l10n-1129/ime_apply.py、ime_test.ps1；构建输出逐项解码和逆向还原校验通过，原生 CRC 全部 403,920 项及 24,354 次倍率验证通过。独立包与日志在 artifacts/台服PVF国服译名-20261129/同源85A逐路径补译版。无部署、无客户端操作、无服务端代码或存档改动。

### 11 月 29 日　同源 85A 逐路径补译版部署

- 使用 _tmp/pvf-l10n-1129/ime_deploy.ps1 独立备份并核对两端旧包，部署 7,631 处补译到正式客户端 Run/Script.pvf 与服务端 runtime85/Data/Pvf/Script.pvf。两端回读 SHA-256 均为 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。服务 PID 15652 热更新记录为 PVF_ACTIVE generation=6 channels=22，目录与 22 条频道监听通过检查。备份及清单见 artifacts/台服PVF国服译名-20261129/同源85A逐路径补译版/部署前备份-20261129-133249-578/部署记录.json。本轮按用户要求未启动客户端，未新建构建或操作角色存档。

### 12 月 4 日　单技能树遗忘契约与确认券通知

- 续做核对：11 月 29 日正式部署包与本轮实读 runtime85/Data/Pvf/Script.pvf 的 SHA-256 均为 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。此前工作区已有遗忘契约实现；_tmp/lethe-contract-wire.log 记录礼包 10086522 生效 604800 秒、双树重置、到期和购买确认券通过，夹具把 195 号物品放入隔离商城。
- 85A inter_update_one_day_lethe.cpp 的 Inter_UpdateOneDayLethe::dispatch_sig 只在试用备份成功时发送 NOTI180，技能树索引 -1 仅发 (2,1)，已开通双树发 (2,1)、(2,2)。确认分支走 handleRemoveOneDayLethePremium，通知 33 型权益零秒。现有 ServerHost 在激活、选角两个入口均固定发两条，确认券结束契约也进入激活通知分支。检查点：已补隔离回归，正在核对修复前结果，正式端与存档未操作。
- 修复前 --selftest-booster 在“购买确认券结束遗忘契约后仍收到技能重置入口”断言失败，见 _tmp/lethe-trees-1204-red-test.log。进一步核对 premium_lethe_skill_runtime.cpp 的 BackupSkill、skill_tree_param_runtime.cpp 的 SetSkillTree 以及 inter_load_etc_break_away_reward.cpp 的 ProcessOneDayLethe / 2ND。续期或已有试用备份的重登不触发新备份；选角时恢复未确认树发送 (1,树号)，确认树无此提示。inter_load_etc_dispatch.cpp 先发 CMD4 成功应答再执行 SetSkillTree。
- WorldPackets.cs 按角色开通的树和试用标志变化生成 NOTI180；NativeTownStore.cs 在选角事务内取恢复前后状态，ServerHost.cs 在事务成功后的选角或权益发放流程发送。NativeBoosterSelfTest.cs 沿原生礼包 10086522、隔离商城确认券 195 和 CMD4 验证单树首次启用只报 1、同角色续期时长翻倍且不再提示、同账号切至双树角色首次生成两条、单树重登不重复，以及两名角色离线到期后各自收到恢复提示。确认券仍发 NOTI66 零秒并清除备份，关闭时没有启用提示。
- 最终命令：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore；再串行执行 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll <专项> runtime85/Data/Pvf/Script.pvf，专项为 --selftest-booster、--selftest-premium-contract、--selftest-town。Release 零警告零错误，三项均以 0 退出。日志 _tmp/lethe-trees-1204-final-{build,booster,premium-contract,town}.log。隔离库标识分别为 c765b73bc0b540c6a97e47463bca9362、915d0d0c39924ceb9f5f4f4b46fa29ad、affaf6cb565445b4a3169cb030c19f1f。
- 本批仅验证普通频道。角色实机提示未验收；若契约期间 PVF 改动同一技能的学习费用，到期恢复是否与原端 BackToPre 按当前费用扣点一致，尚未做隔离差分。原端入口为 premium_lethe_skill_runtime.cpp 的 BackToPre 和 cuser_master_new_skills_runtime.cpp 的 master_new_skills。正式端未部署，客户端和实机存档未操作。

### 12 月 4 日　遗忘契约恢复技能费用（续做检查点）

- 已定位普通频道恢复路径。85A CPremiumLetheManager::BackToPre（0x85C3E2A）先执行 InitSkill，再交给 CUser::master_new_skills（0x866B53E）。后者从初始化的 SP、SFP 分别减去 calcUsedSP 的结果，各自最低为零，再还原备份技能槽。SkillSlot::calcUsedSP（0x86055EC）按槽 0–203 计算，排除当前职业及转职免费等级，费用由 calcReturnSpSfpPerOneSkill 决定。
- 模拟端 NativePremiumContract.cs 的 ResolveLethe 直接取两棵备份树的 Sp、Sfp。WorldState.GainSkillPoints 会向备份同步升级增量，但没有读取恢复时的技能价格。已确认实现差异；隔离 PVF 改价前后的实际余额尚待复现。下一步核对逐级费用、偷学和特殊点数分支，使用正常习得的技能分别验证两树，通过到期选角回读余额。此检查点只读源码并登记，未构建或部署。
- 隔离差分已复现。NativeBoosterSelfTest 通过 CMD29 正常学习技能 1 九阶与强化 210 一阶，CMD160 开包、CMD210 重置试用树；替换隔离 PVF 的普通和特殊学习价格后让契约离线到期，经 CMD4 选角。修复前实际仍为 4785 SP / 5 SFP，按当前两表应为 4740 / 3。初次夹具覆盖文件被 Windows 拒绝；释放隔离启动包句柄后复现，日志 _tmp/lethe-cost-repro-booster.log。原端 calcReturnSpSfpPerOneSkill 逐阶取价、应用职业适性与偷学倍率，再分别计入 SP 和 SFP；master_new_skills 各余额最低取零。检查点：恢复代码已接入，正在运行隔离回归。
- NativeCharacterSkillGrants.cs 复用当前 PVF 的职业免费等级和逐阶费用，按当前角色等级确定两种点数池；NativePremiumContract.cs、NativeTownStore.cs 将权益结算、选角与在线到期接到同一恢复入口。旧备份内的已学等级仍可直接恢复。原双树测试曾手填 55 级余额 200/3，现按该等级 PVF 初始点数建夹具，保留原有相等性断言。NativeBoosterSelfTest.cs 的新增差分用正常技能购买形成备份。
- 后续复现：只把两项价格切回原值，在线角色的技能槽不变，旧通知条件只比技能数组；数据库已还原 4785/5，缺少对应 NOTI19。见 _tmp/lethe-cost-notice-red-booster.log。ServerHost.cs 在试用备份结束时一并比较两树余额。最终专项已观察到客户端协议连接和 SQLite 都恢复 4785/5；第一轮离线改价的树为 4740/3，对照树为 4920/6。原包 runtime85/Data/Pvf/Script.pvf 的 SHA-256 为 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，隔离改价包为 837B9BF99EF998EA3C5E7F4DE18903019D540EF62B70B14EEC7BE6B5BEF171C1。
- 最终验证：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 为 0 警告、0 错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll <专项> runtime85/Data/Pvf/Script.pvf 依次执行 --selftest-booster、--selftest-premium-contract、--selftest-town-skills、--selftest-skill-reset，全部退出 0。日志 _tmp/lethe-cost-final-{build,booster,premium-contract,town-skills,skill-reset}.log。所有验证均使用隔离角色库，未部署，未操作游戏客户端及实机存档。
- 剩余：原端 master_new_skills 在恢复备份后调用 ApplyGrowthGiveSkills 补入缺失的转职或觉醒技能。契约期间完成转职任务并在普通频道到期，需要核对两棵备份树是否仍能得到新职业赠送技能。公平决斗技能树使用独立点数规则，本批只验普通频道。

### 12 月 4 日　契约试用期间转职和觉醒

- 当前工作区的 NativeGrowthQuestSelfTest 已有 7803、977、4730 三次成长任务的正常接取和交付。扩展该链，在每个任务前通过 CMD160 使用礼包 10086522，交付后断开，隔离时钟推到契约截止，再以 CMD4 选角读两棵技能树。先用正式源码复现：任务 7803 已完成，重登的第一棵树缺失 PVF 赠送技能 27（应为 1 级）；_tmp/lethe-growth-1204-red-growth-quest.log，标识 850fb65c9de3438cb04bbd4f08fbd3c2。输入 runtime85/Data/Pvf/Script.pvf，SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。
- 依据 cuser_master_new_skills_runtime.cpp 的 master_new_skills / ApplyGrowthGiveSkills，恢复备份后按现职业的技能组及可用快捷槽查找，已有技能保留，缺失才调用 growtype_skill。character_growth_tables.cpp 的 get_give_skill 在第一转职时读取职业赠送，已有觉醒时收集职业与全部已达觉醒阶段；不含初始技能组。NativeCharacterSkillGrants.cs 的原到期路径只恢复备份与点数。检查点：已接到既有 PVF 成长技能读取、等级计算和槽位分配，正在串行验证。
- 修复与复核：NativeCharacterSkillGrants 按 PVF 定义顺序枚举当前职业及已达觉醒阶段的赠送项，复用既有固定等级和槽位规则；恢复两树时保留已有等级与槽位，向空位补入缺失赠送技能。NativeGrowthQuestSelfTest 沿每个任务的 CMD31/33/34 验证交付、到期重登、两树所需等级及 NOTI19 与数据库一致。确认旧 NativeBoosterSelfTest 的觉醒女剑夹具以未转职技能写入，再直接设 grow_type=19。原先整棵树等于不完整备份的预期与原端补发规则冲突。保留该夹具输入，现逐项验证所有原槽位和等级，同时按独立的职业初始树验证新增 ID、等级及准确数量，并核对两树 SP/SFP。第一次修复构建中的旧断言失败记录为 _tmp/lethe-growth-1204-fix-booster.log。
- 最终命令：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 得到零警告、零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll <专项> runtime85/Data/Pvf/Script.pvf 串行运行 --selftest-booster、--selftest-growth-quest、--selftest-town-skills、--selftest-premium-contract，四项均退出 0。日志 _tmp/lethe-growth-1204-final-{build,booster,growth-quest,town-skills,premium-contract}.log。鬼剑士三次成长交付均已核对两树；76 条原包成长奖励布局另有静态遍历。其他职业未逐一做三次交付，公平决斗技能树未验收。未部署、未操作客户端和实机存档。
- 后续单机消耗品线索：NativeInventoryStore.PlanStackableUse 在已有 50 项有效期效果时拒绝新增。原端 cuser_continuous_item_runtime.cpp 的 _processEffectItem 将新效果先加入在线列表，UpdateEffectItemInfo 才按 50 项上限决定是否发存盘消息。尚需核对普通道具真实入口处的互斥与可达性、在线效果和重登结果，不能仅凭列表函数认定第 51 项必然可用。

### 12 月 4 日　宝藏猎人药剂与任务材料掉率

- 续查 50 项边界：CUser::use_stackable、CAlchemist::CheckUsableStackableItem、CInventory::use_item / try_use_item 的入口分别检查交易、特定药品互斥、冷却、背包位置和数量。_processEffectItem 更新在线效果，UpdateEffectItemInfo 在表长至多 50 时才提交保存；LoadEffectItemInfo 重登读取持久条目并过滤过期项。跨角色交接另走 GetContinuousItemInfo，尚无证据能将超限时的各条路径统一为“照常新增并持久化”。暂保留模拟端上限，未做原端超限实验。
- 在同一入口定位有完整证据的普通药品。生效包 stackable/professional/potion/ptn_treasurehuntersecret.stk（2600018）与 stackable/event/childrenday/ptn_treasurehuntersecret_event.stk（8078）均启用 [effect maintenance]，时长 1800000 毫秒。两者都没有经验倍率或属性变化段，旧 PlanStackableUse 拒绝；修复前 --selftest-inventory 经隔离副本 CMD44 使用 2600018 得到错误 19，日志 _tmp/quest-potion-1204-red-inventory.log。
- 85A cuser_quest_drop_leaf_runtime.cpp 的 GetQuestItemDropRate（0x85D12EE）按物品号和当前时间读取两种药效，命中任一时将基础概率乘以 (10000 + 配置值) / 10000，取整数；cuser_check_quest_monster_runtime.cpp 随后另加装备部分。expert_job_import.cpp 依序从炼金 [potion info] 的对应行写入同一配置，2600025 属于单独值；原包对应加成最后为 10000。检查点：已接普通使用和共享任务掉落入口，隔离测试进行中。
- NativeExpertJobCatalog.cs、NativeInventoryStore.cs、NativeQuestMonsterRewards.cs 读取同一资源代的炼金配置，接入道具使用和持有者自身的掉落判定；TutorialProgress.cs、NativeDeathTowerStore.cs、NativeTournamentStore.cs 传入结算时钟。NativePeriodExperienceSelfTest.cs 与 NativePvfRuntimeSelfTest.cs 核对业务读取。两种药均在隔离背包实际扣量，选角 NOTI174 读到各自的 1800 秒，任务奖励进库存，到期等值时使用基础概率。任务 201 的已接状态、任务材料表和发放药品为隔离夹具。原包 [potion info] 提供 10000，隔离修改到 30000；以 25% 基础率和相同随机序列测试，旧代实际按 100% 发放，切回的资源代按 50% 不发。验证专用包 SHA-256 分别为 227D525611806CA01D2D99C339E9607B35E228CACF61DB02DCE555EC29818FAE、921A57F756DCF4BE1AD9F54AAD7711EA86EF59D5306AB938EBC5380C71084ABB；正式 runtime85/Data/Pvf/Script.pvf 为 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。
- 验证命令：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，随后以 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 串行运行。inventory、quest、profession、death-tower、tournament-wire 通过（_tmp/quest-potion-1204-wire-*.log）。补充换包判定后 inventory 和 pvf-runtime 通过（_tmp/quest-potion-1204-final-*.log）。收紧炼金配置缺失的错误处理并复用进副本夹具后，最终构建零警告零错误、inventory 通过，标识 5db2dacc4be34fa283d31bed4444c23b（_tmp/quest-potion-1204-checked-{build,inventory}.log）。首次修改时局部变量重名的编译错误已更正。正式 PVF、游戏端及实机存档未操作，未部署。
- 下一项单机入口：2600025 位于 stackable/professional/potion/secret_reinforcement.stk，类型 [expert town potion]，有效期 1800 秒。原端 item_upgrade_proc.cpp 在普通强化判定读取此效果及 GetItemUpgradeSuccessRate；后者使用 [potion info] 的独立值。当前 NativeTownEconomyStore 的强化概率已读称号，需沿城镇服药、强化、到期核对药效以及强化券适用范围。79 型会员的任务材料加成另有原生分支；不与本轮炼金配置混算。

### 12 月 4 日　城镇强化药剂与强化券

- 续查 2600025。正式包 runtime85/Data/Pvf/Script.pvf 的 SHA-256 为 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。强化秘药的城镇类型和 1800 秒期限来自 stackable/professional/potion/secret_reinforcement.stk；expert_job_import.cpp 从当前炼金脚本 [potion info] 的本物品行取独立万分比。GetItemUpgradeSuccessRate（0x85D1360）除以 10000；item_upgrade_proc.cpp（0x854755A）先应用频道效果，再应用有效药剂，最后处理称号，使用 100000 档比较。item_upgrade_main_proc.cpp 普通强化、增幅、便携器共同调用此入口，定级券另以 99 为随机上限抽券面概率。
- 原有 --selftest-town 覆盖普通、增幅、定级券和保护券，但未用药。新增隔离连接在城镇 CMD44 使用 2600025，原先收到错误 19，日志 _tmp/reinforce-potion-1204-red-town.log。NativeExpertJobCatalog.cs 保存强化药专用配置，NativeInventoryStore.cs 接通已知药效和原有持久期限，NativeTownEconomyStore.cs 在普通概率分支读取当前角色药效并使用本次请求绑定的资源包。Program.cs、NativeEquipmentUpgradeSelfTest.cs 复用正规城镇连接、原有事务和测试抽数入口。检查点：正在串行验证原价阈值两侧、隔离 PVF 热换、两种强化路径、券面阈值和期限边界。
- 隔离验收：CMD44 在城镇消费一瓶，CMD4 重登后 NOTI174 返回物品号和 1800 秒。原包炼金值 100 在十万档降低 1000，普通 +7 的失败阈值由 20000 降至 19000；抽数 18999 降到 +4，19000 升到 +8。将隔离炼金值改为 2000 后，独立断言阈值为零时不抽数，同连接 CMD80 成功回包的 7→8、原格号及剩余材料与 SQLite 一致，金币按本次 PVF 扣除。普通增幅同样受药效影响；固定增幅券仍使用上限 99，60% 券在抽数 60 时失败。药效截止秒的原抽数重新失败，再次选角无效果通知条目，存档期限已清除。隔离包 SHA-256 A2771D3262BAF6578017504F0E8BC0E532A49E268AE5D61EB9EF351C5E1E1CE8。
- 构建命令 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore。使用 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 依次运行 town、inventory、profession、global-effects，全部退出 0，日志 _tmp/reinforce-potion-1204-verify-*.log。增强回包、零阈值和到期重登断言后，最终构建零警告零错误，town 通过，标识 cf16981bc0ed4fdaadd9d7d1bbf8ae75，日志 _tmp/reinforce-potion-1204-final-{build,town}.log。未部署、未操作游戏客户端或实机存档。
- 下一单机入口：原包 etc/newcashshop.etc [premium] 商品 510409 的目标 2660408 为 drawonly_growth 且 sticker=99；活动任务或礼包中实际期限物品应按 etc/premiumlist_new.etc 第 79 型的 1/3/7/15 天条目核对。枚举 stackable.lst 得到这四个物品号的 159 处整数引用（包含礼包 2660412 内 2660409），尚未逐一确定所有上架或任务来源。可从真实礼包开始核对领取、账户期限、经验/任务材料/独立掉落三个收益和重登到期。当前 SupportsCheckout 不接受 79 型。

### 12 月 4 日　背包开成长契约与副本收益

- 复核上批线索：2660412 是 [cera package]，其商城结算与 [usable cera package] 的 CMD516 不同。沿 stackable.lst 找到真实背包 CMD160 入口 690001347（tw_grow_contract_3_day.stk），[etc] 奖池只含一份 2660409，79 型三天权益。未改输入物品定义。原实现因 SupportsCheckout 排除 79，通过 CMD160 返回 19，日志 _tmp/growth79-red-premium-contract.log。690001348、690001349 是七天与十五天变体。
- 原端权益：user_premium_load.cpp 的 [bonus exp]、[quest item drop rate]、[independent drop rate] 属于当段类型。cparty_sum_gained_each_exp_runtime.cpp 和 cuser_quest_reward_runtime.cpp 取基础击杀、基础任务经验乘百分比；任务先加契约经验再应用惩罚。cparty_clear_reward_runtime.cpp 和通关明细单列 premium_exp_rate，NOTI37 的周末加成后另有会员经验证明字段。CUser::CheckQuestMonster 对会员任务材料执行配置值整数除以 100 后乘基础率，当前 20 在此分支给零。battle_field_die_mob_runtime.cpp 的 setPremiumDropRate 排除远古、异界、绝望塔、血战与地狱；怪物专属生成时 generator_data+8 是 monster_kind，independent_drop_generator_runtime.cpp 仅对值 3 且权重总和为正的掉落列表乘人数档。
- 检查点：已接账号期限、背包开箱、经验和掉落规则；最初开箱/同账号重登/旧代 20% 与新代 40% 通关收益/到期已通过。正在验证真实任务交付、击杀和独立掉落的差分，尚未部署。
- 变更文件：NativeCeraCatalog、NativePremiumContract、LocalStore 处理原包 79 型定义、开包账户期限与按当前时间查权益。NativeDungeonEconomyRules、TutorialProgress、NativeSoloClearPlan、DeathTowerReward、NativeQuestRewardRules、NativeQuestStore、WorldPackets 和 ServerHost 将各自已确认的经验基数和会员明细接入原业务事务；含死亡之塔的世界地图使用原生击杀经验排除条件。NativeQuestMonsterRewards 接入会员材料率；NativeMonsterDropThresholds、TutorialRun、NativeTutorialMonsterDropGenerator、NativePartyDungeon、ServerHost 传递在场的有效权益人数，由本局 PVF 决定对应人数档。专属掉落分支不修改原表或随机抽取次数。
- Program、NativeGrowthContractSelfTest：开包失败已在修改前复现。--selftest-premium-contract 验证三天盒实际发 NOTI66、已用格重放失败、换角 CMD4 恢复账号期限。在隔离包追加任务 201 的 25% 怪物材料和哥布林权重掉落表，旧代经验 20%、新代 40% 分别生效；同一随机序列下材料配置 20 和 300 分别错失和命中，专属掉落在三号怪生效、普通怪不变。真实任务 201 的接取、提交经验与 NOTI37 对齐；击杀经验单独回读入库。初次专项把任务经验通知放在 CMD34 回复之后等待而超时，核对 ServerHost 实际发送次序后从该回复前已收帧中核验，见 _tmp/growth79-routes-premium-contract.log、_tmp/growth79-verified-premium-contract.log。当前继续核对多盒续期及截止通知。
- 同账号同一有效期用 690001347、690001348、690001349 依次开箱，三天、七天、十五天累计 25 天。确认最后一秒通关加成有效，截止时在线 NOTI66 的 79 型为零秒，账号查询和收益回落。CMD34 的经验总额、在其之前发送的 NOTI37 会员明细和 SQLite 都已核对。原活动 event/tw_senseofchoice.evt 的 [choice info] 中有 690001347，日期行属于历史活动；此次礼盒放入隔离库存测试，没有把该活动记作当前获取途径。单人加成和掉落覆盖普通洛兰；多人档位、特殊副本加成和 1 天随机箱未一一实机验证。
- 当前部署 PVF SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，专项隔离改表包 21459B60D46B052D981E4B0724966316DE605630F481E6246CF5C30DDD78CCB7。构建命令 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，执行 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf，premium-contract、quest、booster、death-tower、pvf-runtime 均退出 0，见 _tmp/growth79-verified-*.log；--selftest-open-cera-package 也通过，见 _tmp/growth79-exp-open-cera-package.log。25 天续期验证日志 _tmp/growth79-final-premium-contract.log。--selftest 在当前单机版止于固定原服组一 31 线断言（_tmp/growth79-foundation-selftest.log）；另用部署前 98 线备份进行全量验证。
- 12 月 5 日续验：同一 Release DLL 对 11 月 29 日单机部署前备份 artifacts/台服PVF国服译名-20261129/单机部署版/部署前备份-20261129-032433-019/服务端原包.pvf（SHA-256 B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）运行 --selftest 全量退出 0，日志 _tmp/growth79-original-selftest.log，标识 ff20577392b744378cdef068102bff73。保留当前单机排线及原断言。额外加入开包落库故障后的同帧重试，并在已持有权益却缺失当前 79 型规则时显式报告 PVF 缺项，最终专项在跑。
- 下一条普通单机掉落线索：当前 etc/independent_drop.etc 实际含怪物 50071 → 装备 27111、56116 → 34003、56117 → 27564，三件装备在原包均声明 [sealing]。NativeTutorialMonsterDropGenerator.AddSelectedItem 会过滤该附着类型；后续核对原端实例化、封装标志、地面展示、领取和保存，避免重复验证会员倍率。
- 最终 Release 构建 0 警告、0 错误，现行单机 PVF 的 --selftest-premium-contract 退出 0。SQLite 注入失败时礼包仍在、账号无 79 型；撤掉故障后同一 CMD160 帧成功，仅扣一件、期限只登记一次。日志 _tmp/growth79-commit-recovery-{build,premium-contract}.log，隔离标识 390877ac53c54a929187b0584c384e6c。整批未部署、未启动游戏客户端、未改正式存档。

### 12 月 5 日　怪物独立掉落的封装武器

- 生效 PVF 在 etc/independent_drop.etc 将 50071 对应 27111、56116 对应 34003、56117 对应 27564；三件均为 [sealing] 武器，无 [random option]。三个普通难度原始概率分别为 46、110、0（百万档）。为确定性回归，仅将隔离包中三条记录的普通难度概率改为 1000001，并把对应怪放进隔离教程房间。原实现 CMD39 后 NOTI38 没有 27111，日志 _tmp/sealed-independent-1205-red-sealed-drop.log，标识 c9ca05238db448e1b534a38aca39cfb6；原来的随机魔法封印专项在同轮仍通过。
- independent_drop_generator_runtime.cpp 的 generateIndependentItem 按条目命中后调用 create_item(1,item,1)。item_list_create_item.cpp / item_list_pvf_runtime.cpp 先设置传入 add_info 再调物品原型；item_prototype_lifecycle.cpp 的 CEquipItem::make_item（0x851098A）用 get_rand_int(0) 重写该值、设置 attach_type 3 的封装标志并分配实例 ID。inven_item_runtime.cpp 的 set_add_info 为直接赋值。随后 type 1 才判定增幅并抽取耐久。此前 11 月 19 日记录中的 add_info=1 是创建输入，不能作为指定装备的最终实例字段。
- NativeTutorialMonsterDropGenerator.cs、NativeItemFactory.cs、WorldState.cs 接通指定装备的封装、附加值与地面布局。明确指定原型的创建路径不再使用随机候选池的 special monster drop 标志过滤。Program.cs 和 NativeNetworkEquipmentPickupSelfTest.cs 扩展 --selftest-sealed-drop，逐件用 CMD39、CMD43 和重新选角回读核对。检查点：正在运行封装、普通装备、物件、深渊及 PVF 热换回归。
- 另从回房协议发现 NOTI29 的旧验证拒绝任意非零 SealState。用保留拾取前实例字段的房间记录复现（_tmp/sealed-independent-room-red-sealed-drop.log）。85A battle_field_packet_runtime.cpp 的 PutItem 只序列化动作、地面 UID、物品号、附加值、耐久及显示增幅。WorldPackets.cs 允许封装装备生成这条记录。隔离验证对照 NOTI38/NOTI29 的 UID、物品号、附加值和耐久，并验证 NOTI13 的原槽和封装字节，以及 SQLite 中的逐件实例和唯一 ID；房间重发为序列化验证，拾取和重登走加密连接。普通怪物独立表共 57 条直接装备记录、24 个有效怪物编号、55 种装备，全部为 [sealing] 且单人抽数及命中上限均为 1；回归抽取其中三条。未调整实包概率。
- dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，随后用 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 串行验证。sealed-drop、equipment-wire、object-drops、active-hell、pvf-runtime 通过（_tmp/sealed-independent-1205-fix-*.log）；包括 NOTI29 修正后的 sealed-drop、wire 通过（_tmp/sealed-independent-1205-final-*.log）。补入原型随机值和选角背包字段的独立断言后，最终 Release 零警告零错误，sealed-drop 通过，标识 884b4dfc669d4464af7873f0cc50bfcf。正式源包 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，专项隔离包 817F33EC67B2B091EBAFA1FCD186845DF4EE257DF9267D61A39A2546E5882DD4，日志 _tmp/sealed-independent-1205-checked-{build,sealed-drop}.log。检查点：兼容 98 线原包的 --selftest 全量正在运行。
- 剩余：主动深渊组末的 CMonsterDrop_Hell::generateSpecificItem 同样进入 create_item(1,item,1)，NativeItemFactory.CreateHellEquipment 的非宠物装备分支仍显式传入附加值 1。已有 NativeOrdinaryHellMapSelfTest 覆盖组末装备数量、领取和宠物背包，尚未核对普通深渊装备的原型随机值。另查本包 etc/worlddrop.etc、etc/worlddropwararea.etc：正权重物品分别为 100 种、2 种，均为堆叠物，暂无该两表直接发装备的原包样本。
- 最终全量：同一构建执行 --selftest，使用 artifacts/台服PVF国服译名-20261129/单机部署版/部署前备份-20261129-032433-019/服务端原包.pvf（B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38），退出 0，NATIVE85_FOUNDATION 通过，标识 f85e9513618d46b4973fc3a81c66d2ad，日志 _tmp/sealed-independent-1205-checked-foundation.log。工作区 diff --check 通过；发布、客户端、正式角色库均未操作。

### 12 月 5 日　主动深渊组末装备实例

- 入口是普通副本主动深渊的封印组末击杀。85A item_generator_hell_party_runtime.cpp 的 CMonsterDrop_Hell::generateSpecificItem 调用 create_item(1,item,1)；item_list_create_item.cpp 先设输入值，随后 item_prototype_lifecycle.cpp 的 CEquipItem::make_item 用 get_rand_int(0) 生成附加值。增幅抽取和装备耐久抽取在原型创建之后。现有 NativeItemFactory.CreateHellEquipment 对普通装备把输入参数 1 当作成品字段，而宠物装备已走默认原型工厂。
- 修复前沿原有隔离封印房 60020 的组末击杀、地面登记与拾取复现：8 件装备中，六件普通装备 2274110、2253110、39375、2223110、2251110、11265 回读的附加值全为 1；两个宠物装备的原断言通过。日志 _tmp/hell-instance-1205-red-active-hell.log，标识 092a6c3fdb49458fabbd134ef1de5d08。
- NativeItemFactory.cs 在深渊装备分支交由 CreateDefaultCore 写入随机值，保持未开启的随机词条、增幅及耐久的原有流程。NativeOrdinaryHellMapSelfTest.cs 对照掉落行、拾取后 SQLite 原实例及再次选角收到的背包记录，核对格号、物品号、附加值、属性、耐久和封装标志。以种子 1 独立核对原型首抽 1804289383。测试沿用原有两名受掉落限制的组员和隔离概率表，宠物装备另按原有宠物栏断言核验。正式 runtime85/Data/Pvf/Script.pvf 的 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，隔离包 677E7B45E93F14C92CC501AE56946E79EE2DCAC36E27D60FE7224FD40811F399。
- 检查点：Release 构建及 --selftest-active-hell、--selftest-sealed-drop、--selftest-pet-equipment 已通过，日志 _tmp/hell-instance-1205-checked-*.log。最后固定封印组物品工厂种子，再次核验专项，未部署。
- 最终验证命令：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf。修复后 active-hell、sealed-drop、pet-equipment 全部退出 0；固定工厂种子后的最终构建零警告零错误，active-hell 退出 0，标识 2c7eded89c034ec0bb3f608785b24a97，日志 _tmp/hell-instance-1205-final-{build,active-hell}.log。同轮六件普通装备通过原型附加值、地面行、领取、重新选角检查，两件宠物装备仍进入宠物栏。未部署，未启动游戏客户端或操作正式角色库。
- 下一处正常入口：普通背包与已穿戴装备相互交换时，原端 cinventory_move_item_runtime.cpp 的两个方向都会对即将穿戴的随机词条装备检查 random_option_.empty()，空时返回 17。当前 LocalStore.MoveInventory 的 FitError 调用原型 EquipError，尚待用真实未解封实例核对失败状态、原槽保持，以及解封后是否能穿戴。备用装备栏另有独立 owner。另查当前装备索引中非零 [usable period after unsealing] 仅见 26075（一日称号）；原端普通与备用穿戴路径有独立时间写入，不能仅据标签名称认定只能写一次。

### 12 月 5 日　魔法封印装备的普通穿戴资格

- 复核 85A cinventory_move_item_runtime.cpp 的主背包→已穿戴与已穿戴→主背包交换：IsEquipable 成功后才检查即将穿戴的随机词条装备，词条为空返回 17。item_option.cpp 的 RandomOption::empty（0x822ABD0）只取第一条，RandomOptionField::empty 由 option_index_ 为零决定；备用装备的 CExpandEquipslot::Move_Item 有独立实现。原有 CMD398 也走此空值规则。
- NativeOptionResetSelfTest.FirstRoll 复用原包魔法封印左轮 2200103（枪手、15 级、[sealing]、[random option]）和现有解封费夹具。修复前等级不足返回 14；升到装备等级后，以未解封实例从主背包请求交换，CMD19 本应返回 17，却成功交换。见 _tmp/unopened-equip-1205-red-option-give.log。NativeInventoryStore.MoveInventory 在穿戴资格校验之后、普通双向交换提交之前按首词条判定。检查点：正在核对两种方向、旧存档显式空首条、正常 CMD398 解封、实际穿戴和重登。
- 最终：CMD19 未满足等级条件时为 14；已达等级、词条未开启时两个方向都为 17，背包和穿戴的两项记录逐字段一致。旧文档即使含第二条词条及种子，第一条编号为零仍被拒，原记录保留。按当前隔离 PVF 的 37 金币费用经 CMD398 解封后，反向 CMD19 成功穿戴；重登确认新武器保留实例编号、耐久、词条且物理封装状态已解除，换下的武器回到原背包格。普通物理封装和随机词条开封各按其原入口处理。
- 命令 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，随后 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf。option-give、option-reset、equipment-wire、equipment-set、inventory 全部退出 0，Release 零警告零错误。正式输入包 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，日志 _tmp/unopened-equip-1205-checked-*.log，穿戴专项标识 8abc324bad4546968130eebd61940c6f。未部署，未操作客户端及正式存档。
- 剩余：原版 CMD398 卷轴分支存在 2600460、2600461、2600462、2600546 四种实际道具，炼金表按索引 0–3 分别限制 30、50、70、80 级。原版先查卷轴合法性再查价格表，随后生成词条、扣卷轴；当前实测的是金币解封。后续沿背包卷轴、等级边界、免金币、失败回滚和重试做专项。
- 解封专项的隔离 give.pvf SHA-256 为 C9703CA3592E960BEAE5BD1EA2999B495D2C7B9791F244487662F4FF610EDE19（保留的修复前夹具，同一输入和构造规则）。

### 12 月 5 日　四档解封卷轴的适用等级与回执

- 续做核对：生效包的 2600460、2600461、2600462、2600546 分别使用卷轴索引 0–3，原包对应上限 30、50、70、80；左轮 2200106、2200110、2200114、104000034 分别恰好达到这四档。[break seal cost] 各原价 200、520、1000、1300。packet_dispatcher_unseal_random_option.cpp 的 _check_unseal_scroll_item 在查询 [break seal cost] 前判空格、物品类型、卷轴索引和目标等级，合法卷轴消费后依次发送卷轴更新、余额更新、CMD398 成功、目标更新。expert_job_import.cpp 对重复索引返回失败，合法等级以 uint16 保存。
- 检查点：新建 NativeUnsealScrollSelfTest 并接入现有 --selftest-option-give，使用隔离角色四把未开启的真实武器及对应卷轴，正在复现价格缺行与空卷轴格并存时的错误优先级，随后验证换表、失败回滚及重登。
- 修复前复现：隔离删除 80 级左轮的价格键后，以空格 120 当卷轴，期望 21，实际 17，见 _tmp/unseal-scroll-1205-red-option-give.log。NativeUnsealOptions.cs 改为先检查卷轴和目标等级，仍要求价格配置有效，生成词条后才进行实际扣除。用另一个隔离包把炼金索引 1 改为 0，复现旧代码接受重复索引，见 _tmp/unseal-scroll-1205-reload-red-option-give.log。NativeExpertJobCatalog.cs 按原生导入器拒绝重复项与截断项，写入等级遵循原生 ushort 转换。坏候选被拒后旧租约仍读到 30/50；下一份合法配置可发布并读到 29。
- 验证结果：四个上限分别降一级，同一连接全部返回 17；换回原包后四把原装备均在等级等值时解封。每次只扣一张，余额不变；分别核对有余量和耗尽时的卷轴更新、余额更新、成功回包及装备词条更新，再次请求返回 19。首件注入写库失败，物品完整回滚，原帧重试成功；重登背包与四件已提交实例相符。卷轴和未开启武器从正常拾取存储入口放入隔离背包，本批不计为卷轴制作验收。
- dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 串行执行 option-give、option-reset、profession、inventory、equipment-wire，均退出 0。日志 _tmp/unseal-scroll-1205-final-*.log；主专项标识 1efb3adb174c4d1694e0eb6ac643d799。正式输入包 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，缺价夹具 4352200BFACB5A5783681584169550EF6C06D1C034D6959B029FEA79FECCE742，四档各降一级夹具 6A06B6220731F93AD580C71FD5C9FBEEF8E9227305A1162DB6249A1E83EFE361。git diff --check 通过。未部署，未操作客户端和正式角色库。
- 下一处正常获取入口：前三档配方 2600489–2600491 分别出现在 alchemist.exj 的 [items]，槽 59–61、需求炼金等级 3/6/9，每次成功产量由配方 [int data] 给出；第四档 2600575 虽有脚本和产物 2600546，在当前炼金 [items] 中无记录。需按实际配方来源核对学习、制作和成品使用，不应据脚本存在推定四档都能学习。

### 12 月 5 日　解封卷轴图纸与炼金装备增产

- 生效包 itemshop/itemshop.lst 的 6 号 magic1.shp 实际上架 2600489 和 2600490，物品 PVF 定价 40000、100000 金币。第三档 2600491 登记在炼金技能表，但当前 itemshop.lst、n_quest/quest.lst 和 stackable.lst 索引的脚本没有发现其直接发放；第四档 2600575 只有脚本，无炼金登记。CCharacExpertJob::learnRecipe 先查登记索引，再按学习所需等级和角色副职业等级 +2 判断，成功登记后 SendExpertJobInfo。产出五张来自各自配方 [int data]。
- 440352 辅助装备原包 [expertjob only] 为炼金 9 级，[prof result variation] 为 5、200。原端 equipment_script.cpp 依序 ScanFloat，CInventory::GetExpertJobCompoundResultVariation 累加穿戴且满足副职业限制的装备两项值。CUser::compound_item 先按所有尝试均成功且触发额外产量预估背包；任一产物非堆叠或上限为 1 时不增产。每次成功只判定一次，产量增量先对单次基础数量乘浮点倍率并截断，再按触发次数累加。CMD238 在成功、失败次数后另写一字节触发次数。
- 修复前已用真实 CMD21 买第一档并经 CMD44 学习，隔离将 440352 触发率设 101、仍为原 200% 产量。两次制作均成功，预期 20 张和额外触发 2 次，实际 10 张、触发 0，见 _tmp/scroll-craft-1205-red-profession.log（dfba843c707642ab91af9f65da22f5ed）。检查点：NativeItemCatalog、NativeExpertEquipment、NativeRecipe、NativeCraftPackets 接入装备配置、最大产量容量检查、实际产量与回执；Program 和 NativeScrollCraftSelfTest 正在验证购图至解封、改表和写库失败。
- 来源追查结果：第三、四档都在 etc/worlddrop.etc 中有正权重。未改该表，测试分别以 61 级怪、种子 105829 命中图纸 2600491（门槛抽数 4569，权重抽数 12845），以及 71 级怪、种子 73184 命中 2600575（3621、12854）。通过正常掉落生成器、地面登记与拾取事务入包。CMD44 成功登记第三档；第四档因不在炼金 [items] 返回 13，保留图纸。前两档由 CMD21 在 6 号商店购买，合计扣 140000 金币。角色的专业等级、穿戴 440352 和制作材料为隔离夹具。
- 差分：原包正常产量每次 5 张，原版 440352 配置为 5% 概率、200% 产量。隔离固定成功与增产触发，首次批量成品 20 张；同连接改产量为 150%，每次额外 2 张，两次共 14；再关闭触发则共 10。原有费用、材料按尝试次数扣除。第一批在只能容下 10 张时拒绝（100），写库故障时回滚材料、产出和熟练度，原帧重试成功。各档成品通过 CMD398 分别解封对应等级的装备，重登确认登记槽 59–61、卷轴余量、余额和装备。以现有索引另查 440354 有控偶师同类增产字段，未逐件做控偶制作专项。
- 命令 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，随后以 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 串行核验。profession、expert-modifiers、craft、commission-enchant、option-give 均通过，日志 _tmp/scroll-craft-1205-verify-*.log；更新单次产量取整断言及实现后复核 profession、craft、expert-modifiers（_tmp/scroll-craft-1205-final-*.log），最后加入原包世界掉落来源的 profession 退出 0，Release 零警告零错误，标识 6be9546907f646bf9726413ba6824c39，日志 _tmp/scroll-craft-1205-world-{build,profession}.log。正式输入 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A；隔离初版 BF4C24D8744ECFC2069455D37B9B736F30C5FC76F44F1265F7AD0C1A4AFFCAFE；隔离关闭触发后的包 F15BF96FA854D665DEBDD51295813B25BA26E0116CEBB8F4EA31A60DABF9EBB6。未部署、未启动客户端、未操作正式角色库。
- 下一条单机入口：原包辅助装备 440353 含 [prof disjoint result variation] 10。expert_job_disjointer_runtime.cpp 从机器主人穿戴装备取得 GetExpertJobSelfDisjointResultVariation，当前 UseDisjointMachine 的材料生成传入机器等级与自用标志。需沿单人摆机、自用分解、产物和耐久入库核对具体作用项。当前原包字符串表没有 [prof disjoint big win rate]，不把该独立字段视为 440353 的效果。

### 12 月 5 日　分解师辅助装备的分解机产量

- 生效包 equipment/character/common/support/support_440353.equ 的 [prof disjoint result variation] 为 10，[expertjob only] 要求分解师 9 级；原包仅查到这一个带该增产标签的装备。equipment_script.cpp 以 ScanFloat 读取。inventory_event_items.cpp 的 GetExpertJobSelfDisjointResultVariation（0x850CB94）按机器主人已穿戴普通装备槽和本人副职业资格累加。expert_job_disjointer_runtime.cpp 的 get_disjoint_result_（0x85D234A）在各材料分别确定后，逐项增加截断到整数的数量乘百分比，付费顾客的产物也看店主装备；自用追加材料及自用大成功率另有 owner_request 判断。
- NativeMachineSelfTest 沿既有 CMD234 实际摆机、CMD235 主人自用及他人付费分解。目标为原包武器 27111；隔离修改二级机附加材料两池的第一项选择权重和除数，固定选择 3167×15，并固定主人自用奖励 2610045×11，以区分逐项取整和总量取整。低于职业要求时的机器产量作为基线。修复前 9 级店主自用基础晶块应为 183，实收 167，日志 _tmp/machine-output-1205-red-machine.log（acd3be3228fd477e98d21a25913d15f1）。
- NativeItemCatalog、NativeExpertEquipment、NativeMachineDisassembly、NativeDisjointMachineRules 对应装备导入、店主属性和产物逐项调整。检查点：正在核对原包加成、自用与付费结果、同一摆机时换 PVF，以及重登入库。
- 验收：低于要求时三项为 167、15、11；达到 9 级后，[prof disjoint result variation] 10 得到 183、16、12。收费服务只向顾客发放前两项并扣 13 金币。机器保持摆放，隔离热换为 25% 后，自用为 208、18、13，逐项比对 CMD235、库存增量、机器耐久和重登。最初故障夹具拦截了所有角色文档更新并影响验证读取；改为只在耐久减少写入时触发。注入失败后原装备、金币、熟练度、耐久和材料均保留，同一帧重试成功。
- 验证命令：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf，machine、disassembly、profession、expert-modifiers 均通过（_tmp/machine-output-1205-checked-*.log）。最终 Release 零警告零错误、machine 通过，标识 babaab7a1bdb491aa9f19323a85aa9f4，日志 _tmp/machine-output-1205-recovery-{build,machine}.log。正式输入 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A；隔离初版 4D33B9C0724F88A93976B707598AAA7D90855F2A0A0C03DFE9F2CC66960E8FF4；换版 30C467CD99970F44D4B50A4C19E0A26A6C16915C07CC5AC671E015DCA6E13FAB。未部署、未操作正式客户端或角色库。

### 12 月 5 日　分解机开店期间的拒绝通知与关闭

- CDisjointer::OnStartMission 先检查非店主请求人的余额，再调用店主 CheckMoney(收费额)，即使自用也检查金币接收上限。此检查失败先向店主发 NOTI203(0,10)，再由 OnCloseMission 向区域发 NOTI217 并注销机器，随后请求人收到 CMD235 错误 10。若只是开市机器耐久为零，则店主先获 NOTI203(0,189)，请求人获错误 189，该拒绝分支不关机。
- 修复前隔离测试用达到等级金币上限的店主自用，CMD235 返回 10，但店主未收到错误或关机通知，见 _tmp/machine-fee-cap-1205-red-machine.log。NativeDisjointStore.cs 利用既有机器管理和区域通知，ServerHost.cs 为当前连接在失败回执前发出应有的通知，避免由队列重复发送。NativeMachineSelfTest.cs 用开店后置零的隔离耐久验证顾客请求与店主自用的错误归属，再同时设置钱满和耐久零，确认 10 优先、物品/耐久/余额不变、顾客 CMD241 查询已注销机器返回 19。
- 同一原包与上一批的隔离 PVF，dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf，machine、private-store 均退出 0。日志 _tmp/machine-fee-cap-1205-fix-{build,machine,private-store}.log，主专项标识 44e717fe27e14511bf35b10588e05264。未部署，未修改实机存档或启动游戏客户端。
- 下一处单人共用机制：原端 expert_job_runtime.cpp 的 CExpertJob::IncreaseExpertJobExp 接收新的累计熟练度，先限制到 PVF 经验表末值，再按角色等级及副职业等级边界决定能否跨档和发出升级通知。核对目前分解机、配方制作、附魔分别直接写累计经验；需沿正常入口验证临近上限和跨级时的持久化、通知及重登。保留先前各专项对基础经验与随机增量的结论。

### 12 月 5 日　副职业熟练度上限与等级通知

- 85A expert_job_runtime.cpp 的 CExpertJob::IncreaseExpertJobExp 先以当前职业 [expertness exp] 最后一项限制累计经验，按 CUser::GetCurExpertJobLevel、当前档边界和 [expertjob level limit] 判定升级；相同副职业等级但恰到经验边界、角色等级等于表内门槛且当前非 11 级时另有升级通知分支。普通增长给本人 NOTI2，升级后另发双树 NOTI19 及 NOTI21。cuser_runtime_state_accessors.cpp、quest_skill_expert_job.cpp、userquest_leaves_runtime.cpp 对应等级换算及任务包。分解机、附魔和专业配方原端均调用此公共入口。
- 此前模拟端三个事务分别直接累加经验。隔离炼金师 20 级、熟练度 448，两次正常制作链中的边界用例以一次制作应保存 449；修复前实际保存 458，且没有角色经验通知。见 _tmp/expert-exp-1205-red-profession.log，标识 f4453beae2194b21b76451ba66fdc947。检查点：已接公共计算与双技能树持久化；制作、分解机及附魔按提交结果发送，委托按报价所绑定的资源生成技能/任务包。首次联查四项通过，继续验证远端店主与附魔师收到的通知以及改表边界。
- 改动 NativeExpertJobCatalog、NativeRecipe、NativeMachineDisassembly、NativeCommissionEnchant 和 Runtime 的 ServerHost、NativeDisjointStore、NativeEnchantmentMission、NativeDungeonPublication、NativeWorldSessions。一次成功制作（包括批量）只结算一次累计经验；分解按机器主人结算；委托附魔按附魔师结算，回执使用提交后的实际经验。达到上限的无变化操作不额外发熟练度通知。旧存档沿已有字段读取，未改库结构。NativeProfessionSelfTest、NativeMachineSelfTest、NativeCommissionEnchantSelfTest 覆盖本人和异连接的实际收包。
- 隔离结果：20 级炼金师从 448 增至 449 后停止，再制作不重复发通知；30 级同起点可到 458 并得双树技能 193 等级 3。原端同档恰到边界的通知分支亦通过。85 级角色只积至该表最大值 2564。改隔离角色门槛表中第 3 档为 20，同连接的新制作允许跨档，重登确认双树和总值。付费分解将 2053→2055 的第 10 档技能 194 和通知交给店主；普通委托附魔将第一档升至第二档，技能 191 和回执给附魔师。委托写库故障回滚经验与材料。首次换包断言收到了热更的独立 NOTI19，补入换包应答屏障后再观测制作通知，见 _tmp/expert-exp-1205-pvf-profession.log 和 _tmp/expert-exp-1205-final-*.log。
- 同链补查：原端 cuser_exp_sp_leaf_runtime.cpp 在人物升级时以原累计值再次调用 IncreaseExpertJobExp。修复前隔离角色 39 级、炼金 899 熟练度，普通 CMD30 使用经验书跨至 40 级后未得两树 5 级技能，日志 _tmp/expert-character-level-1205-red-profession.log。NativeExperience.Add 在人物实际升级后调用同一入口，复用既有升级通知。检查点：正在运行带经验书的最终回归和参考包全量。
- 最终 39→40 的 CMD30 通过：累计熟练度仍为 899，角色等级门槛解开，两树技能 193 都升为 5，实际收到对应 NOTI19；不是选角时才补写。Release 构建命令 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，0 警告、0 错误。使用 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 依次运行 profession、machine、commission-enchant、expert-modifiers、craft，五项退出 0，日志 _tmp/expert-progression-1205-checked-*.log。主专项标识 4973e9f742c246a6bf63dcee6c9ff913。正式输入 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A；隔离炼金成功率及经验表包 32F74EBCC483AE35128C83807E1C60433C6D9A4F61D6DE414F295E96643B3AFC，改角色门槛包 248115C4A9C154C59C54806FAD7F16D875A14513EB3CFFE61FBB447479D2FCF8。未部署，未操作客户端和实机存档。
- 下一条单机道具入口：当前 stackable/professional/potion/blessing_sacred.stk 为物品 2600020，[cool time] 为 1200000 毫秒。CAlchemist::UseRevivalItem（0x85D1694）、CParty::die_user 与 TimerRevivalCharac::dispatch_sig 显示原端分别负责设置会话复活截止秒、死亡时消费效果、定时发送 NOTI228。待核对正常副本使用后的 CMD 死亡、复活币、过期和换角色状态。原端 switch 中另三个物品号 2680783、2749063、2749165 在当前 stackable.lst 中无定义，不以它们替代实际药品。
- 同一 Release 构建对 98 线参考包 artifacts/台服PVF国服译名-20261129/单机部署版/部署前备份-20261129-032433-019/服务端原包.pvf（SHA-256 B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）运行 --selftest，全量退出 0，NATIVE85_FOUNDATION 通过；标识 91da7124b6134e309f2ce14cc499421c，日志 _tmp/expert-progression-1205-checked-foundation.log。git diff --check 通过。

### 12 月 5 日　神圣祝福药剂与副本死亡

- 原包物品 2600020 的 [cool time] 为 1200000 毫秒，没有 [effect maintenance] 或 [cooltime maintenance]。原端 CAlchemist::UseRevivalItem（0x85D1694）另外设置会话截止秒并插入 130 号定时器；TimerRevivalCharac::dispatch_sig（0x8638E78）核对原截止秒后发送空体 NOTI228。CParty::die_user 以严格大于当前秒检查，依次广播 NOTI32 状态 0、2，清除祝福；set_charac_live 只在状态 1 记用币次数。GameWorld::out_from_dungeon 清除复活期限。
- 修复前实际洛兰 CMD44 扣了一瓶药，药效截止前一秒报告死亡，CMD40 只收到 0。初次夹具误读了 CMD4 的 UID 字段，改从 NOTI2 的角色信息读取实际世界 UID 后复现，日志 _tmp/blessing-1205-repro-inventory.log。为验证效果期独立于冷却，隔离包只把药品冷却改为 1000 毫秒，原端定时器仍应为 1200 秒。
- NativeInventoryStore、ServerHost、TutorialRun、NativePartyDungeon：从实际成功消耗的服务端物品识别祝福，当前角色会话保存唯一有效截止秒。普通副本死亡的有效状态转换在同一次处理完成，更新死亡序号、取消失败倒计时；不走消耗复活币或统计用币的路径。普通队伍按同一成员发布 0、2，回城/退选清除截止秒。Program、NativeRevivalPotionSelfTest、NativeRecruitmentSelfTest：新增隔离复现，验证到期、重用、重放、退出、写库失败与双方状态。检查点：第一轮 inventory 已通过，正在核验强化断言和队伍回归。
- 最终结果：正常 CMD44 消耗后第 1199 秒 CMD40 返回角色自身的 0、2 两条 NOTI32，钱包仍为普通币 2、付费币 1；再死走正常 CMD41 付款。重发原使用帧不多扣、重发原死亡帧返回 18，延后 11 秒没有误回城；重复使用覆盖旧截止秒，旧时刻不发超时，最新截止收到一次 NOTI228，之后不能再自动复活。带药退出再进、CMD7 后选同账号另一个角色均不继承祝福；写库故障拒绝并保留药品，下一次死亡只发 0。普通组队测试中两名成员都收到目标角色的 0、2，随后沿用原有代付/全员死亡验证。原端死亡之塔 CDeathTower::handleDieUser 和 BloodHandleDieUser 有独立分支，未将普通死者状态转换套入这两条；另一个 CBossPlay 特殊塔 owner 尚未按客户端完整入口验收。
- dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告、零错误。执行 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf，inventory、wire、party-revival、death-tower、blood-battle 均通过。日志 _tmp/blessing-1205-check-*.log、_tmp/blessing-1205-final-*.log；最后加入同连接换角色断言后 inventory 通过，标识 357b6185dae54c549fa98f24b24b3ee0，日志 _tmp/blessing-1205-selection-{build,inventory}.log。正式输入 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，隔离冷却改表包 9B384FF32BFBADF3581B4F86BC4F20788BD6BC0F3C3C481D21259F7D6D12B9FE。未部署、未启动游戏客户端或操作正式角色库。
- 下一处单机入口：CAlchemist::CheckUsableStackableItem 对 [sub type] 等于 2 的物品检查在场队员的 APC 药剂占用期限，拒绝时 CMD44 返回 7；OnUseStackableItem 按该道具当前 PVF 冷却设置角色截止，死亡或出副本清除。stackable_script.cpp 对 [sub type] 写 value_1e4，item_prototype_lifecycle.cpp 映射到 sub_type_，与 [stackable type] 的第二个值用途不同。原包索引有 54 种显式 [sub type] 2，包括 2600029、2600030、2600031，三者冷却皆为 900000 毫秒且无持久冷却开关。可从同一角色依次使用两种不同人偶，核对拒绝不扣、到期与死亡释放；现有 SAO 人偶专项只证明其按物品号的持久冷却。

### 12 月 5 日　人偶道具共用冷却

- 当前 stackable.lst 有 54 项在独立的 [sub type] 标签写入 2。原端 stackable_script.cpp 将此值存入 value_1e4，item_prototype_lifecycle.cpp 的 sub_type_ 使用该字段。CAlchemist::CheckUsableStackableItem / OnUseStackableItem 分别按现有队员严格大于当前秒的截止时间检查、按成功使用的道具 [cool time] 毫秒整除 1000 设定期限；cuser_use_stackable_runtime.cpp 在单件道具的持久冷却前检查，CMD44 的拒绝码是 7。普通死亡和退出副本分别由 CParty::die_user 与 GameWorld::out_from_dungeon 清除当前角色的期限。
- 修复前经隔离洛兰普通入口，先用 2600029，再用 2600030，第二次预期返回 7、实际成功并消耗第二种人偶，日志 _tmp/apc-doll-1205-red-inventory.log。为测试边界，将第一种人偶 [cool time] 改为 7500 毫秒，第二种沿用原 900000 毫秒；既有 SAO 人偶及其按物品号的持久冷却是另一条规则。
- NativeStackableUseCatalog、NativeInventoryStore、NativeWorldSessions、NativePartyDungeon、ServerHost：按使用格内的实际定义读取子类型与冷却，仅在扣量提交后发布会话截止；同队的检查、使用和发布在同一临界区内完成。普通房间迁移保留，死亡和出副本清除，角色退出释放选角状态。NativeRevivalPotionSelfTest、NativeRecruitmentSelfTest 将两种人偶加入原有洛兰和组队死亡夹具，核对拒绝扣量、期限、与祝福同用、角色死亡和队员并发。检查点：基础修复后 inventory、party-revival、booster 通过，正在验证隔离改包、故障回滚及并发断言。
- 隔离实测：第一种人偶用后第 6999 毫秒第二种仍返回 7，扣量前后相同；第 7000 毫秒可用。已成功的使用帧在截止后重发仍拒绝且不重扣；写库故障后可立即用另一请求成功，未占用队伍冷却。普通死亡（含祝福自动复活）及回城再入均释放使用者的期限。运行中将 2600029 的 [sub type] 热换为 0，已进入的洛兰仍按原包子类型拒绝，重新进入后可在 2600030 生效期间使用新版的 2600029。组队两人竞争时只有一人成功，另一人收到 7，两个背包只净扣一件。未做实机人偶召唤画面或 AI 验收。
- 使用 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，随后 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf。inventory、party-revival、booster、wire 全部退出 0，日志 _tmp/apc-doll-1205-verified-*.log。最后加入重放和拒绝回执字段核对后，Release 零警告零错误，inventory、party-revival 再次通过，日志 _tmp/apc-doll-1205-final-*.log。正式包 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，隔离冷却包 217D7EBE9B58859587E598E3B467CAADFCDFAE4A482FB834BFA5D1F99D696B95，子类型热换包 AFB2C74C2DD7C62C3AC8BFDF9DE6F38D6F265FB7578858C4442853E9C0966305。未部署、未修改正式角色库或启动游戏客户端。
- 同一入口的下一项：2600154 为德利拉人偶，[sub type] 2、冷却 300000 毫秒。CAlchemist::UseDelilah 调用 CBattle_Field::SetAssignNPCByPotion 写当前 MapInfo 的标志；MapInfo::Clear 初始化、复制房间状态时保留。普通副本合法商人交互可在该房出售，当前 ServerHost 的出售条件只处理通关商人。原端 CheckNpcPresence 对不在场的商人记检查事件，实际价格和库存仍由 Store::user_sell_item 决定。应核验用药房间、换房/重访和回城后的作用范围，不改动正式副本或存档。

### 12 月 5 日　德利拉人偶与当前房间出售

- 原端 CAlchemist::OnUseStackableItem 按成功使用的物品 2600154 调 UseDelilah（0x85D18AE），SetAssignNPCByPotion（0x85D19D6）写当前 MapInfo。房间清空时初始化，复制时保留。CheckNpcPresence 将此标志视为合法 NPC 在场，随后由 Store::user_sell_item 处理交易。此处沿用模拟端既有的场外出售拒绝规则。随机商人的抽选和商品列表另有入口。
- 隔离洛兰 CMD44 真实扣掉人偶后，首次 CMD22 应可出售，实际返回 0、19，见 _tmp/delilah-isolated-red-secret-shop.log。较早的 _tmp/delilah-room-1205-red-secret-shop.log 停在原加百利夹具换房，未执行到人偶断言；检查发现旧路线只按相邻非空格寻路，没有核对两个格子的门向。NativeRecruitmentSelfTest 抽出既有双向门路线供两项商人测试共用。
- NativeInventoryStore、NativePartyDungeon、TutorialRun、ServerHost 在扣量事务提交后对成功使用的人偶设置房间标志。普通组队复用本局房间并在队伍锁内设置。CMD22 按当前已加载房间或既有通关商人条件判定，售价、金币、库存和回购沿用当前副本绑定的资源及原交易入口。NativeSecretShopSelfTest 验证使用前、相邻房间和重新进本均拒绝，同一房间及重访可分别卖一件，重放保留数量和金币。
- 检查点：Release 首轮通过，_tmp/delilah-room-check-secret-shop.log 实测每次收入 160 金币，两件回购均可从角色库读回，既有加百利购入亦通过。已补写库失败、保留人偶、同帧重试检查，正串行执行最终专项。正式输入 runtime85/Data/Pvf/Script.pvf 的 SHA-256 为 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。未部署、未操作客户端或正式角色库。
- 最终验证：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误。dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 依次执行 secret-shop、town、inventory、party-revival、quick-party、wire，全部退出 0。使用人偶遇到写库故障时物品仍在、房间仍拒售。解除故障后原帧可用，同房首次出售和重访出售的两条回购记录均已持久化。隔离商人包 FC1F6C444D8021247854E182583AA944B3E4E6F17161B828743216234761B687，日志 _tmp/delilah-room-final-*.log。未实机验证召唤画面，未专项验证同队另一角色向德利拉出售。
- 其他线索：用 tools/native_pvf.py 遍历正式包 stackable.lst 对应脚本，原端 arad_secret_shop_event_item 所需 [additional item] 当前有 0 种，未据此增加奖励。城镇抓取机目前有 130 个奖品，其中 96 个在装备索引内；首件武器 29154。CraneMinigameManager::sendItem 调用 process_action_send_mail，后者先 set_add_info(数量) 再调用原型 make_item；CEquipItem::make_item 重新生成装备附加值。NativeCraneGame 仍把奖品数量传作成品附加值。下一项沿 CMD483/484 核对付费后换版及装备到包和邮件领取。

### 12 月 5 日　城镇抓取机装备与满包邮件

- 85A CraneMinigameManager::sendItem（0x80EBD7A）从本局选中奖项取物品和数量。process_action_send_mail 初始化数量后调用原型；CEquipItem::make_item（0x851098A）重新抽取装备附加值，写原型耐久和实例标识。邮件分支经 process_mail_send、MakeSystemMultiMailPostal 另行调用默认 create_item 创建附件。原包 etc/craneminigameitem.etc 内武器 29154 数量为 1，拾取概率为 10，背包直发开启。原有抓取机专项只验堆叠物。
- NativeVendingSelfTest 的修复前回归在同一角色获取直发和邮寄的两件 29154，两个不同实例的附加值都为数量 1；见 _tmp/crane-weapon-repro-crane.log。第一次切换隔离 PVF 时启动夹具仍占用原文件，_tmp/crane-weapon-red-crane.log 当时未到达该断言。释放启动夹具的源文件句柄后复现。NativeCraneGame 改用装备原型工厂生成最终值，邮件分支按原端顺序重新创建附件，堆叠数量仍取所中奖项。无需迁移已有存档。
- 最终隔离回归：CMD483 消耗两枚材料，换版后本次 CMD484 仍从原奖池直发武器 29154；新局只扣一枚，当期奖品为 29746。装满装备栏与快捷栏后，邮寄写库故障时包内和邮件均无新增；解除故障后这次已付费的领取可再次完成，满包领信返回 4。CMD22 卖掉一件填充装备后领信成功，重领返回 21。数据库中两把武器有独立标识和附加值 722405844、119683377，领信保留附件标识与附加值。
- 执行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore，以及 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf，crane、town-wire 全部通过，Release 零警告零错误。日志 _tmp/crane-weapon-final-{build,crane,town-wire}.log。正式输入 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A；隔离付费时包 0A665654DC564787876BBCF62D3BB08E3D738EAFF01D4B358046DDCAAF16EC48，换版包 B662796C7730F44BBE980080E1C739A079360939960C61E98E47D36C75121418。此前单独验证配置指定走邮件，日志 _tmp/crane-weapon-check-crane.log。本轮验证普通武器，无客户端操作、部署或正式存档修改。

### 12 月 5 日　第三台自动售货机的限时称号

- 正式包 etc/vendingmachine.lst 有三台机器。逐行比对正权重奖品和 equipment.lst，两台没有装备，第三台 pcroom4.vm 有 26524、26525、26526、26527 四件称号。26526 的 [usable period] 为 7 天，本机材料为 8059。原端 Dispatcher_UseVendingMachine::_putItemIntoUser 对普通道具调用默认 create_item 再插入库存，CMD215 的奖品数量和已入库物品行分别发送。CashShopModeItem 及徽章合成在原型创建后另写附加值，不能作为本请求的规则。
- 检查点：现有 NativeVendingSelfTest 专项只验堆叠奖品；已加入第三台机器正常入口，将隔离 pcroom4.vm 的正权重集中到已有的 26526。同连接发布后连续消费，核对背包行、两笔存档实例、附加值和期限。正在执行修复前回归。
- 修复前两件 26526 都保存为附加值 1，见 _tmp/vending-title-red-vending.log。NativeVendingMachines 的普通奖品入包改为使用原型工厂生成附加值。修复后两笔各消耗 1 枚 8059，回执和存档的附加值分别为 1923163730、826395434，实例标识不同，期限字段按各实例创建时间和 7 天期限编码。NativeVendingSelfTest 保留原有堆叠物、写库回滚及重放检查。三台机只有 pcroom4.vm 的四个正权重奖品属于装备，其余两台的堆叠物发奖规则沿用原有实现。
- Release 构建 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 的 vending、global-effects、clone-title 全部退出 0。日志 _tmp/vending-title-final-*.log，隔离包 4D19719A91EC34E29AE92ED0B170FE13A837D2AD9F220D7466305B57811D018A，正式输入 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。未部署、未启动客户端或修改正式数据。抓取机另外逐项核对原包 96 件装备全部为普通武器，均无 [random option]，当前奖池没有宠物或时装类装备。
- 后续入口：CUser::AddDailyItem 由 Inter_LoadEtc 和 GameWorld 的日切路径调用，deleteSpecificItem 会检查背包、穿戴等空间的超时物品，CTitleBook::deleteTimeoutItem 另扫指定分类。item_timeout_runtime.cpp 的 _checkTimeoutItem（0x867CF8D）对不同原型和未解封状态有例外。称号已验证发奖时的期限字段，尚需按实际选角及日切调用条件核对到期后的存档和可见状态。
- 已定位日切入口。Inter_LoadEtc 先用 CheckDailyScheduleTime 比较疲劳刷新点、上次游戏时间和当前时间；GameWorld::AddDailyItem（0x86CCDCE）处理状态大于 2 的在线角色。_checkTimeoutItem 的虚表偏移 0x10 对应 is_avatar_item，偏移 0x48 在封装状态下还需核实。后续可用 26526（[trade]，未封装）和永久称号作对照，经 NativeTownStore 的选角及 ServerHost 的 RefreshDailyFatigue，在到期前、等于截止及跨日重登时分别回读。

### 12 月 5 日　限时称号的跨日选角与在线日切

- 正式 PVF 的售货机称号 26526 为交易型、使用期 7 天，26527 为 30 天对照（后续读表更正）。选角由 Inter_LoadEtc::SetFatigue 在 CheckDailyScheduleTime 成立时调用 AddDailyItem；在线通过 GameWorld::AddDailyItem，角色疲劳日边界取频道配置。原端 _checkTimeoutItem（0x867CF8D）先检查当前原型的 usable_period / expiration_date。item.h 虚表 0x10 为 is_avatar_item，0x48 为 period_after_unsealing，已配置解封后有效期且仍封装的物品免于该检查。称号按实例日期乘 86400 加 1151683200，小于等于当前秒即过期。更正上一检查点的分类描述：CTitleBook::deleteTimeoutItem 遍历四个物理区，ResolveTitleBookSlot 映射到全部五个逻辑页，包括活动页。
- NativeDailyScheduleSelfTest 从正常选角及同连接切角复现，隔离角色在到期当秒跨日重登，预期移除，实际背包、装备、个人仓库仍有三件 26526，活动称号簿及回购各一件。见 _tmp/timed-title-red-daily-schedule.log。NativeTitleBook、NativeTownStore、TutorialProgress 现于日切事务按当前 PVF 核对称号，对这五处执行清理，角色文档、物品表及已处理日期同时提交。ServerHost 在线同步具体空槽、个人仓库、活动页、回购与受影响的外观。
- 初步结果：截止前一秒跨日选角保留；截止当秒的跨日角色清理，同日重选直到频道 06:00 日切才清理。写库故障回滚后保留原实例，普通选角可重试；尚未到期的 30 天称号 26527 和旧存档首次记日均保留。隔离包把 26526 使用期限改为 0，另一名角色跨日选角按新定义保留原件。--selftest-daily-schedule 退出 0，_tmp/timed-title-boundary-{build,daily-schedule}.log，改包 6CA12F92FB422C14E6DB78D670B2B4271A542698CEB64AD285C87AB3E5F5036D。正式输入 runtime85/Data/Pvf/Script.pvf，SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。检查点：正在串行验证称号簿、外观、城镇与副本路径。账号仓库与邮件各有单独的数据、访问和同步入口。未部署、未修改正式存档或操作客户端。
- 回归结束：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误。dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 执行 daily-schedule、title-book、clone-title、town-wire、vending、wire 全部退出 0，日志 _tmp/timed-title-boundary-*.log 和 _tmp/timed-title-regression-*.log。下一项账号仓库：原端 _deleteSpecificItemAccountCargo（0x867D8A4）只在已开仓时按实际容量扫描，仍调用相同的超时规则。正式包的 26076 是封装型三天称号且可入账号仓库，终止条件以实例日期和解封后期限标志为准。邮件部分另有依据：setMailIterator/getNextMail 扫描用户当前已加载的 mails 映射，不能直接批量清理角色全部历史邮件。

### 12 月 5 日　账号仓库内的限时称号

- 正式包 26076（character/common/title/toonies3_dnf.equ）为三天封装称号，未配置解封后期限。_deleteSpecificItemAccountCargo 取得已开仓的实际容量，逐格检查 _checkTimeoutItem。对应的 CAccountCargo::MakeItemPacket 空格行含槽号、物品 -1 和空实例尾。NativeDailyScheduleSelfTest 经 CMD19 将两件到期日不同的封装称号放入共享仓库第 4、5 格。同账号另一个角色跨日选角时第 4 格已到期，修复前仍读到两格，日志 _tmp/timed-cargo-red-daily-schedule.log。
- NativeTitleBook、NativeTownStore、TutorialProgress 共享角色已有的日切事务，在存在的账号仓库内按实例日期逐件删除到期称号。ServerHost、InventoryPackets 在提交后按实际空间发布空格 NOTI14，个人仓库也使用其空格行。创建日期、PVF 定义、已封装且配置解封后期限的判断与角色持有称号共用。
- 初次清理的故障回滚保留共享两格。正常切角只移除第 4 格，次日在线只移除第 5 格并收到空间 12、第 5 格、物品 -1；容量 8 和仓库金币 321 从数据库复核一致。dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 的 daily-schedule、account-cargo、cargo-transport 均通过。日志 _tmp/timed-cargo-final-*.log。正式源 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，隔离称号换版包 6CA12F92FB422C14E6DB78D670B2B4271A542698CEB64AD285C87AB3E5F5036D，未部署或操作正式存档与客户端。
- 邮箱核对：SetMailBoxInfo 在 DB 分页返回后将附件加入该用户内存 mails，RemoveMail 释放附件记录。每日清理和正常提取均调用 ReqDBRemoveMail(...,false)，对应 DB_Mailbox_Req_Delete 的 postal.delete_flag=1，信件状态独立。下一批需从正常开信箱加载的附件里扣除已领取、已切角及未加载邮件，并核对 NOTI98、附件金钱和信件状态。

### 12 月 5 日　邮箱内已加载的限时称号附件

- 信箱列表信号 127 进入 SetMailBoxInfo。CMailBox::setMailIterator/getNextMail 只遍历 mails 已加载映射，成功提取会从映射删除。CUser::deleteSpecificItem 检查 GetPackageItem，以原附件号发送 NOTI98；DB_MailBox_Req_Delete 使用与成功提取相同的 flag 1。邮件文本、收件箱页位置与是否仍可提取是各自的状态。
- 隔离角色正常 CMD96 打开信箱，先领一件，再收到一件未开信箱的新投递；次日已加载且到期的未领取附件仍可读，修复前 _tmp/timed-mail-red-daily-schedule.log。NativeMailStore、TutorialProgress、ServerHost、NativeTitleBook 在已加载附件号范围内回读当前角色的可领取记录，以当前 PVF 和实例日期清理。领取或切角会释放会话记录，NOTI98 在日切事务提交后发送。
- 纠正先前对照物判定。equipment/character/common/title/imseria_cast.equ 的 26527 具有 [usable period] 30，原角色对照只验其仍在有效期。第一轮邮箱测试人为给其设置到期日期，SQLite 显示它与 26076 均按期清理，日志 _tmp/timed-mail-verify-daily-schedule.log。保留 26527 背包未到期和邮件已到期两种样例，另取 character/common/title/kannaslave.equ 的 26001 为真正永久对照，测试检查三种原型的实际期限。修复前记录及之前章节已据此订正。检查点：正在复核对应日期、包内附件号、保留的信件和可领取金币。
- 最终复核：同一次日切，NOTI98 含两件已加载过期附件的准确邮件号；已领取的附件没有重复通知。CMD95 再领返回 21，附带的 13 金币不入账，文本与原信件状态仍在。未加载的新邮件和真正永久的称号附件仍可见。Release 零警告零错误；dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 后运行 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf，daily-schedule、town-wire、account-cargo 通过，日志 _tmp/timed-mail-corrected-*.log。最初一次构建因 ServerHost 局部变量重名失败，已更名并重新构建。正式输入 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，隔离换版包 6CA12F92FB422C14E6DB78D670B2B4271A542698CEB64AD285C87AB3E5F5036D；未部署、未操作客户端或正式存档。
- 下一处正常入口：普通副本及活动礼包中也有期限堆叠物。逐项读取 stackable.lst 脚本，原包有期限的 [booster] 796 种、[waste] 427 种、[material] 215 种。7583、7833 都是三天的相对期样本，7361 使用绝对截止 1213887600。CStackableItem::make_item 将截止编码至实例，_checkTimeoutItem 对普通类型读取该实例日期。类型 11（堆叠 [etc]；装备 [weapon] 也返回 11）在参考恢复代码中改用原型绝对秒；包含只有相对期的样本 28，需以对应版本进一步核实此分支，避免按购入数量或物品名推断日期。

### 12 月 5 日　普通期限道具的原型类型核验

- 已重新核对可运行 VM 游戏服务端 D:/_codex_ida_tmp/vm85-df_game_r.elf，SHA-256 D3FF496DCC2EABF23443D722895988BEAF0F60C773B172FB4F5BD08A9F6117C8。IDA 在独立数据库副本 _tmp/item-expiry-vm1205.i64 中定位 _checkTimeoutItem 对应函数 0x8547690；反汇编与调用方摘录 _tmp/timed-item-vm1205.log。0x854772C 比较完整虚函数返回值 11。相等分支调用 0x8080890 读取原型偏移 0x70，判断当前秒大于等于绝对截止。另一分支读取实例偏移 11 的无符号 16 位日期，实际比较为 now > 86400 * date + 1151683199。函数先要求原型有相对期或绝对期，排除时装及配置解封后期限的封装状态。恢复源码 0x867CF8D 的这条规则与 VM 一致，原始数据库未编辑。
- NativeDailyScheduleSelfTest 新增实际三天消耗品 7583、礼包 7833、[etc] 型 28/2660233 和有绝对截止的武器 601000000。通过普通选角到期检查，修复前五件都在；应当仅保留次日到期的 7833。日志 _tmp/daily-items-types-red-daily-schedule.log。NativeDailyItems 将角色、仓库、回购、称号簿的清理归入同一个日切入口；NativeMailStore/TutorialProgress/NativeTownStore/ServerHost 对已加载堆叠附件同样取当前原型和实例期限。主背包从快捷槽 3 起，穿戴仅扫描普通装备 11–22；时装与宠物栏另有原端生命周期。检查点：基础离线改动已通过 daily-schedule，正验证库存、城镇、普通副本，以及绝对截止热换后的相等边界。
- 加强回归：隔离包同时把 2660233 的 [expiration date] 改到下一次 06:00。角色在该时刻前重登，保存的实例日虽已过去仍能持有；到达该秒后正常在线日切清除。已加载的三天消耗品附件与两件称号在同一条 NOTI98 中返回，无期限物品及未加载附件保留，实际数据与通知一致。最终换版 SHA-256 为 391329B02297786765C1019561F9F30E4E1A3FE06E9F6EC1072F1E9F73768774，active runtime85/Data/Pvf/Script.pvf 为 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 的 daily-schedule、inventory、town-wire、wire 均退出 0，日志 _tmp/daily-items-types-check-*.log、_tmp/daily-items-types-final-{build,daily-schedule}.log。单机包运行 --selftest 在 Program.cs 对原始 31 线的固定断言处停止（当前组一 16 线），日志 _tmp/daily-items-types-final-base.log。沿用记录中的 98 线部署前备份复核全量，未更动断言。
- 下一项已核对同版 VM。角色升级函数 0x8617840 在等级等于 20 时、日切函数 0x8643A70 在等级大于 19 时查物品 4183；已有栈数不足三份则补至三份，足量保留，缺少时创建三份并尝试正常入包。摘录 _tmp/daily-invitation-vm1205.log。正式包 stackable/quest/invitation_drapyus.stk 是任务类道具；dungeon/Towers/TowerOfDeath.dgn 和 TowerOfIllusion.dgn 都以 [required item] 4183、1、1 指定入场并扣一份。n_quest 中搜到的两处 4183 都是前置任务号，已排除为物品来源。需经 19→20 升级、下一游戏日、满格、已足量和塔入场扣票复现，留意经验发放的各个正常入口在同一事务持久化并同步背包。
- 全量验证结束：同一 Release 对 artifacts/台服PVF国服译名-20261129/单机部署版/部署前备份-20261129-032433-019/服务端原包.pvf（B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）执行 --selftest 退出 0，NATIVE85_FOUNDATION 通过，标识 24e44a4832df4ca8a15ba67a2e5dce30，日志 _tmp/daily-items-types-foundation-base.log。客户端、正式运行实例和正式角色库均未操作。

### 12 月 5 日　20 级塔邀请函与每日补票

- 入口为城镇经验书 CMD30 升至 20 级、疲劳日边界重登或在线日切，再从亡者峡谷 CMD15/16 入塔。85A 的 CUser::_check_level_up 在每次升级执行 _onLevelUp，CUser::AddDailyItem 单独检查角色等级 >19。两处实际 VM 入口 0x8617840、0x8643A70（上一节的 VM 摘录）。CInventory::GetInvenData 先按物品页从低槽查首个 4183，再查快捷栏；只对该栈补足三份。原端查不到原型时跳过，满包插入失败不发邮件。原包两塔的门票扣量一份来自各自 DGN，与补票数量独立。
- 修复前：隔离角色 19 级，经验距升级 1 点，正常 CMD30 使用物品 1034 后角色到 20 级，重新读库只有 0 张，日志 _tmp/tower-invite-red-death-tower.log。NativeDailyItems、NativeExperience、NativeTownStore、TutorialProgress、ServerHost 在经验或日切原事务补票，成功后更新对应背包格。NativeDeathTowerWireSelfTest 检查经验书应答、NOTI14、满三级票数及入塔消耗。第一轮 death-tower 已通过，_tmp/tower-invite-check-death-tower.log。既有 tower-settlement 的结算倒计时因夹具误用静止的手动时钟超时，已将该专项恢复为真实时钟。当前检查点：补入满包、旧栈、故障回滚与换版改价回归。未部署、未操作游戏客户端或正式存档。
- 持久化回归：同一经验书帧在扣写邀请函时触发 SQLite 故障，等级仍为 19、经验书仍在、邀请函为 0；解除故障后原帧升级至 20 并得到 3 张，重发不多给。高等级角色跨日从无票补至 3 张，已足量的 5 张维持原数，有两个旧栈时优先补任务页的 1 张至 3、快捷栏仍为 1；背包与快捷格均满时无新增物品或邮件。首轮普通塔以隔离 PVF 扣 2 张，房间内替换为每次扣 1，重发旧入场帧仍剩 1 张；回城次日补至 3，第二局按新版扣 1 后余 2 张。旧包 943253B8E180503B09AED90506D8355AA2E45DB31D0D631599440344083985E0，新包 CDD7DEC96874D35F9DDAE5EB82E7EE3CC459211EC496FEEBF18D66854BF24C2B。正式输入 runtime85/Data/Pvf/Script.pvf，SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。
- 第一轮组合回归中，tower-settlement、daily-schedule、profession、quest 已通过。inventory 中 8078 的 CMD44 实际返回 23；从隔离库读到疲劳日已变为 06:00，当时 8078 已被清理。核对正式 PVF 的 [expiration date] 为 1305385200；原有药剂自检将测试时钟推进 1800 秒后立即断开、投放下一瓶，跨 06:00 时日切与投放顺序取决于调度。NativePeriodExperienceSelfTest 在推进时钟后用原在线连接等到有序应答，并断言角色日期已更新再投放下一瓶；保留原数据与全部效果、掉率、到期断言。修正后 inventory 通过。详见 _tmp/tower-invite-durable-inventory.log 和 _tmp/tower-invite-final-inventory.log。战场击杀共享 NativeExperience.Add，在库存确实改变时通过既有库存重读同步相应成员（NativeWarField、NativeWarRooms）。
- 最终结果：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 的 inventory、death-tower、war-battle、war-finish、wire 全部退出 0，见 _tmp/tower-invite-final-*.log。前一组合 tower-settlement、daily-schedule、profession、quest 全部通过，见 _tmp/tower-invite-durable-*.log。额外核对 19 级过日不补，单笔经验超过 20 级后到 21 级仍补三份。未部署、未改正式数据。普通死亡之塔已验证到第二层与回城；迷妄之塔复用同一入场扣票入口，尚未在本批单独走迷妄之塔的房间流程。
- 继续核对 VM 时找到另一条生效规则：0x8141465 加载 Etc/Chn_Server_LimititemUsageinfo.etc，0x81492B0 解析 [reset item] 和 [refill item]。正式包有两条至 2030-01-01 06:00 的有效三份日切补给，10093393 螺旋实验室邀请和 10002520 巨龙邀请；另两条 SAO/ALO 记录截止于 2014 年，reset 段为空。这种补给不分等级，对首个已有栈直接设置指定数量（包括减少）。Bingo 道具另有 [daily delete item]，原包仅十种。其 GameWorld::DeleteDailyItem 是独立入口，VM 0x86640A0 未发现直接调用，未将它套入每日邀请函处理。

### 12 月 5 日　螺旋实验室和巨龙邀请函的 PVF 日切补给

- 85A 原端 importLimitItemUsageInfo（0x890D871）、VM 0x8141465/0x81492B0 与正式 etc/chn_server_limititemusageinfo.etc 对照。RefillItemByScript（0x86890BE）在 now 严格早于截止时才补给，已有首栈设为指定数，数量为零的记录交给 deleteSpecificItem。ResetItemByScript（0x8689010）在 now 达到时间后统一清理。正式螺旋实验室 3900 与巨龙巢穴 3538 的 DGN 均要求并扣除各自一张，与原生固定补票的 4183 分属两个入口。
- 修复前：隔离 1 级旧角色持有 7 张螺旋票、0 张巨龙票，跨日 CMD4 后预期 3/3，实测 7/0，日志 _tmp/daily-refill-red-daily-schedule.log。NativeDailyItemRules、NativePvfResources 读取候选快照中的配置并缓存，NativeDailyItems、NativeTownStore、TutorialProgress、NativeMailStore、ServerHost 在同一日切事务更新普通库存及已加载附件；补给通知的槽号由事务返回。NativeDailyScheduleSelfTest 加入原包及换版差分。初版构建因局部变量重名失败（_tmp/daily-refill-check-build.log），改名后首轮 daily-schedule 验证 3/3、换表当日不重复、次日 5/0、到截止不再补，改包 3E01E53710EAF36595026B10A260D0BB696AB9885142EFCB49C8050BCD64233A。正在核对显式 reset 行对主包、仓库和邮件的影响及候选日期格式拒绝。未部署，测试使用隔离时钟和角色库。
- 加强验证：同时在隔离表增加 4182 的显式 reset 行，截止前主包和个人仓库均保留，到达同一秒后两个库位和已加载邮件附件一起清掉。模拟角色文档写入故障后两库仍保留，重试正常。正数量的螺旋票从 3 更新到 5，零数量的巨龙票收到空槽 NOTI14；螺旋票卖掉一张后，到补给截止当秒仍为 4 张。把候选日期改成段名字符串触发拒绝，旧租约继续读 5，替换回合法表后新租约读 3。最终隔离包 3A662CC34CA0ED3343731070FB41E84FB957E552566EE1EA39F7007D86083AAA。正式输入 runtime85/Data/Pvf/Script.pvf，SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。daily-schedule、death-tower、town-wire、pvf-runtime 通过，日志 _tmp/daily-refill-verify-*.log；加入故障与无效日期后 daily-schedule、death-tower 再过。Release 零警告零错误，命令 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 及 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf。_tmp/daily-refill-final-foundation.log 正使用 98 线参考包运行 --selftest。
- 接续排查：巨龙巢穴 3538 的正常入口是素喃圣地（村庄 100、区域 2）→世界图 98→固定难度 2，等级至少 84，[limit party count] 3 为上限。DGN 的十个 [pathgate object] 中有明确 -1 的不存在门位，当前 NativeDungeonSceneLoader 要求十个 ID 全部大于 0。应先用独立角色日切取得 10002520，在未部署的隔离服务端核验选图、首房、换房和扣票。螺旋实验室 3900 从村庄 14、区域 2 的世界图 19 进入，另有 [time spiral] 传送陷阱、选择和房间状态，不按普通迷宫直接放行。
- 98 线参考包全量结果：同一 Release 构建执行 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest artifacts/台服PVF国服译名-20261129/单机部署版/部署前备份-20261129-032433-019/服务端原包.pvf，SHA-256 B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38，退出 0，NATIVE85_FOUNDATION 通过，工作区 3bbcd41af556456caecb92f5807411ae 已清理。最终日志 _tmp/daily-refill-final-{build,daily-schedule,death-tower,foundation}.log。逐项扫描正式 DGN 发现七个地下城合计 44 个 -1 门位（3536–3540、3901、3902）；3538 显式普通地图为 25285、25286、25296。当前只确认阻断所在的场景入口，尚未把这七个地下城列作已验证。

### 12 月 5 日　巨龙巢穴单人入场、通关与翻牌

- 正式 3538 的 [pathgate object] 十个位置为 54207、54209、-1、54208、54210、-1、-1、-1、-1、-1。原端 map_runtime.cpp 的 DGN 导入逐位置读有符号整数。房间使用的三个实际 MAP、被动物件均在原包。NativeDungeonSceneLoader 将 -1 当作需要查找的正数索引之前即拒绝了整个 DGN。复现：84 级角色跨日取得 3 张 10002520，经 village 100 / area 2、CMD15 和固定难度 2 的 CMD16 返回错误，三张票仍在；日志 _tmp/dragon-gates-repro-normal-hell-maps.log 和保留的隔离目录 080dbbf14fdb474f946267688ac3aea2/normal-mode.log 内的 DUNGEON_ENTRY unavailable。首个夹具版本编译引用 StreamWriter.Name 的错误已修正。
- NativeDungeonSceneLoader 保留十个位置，仅跳过 -1 的资源查找；其余 ID 仍逐一读取被动物件原型。NativeOrdinaryHellMapSelfTest 通过正常入口依序加载 25285、25286、25296，首房加载前 3 张票，加载后剩 2 张，后续房间不再扣。隔离角色报告前两房实际怪物死亡并由自己发 CMD45 换房；首领采用 CMD117 的实际 UID 确认。CMD46 的 95 分由隔离连接提交，客户端画面和自动评分未实测。NOTI34/35 后正常、付费两卡结算，本次经验 54648、两卡金币 3290/0、费用 10060。SQLite 中已结算、两张卡归属、余额和经验均符合回执，重放第二张卡后存档相同。原包 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A；见 _tmp/dragon-gates-check-*.log、_tmp/dragon-gates-reward-*.log，未改包或部署。暂仅 3538 有完整新路径证据，其他六个含 -1 门位的地下城需按自身入口和资源逐个核对。
- 最终命令：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误。dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 依次运行 normal-hell-maps、dungeon-metadata、active-hell，全部退出 0；_tmp/dragon-gates-reward-{build,normal-hell-maps,dungeon-metadata,active-hell}.log。本轮仅操作隔离连接、角色与构建目录，正式游戏客户端、运行实例、角色库均未操作。

### 12 月 5 日　素喃圣地训练场、洞穴与剧情任务 20727

- 正式世界图 98 依次列 3536（完成 20720）、3537（完成 20722）、3538（完成 20728）和 3540（进行中 20727）。3536、3537 最低等级 80、82，均为五个横向房间；3540 的 25290/25291 为两房，末房怪物 100010 实际配置 [normal]。修复前日切得到三张巨龙票，正常 CMD16 选择 3536 失败；隔离服务端报告缺少 passiveobject 索引 0，日志 _tmp/dragon-solo-more-normal-hell-maps.log 与 %TEMP%/Native85Server-tests/e1bcc824004541c98b7cb34d4d057ee9/normal-mode.log。
- 定位到地图 25278 的 [special passive object]：在 803 的记录之间出现三条 0、1、-1、-1、0，按原生导入器是物件号 0、三个坐标、动作数 0。map_runtime.cpp 的 ImportMapScript 读取位置和动作数后保留行；CMap::set_map 以每个物件行递增位置索引，只有动作表参与普通地图的生成。NativeDungeonSceneLoader 读完整行且计过位置后才跳过空的零号行。正号和具有动作的物件仍需验证其原型，掉落或刷怪动作的编号顺序沿用原始数据。
- NativeOrdinaryHellMapSelfTest 复用原巨龙回归，在隔离库准备城镇/世界图前置，3540 经 CMD31 正常接受任务 20727。角色逐房报告实际击杀并自己发 CMD45。3536 途经 25275–25279，3537 途经 25280–25284，均在最后一房用实际首领 UID 发 CMD117；3540 通过最后一房的 CMD39 清除普通怪物。CMD46 的 95 分均由隔离连接提交；收到 NOTI34/35，普通/付费选牌、金币/经验及重放经 SQLite 核对。三图均不扣巨龙票；最终测试经验分别 224652、187581、9108。3540 另经 CMD33、回城、CMD34 交付，已完成标记为 1、3326 多 5 个、10002515 多 3 个，接续 CMD31 接到 20728 并已持久化。3538 原有扣一票和翻牌断言继续通过。
- 验证：dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误。dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf，normal-hell-maps、object-drops、quest-dungeons、active-hell 均退出 0；_tmp/dragon-solo-final-*.log，巨龙专项 d4db5bffd55c42be95d4417cf38d5a5b。正式包 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A；本批没有改包、部署或实机操作，尚未验客户端评分画面。
- 剩余三图的入口证据：世界图 4 的 [dungeon] 以成对的地下城和条件号列出 3902、3901；世界图 10 的 3901 是条件号而非副本号。两图各有 [SAO dungeon]、独立楼层及通关派奖。3902 所需的 10086544 来自 2014 年的开服给物和日切补给，3901 所需的 10086545 在 etc/sao_clearreward.etc 的 [SAO 2nd Bungee Dungeon] 各评分段内；两物绝对到期 1412266200。3539 的 DGN 确认需要 10002519，世界图 98 未列 3539，脚本索引抽查未找到有效出票来源。dragon_timeattack_rank_runtime.cpp 指向 3539、难度 2 及 CMD696 榜单，需分开核对观察榜单与实际入图入口。

### 12 月 5 日　巨龙计时赛的职业榜单和个人纪录

- 目标客户端解包分析输入 SHA-256 CD5D4B9DA675D4BCCF729F490F2D02A8AA437AF4F2F520F1CF1F51631CB53208。IDA 0x503270 写 CMD696、动作 1 和当前选择的职业；0x57F876 注册 reader 0x57A310。成功回执读取记录数，各行名字、职业、转职、觉醒、等级、毫秒，随后读取个人毫秒、名次。VM ELF SHA-256 D3FF496DCC2EABF23443D722895988BEAF0F60C773B172FB4F5BD08A9F6117C8，0x83F7D50 只在地下城 3539、难度 2、已冻结的全程时间 >0 时逐成员保存。源端 CParty::SetPlayResult 排除任务迷宫。db_dragon_timeattack_rank.cpp 的 UpdateBestTime 仅在更快时替换当时的身份与刷新秒，榜单按职业、用时、更新时间及角色号排序。证据 _tmp/dragon-rank-ida-{client,vm}.log。
- 初始加密选角后 CMD696 无应答，_tmp/dragon-rank-red-dragon-ranking.log。NativeDragonRanking、WorldState、NativeDungeonResultStore、NativeDungeonClearStore、ServerHost：纪录归属原角色，以既有角色文档和通关事务保存，不改 SQLite schema。普通最佳时间和排行纪录分开；旧档中缺少排行时按该职业无参赛记录处理。CMD696 的前 100 名与个人名次取同一个 SQL 快照，无效动作或职业返回错误码 1。Program、NativeOrdinaryHellMapSelfTest 增加 dragon-ranking。
- 正式 PVF 的世界图 98 与可用出票配置没有 3539 入口。仅在隔离包将可用的世界图条目从 3538 替换为 3539，日切补给 10002519 两份（该券原型每栈上限 2），其他地图、等级、难度、掉落及排行榜规则使用原表。正常选图加载 25292/25293/25297，首房扣 1 票，CMD117 首领确认后测试连接提交 95 分并选牌，实测经验 99049、金币 4755/0、费用 10540。原包生产选图和库存未调整。
- 阶段验证：空榜、无效查询、不同职业、以实际通关毫秒回读排名第一；同秒同分按角色号、同分不同时按刷新秒、列表显示 100 条时本人第 102 名仍可查询。更名后同分和慢成绩保留原名，更快成绩才同步新名；SQLite 写入故障回滚后可重试，物品和奖励重放未重复。见 _tmp/dragon-rank-durable-*.log，隔离包 EE42AF4787ECA1790492B37A8CCF4BD3413B99D142DC2E5F9F1FA7965B7B9D53。正在补核原包重启后查询同一隔离库。
- 最终验证：同一隔离角色库换回正式输入并重新启动隔离 ServerHost，重新登录后 CMD696 返回职业前 100 及原第 102 名的个人成绩。Release 零警告零错误。执行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 及 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf，dragon-ranking、normal-hell-maps、wire、dungeon-metadata 全部退出 0。重启断言最初出现局部变量重名编译错误，已更正并重建，见 _tmp/dragon-rank-{durable,reopen}-*.log。正式输入仍为 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。仅修改隔离资源和本地源码，无正式存档、客户端操作或部署。
- 3902/3901：EXE 的 NOTI672 在 0x5A70BD 注册，到 0x59CF90 读取两个 int；NOTI673 由 0x4EA166 注册、0x4E98F0 处理。VM 的 .rodata 有这两个枚举名及 [SAO dungeon] 标签，但未发现 sao_clearreward.etc、[SAO 2nd Bungee Dungeon] 或该奖励表的已确认服务端消费者。VM 代码中找到的立即数 673 为脚本诊断行号和 DB 传输参数；672 的发包命中属于 class 1 的其他请求，不能据此构造楼层或通关奖励。当前时期两种入场券已过期。这两图只登记资源、历史出处与客户端读包证据。

### 12 月 5 日　螺旋实验室入场、陷阱选择与终点结算

- 正式世界图 19 的 3900 使用 5×5 固定地图，起点 27100、中央首领房 27112。DGN 的 [time spiral]、单人上限、难度 2 和 [required item] 与 global_timespiral.etc、MAP 及陷阱原型 12577 关联。VM 实际导入该 ETC；0x846CC70 限定当前角色和陷阱房，承认正常客户端无参数 CMD736 的晚到激活，成功返回三个字节、上下文错误返回 19。目标 EXE 0x4FA410 发送空业务体，0x55BA2B 注册的 0x558690 消费目标 X、Y 和结果码。VM/恢复源码的 ResolveMoveRequest 同时接受已选目标或该源的普通出口，成功后才消费选择。结果码 0 的出口与 DGN 首领坐标均可作为终点。
- 修复前，83 级隔离角色通过日切取得三张 10093393，正常选图 CMD16 拒绝 3900 的模式，三份票均在；_tmp/helix-solo-red-time-spiral.log 和隔离工作区 370c2273b9ee4d25b5398c2a7a3e31d0/spiral.log。NativeTimeSpiral、NativePvfResources、NativeDungeonSceneLoader、NativeSoloDungeon、NativeTutorial、TutorialRun、NativePartyDungeon、ServerHost 接入资源代内的固定房间和权重，验证源地图含正确的特殊物件动作及 [trap] 原型；每次激活一个源房只抽一次。房间切换失败保留选择，成功后通过实际目标固定 MAP 加载；普通移动、门票、评分与发奖复用现有入口。加密回归通过首房扣票、跨房、结果重放和两个终点实测。首轮回读测试误用了基础 PVF 加载改包生成的结算凭据，_tmp/helix-solo-check-time-spiral.log；现按凭据 ArchiveHash 打开已保留快照。
- Program、NativeTimeSpiralSelfTest 增加 time-spiral 专项。阶段结果：旧包 379D283555949283FBC27EFE1BA597C9A0362FC209B6E3A5240BB80C54C527FC 入图时已绑定，换版后仍选 (0,4) 并在 27104 清房；新包 FD3F858DBB2248F9F1BC55FEEBB92C8032ABCFBF671C794DBD1545D591CDEE45 新局选 (1,3)，27108 清房。两局均由隔离角色逐怪报告 CMD39、主动 CMD45 移动、提交 95 分并从数据库核实结算和重放。原表 668999/669000 边界、固定 MT 种子 31 第一次抽到 709330 的非相邻目标 (1,4)，模拟提交故障后重发原普通出口仍实际到 27109。_tmp/helix-solo-bound-*.log、_tmp/helix-solo-portals-*.log。正在补验不修改原表的完整第三局和无效候选资源。正式包 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，未部署或操作正式客户端、运行数据。
- 三局完结确认：第一、二局取各自隔离包；第三局恢复正式 Script.pvf 原内容，通过原始权重选择后实际在 27104 结算，门票 3→2→1→0，经验 166409/196125/166409。每局再次提交已结算付费牌后 SQLite 状态不变，CMD72 回城。两种无效候选（路线权重和不为 1000000、实际物件 [trap] 由 1 变为 0）均被拒；旧快照仍能按原权重抽取，恢复正确文件后重新发布。日志 _tmp/helix-solo-verified-{build,time-spiral}.log，标识 367021c5a9474bdfa5e695d445b59fa7。中间一次第三局测试改动出现本地变量重名，已纠正重建。原生 VM 和 EXE 摘录分别存 _tmp/helix-ida-{vm,client}.log。陷阱 buff 段已读取验证；本批只确认选路、终点和结算，客户端的战斗增益与动画未实机验收。现有整链 normal-hell-maps、dungeon-metadata、object-drops、party-dungeon、daily-schedule、wire 已全部通过。当前检查点：98 线参考包基础全量运行中；另加跨局重发旧 CMD736 的专项，核对同一陷阱房的上一局应答不会占据新局选路。
- 跨局回归另复现：第二局回到相同陷阱房后重发上一局的 CMD736，在首次实现上会被接受（_tmp/helix-room-replay-red-time-spiral.log）。现按当前房间请求序号判定；同房重复返回同一结果，上一局的旧帧返回 19。单席队伍的击破和选择也绑定当前 visit、房间及存活成员。最终 Release 零警告零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf 的 time-spiral、party-dungeon 均通过，_tmp/helix-room-replay-fixed-*.log、_tmp/helix-party-last-*.log。按各次实际构建记录：加入跨局保护前，同一组螺旋和排行业务修复对既有 98 线参考包（B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）的 --selftest 全量通过，_tmp/helix-foundation-final-foundation.log。加入跨局保护后运行针对房间和队伍的专项。所有测试均用独立库。

### 12 月 5 日　每日普通复活币领取（用户暂停检查点）

- 当前 EXE 在 0x432BAC 发空 CMD207，0x56A5D0 读成功后的新增数量，0x5A78E0 读 NOTI177 的开关。VM 0x8599A20 按普通币余额补差并设置角色领取标志，0x8647FE0 日切用角色等级，0x8647E60 通知及领取使用活动 4 第一档。CInventory::UseCoin 按普通、活动、付费顺序扣；自动售货机 1 号奖品加活动币，选角显示合计。活动 13 取疲劳时刻及两个配置小时；VM 0x84EC120 的选角时段外返回末尾 -1。证据 _tmp/daily-coin-ida-{vm,client}.log，原端 npc_shop_params.cpp、cuser_load_etc_postload_packets.cpp、event_value_types.cpp、inventory_value_state_batch026_runtime.cpp 和 user_premium_load.cpp。
- 修复前隔离角色有一枚付费币和一枚售货机活动币，CMD207 未应答、读库总数 2（_tmp/daily-coin-red-daily-coins.log）。WorldState、NativeDailyCoins、NativeVendingMachines、TutorialProgress、NativeCeraStore、NativeCeraCatalog、ServerHost、Program、NativeDailyCoinSelfTest 接入独立活动币小计、按普通币补差、角色领取持久化、活动参数和 [bonus] 类权益的 [coin] 及适用星期；旧存档未归属的余额沿用普通币。使用独立角色库，未部署或操作正式客户端、运行实例或存档。
- 隔离实测：初次领取 1 枚，三次副本复活先后消耗普通、活动、付费币，同日重登不能重领。活动 4 配成 3/5/7，28 级角色日切以 7 判断资格、领取以 3 补差；活动 13 的 12/18 时额外刷新已观察到。9 型既有权益的隔离 PVF 将 [coin] 从 2 改 4，写库失败旗标和余额回滚，同帧重试入账 7，期限结束再领取只得 3。测试使用正式输入 runtime85/Data/Pvf/Script.pvf（E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A），改权益包 64BBDF7A2233AF6E79B60B6D03E882C96A847307814D879C7B6C98A9C2F46159。dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> runtime85/Data/Pvf/Script.pvf；daily-coins、daily-schedule、vending、party-revival、premium-contract 在 _tmp/daily-coin-rules-*.log 均退出 0。
- 用户已暂停目标。最后补入跨领取窗口/跨选角的旧帧门槛和同账号第二角色断言，Release 及 daily-coins 通过（bb03a70ccb1a4ddca6dd6e8d3911ce81）。_tmp/daily-coin-final-inventory.log 在运行中按明确 PID 17232 停止；本组 wire 尚未执行，未将其记作通过。IDA 隔离副本已关闭。恢复时从最终 inventory 和 wire 回归继续，再核对星期限定权益及离线活动 13 边界。

### 12 月 5 日　复核遗忘契约费用及每日复活币的星期、离线刷新

- 恢复时 main 在 d355ee0，工作区干净。NativeCharacterSkillGrants.RestoreLetheTree 已按生效 PVF 扣逐级费用并恢复两树，NativeBoosterSelfTest.VerifyLetheRepricing 覆盖 CMD29 学习、开包、CMD210 重置、改价和到期选角。核对 _tmp/lethe-cost-final-booster.log 第 13–14 行：离线 4785/5 → 4740/3，另一树为 4920/6，在线换回原价后 NOTI19 和 SQLite 均为 4785/5。原先暂停的 inventory、wire 在后续便携构建批次已有成功结果，见 _tmp/windows-portable-{inventory,wire}.log 末尾。当前未改这些流程。
- NativeDailyCoinSelfTest 扩展角色选角和 CMD207 整链。85A user_premium_load.cpp 导入 [apply date]，CUserPremium::_CheckApply（0x86AE834）逐项与当地 tm_wday 比较。实际 etc/premiumlist_new.etc 的类型 9 有 [bonus]、[coin] 2，正式表未配星期。隔离包用相同类型配置 [coin] 4、只在周一生效。周日 18 时额外领取 0，离线到周一 12 时选角后补 4，角色库分别为 7、3。线上替换隔离 PVF 后使用新值。运行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-daily-coins runtime85/Data/Pvf/Script.pvf；Release 零警告零错误，专项退出 0。_tmp/daily-coin-weekly-{build,daily-coins}.log，隔离包 9A9BE9127F8BB004E3ADB25A637EC177729B9541FE549D45A4BBADE278BCCFFB。原包与已记录的正式输入相同。
- 正在核对事件 13 最早时刻之前的隔夜选角。VM 0x84EC120 的 -1 时刻经 CheckDailyScheduleTime（global_tools.cpp 0x846C0A8）按昨日 23:00 归一化，并与上次游戏时间比较；Inter_LoadEtc::dispatch、CUser::_SaveCharacData（0x8650AA2）、db_save_charac.cpp 和 db_load_charac.cpp 确认角色时间的读写。现有实现比较上次补给边界。本轮在隔离角色周一 23:01 退回选角、周二 00:01 重新进入，检查 SQLite 是否仍保留周一 18:00 的刷新标记。复现日志 _tmp/daily-coin-offline-red-{build,daily-coins}.log。全程未启动客户端、部署或写正式存档。
- 隔离复现退出 1，预期保留 1796637600，实得 1796655600。WorldState 与 NativeDailyCoins 增加可缺省的角色离开世界时间，NativeWorldSessions.Clear 在正常返回选角和连接释放的共用入口局部更新同一角色的 JSON 文档，完成后释放账号占用。选角额外检查上次离开时间是否晚于本次边界，旧数据无此字段时沿用已持久化的补给标记；在线定时仍按当前资源及补给窗口执行。本轮未改数据库表结构。
- NativeDailyCoinSelfTest 验证周一 23:01 返回选角、周二 00:01 进世界，保留 18:00 已领取标志。隔离库存模拟已花完，CMD207 回 0，回读仍为 0。周二 23:00 整离开、周三 00:00 进世界，CMD207 补 3，SQLite 为 3 且标志关闭。_tmp/daily-coin-offline-fix-{build,daily-coins}.log，Release 零警告零错误、专项退出 0。正式输入 SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。当前检查点：同一构建按序运行 daily-schedule、wire，日志 _tmp/daily-coin-offline-fix-{daily-schedule,wire}.log。
- 整链首次运行 daily-schedule 通过，wire 在 CharacterOption 测试返回选角后比较完整角色状态时失败，见 _tmp/daily-coin-offline-fix-wire.log。原因是首次实现把会话退出时间作为 WorldState 业务字段读出。已保留原断言，将时间作为 JSON 存档元数据，由选角的复活币事务单独读取。WorldState 中的共享更新 SQL 供 NativeInventoryStore、LocalStore 及 TutorialProgress 的完整文档写回复用，保留已保存的退出时间；未记录退出时间的旧角色仍可正常加载。再次 Release 零警告零错误，daily-coins 通过，标识 3e8804bf84284c71a80c276641dd518d。正串行执行 wire、daily-schedule、98 线参考包基础全量。日志 _tmp/daily-coin-exit-final-*.log。
- 下一批单机入口已找到实际原包样本：枚举 stackable/stackable.lst 中 669 个原生开罐物品，按 [int data] 检索装备路径，7254 的有效奖项包含 63006 等宠物蛋，7486 包含 47176 等时装。原端 cuser_lottery_transaction.cpp 分别使用 SetEggItem、InsertCreatureItem 和 AddAvatarItem；模拟端 NativeLotteryPot.OpenLotteryPot 对相应背包类型直接返回 17。原包扫描结果 _tmp/lottery-reward-types-check.log。尚待正常 CMD27 复现、确认当前客户端回读字段、各自的物品身份、提示和入库。
- 最终 wire、daily-schedule 均退出 0，隔离标识分别为 567546016e384154a86035ccec72559f、f9060ce2cbcb4a8a8a85c88921ee5906；原 CharacterOption 完整角色比较和各职业重选均通过。98 线参考包路径 artifacts/台服PVF国服译名-20261129/单机部署版/部署前备份-20261129-032433-019/服务端原包.pvf，实测 SHA-256 B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38，正在执行 --selftest。继续核对中奖原型：7254 的 63006 为 1 级、封装宠物，7486 的缺省奖 47176 是 1 级、15 天帽子时装；两只罐子最低等级均为 1。
- 两个开罐样本都可在正式奖表确定复现，无需替换奖池。按首次开启该物品时用隔离时钟 Unix 秒初始化的 NativeMt19937：7486 用 1796400001，首抽 78379，超过累计 76315，落缺省 47176；7254 用 1796400011，首抽 56627，落在 63006 的半开区间 [54618,58368)。记录的是奖表和伪随机数预测，尚非开罐成功验收。
- 98 线参考包基础全量 --selftest 已退出 0，NATIVE85_FOUNDATION 通过，隔离目录 0213af113b084e259823562bccb77af4 已清理。_tmp/daily-coin-exit-final-foundation.log。最终构建与三个原包专项均通过。当前改动留在工作区；本批未部署，未操作实机游戏或读写正式角色库。

### 12 月 5 日　频道名称直写时的 token=158（仅本地）

- 用户提供的 Downloads/Script.pvf 摘要 354248D7825C13C5631406BA594F81B0A155BF08A152A3E044724F309B4C3C32；与原 0828 客户端 PVF（B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）逐条比较目录中 403920 个条目的编号、长度及 CRC，差异为 etc/channel_info.etc 和 stringtable.bin。第 155 项为 [server]，156 为大区 1，157 为频道 1，158 为单个字符串“亡者峽谷”。旧发布程序 --inspect-pvf 对附件原样报 token=158；复现日志 _tmp/channel-158-attachment-red.log。排除了文本行数和 Tab 数量。
- channel_script_t.cpp 的 applyChannelScript 调用 ScanStr 读取名称，rdar_script.cpp 接受直接字符串或完整的表编号/键，ScanFloat 接受整数和浮点；频道行读完十项比例后允许单个空字符串。ChannelCatalog.cs、ChannelScript.cs 共用行读取器，保留原有名称键与表号，避免名称宽度改变造成后续字段错位；tools/export_native_channel.py 同步更新。当前客户端 0x464351/0x46436B 核查名称定界符，0x4647A7 读取末尾描述，0x1432B80 使用本机台服版本的字符页（默认 950）。本次在服务端目录响应字节处验证中文，没有操作游戏画面。
- NativeChannelReadinessSelfTest.cs 的真实加密频道请求验证含直接中文、整数比例和单个行尾空字段的隔离更新，旧引用行继续可读。首轮测试夹具给缺少地下城的战场模式 0 配非零比例，候选未发布；改用有真实地下城的模式 2，同一数值和断言通过。dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误；--selftest-pvf-runtime runtime85/Data/Pvf/Script.pvf 退出 0，日志 _tmp/channel-literal-final-{build,runtime}.log。另一个历史 VM 对照包有独立的末行缺频道编号，仍按错误拒绝。
- 附件实测：修正版 --inspect-pvf 读出大区频道数 31/31/36，见 _tmp/channel-158-attachment-fixed.log；Python 导出也读满 98 行。--serve 使用附件副本、隔离库和 127.0.0.3，单进程依次冷启动附件、原子换入原 0828、再换回附件。三次通过真实目录请求 9 解读应答 10，均有 36 条希罗克频道，11 线名称依次为“新手區 A”、表 4 的 channel_info_cname_11、“新手區 A”。日志 _tmp/channel-158-attachment-live.log 和 _tmp/channel-158-live-1zcktnfw/logs/server.log。用户原文件摘要复核相同，未部署、未提交或发布。

### 12 月 5 日　原版 0828 客户端直连（本地，实机由用户操作）

- 旧版 v1.0.1 没有 channel.cfg 时监听 127.0.0.1:7001，DNF (2) 的旧日志在 READY 后只有一次空连接。原包 DNF.exe（378C3D66EE380E8E662E8C75F4CC87BB3A9E1457010B672CD517D95B1BB64077）及 dbghelp.dll（DEC81D213BF9C0A52896E06661783384D37DA8E64DCF0C6E470B7B1F41D6A58B）与既有原样解压样本一致；本机 start.dnf.tw 解析为 127.0.0.2。11 月 26 日原包在此地址的 TCP 7101 已有实机选角、进入城镇记录。
- NativeChannelSchedule 改为原版频道目录默认值，已有显式 channel.cfg 继续生效。PortableInstallation 在原版端口启动前核对系统对 start.dnf.tw 的 IPv4 解析与监听地址；开发工具 tools/run-native.ps1 去掉默认客户端辅助进程。NativeProtocolSelfTest 从实际主机目录端口构造本地登录票据。README 说明原版 Run、hosts 与 v1.0.1 的配置方法。
- 实际安装 DNF (2) 只新增 Server/Data/cfg/channel.cfg，运行 v1.0.1 的 --check-runtime 确认 127.0.0.2:7101。备份 _tmp/stock-0828-backup-20261205-150316/native85.db 与已安装存档哈希相同。未改 Run 或系统 hosts。使用同一已安装服务端程序、SDK、配置和原包 PVF（B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）在隔离库经域名连接，真实目录请求 11/9/1 取得 36 个频道，11 线地址为 127.0.0.2:30011；登录和获取角色列表返回 SDK 封装 NOTI714。日志 _tmp/stock-0828-probe.log。
- 新源码 build.bat --ci 与发布产物 --selftest-wire 针对原包 PVF 通过，包含十二职业开场任务、回城和重选；日志 _tmp/stock-0828-build-final.log、_tmp/stock-0828-wire.log，标识 1f525343f5424d4a9cba3db055e76e3e。初次构建继承桌面环境的 PowerShell 模块路径，Windows PowerShell 无法加载 Get-FileHash，当前进程改用其标准模块目录后成功。未提交或上传。本轮没有启动客户端、操作游戏窗口，实机按钮和任务领奖由用户验证。

### 12 月 5 日　异机频道发现和换图、上架耗时（本地）

- 原版 0828 EXE（SHA-256 378C3D66EE380E8E662E8C75F4CC87BB3A9E1457010B672CD517D95B1BB64077）的频道线程确实接受连接类型 9 的数字地址。继续向上核对，0x93D44A 的启动辅助函数先对 start.dnf.tw 调用 gethostbyname；解析失败会返回，成功才把内部字段填为 9、解析得到的 IP 和 7101。0x93D830、0x93D8B0 和 0x51E95F 读取的是这些内部参数。单改外部票据首字段没有绕过发现的证据。玩家确认加载其免 hosts 组件后可见频道；尚缺组件文件和目标地址。已知本机旧 DNFServer.ini 的目标是 127.0.0.1:7001，与当前默认 127.0.0.2:7101 不同。
- PortableInstallation 恢复按配置的数字地址探测监听：客户端有进程内解析组件时，启动器自身的系统 DNS 结果不能代替客户端的解析。本轮没有修改客户端、系统解析或票据格式。README 区分原版和已有免 hosts 组件的检查方法。
- NativeGameInbox、ServerHost 给完整帧标记单调时钟，在 CMD16/36/37/45/183 的 REQUEST_READY 写明已读帧等待、解码及 SDK、取得资源的毫秒数。SLOW_DISPATCH 和 SLOW_SEND 记录超过一秒的分派和编码/SDK、写出；PVF_ACTIVE 标记本机使用 file-id 或 full-hash。RECV 与 SEND 是服务端观察，点击前后及客户端渲染需和玩家时刻对照。
- NativePvfRuntime 在本机 NTFS 不能取得 128 位文件标识时改取按句柄的 64 位文件序号与卷序号；仍核对 ChangeTime 和替换身份，ReFS 保留全宽标识，不可信的文件系统仍逐次做完整摘要。此前本机读日常 PVF（E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A，263126292 字节），8 次未变化的检查 3 ms、0 次重新哈希；强制逐次哈希为 7550 ms、8 次。副本内已绑定资源，普通换房不会逐包重读 PVF。未在 Win7 上运行。
- 同会话历史日志抽取：pre-dungeon-merchant-20261128-202310 共 16 次 CMD45 至 NOTI29 为 0–9 ms；appearance-20261125-141459 和 142506 两次 CMD183 至 ACK183 为 27、22 ms。证据 _tmp/channel-delay-check/historical.log。不是反馈玩家的现场日志。
- 本地自包含发布与 --check-runtime、原版 PVF（B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）的 --selftest-services、--selftest-wire 通过。正在串行核对资源更新、隔离启动器和数据库写锁实验，日志 _tmp/channel-delay-check/。正式角色库、GitHub 发布和游戏窗口保持原状。
- 资源回归 --selftest-pvf-runtime 退出 0，覆盖同时间戳替换、已绑定副本、无文件标识时的内容校验、频道和登录随资源热更新。另用 legacy-id.ps1 调用构建产物声明的旧 Win32 API，同文件反复取号稳定、同长度同修改时间的替换得到新号。日常 PVF 再测依次为 3 ms（0 次重读）和 7612 ms（8 次重读）。没有旧驱动实机。
- 隔离目录使用新 Server 及 SDK、原版 0828 PVF，把目录配置为 127.0.0.3:7101。用参数记录程序代替 DNF.exe，生产 --launch-client 启动成功并传入配置地址；独立协议探针直接对数字地址请求 11/9/1，取得 36 个频道，连接 30011 并收到 SDK 角色列表通知 714。见 _tmp/channel-delay-check/direct-probe.log。未用真实客户端验证免 hosts。
- 真实金币上架 CMD183 隔离回归中，用第二个 SQLite 连接独占写事务 32 秒。16:39:09.835 收包，16:39:39.855 报 SQLite Error 5 / database is locked，39.856 发出失败 ACK，合计 30.021 秒（资源检查 0 ms）。释放锁后同一会话成功上架 22 ms，重放 2 ms，库存与保证金只扣一次；之后部分购买、回滚、结算亦通过。日志 _tmp/channel-delay-check/busy-probe.log。此实验重现的是超时后失败；玩家成功或失败、时间段及 server.log 仍待取得。未缩短 SQL 超时。
- 可供本地复测的自包含目录 artifacts/package/Server，Native85Server.dll SHA-256 E83770987035B3C5A5B8F1FFDF0F145A7CB460A8272E613737121D14B9695B88；没有部署到日常安装或上传。前次独立字体库由隔离 GDI 程序验证，当前原版 Run 仍未接入。

### 12 月 5 日　Windows 服务端单文件发布（本地构建）

- 旧 85A 构建根目录实数为 201 个文件。A13 的 standalone-server/server 使用一个主 EXE，旁边仍有 SQLite 和 ASP.NET 原生 DLL。85A 的 build.bat 改为使用 .NET 自包含单文件发布；Native85Server.csproj 将主程序、托管程序集、原生运行时、SQLite 和加密适配器打包，调试符号内嵌。启动脚本、可编辑配置以及独立 32 位 SDK 的会话程序、DLL 和三份配置保留外置。README 说明迁移目录和临时解包缓存。
- NativeDungeonRecoverySelfTest 的独立恢复子进程在通过 dotnet 启动时从实际命令行取得程序集路径；在 EXE 下直接启动当前进程映像。首次单文件构建的 IL3000 指出了原 Assembly.Location 不适用于嵌入程序集，已修正。隔离验证记录在 _tmp/single-exe-20261205-191950；当前检查点为正式入口的重复构建、中文空格目录搬迁和协议回归。
- 重复发布暴露了配置清理回归：首次发布可读 siroco.cfg，第二次 SDK 增量清理移除了它。显式将原有六个 cfg 文件列为外部发布项后，连续两次 build.bat --ci 均通过 --check-runtime，且从旧版目录增量发布能清理构建清单内的旧 DLL。最终根目录实际四个文件（Native85Server.exe、start-server.cmd、start-client.cmd、VERSION.txt）、零 DLL，保留 cfg 与 Data/dproto85；EXE 为 83667384 字节，SHA-256 8D287D19A647B2DA4C3F02F2A2468888F4799E3BF34D47813226C1C3C8262ABD。
- 将实际产物复制到“便携 路径/Server”，使用全新本地解包缓存和同级 Run/Script.pvf（原 0828，B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）。从另一工作目录运行 --serve；使用 start-client.cmd 加参数记录程序验证同级 Run 的路径、账号和配置端口；真实目录请求 11/9/1 返回 36 条，连接 11 线后返回 SDK 角色列表 714，隔离 SQLite 内查到实测账号。--selftest-wire 覆盖十二职业开场任务、换房、回城和重选，退出 0。--recover-dungeon-clears 在已无待结算的隔离库返回成功。见该批目录的 build-1.log、build-2.log、probe.log、wire.log 和 recover.log。日常安装及正式存档未改，未启动游戏、未提交或上传。
- 用户随后指定部署到日常目录 D:\网单\DNF\85A\DNF\Server。停用状态下完成目录切换；完整旧版保存在 D:\网单\DNF\85A\Server-部署前备份-20261205-193820。现有 Data（含存档、频道配置和历史 PVF）、cfg 和 logs 逐文件 SHA-256 比对通过；native85.db 摘要 44088C6AAF8A0A52473AF6FE653BAE50DFCEC864B6231A3C48D4643B989EE239。目标 EXE 与上条验证产物一致，在安装目录运行 --check-runtime 通过 SQLite、加密库和频道配置检查；根目录 4 个文件、0 个 DLL。证据 _tmp/single-exe-deploy-20261205-193820/result.json 和 runtime.log，未启动游戏或正式服务。
- 用户确认在日常 DNF/Run 复用 85A 汉化客户端（修复输入法问题）的组件，保留原端口。已检验来源并部署三份原样 DLL 和 DNFServer.ini，配置仅把目标 IP 从虚拟机地址改为 127.0.0.2，域名 start.dnf.tw，OriginalPort 和 RedirectPort 均为 7101，与服务端 channel.cfg 一致。原版 dbghelp.dll 已备份至 D:\网单\DNF\85A\客户端汉化部署前备份-20261205-195150。部署后核对配置、DLL、日常 EXE 和 PVF 摘要，见 _tmp/localization-20261205-195150/result.json；字体、输入法和频道显示待用户启动游戏验收。

### 12 月 5 日　希罗克固定频道表，关闭 10 线龙之路（本地）

- 日常 Server/Data/Pvf 无当前 Script.pvf 覆盖，实际使用同级 Run/Script.pvf，SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A。旧 EXE 经目录握手 11/9/1 发布 22 条：1、6、10、11–24、52–56；其中 10 的名称键为表 4 的 channel_info_dname_14、地下城组 [dragonroad]。_tmp/fixed-siroco-20261205-200506/red.log 已复现旧目录仍返回 10。
- LocalChannelTable.cs 内置同一份频道行与频道地下城分类，只删除希罗克 10 线，沿用原本的名称引用、类型、经验加成和十项比例。频道脚本和列表仍发送实时监听地址、容量与在线人数。ServerHost 启动时绑定固定游戏端口再发布目录，NativePvfRuntime/NativePvfResources 使用固定频道行构建依赖它的规则；其他资源照常按代际更新。Program 的运行入口与 --inspect-pvf 的原文件检查区分处理。README 更新。调整频道就绪回归和两项有意修改测试频道的专项夹具。
- 检查点：通过旧包复现，开始单 EXE 发布和隔离回归，证据目录 _tmp/fixed-siroco-20261205-200506。两份实际 PVF 检查加密目录数据与 30010 拒绝连接；资源专项在单进程修改频道行和登录版本，检查两类配置各走预期路径。
- 新单 EXE 已构建。分别用日常 PVF 和原 0828 PVF（B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38）启动隔离服务。解密 9/10 的完整脚本文本逐字节等于日常基线去掉 10 线后的导出；1/3 返回正确的 21 行和端口；两次对 30010 的连接均被拒绝，11 线 SDK 返回角色列表 714。战场、专用决斗技能专项通过。完整回归第一次在自选测试长路径下遇到 260 字符的 SQLite 备份路径限制；改用默认临时目录，WAL 备份与独立子进程恢复已通过，继续后续回归。
- 默认隔离路径重跑完整 --selftest 退出 0，工作目录标识 39fc873016af43a1b482ab37e592c86b。验证登录版本在同进程替换后生效，过期版本返回 23；两类目录回复逐字节不变，全部监听保持，部分启动绑定冲突回滚，PVF 业务缓存和副本旧快照隔离通过。部署仅替换日常 Server/Native85Server.exe，SHA-256 E93A8BBD7B10A52574E0D2CD50CD63286D7B34BF1C08E284DDDAB0DD2600B493。安装目录 --check-runtime 确认为 127.0.0.2:7101，存档摘要 44088C6AAF8A0A52473AF6FE653BAE50DFCEC864B6231A3C48D4643B989EE239。旧 EXE 备份在 D:\网单\DNF\85A\固定频道部署前备份-20261205-203125；未改日常 PVF、未启动游戏或上传。

### 12 月 5 日　首次选线等待与客户端加载页耗时（实机日志及隔离计时）

- 日常客户端 20:34:08.664 启动连接监视，08.745 已将 start.dnf.tw 指到 127.0.0.2；16.292 才连 TCP 7101。16.292–16.301 客户端日志完整记录目录 11/12、9/10、1/3，耗时 9 ms。第二次查询 24.258–24.259，约 1 ms。该次日志没有游戏频道连接；请求之前的约 7.6 秒没有客户端资源加载分段数据。没有操作客户端。
- 已部署旧版曾在两次隔离连接中从 CONNECT endpoint=3/11 到首包各耗时约 3.14 秒。新建 _tmp/first-channel-20261205-203650，使用日常 PVF（E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A）、隔离新库和会话 SDK 计时，单个服务进程连三次。baseline.log：从连接到收到首包，依次 3159.93、2.56、0.72 ms。首次登录 ACK 为 68.43 ms，角色列表为 8.42 ms。
- Native85Server.csproj 为单文件发布启用非组合 ReadyToRun，由 SDK 在构建时生成服务端机器码。包结构、业务和协议沿用既有实现。build.bat --ci 通过，precompiled.log 首次连接 17.65 ms，同进程重复连接为 2.39 与 0.75 ms。验证仍在进行：新旧包交替冷启及 --selftest-wire，确认后部署。
- 三组对照汇总（首次请求，毫秒）：旧版 3159.93 / 3112.74 / 3226.25，新版 17.65 / 17.87 / 17.41；首次登录 ACK 新版 58–63 ms，实际 SDK 角色列表 3.65–3.92 ms。服务端进程启动至就绪旧版 9.10–9.14 s，新版 9.69–9.90 s。EXE 从 83,667,384 增至 95,772,600 字节。原 0828 PVF B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38 的 --selftest-wire 通过（十二职业开场、换房、回城、重选等）；证据 old-{1,2}.log、new-{1,2}.log、wire.log。日常安装已备份旧 EXE 至 D:\网单\DNF\85A\选线首包优化前备份-20261205-204817，并仅替换 Server/Native85Server.exe（SHA-256 CCE18B36D6391721791269B6B8FD0487B53B122CBD049AE63C1F8F6FF27AB1B1）。安装目录 --check-runtime 通过，角色库摘要保持 44088C6AAF8A0A52473AF6FE653BAE50DFCEC864B6231A3C48D4643B989EE239。启动画面到第一条频道请求间的加载尚未定位，未启动实机游戏。

### 12 月 5 日　v1.0.2 游戏目录覆盖包与本机 GM

- 提交 2512b7886b1dc8c7b3499ffbf62170ea624f7750，GitHub main、v1.0.2 标签和公开 Release 对应同一版本。README 改为自备 0828 客户端、合并 Server 和 Run 的安装教程。build.bat、restore-dproto85.ps1、Windows 工作流加入四个经过哈希验证的客户端组件；离线从本地目录取，在线从固定版本资产取。旧服务端 SDK 仍从 v1.0.1 提取。
- 干净检出通过 build.bat --ci。ZIP 中有 20 个清单内文件，无客户端本体、PVF、存档或日志。Run 包含 dbghelp.dll、db_ghelp.dll、DNFServer.dll、DNFServer.ini；免 hosts 指向 127.0.0.2，端口 7101→7101。ZIP 为 45519062 字节，SHA-256 E009AACD2E2B6C548A463F2D832C3528EFCB2E1FF05FB2DD7131B2D768E31069。中文路径覆盖原版必要文件后，从新包服务端读取同级原版 0828 PVF（B4EE7EF6D9BB091ACDE8115A09E5BC54FBC1D3A77E13515065F40B4DDF85BC38），返回 21 条频道及角色列表 714。实机游戏由用户操作。
- Release 公开后，为日常库默认账号 codex85 授予 gm_manifest.level=1；SQLite 在线备份并通过完整性检查，备份在 D:\网单\DNF\85A\GM授权前备份-20261205-211245\native85.db。使用正式库隔离副本验证 v1.0.2 登录 ACK 的 GM 标志为 1、角色列表可读。当前 PVF（E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A）的 clientonly/gmcmdmap.co 原始韩文字符串按 CP949 读取，142 项与中文用途逐一对应，写入游戏根目录 85A-GM指令.md。服务端 GM 文本处理已接入 //dhflwls 和 //kill。证据 _tmp/release-v1.0.2-20261205-205537/{build,package-check,gm-check}.log。

### 12 月 5 日　本机 GM 命令接入（进行中）

- 依据日常 Run/Script.pvf（SHA-256 E2E01461ED7152AFEA305A6ED5ADD6FE5A2EAC053AC202D13E2F019BECA6052A）142 项定义、85A 参考源码 old_game/gm、客户端 EXE、VM 对照。原客户端 sub_BAE710 将双斜线文本写入 CMD176，另有本地处理如 0xBAE2E0 的 showmaster、validatemaster。CMD62 在 VM 0x8376E90 的已授权路径直接返回；不能从 PVF 编号推断操作码。
- NativeGameMasterCommands、NativeGameMasterStore、NativeCeraCatalog、NativeRainbowEvent、NativeQuestStore 和 ServerHost 增加命令解析、事务与回包，增加重放防护。现有接入编号 1、2、7、10、11、14、15、30、31、32、35、40、41、64、67、68、72、73、78、88、95。角色等级调整按逐级 PVF、两树点数和原生等级上限处理；普通道具数量取 100 与 PVF 堆叠上限的较小值，装备一件，宠物走独立栏。GM 任务就绪标记限对应任务，领取走原事务。当前房间与本次副本后续房间清怪、仓库和契约等复用各自 owner。
- 按用户确认，空 execute 保留空行为。VM 虚表 0x86FF238、0x86FF250 的 execute 分别为 0x8375880、0x8375890，均直接返回，故 npcfav、favterm 仅解析参数。另有原生未注册转发目标：VM 0x8378AC0 将 mailitem 转发给 61，但 0x8374920 全部 28 个数字注册项不含 61，0x83789C0 仅在查询成功时执行。已排除从独立 CAddItemByMail 类存在直接推断命令可达。其他如 dirty→31、durable→41、sumhell→21、guildfund→65、guilddebug→66 同属转发表缺目标；与具体聊天命令、客户端独立处理仍须逐项对照。未给其余原表项目统一返回成功。
- 隔离协议自检 NativeNetworkDungeonReturnSelfTest 覆盖权限、首次开启、CMD176 数值及实例背包、等级与两树点数、任务受理/交付、别名、重复报文、库中余额、仓库、契约、黑名单、后续房间及首领结算等。首次契约到期测试发现 ActiveContracts 把远期秒数转为 int 会溢出；修改事务为 UPDATE … RETURNING type，保留夹具与原断言。普通 Release 构建与 wire 已通过多批。目录 _tmp/gm-commands-20261205-220012，wire-first.log、wire-second.log、wire-level.log、wire-quest.log、wire.log；正在用最终单 EXE 验证 --selftest-wire、--selftest-quest、--selftest-pvf-runtime。尚非全部 GM 完成，未提交、推送或发布。

### 12 月 6 日　GM 扩展、85 级与普通首领房死亡顺序

- 用户更正空函数/未注册者的策略：有明确 PVF 用途的补实际效果、标注模拟端扩展，取代上一条保留空行为的阶段决策。已在隔离库验证 //npcfav、//favterm 真实关系、信赖到期边界、送礼及每日限制；//mailitem 创建实际附件并阻止相同报文重复发放。//dirty 调用当前 PVF 的异界装备资格、词条概率、属性与稀有度数值。另接公会资金/经验、装备耐久等。NPC 信赖扩展按当前 PVF 最上档/第三档阈值，正数天数开始信赖，零天回第三档，超期限后按第三档读取。
- //lv 采用 85A 的 1–85 上限，超界按原生范围取值。隔离协议测试依次验证 51、70、85、86 和降回初始，核对双方技能树、PVF 累积经验、持久化和回包。初次扩充断言发现 //lv 自身还会先发 CMD439，旧通用测试屏障会误吃等级变更产生的 439；改为先校验本次 NOTI37 再执行屏障，原有断言保留并改进错误信息。
- 普通首领清房。0828 EXE NOTI115 reader 0x5817C0 的 depleted 分支调用 0xABD260/0xABD330 遍历敌对演员；0xABD260 设置的状态经 0xA198B0 写入，而随后 NOTI38 处理会用 0xA198E0 读取并跳过常规分支。原版 85A 的服务端本身也有一秒首领收尾计时。旧实现虽逐只发死亡，但先发最终确认。新增严格顺序断言在旧版得到 death=14、ack=2。ServerHost/TutorialRun 在单人普通最终首领房先走存活目标的逐只真实击杀/掉落/经验，再发最终确认和通关；实际最后一个首领死亡可启动收尾计时，切房清理挂起确认。两种 CMD39/CMD117 顺序的加密洛兰测试均覆盖逐只 UID、只发一次、评分、掉落及后续结算。实机动画未观察，多人独立流程未作相同验收。
- 首个本地批次已部署到 DNF/Server，旧 EXE、原始 Script.pvf、原 GM 清单位于 D:\网单\DNF\85A\GM85与首领死亡部署前备份-20261205-235557。用户日常 PVF 的命令文本用单独新字符串将 //lv [1~70] 改成 //lv [1~85]；仅 gmcmdmap.co 和 stringtable.bin 两个条目的 CRC 改变，142 项中除该显示串外 token 一致。日常文件新 SHA-256 BE6E9B78F4486E0DEC0FC7EE1F452B9E48A0836F8C844DE34743F62980A796FF，全部 403920 个条目通过 --verify-pvf。旧 25 项批次 EXE 摘要 21D3597B48545F8C244AD9B7DEB08CE8741E742FF12E65A20DD664B7F24BEB31。未改客户端 EXE、DLL、正式账号权限或存档。
- 第二批增加转职/觉醒、年龄、决斗等级、幸运点、副职业经验、宠物经验/饱食度、公会势力点、配方材料、称号簿和成就命令。GM 扩展事务沿用部门业务模型；NPC 信赖到期在读取角色时也落库。日常更新 PVF 的 --selftest-wire 已通过，按角色重新读取等级/积分/技能点和任务等。第二批单 EXE 发布和专项验证进行中，证据目录 _tmp/gm-commands-20261205-220012。
- 最终本地部署：GM 文本注册 49/142 项；客户端另定位 showmaster、validatemaster 两条处理，客户端画面未实测。其余 91 项仍标“原表”，不能算作已接入；涉及客户端判定框、坐标、图像信息等还需对应客户端调试入口。尚有服务端玩法和活动类命令待实现，不将缺失注册的原版分派当成功。补入装扮生成、宠物进化与装备、异界与极限祭坛次数重置、战场列表、绝望/死亡之塔楼层和公会签到重置等；游戏根目录的 85A-GM指令.md 已与注册编号对照，并注明当前 PVF 摘要。
- 单 EXE 通过 build.bat --ci，以更新显示范围后的日常 PVF 通过 --selftest-wire、--selftest-avatar、--selftest-death-tower、--selftest-entry-counts、--selftest-creature-evolution、--selftest-guild-attendance；前批通过 --selftest-quest、--selftest-npc-gift、--selftest-achievement、--selftest-guild-growth 及资源更新专项。日志 _tmp/gm-commands-20261205-220012/end-selftest-*.log。程序部署到日常 Server，最终 EXE 摘要 E9169A61E283DCB5D54466E640EFF9C883AAED0181EC558451ADD7FB9EFEEF2F；安装路径 --check-runtime 通过，正式角色库摘要 A9571781D1812D78E51A53BAFB979C30D88A690EA1B9B31271647D00E68D6B69。末次替换前 EXE 备份为 D:\网单\DNF\85A\GM第三批部署前备份-20261206-004553。未上传 GitHub，未启动游戏画面。
### 12 月 6 日　GM 第四批与后续指令核对

- 第四批已部署到日常 Server。修改 NativeGameMasterCommands、NativeGameMasterStore、NativeTownEconomyStore、NativeSecretShop、NativeBloodAdmission、NativePartyDungeon、ServerHost 及 wire 自检。接入下次强化成功/失败、移动、活动启停、祭坛开关、加百利、奖池预览、装备掉落与结算评级。道具冷却可清，客户端技能冷却待验。日常指令表此时为 60 项整项接入、1 项部分接入、2 项已定位客户端处理、79 项原表。
- 日常资源 D:\网单\DNF\85A\DNF\Run\Script.pvf，SHA-256 BE6E9B78F4486E0DEC0FC7EE1F452B9E48A0836F8C844DE34743F62980A796FF。第四批 build.bat --ci 的同一 EXE 通过 --selftest-wire、--selftest-equipment-wire、--selftest-secret-shop、--selftest-altar-entry、--selftest-daily-schedule、--selftest-party-dungeon。工作区 _tmp/gm-next-20261206-085314/publish.log、end-selftest-*.log、deploy.log。日常 EXE 42A7493DD9D27CAF866C8A30646F03DA2428BF292245C28B327DC79517FAD6E5，备份 GM第四批部署前备份-20261206-092156。
- 后续源码包含决斗任务、GM 技能/装备、角色可见性、公会解散等。NativePvpMissionBook 按 pvp_mission/mission.lst 和 etc/missionsystem.etc 构建，隔离回放确认相同 CMD176 只发一份奖励。角色制作熟练度取 etc/itemmakingskill.etc，依据 CItemMakingSkill::SetItemMakingSkillPoint 及原生 350 通知。个人势力点依据 IncreasePowerWarPoint、CUser::make_basic_info 和 CGuildServerProxy::OnBuyItem。第四批之后的开发构建与 wire 见同目录 wire-fifth-core.log、wire-itemskill.log。当前正在检查成果包 _tmp/gm-fifth-20261206；这是中间版本。
- 从 gmcmdmap.co 字符串原始字节按 CP949 核对详细说明：131 针对后续接取的任务自动执行 questclear2；135 支持不填等级、只填一项或范围，明确无奖励；112 按最多三组编号和百分比；117、127 依赖鼠标悬停/工具提示，127 还要求 F4。在原版 0828 的客户端聊天预处理 0xBAE710 / 0xBAE6A0 及各子分支，定位 showmaster、validatemaster 的本地行为，所查路径不包含 showcmd、showpos、showbox 等。新实现和未覆盖项分别核验，未做画面测试。
- 第五批按原始韩文帮助修正 112、131、135。随机装备允许一至三组独立百分比，去重并校验当前 PVF 可生成的类型、数量和同一词条组。普通接受任务及 GM 接任务共用就绪通知，正常交付领取奖励；重放、防跨角色和退出 GM 清理沿用会话权限。史诗清除按零、一或二个等级参数，原表明确无奖励。新增 115 原生类别 0–10，85 级及各级别限幅，NOTI350 写 11 个类别值。世界存档只是现有 JSON 字段扩展，旧档缺字段按原生初值读取。
- 70 个人势力点走原生增加逻辑，上限 9999，个人资料最低信息中的两字节改为真实余额。城镇购买 NPC 37 的个人势力点称号按 PVF 扣款，余额不足或背包问题应整笔拒绝。11 月原表缺共用币种时统一拒绝的专项，现分别断言无公会货币、个人余额不足、具备 3000 点时商品与扣款均落库。
- 97 startwarroom 保留正常入座/收费/疲劳/波次，GM 可以让一席的房间开始实际倒计时。42 sumhell 修改本次单人主动深渊的封印房，使用绑定资源版本的怪物编组、专属难度及资源表；房间已建立后拒绝。附加验证覆盖倒计时、首波、费用及重复报文，深渊入场券、替换后的真实演员和拒绝修改已进入的封印房。发包与持久化的开发构建通过，见 _tmp/gm-final-20261206/check.log、dev-wire.log、dev-war-rooms.log、dev-active-hell.log、dev-town.log。
- 本轮已排除用战场或祭坛专用刷怪包给普通副本召怪。原表 44 另涉及 dungeon 100：日常 PVF 有 dungeon/southerndale/grimseeker.dgn，但 dungeon.lst 和世界地图 14 均缺登记。原 85A 参考 script_initializers.cpp / world_map_script.cpp 会恢复这两条，etc/power.etc 的个人入场门槛为 10；副本另声明 revision table。单纯加点不能算命令已完成。原表 100 的“今日公会成员”来自 Inter_TodayGuildMember/NOTI304，是指定成员与组队奖励，非公会签到。127 的 F4 导出是客户端完整 tooltip，与服务器物品属性报告分列。
- 第五批最终本机验证及部署：同一自包含 EXE 经 --selftest-war-rooms、--selftest-active-hell、--selftest-wire、--selftest-town、--selftest-option-give、--selftest-quest，隔离专项成功。前序构建另通过 services、guild-departure、avatar-compound、card-bind、town-skills、manual-pvp、craft。部署后执行 --check-runtime，日常 EXE SHA-256 70BAFDE9CCE7084B34A640B2DB48272B2E5BB48ED0EEAD7E8F68FC0079A9A35E，正式库部署前后均 A9571781D1812D78E51A53BAFB979C30D88A690EA1B9B31271647D00E68D6B69，日常 85A-GM指令.md 与审核副本摘要一致。备份 D:\网单\DNF\85A\GM第五批部署前备份-20261206-104839；日志 _tmp/gm-final-20261206/{end-selftest-*,deploy,publish}.log。共有 87 项服务端有实现，含 7 项部分效果；2 项客户端已定位、53 项尚未接入。无 GitHub 发布或应用内操作。继续核对剩余 GM 及客户端入口。
- 第六批，NativeEquipmentPartSets 从当前 PVF 的 equipment/equipment.lst、各装备 [part set index] 和 etc/equipmentpartset.etc 的部位列表解析。属于同部位的多件候选按可穿职业、背包类型与 ID 顺序选定，保留输入上衣。仅读取当前服务器可解析的脚本，候选表每个资源快照首次使用建立。装备以现有工厂创建，装扮由 CreateAvatar 发放永久实例，整套入包与角色/装扮信息共用一笔事务。日常 PVF 夹具 100411 为五件装备、48823 为八件装扮。隔离装扮栏至 104/105 时拒收整套，已有实例数与角色重载一致。修改 NativeItemCatalog、NativeGameMasterStore、NativeGameMasterCommands、ServerHost，新增 NativeEquipmentPartSets，扩展 NativeEquipmentSetSelfTest 与 NativeNetworkDungeonReturnSelfTest。
- 29 sethp：0828 NOTI136 客户端注册 0x58FB1D，reader 0x5847D0 取角色 UID 与 32 位 HP，对找到的角色调用现有处理；原生 CAssaultPlace::_MakeChangeHp 亦写 u16 UID / i32 HP。本地先在单人普通已加载副本发给本人，保留为部分实现，尚无血条画面实测。决斗任务另验证装满奖励页时真实拒领、保留任务及原物品，腾出空间后重试一次到账。日志 _tmp/gm-sixth-20261206/{set,wire,build}.log。最终单 EXE 另覆盖随机装备两个不同词条百分比的落库和重放单发，待构建及回归后部署。
- 第六批最终单文件通过 --selftest-wire、--selftest-equipment-set、--selftest-option-give；日志 _tmp/gm-sixth-20261206/end-selftest-*.log。本机部署及 --check-runtime 通过。EXE=D:\网单\DNF\85A\DNF\Server\Native85Server.exe SHA256=0974AC46242D5A5AC0373A1A92CCC928D629941954229314801D5E0C5DDA6F11 DB=A9571781D1812D78E51A53BAFB979C30D88A690EA1B9B31271647D00E68D6B69 backup=D:\网单\DNF\85A\GM第六批部署前备份-20261206-112453\Native85Server.exe 。正式库部署前后摘要一致，未启动游戏、未提交或推送。清单 SHA-256 B843D3BED15A0473F5316B8A398EA8EF8054E10831F18D2D4ACB93F7B454F2A7 ，共 81 项服务端实现、8 项部分实现、2 项原客户端入口、51 项待接入。
### 12 月 6 日　GM 第七批、南部溪谷原入口与客户端边界

- 从第六批的 51 项原表逐行对照 gmcmdmap.co、85A C++ 分派、0828 客户端 reader 与本机活动 PVF；本轮按用户要求不改 EXE/DLL、不操作游戏窗口。新增操作为 12、13、36、44–50、52–55、77、83–85、89、91、100、129、141、142，另外补既有 39 的会话冷却与 69 的通用快捷栏使用。服务端只根据已授权 GM 账号的活动角色执行。112 等上一轮已验证命令沿用原结果。
- 南部溪谷：参考官方 85A script_initializers.cpp / world_map_script.cpp、配对 PVF 的 map/map.lst、dungeon/dungeon.lst、worldmap/granflorishillside.wdm、town/hendonmyre.twn。日常 PVF 缺世界地图 14 的入口行、赫顿玛尔区域 7 指向另一地图，且缺 dungeon 100 和 12000–12019 的地图索引；本包已有全部 DGN/MAP 资源。隔离修补仅改变以上四个条目与 stringtable.bin，保留全部原条目、原字符串编号及 GM 表。早期试用原 PVF 时在地图入场校验发现入口不可达，随后补齐原始映射，撤销临时 GM 直入方案。字符串表同时校验旧索引、偏移基准和新索引。当前候选 PVF SHA-256 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED。全部 403920 条 CRC 通过。新地图沿用 PVF 的 10 点个人势力门槛与不可翻金牌标记，金牌禁用随已承诺结算保存。开发及单文件回归看到 CMD15/16 正常入场 12000，加载并回城。
- 势力按本服务组记录开关、参战角色、阵营、个人强化、连胜。参考 power_manager_join_power_war_runtime、game_world_power_war_lifecycle、inter_power_war_dialogue2_returns、pvp_assault_state_callbacks。NOTI161/162 时刻与结局、216 强化、224 连胜和最低人物资料；连胜公告门槛读 etc/power.etc。普通多人袭击的比分、排位、胜方奖励未实现，目前 GM 场结束时无袭击得分。不能把 GM 分组与原生全套多人战活动等同。
- 城镇入侵依 etc/villageattacked.etc、当前服务器地图的 [attacked monster info] 七列（权重、位置、关联地下城、战斗限时），原生 village_attacked_runtime、packet_dispatcher_village_monster 以及 CParty::OnFightVillageMonster/OnFinishVillageMonsterFighting。在同频道公布每个区域真实对象和 UID，定时补怪，263 检查位置和占用，选择对应单房间战斗，264 检查服务器存活怪，失败解锁入侵怪、成功移除，实际给出 249 和返回城镇。GM success/fail/end、超时、退出均有对应状态处理。模拟端限时自然结算采用至少一场成功作为防守胜利条件；防守成功最多返还 5 点疲劳。全服 monitor 的区域目标和复仇地下城奖励/惩罚仍是缺口，未假发奖励。隔离单文件测试验证创建、参战、清房、判定成功/失败及移除结局。
- 第三期勇者参考 item_upgrade_3rd_chronicle.cpp、CItemUpgrade::make3rdChroniclePacket (0x854A9AA) 和 0828 CMD367 (0x577890)。读取材料 [3choro enchant] 和目标 [character item check]；两个气息独立记录，装备清单与增量均在公共尾前发送材料编号、职业、转职、装备类型与技能索引；公共尾的独立升级字段保持正确。成功写装备，失败消耗目标、向背包发分解结果，事务提交后回包。原生概率或 GM 强制结果均保留业务条件，reset 恢复 PVF 概率。其他角色职业不可直接写入不相符数据。//super 解析角色脚本职业/觉醒名称与 n_string 的繁体文本，同时支持简体名称，在单一事务同步当前基础职业的转职、等级与技能树；跨基础职业未实施。
- //guilddebug 1 从真实公会成员选取，存角色 JSON 并发送 NOTI304。重置按成员编号轮转，重登读取当天同一成员；独立于签到。//add item -1 使用账号 12 号限时权益；//pcroom on/off 使用本服务组当前会话，off 后重登释放，副本正常翻牌取 pcroom default、pcroom event，额外奖励取 pcroom bonus，活动 29 使用 PC 空卡表。同一角色会话的里程开关用商城 11 号分组控制新订单，已入账回执保留。//itemseed 可识别当前 PVF 样本表确定的品级，任意种子所对应的精确百分比仍无可靠入口。//tm、//testai 复用正常建新房时的同类出生点和独立 UID，限下一个合适的新房间；不重置当前房间。//kill u/all 清除对应队伍的服务器演员；可破坏物尚缺本机对象映射。//use item 复用属性和普通堆叠两条业务入口。需额外目标或界面参数的使用仍待接入。
- 核对客户端 0828 NOTI22 对本人的 UID 跳过位置写入，不能冒充副本内脱困；NOTI39 会执行实际拾取侧效果，不能用它伪造地面道具移动。原表 22、23、24、28、38、56、59、60、62、63、65、74、92、96、107、108、109、111、128、132、134、139 归入客户端操作跳过，未把另一个窗口、聊天打印、累计计分当作对应 UI。51 缺少无尽祭坛 BP 更新入口，不能用 BloodWeek.Points 替代；81/82 未接入 Clean Pad 官方调试服务；110 的公平决斗场燃烧场数不能按普通疲劳燃烧替代；143 缺促销网吧注册名单和计时积分规则。无法由现有证据断定这些条目一律需要 EXE 源码。
- 所有测试使用隔离数据库及 _tmp/gm-remaining-20261206/dale.pvf。首轮单文件 build.bat --ci 及 --verify-pvf、--selftest-dungeon-metadata、--selftest-war-rooms、--selftest-guild-attendance、--selftest-effect-bonuses、--selftest-wire、--selftest-chronicle-ticket、--selftest-party-dungeon、--selftest-pvf-runtime 通过，证据 end-*.log、publish.log。最后补的共用物品字段、召唤与里程开关进行最终单 EXE 回归；未提交或推送。
- 最终第七批 EXE 通过 build.bat --ci、--selftest-wire（含新增怪物的真实 START_MAP 与 UID 死亡）、--selftest-dungeon-metadata、--selftest-war-rooms（含南部溪谷原入口和单人入侵）、--selftest-services（含里程订单关闭/旧回执）、--selftest-guild-attendance，见 _tmp/gm-remaining-20261206/final-*.log。日常目录 --check-runtime 通过，已核对三个替换文件和三个备份文件的 SHA-256。游戏目录 85A-GM指令.md 包含全部 142 项，92 项服务端实现、21 项部分接入、2 项原客户端有处理待实测、22 项依赖客户端操作跳过、5 项缺少已核实入口。源码在本机，未上传。
- 发布前本地安装备份 D:\网单\DNF\85A\GM第七批部署前备份-20261206-135622。日常 Native85Server.exe E92D28BF6FCAB942D2666F4B2F07227E78A786CEF4760DA609A0CD17326B60FF；Run/Script.pvf 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED；指令表 80112BABE1D251B7C0A9D3751472CDC273233A654E3A7844077F404C8304CAAC。正式库部署前后均为 A9571781D1812D78E51A53BAFB979C30D88A690EA1B9B31271647D00E68D6B69。客户端 EXE/DLL 未改，未启动游戏，实际窗口效果待用户验收。

### 12 月 6 日　默认账号 GM 发行版 v1.0.8

- Git main 与公开 v1.0.8 标签指向 545f8c7e88c62d27e07db326ef6b1ffaeeaa69bb6058，功能提交 267e7308633642f7c2a1c43b1ffaeeaa69bb6058。默认账号 codex85 首次创建在同一 SQLite 事务中获得 gm_manifest 一级；已存在的默认账号仅在安装迁移时补缺，保留已配置等级和迁移后的手动撤权。自定义账号维持普通权限。README、docs/85A-GM指令.md、项目发布内容与 GitHub 打包工作流已同步。
- Actions 47619677992 成功发布 DNF-85A-Server-win-x64-v1.0.8.zip，SHA-256 05135F8DA4E91F394AAEDDDC92C67E9D95C4FD65676A04F7C2DC810D87391005。回下载后验版本、142 项表、Server/CHANGELOG.txt、Run 四项组件和 dproto85 五项文件。下载包 EXE 在空库用默认账号通过加密登录、选角、GM 命令和持久化断言，--check-runtime、--selftest-wire 通过；测试 PVF 为安装 Run/Script.pvf，摘要 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED。证据 _tmp/release-defaultgm-267e730/{ci-watch,publish,wire,release-wire}.log。未操作客户端画面，未修改正式安装或角色库。
### 12 月 6 日　遗忘契约跨频道备份与到期改价

- 续做从 545f8c7 核对 Git 工作区：原有 AGENTS.md、进度记录与未跟踪的 native/font85 不属本轮。普通频道的 12 月 4/5 日改价验证已有证据；本轮沿同一角色从普通副本技能树切换到公平频道后的选角、存储和再入普通频道复核。
- 85A DB_LoadEtc::GetUserSkill 通过 get_skill_table_name 选表，同表读取双树槽位、SP/SFP、遗忘备份与状态。CSkillTreeParam::SetSkillTree（0x84EF4A6）在公平频道仅段位 >9 才处理遗忘。CPremiumLetheManager::InitSkill、CUser::master_new_skills 及 SkillSlot::get_give_skill 指向公平点数预算、独立静态基础技能和不追加普通转职技能。原来的公平存储只切换技能与点数，普通遗忘备份随 WorldState 进入公平树，普通树被重置后首次到公平频道可丢失备份。
- NativeBoosterSelfTest 在普通 CMD29 购技、CMD160 开包、CMD210 重置及隔离 PVF 改价后插入公平选角。旧代码明确失败于“公平选角误用普通遗忘备份覆盖决斗技能或点数”。NativeFairSkillStore 将两组标志与备份随技能树存入相应 JSON，旧公平行中缺字段视为没有公平备份；NativePremiumContract 按原生段位判断；NativeFairSkillRules、NativeCharacterSkillGrants 使用当前公平段位预算与 PVF 静态免费等级扣逐阶费用。
- 原始生效 PVF D:\网单\DNF\85A\DNF\Run\Script.pvf SHA-256 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED，验证输入为 _tmp/static-lethe-ownership-20261206-160126/Script.pvf 独立副本。dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll 针对此副本依次执行 --selftest-booster、--selftest-premium-contract、--selftest-fair-skill-reset 均通过。隔离更新的 PVF 90167366DF9DDA6B5BF41711C4086C22F107F9A6BA9553BCEF39339DC085CD2E，10 段公平 SP/SFP 恢复 2420/4，普通树由旧价 4785/5 改为 4740/3，另一树 4920/6，热切回原价在线到期恢复 4785/5，均回读 SQLite。日志见同目录 red-*、fix-*。客户端、日常安装与正式存档未操作，未提交或上传。下一项核对在有效契约期间仅缺一棵备份的旧行。
- 旧存档差分：以正常 CMD29、开包、CMD210 形成“已学技能备份与当前试用树不同”的角色，再将隔离 JSON 还原为仅含第一棵备份、第二棵字段缺省的形状。重选后原实现在“补旧行第二棵备份覆盖了第一棵试用前技能”失败。ResolveLethe 与 ResetLetheSkills 现在共用逐树初始化：未开始试用的树按自己的技能快照建备份，另一棵的试用或确认状态保留。已到期的 CMD210 在备份前按原有失败码返回。仍走同一事务，无 schema 迁移。参考 CPremiumLetheManager::BackupSkill（按树检查、更新标志）及两个 ProcessOneDayLethe 分支；公平表的旧 JSON 缺字段表示没有公平遗忘备份，普通备份保留在普通角色表。
- 再核对普通 SP 的批量购买与逐阶恢复：skill_slot_buy_runtime.cpp 购买费用从旧等级到新等级汇总，skill_slot_over_level_runtime.cpp 的恢复费用逐阶计算，不能互换舍入顺序。公平分支采用 data_manager_init.cpp 的 static_basic_skill_point 和 skill_per_point；原生对没有职业行的 get_give_skill 在扣点前返回。修改 NativeFairSkillRules 与 NativeCharacterSkillGrants 保留该分支。
- 最终核验：在上述隔离目录用 test.ps1 顺序执行 legacy-red（旧行复现）、legacy-fix -Tests booster,growth-quest,town-skills（均通过）、final -Tests booster,fair-skill-reset（均通过）。final-build.log 零警告零错误，final-booster.log 留有改价、两次公平频道选角和 SQLite/NOTI19 结果。git diff --check 通过。剩余：频道定义热切换（同一连接从公平树切回普通树）目前在 ServerHost.SetMode 分支仅重新加载角色；尚需检验契约已到期且普通树待恢复时，新视图是否立即按生效资源结算。日常发行包与正式角色库未部署、未写入。

### 12 月 6 日　核对频道切换、遗忘契约试用入口及已确认备份

- 以 545f8c7 和工作树为准重查上次“同一连接热切频道”的线索。ServerHost.ServeGame 在连接握手时从 settings.Channels 取频道；NativePvfResources.Channels 取固定 LocalChannelTable。游戏请求重新读取资源，但不替换本连接的频道定义。测试专用环境覆盖也仅在握手使用，故日常版本无“同一连接因换 PVF 从公平树变普通树”的正常入口。真实跨频道需新连接和 CMD4；上一批已覆盖普通备份保留、改价重登及在线到期。未人为添加热切入口。
- 继续沿可达入口核对，85A DIspatcher_OneDayLetheTicket::dispatch_sig （0x821B106），条件为角色状态 3 且不在普通决斗频道，公平技能树频道可用。CPremiumLetheManager::ResetSkillReq 检查有效 33 权益，_resetSkill 按活动树确认试用状态，InitSkill 公平分支先 clear_all_skills（清 SP 与技能槽、保留 SFP），再按公平 PVF 赠技与段位 SP 预算初始化。模拟端原来的 channel.IsPvp 限制也拒绝公平城镇。加密 CMD210 在有权的 11 段公平角色上实得错误 1。ServerHost、NativePremiumContract 和 NativeComboSkillSelfTest 改为复用公平树初始规则。隔离段位预算为 7654，实测 CMD210 的 NOTI19 与成功应答、SP 从 321 恢复至 7654、SFP 保留 7、试用备份保留 321/7，普通双树持久化未受影响。
- 另核对有效的账号权益与角色已确认状态同时出现时的重选。ProcessOneDayLethe/2ND 的活动分支明确对 NOT_USE_LETHE_STATE 和 SKILL_CONFIRM_STATE 各自调用 BackupSkill。旧行为在当前权益有效时仍保留已确认标志与前一份备份；复现后改为只对本次需要开启试用的树保存当前技能。CMD210 只重置已处于试用的树，不自行建立备份或改变另一棵树。NOTI180 只报告本次重启试用的第一棵。
- 输入 PVF 与隔离目录沿上节；test.ps1 fair-entry-red / renew-red 分别复现入场范围和确认状态问题；fair-entry-fix -Tests fair-skill-reset,booster 与 renew-fix -Tests fair-skill-reset,booster,premium-contract 验证通过，日志均在 _tmp/static-lethe-ownership-20261206-160126。检查点：追加“旧备份中某项技能已被当前职业索引删除”的真实 CMD4 恢复回归；原生 calcUsedSP 在首个未找到的技能停止计费，随后按槽恢复备份。隔离验证进行中。
- 旧技能索引差分已验证。使用隔离库构造“有效普通技能、当前职业已无索引的 ID 24、有效特殊技能”的原格式旧备份。通过真正的登录与 CMD4 触发到期恢复。旧实现在选角应答失败，日志 missing-red-booster.log。修正在 NativeCharacterSkillGrants.RestoreLetheTree 中使用已有的 catalog.Find；找不到索引时停止累计后续费用，但保留原生 master_new_skills 所需的完整槽位。已登记技能本身缺失或损坏仍由 Get 报错。隔离角色现在能选角进入，普通点数只扣缺失项之前的已学等级、特殊点数保留完整预算，重读数据库与 NOTI19 均匹配。
- 最终命令 test.ps1 missing-fix -Tests booster,fair-skill-reset,town-skills 退出 0，Release 构建零警告零错误；证据 _tmp/static-lethe-ownership-20261206-160126/missing-fix-{build,booster,fair-skill-reset,town-skills}.log。普通有效技能的变价与在线到期金额仍是 4740/3 和 4785/5。此批无部署、无提交，未触碰正式存档。后续可独立核对普通选角的超等级技能退款遇到“前置技能缺失、同一技能多处槽位”时是否匹配 85A 的逐槽顺序和持久化。

### 12 月 6 日　普通选角修复基础技能错组、重复槽位购买与退款

- 恢复时核对 HEAD 545f8c7、本页末尾及 Git 差异，上轮遗忘契约修正仍在工作区。沿普通选角 EnterTownOnSelection → ReconcileOwnedSkills、再学技能 CMD29 → BuySkills → SQLite 核对。原生 skill_tree_param_runtime.cpp 的 SetSkillTree 逐树检查基础技能是否在可识别槽位，SkillSlot::growtype_skill 按相同条件查找已有槽或分配新槽。选角检查前置时调用已保存树重载，先查 0–5、198–203，再查技能组；学习条件的临时缓冲重载在普通快捷栏后先查技能组、最后查扩展栏。原有 IsMastered 已实现两种顺序。缺失的前置定义在 NativeSkillCatalog.ValidateJobs 的候选校验拒绝；仅角色未拥有前置时清除相应已学等级并计算退款。未更改 PVF 校验或依赖检查顺序。
- 原旧存档虽有错误组别中的技能，选角却将其视作正常基础技能，因而未补入实际可识别位置。普通学习还会因任一技能有重复记录拒绝整个请求。用职业 11 技能 1、强化技能 210 和独立第二树构造隔离角色，red-town-skills.log 首次失败于“selection must restore a missing initial skill ...”。另用同一技能在本组与扩展栏分别为 1/10 级的存档复现单次请求误升级本组，见 duplicate-red-town-skills.log。
- NativeSkillCatalog 抽出 FindOwnedSlot；NativeCharacterSkillGrants 的普通初始技能补发和赠送入口都复用已保存树顺序，错误位置原记录保留。NativeSkillStore 对单次修改使用真实树顺序，对有重复编号的批量请求先只读校验临时树，再于现有事务应用真实树的变动。保持单条旧记录改组后的购买兼容，普通技能误入受保留槽的既有拒绝用例仍通过。NativeSkillBuySelfTest 验证双树、失败批次无写入、成功批次逐阶写入同一可见槽并重新选角无重复退款；NativeBoosterSelfTest 在真实加密连接用 CMD4 → NOTI122/19 → CMD29 检查对应角色的 SQLite 状态。
- 使用隔离文件 _tmp/static-skill-slots-20261206-170441/Script.pvf（从日常 Run/Script.pvf 复制，SHA-256 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED），隔离技能改价快照 90167366DF9DDA6B5BF41711C4086C22F107F9A6BA9553BCEF39339DC085CD2E。该目录 test.ps1 checked -Tests town-skills,skill-reset,growth-quest,booster,premium-contract,combo-skills 全部退出 0；test.ps1 wire-fix -Tests booster 退出 0。Release 零警告零错误，git diff --check 通过。wire-fix-booster.log 记录本角色只退 1 SFP、正常购买作用于槽 0、旧槽 54 保持原级、双树余额与选角包一致。未部署、提交或修改正式数据库，未启动客户端。剩余可查：技能拖动 CMD28 对“同一编号同时位于扩展栏和本组”的旧存档是否在实际源槽/目的槽更新后维持原生行为。

### 12 月 6 日　技能拖动重放与黑暗武士扩展栏重置

- 续做核对上节记录、Git diff 和 HEAD 545f8c7。普通 CMD28 的业务入口以请求的源槽、目的槽交换完整技能记录。对照 change_skill_dispatcher.cpp 的 DisPatcher_ChangeSkill::process（0x81BFFBC）和 SkillSlot::skill_move（0x8604428），独立 UID/槽位相同技能的首次拖动核验通过。重复交付同一加密请求则交换第二次，把玩家刚做的拖动撤销。普通 CMD29 已成功购买的帧重放也重复加级和扣点；原来的序号门槛只覆盖公会购买。Move-replay-red 与 buy-replay-red 隔离用例均在持久化断言复现。
- 黑暗武士 CMD508 的 SkillSlot::pullComboSkillExtensionQuickSlot / moveComboSkillExtensionQuickSlot（0x8608EE8）以 get_skillslot_no(...,quick_slot=false) 只在当前 PVF 对应技能组中查找已有记录，已有等级低于扩展槽时才更新。旧模拟端取任意编号相同且位置小于 198 的首条记录。让职业 9 在无关组、本组和扩展栏各有同一技能的 1、2、3 级副本，extension-red-combo-skills.log 复现重置后写错分组。NativeSkillCatalog 与 NativeComboSkills 复用相同的分组查找；保留原有无法归位时的处理，未将本组外的记录改写成另一等级。
- ServerHost 用当前连接的外层扩展序号限定已成功的 CMD28/CMD29，成功提交后记录序号；新的真实请求仍可操作。NativeComboSkillSelfTest 经 CMD28、重复帧、CMD508、重新登录 CMD4/NOTI19 并回读 SQLite，验证原槽 8 的 3 级、无关槽 56 的 1 级、另棵树与扩展栏清空。NativeBoosterSelfTest 在普通角色选角退款后发送两次同一 CMD29、再发新的序号、重新选角，核对旧等级、总点数、NOTI19 及无重复 NOTI122。
- 独立输入 _tmp/static-skill-slots-20261206-170441/Script.pvf，SHA-256 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED。用该目录 test.ps1 串行运行 extension-red / extension-fix、move-replay-red、buy-replay-red；replay-fix -Tests combo-skills,booster,town-skills,guild-growth 全部通过，增强重登断言后 final-move -Tests combo-skills,town-skills 通过。构建零警告零错误。上述标签对应同目录日志。未部署、提交或启动游戏，正式存档未改。后续可从城镇服务的普通入口继续核对：技能点退款道具与同一 CMD29 学习事务复用规划器，尚需核实一次性代币、退款余额及同号重复请求跨入口的整链记录。

### 12 月 6 日　技能退款道具重放和默认 GM 版发布

- 普通城镇 CMD424 与 CMD29 修改同一技能等级及余额。已复现先学习、再收到旧序号退款时撤销较新学习，见 _tmp/static-skill-refund-20261206-182638/replay-red-booster.log。ServerHost 改用同一连接最后一次已提交的学习或退款序号，先落库再记录。NativeBoosterSelfTest 从选角到重登验证旧请求、两次相同帧和第二枚道具的新请求，核对道具数量、等级、SP/SFP 和 NOTI19。原事务内的扣物、退点、失败回滚路径沿用。
- 运行该隔离目录 test.ps1 release -Tests booster,town-skills,wire，三个专项退出 0，Release 构建零警告零错误；见 release-{build,booster,town-skills,wire}.log。隔离 Script.pvf SHA-256 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED。wire 包含空库默认账号 GM 登录、命令落库、普通账号拒绝。未动正式存档或操作客户端。公平频道专用退款道具 2660295 尚未接入，本批验证范围为普通城镇。
- main 提交 d00ae491f98d78ab601ea5eac240d65f7c39797c。GitHub Actions 47639527502 发布 v1.0.9，公开 ZIP 回下载 SHA-256 4629deab3280de2d7551a848401b5fef8c298a3f0079318d8dd32b5aca59ada1。与 GitHub 资产摘要相符，21 个文件，版本、142 项指令表、Server/CHANGELOG.txt、五个 SDK 文件及四个客户端组件校验通过。回下载 EXE 在独立库运行 --check-runtime 和 --selftest-wire 均退出 0，含默认账号首次授权与 GM 指令落库。日志位于同一隔离目录 package-runtime.log、package-wire.log、actions.log。

### 12 月 6 日　公平技能树与普通决斗大厅的退款道具

- 从 d00ae49 核对 CMD424。85A packet_dispatcher_refund_skill.cpp 的 check_error（0x81DAD1C）要求城镇状态，公平树使用 2660295，其他频道使用 2660294，错种返回 22。skill_slot_buy_runtime.cpp 的 refund_skill（0x86069BA）及 get_give_skill 规定公平段位须高于 9，保留公平职业表中的赠送等级；pvp_skill_tree_parameter_script.cpp 的 getGiveSkill 以职业、一转、觉醒索引 0 查表。原来 ServerHost 在决斗频道一律返回 7。red-fair-skill-reset.log 中即在大厅错误种类的回包复现。
- ServerHost、NativeSkillTokenRefund、NativeSkillStore 根据当前大厅/房间、选角已绑定的技能树和当前 PVF 作出判断，同一事务扣道具并退回对应点数。更新 NativeComboSkillSelfTest，先给公平角色已学技能及三枚道具，再核对 9 段拒绝、11 段退款、免费等级下限、重复报文、普通/特殊点数、未用树、普通技能与重登通知。首次修正后的日志已记录业务返回 22，自检测到的剩余字节是加密填充，改以项目 PacketReader 读取状态和错误码并验尾。正式频道表中 52 线是普通决斗大厅，单人透过该频道验证普通道具成功退到 600 SP、公平道具不消耗。公平频道测试使用隔离频道配置，日常固定频道表未改。
- 验证目录 _tmp/static-fair-refund-20261206，输入 Script.pvf SHA-256 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED。test.ps1 decoded -Tests fair-skill-reset,town-skills,wire 全通过；独立区分 9 段门槛和免费等级并增加 52 线后，test.ps1 lobby -Tests fair-skill-reset 通过。公平回包和重登为 7669 SP、9 SFP、1 枚剩余；构建零警告零错误。未部署或发布。下一项核对同一普通决斗大厅的 CMD29 购买入口；当前测试购买夹具调用了 store，尚未证明该频道的购买包能到达事务。

### 12 月 6 日　52 线学习入口、公平技能段位与 PVF 更新

- 用同一角色从普通决斗大厅的真实 CMD29 购买，再用 CMD424 退款。v1.0.9 在购买成功断言失败，见 buy-red-fair-skill-reset.log。85A packet_dispatcher_buy_skill.cpp 的 check_state（0x8231FE4）要求城镇状态；skill_slot_buy_runtime.cpp 的 CanLearnSkill 在公平树按 PVF 所需段位、原生修正等级 70 和职业前置逐项检查。skill_script.cpp 缺省 required_rank 为 0，遇到 [required rank] 从脚本读取。普通大厅沿用角色实际等级和契约规则。
- ServerHost 开放大厅内学习，继续区分房间和地下城；NativeSkillLearning 接入段位字段，NativeSkillStore 公平分支复用 CharacterDisplayRules.RevisedLevel。NativeComboSkillSelfTest 在 52 线购买、退点，切公平树后替换含新段位与等级的隔离技能脚本；新请求即时应用。11 段被拒绝，12 段的 60 级角色按公平 70 级规则买到第 2 级，第 3 级要求 71 级时拒绝；对照重登 NOTI19、SQLite 和普通树。夹具用 NativePvfFixture.EnsureString 将日常字符串表中缺少的标签追加到隔离副本，并在 Windows 替换文件前释放测试自身持有的源文件。二者与正式运行实例无关。隔离改版 PVF 内容摘要 0FB332C622E27180AEBF727606E9A9180A1421B5DB59D31B438F4BBC07BD6880（从中间验证保留的同内容 rank.pvf 取得）。
- 输入同上。在 _tmp/static-fair-refund-20261206 运行 test.ps1 reload -Tests fair-skill-reset,town-skills,guild-growth,booster，四项均通过，构建零警告零错误。日志 reload-{build,fair-skill-reset,town-skills,guild-growth,booster}.log。未操作游戏客户端、正式存档或发布。下一项静态线索是普通城镇的跨职业偷学：原版 CanLearnSkill 允许任务 355 完成或完成过 PVF 第 6 类决斗任务，character_mission_list.cpp 的 loadData / ClearMission 可证实后者。模拟端目前只检查 355，待从已有存档及可学习技能组合复现。

### 12 月 6 日　普通城镇跨职业偷学与已完成的决斗任务

- 基线 d00ae49，工作树含上一批学习/退款改动。沿普通城镇 CMD29 → BuySkills → PlanSkillActions 核对。85A skill_slot_buy_runtime.cpp 的 CanLearnSkill 认普通任务 355 或 is_clear_stealingSkillMission；character_mission_list.cpp 在 loadData 按当前脚本第 6 类的任务编号与已完成位求交，在 ClearMission 时登记，只有任务出现在可接列表还不够。原来 PlanSkillActions 只读 355，真实普通城镇请求在完成任务 123 后仍返回错误 18。
- 独立 PVF 索引中 123–127 分属五个职业，均是第 6 类，123 对应鬼剑士，技能 50 的偷学倍率是 200%，等级惩罚 4。NativePvpMissionBook 按已完成编号查当前版本类别，NativeSkillStore 在现有购买事务中复用；未保存决斗任务的旧角色仍可走任务 355。已移除编号不授予资格。NativeSkillBuySelfTest 用隔离 60 级、10 段角色，经已有 GM 事务完成无关任务和任务 123，使用普通 11 线加密会话购买。未清该任务时失败，完成后首级扣 50 SP，验证重新选角 NOTI19 与 SQLite；同一连接把任务重分类为 7 后拒绝第二级，再设置旧任务 355 已完成的存档后正常扣点升至二级。
- 证据 _tmp/static-steal-mission-20261206，包括独立 Script.pvf（SHA-256 9D09408A37C5BEB8F6FCF3B56A0700F4652AAB1C89B3A866D455FC57A488E6ED）、probe_missions.py 及 inspect.log。test.ps1 red -Tests town-skills 在任务已完成后的购买断言失败；fixed -Tests town-skills,fair-skill-reset,wire 均通过，日志 fixed-{build,town-skills,fair-skill-reset,wire}.log。Release 零警告零错误。未部署或操作正式数据。继续核对损坏的任务类别是否在热更新发布前被拒绝，以及旧资源租约是否独立。
- 第二个复现：任务 123 的 [kind] 置 36 时，原资源候选被允许发布，业务直到第一次读决斗任务才报错。NativePvfResources 现用相同的按归档缓存预载任务表，ServerHost 选角与 GM 任务事务复用该资源。NativePvpMissionBook 的越界错误给出条目路径、实际编号与类别。kind-red 在候选接受断言失败；kind-fix -Tests town-skills,pvf-runtime 全通过。已绑定的类别 7 仍读旧快照，损坏候选被拒绝、正确的类别 6 修复后资源代数只加 1。
- 另核验系列前置：原生 CMission::_isAcceptCondition_Series 只有 -1 代表无前置，join、winning_count 和 kill_count 在 _makeTotalMissionInfo 中按前置任务读取完成条件。当前 PVF 全部前置均可解析。隔离改写任务 2 的 [prev mission] 指向未注册的 63，predecessor-red 证实损坏候选原可发布。NativePvpMissionBook 复用本代完整 mission.lst 校验跨文件引用（支持引用后面的条目），配合已有资源代数验证拒绝和恢复。predecessor-fix -Tests town-skills,wire 通过，Release 零警告零错误。
- 普通任务目标的热更新：85A CMissionList_Charac::Send_MissionList 的 NOTI320 按当前任务定义发目标值，27、31、32 类用角色保存的目标；所有类别的进度仍取角色存档。原 Packet 一律发送存档 Target。target-red 中任务 2 已有进度 10，改写 [condition] 目标 50→53 后重登实收 10/50。NativePvpMissionBook.Packet 现在使用所属资源版本，ServerHost 的选角和 GM 两个发送入口复用；保留上述特殊种类的原存档语义。target-fix -Tests town-skills,wire 全通过，实收 10/53，原任务已完成位保留，Release 零警告零错误，git diff --check 通过。复现用的隔离热更副本（任务 123 改类别、任务 2 改目标）摘要 2E2CE2F27D3A90C4613947183C6E88607BF2C9A5CA239364AE85C8202846CEAA。证据仍位于 _tmp/static-steal-mission-20261206，未提交、部署或发布。
- 后续可验证入口：InterLoadEtc 在普通选角调用 send_MissionList，CMissionList_Charac::loadData 对任务槽和完成位均空的新角色创建常规列表、抽取每日任务；有历史完成记录的角色则补缺少类别。当前选角仅对已保存且有活动槽的角色发 320，未验证空角色首次选角发放、同一天重登及跨疲劳日的每日任务重选。需与原生各任务条件及本项目日切入口同时核对。

### 12 月 6 日　日常客户端新 PVF、VM 活动频道与每日补给

- 用户确认以 D:\网单\DNF\85A\DNF\Run\Script.pvf 作为唯一日常业务配置和回归基线（274902889 字节，SHA-256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF）。不覆盖客户端。虚拟机中的启动配置、频道服务、游戏程序仍作行为参照。_tmp/vm85-server-reference-20261206/client.pvf 为隔离副本，此目录 test.ps1 已指向 client.pvf。--verify-pvf 校验客户端全部 411113 个条目的 CRC。此前只读提取的文件保存在隔离目录，未改 VMDK。
- /root/run 启动 siroco11 和 zombie1，siroco56 的命令被注释；game/log 留有两套启动日志。外部 game/channel_info 与 channel/channel_info 的频道表摘要一致。希罗克 186 对应环境 19、[zombie]、3100/3101、容量 100；187/188 只见表定义。LocalChannelTable 增加活动线；用户此前关闭的 10 线仍不开放。客户端 etc/etc.kor.str 的 channel_info_cname_171 为“生化禁區”。ChannelCatalog 仅读取了本归档可核实的最后一行特殊布局：组 3、环境 19、[zombie]、完整十项比例、末尾编号 186、紧接 [/server]；正式目录仍由独立频道表导出。客户端原有脚本 token=1639 故障，修复后 --inspect-pvf 成功。NativeChannelReadinessSelfTest/Program 已验证广播、对应监听器、加密选角及在线人数 0→1→0。证据 reference.log、event-log-check.txt、client-inspect.log、baseline-zombie-channel.log。VM df_game_r 哈希 D3FF496DCC2EABF23443D722895988BEAF0F60C773B172FB4F5BD08A9F6117C8；副本 IDA 中 0x8398880 确认环境 19 将客户端匹配字段 (0,0) 映射为内部 (1,15)，由 0x844EF90、0x8451020、0x83941A0 调用。186 线进城已核验，六人匹配、感染战斗与奖励链尚未接入。
- NativePvpMissionBook、NativeTownStore、TutorialProgress、ServerHost：首次选角在已有事务初始化常规和每日任务；同日保留进度与抽取结果，离线/在线疲劳日更替重选。按原生任务条件区分重复、系列、跨频道任务。NativeDailyScheduleSelfTest.VerifySelectionMissions 用模拟时钟、正常选角通知 320 和隔离 SQLite 验证，含重复任务 66、历史完成位和 10 段任务 60；current-daily-schedule.log 通过这两段。此前把条件参数序号误作完成次数字段的问题已经纠正，现沿用原字段读取。
- 堆叠上限：NativeItemCatalog 原有 [stack limit] 取自当前 PVF，对整个资源代分开缓存。RefillDailyStack 过去错误要求一笔补给必须装进一格。NativeDailyItems 现按当前上限分配、在空间不足时放弃整笔变更；同一资源日反复补给不能增加溢出份数。ServerHost 和日切输出覆盖补给格。NativeDailyScheduleSelfTest.RefillStacks 将同一客户端隔离物品的实际 PVF 上限依次改成 2、1、4，三份补给分别为 2+1、1+1+1、3；核对非空旧背包、重复跨日、每个堆的更新通知、重登及只有一格空位时的整笔拒绝。baseline-daily-stacks.log、baseline-town-skills.log、baseline-zombie-channel.log 退出 0，current-build.log 零警告零错误。未提交、未部署、未动正式存档或游戏窗口。
- 广覆盖专项仍有资源相关假设：日程在限时称号样本的固定 7/30 天检查停止，死亡塔专项原假设 19 级不会从每日脚本收到 4183，但新客户端日补表显式配置了 4183。二者不能作为玩法故障或完整通过的证据。赛丽亚首次任务 4634 的实际奖励也与旧自检固定编号不同；已沿加密 CMD34 对比本 PVF 的奖励和实际持久化差额。
- 仅以客户端新版进行的最终专项：current-build.log 和 reward-build.log 均为零警告零错误；baseline-daily-stacks.log、baseline-zombie-channel.log、baseline-town-skills.log 通过。reward-wire.log 已越过 CMD34，按当前 4634 的五项实际奖励逐一核对数量和装备身份后通过，后在另一项开场引导测试遇到剑士职业的首任务候选 1016 和 9501，需继续区分实际入口。日程在已通过日切/补给后停于限时称号夹具；死亡塔停于 19 级每日也会发 4183 的数据差异。后续使用同目录 client.pvf，全部结果按各自覆盖范围记录。

### 12 月 6–7 日　新版 PVF 下的日程、塔与初始任务

- 基线提交 d00ae49。Run/Script.pvf 与隔离的 _tmp/vm85-server-reference-20261206/client.pvf 摘要相同，SHA-256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF。以下验证均以客户端新版为输入；虚拟机只作服务端行为参照。未部署、未提交、未启动游戏或写入正式存档。
- NativeInitialQuestCatalog 复用 NativeQuestDefinition.Event。当前 n_quest/quest.lst 中 1016 是普通首次会面，9501 是同样满足职业与等级条件的活动任务，脚本声明 [event] 1；85A quest_script.cpp 按 ScanInt==1 识别。旧过滤仅排除 Event/ 目录，9501 位于 twdf/，导致职业 0 首任务不唯一。现按字段排除活动候选。NativeInitialQuestSelfTest、Program 的 initial-quest 专项验证 12 职业映射与旧存档恢复幂等；wirelatest-wire.log 含 12 职业正常选角、领取、重登和赛丽亚出门。
- NativeDungeonCatalog 按 85A map_runtime.cpp 的 [dungeon type] 处理死亡塔和首领塔隐式 2×2 格；首次显式 [maze info] 复用当前布局，后续块切换才提交前一块。首领塔随机楼层表逐层核对地图/权重对及结束标记。active-death-tower.log 复现打开塔地图时在 towerofboss.dgn 的 [greed] 错误拒绝。tower-layout-death-tower.log 验证正常入塔、扣票、击杀、第二层与返回；tower-layout-tower-settlement.log 验证终局、断线重登和一次性结算。首领塔实际逐层随机战斗尚未验收。
- NativeDeathTowerWireSelfTest 中仅在隔离夹具使日补脚本发放 4183 的日期过期，以分开验证 20 级门票来源；保留缺票、满包、失败回滚与重试断言。NativeDailyScheduleSelfTest 显式构造有期限的隔离装备和绝对截止时间，保留永久物品对照，核对仓库、邮件、称号簿、回购和重登。对日程 (4,10) 的隔离关闭和延长分别验证 554 通知，与 (0,100) 同时存在时检查各次请求区间的正确 key。同一新版 PVF 原型的业务配置未改。
- 新版任务 650 和 649 分别扣 200000 和 100000 金币，原专项把二者当成四种扣除项。NativeQuestSelfTest 现验证金币差一时整笔拒绝、足额时按配置扣费和扩栏持久化。任务 4634 按当前五项奖励核对背包差额和奖励装备实际槽位。当前资源索引没有 [urgent] 任务；专项用达到等级且已过史诗任务门槛的 12 职业角色核实 CMD451 返回 4，库中无待接任务，保留有紧急任务资源时的分支测试。quest-pool-quest.log 通过。
- 验证目录 _tmp/vm85-server-reference-20261206。test.ps1 schedule-final -Tests daily-schedule、tower-layout -Tests death-tower,tower-settlement、wirelatest -Tests wire、one-quest -Tests initial-quest、quest-pool -Tests quest 均退出 0。对应日志命名为标签-专项名.log；Release 构建零警告零错误。待继续：186 线生化六人匹配、转场与战斗结算；首领塔玩法未从完整随机楼层走到结算。

### 12 月 7 日　首领塔日程发布、单人入场预检与选图快照

- 基线 d00ae49；输入为 _tmp/vm85-server-reference-20261206/client.pvf，SHA-256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF。DGN 有七个带 [schedule] 的已登记副本；3505 为 towerofboss.dgn，要求 60 级、物品 2749110 一份，时段及生效日期由副本脚本提供。公共日程里没有 3505。map_runtime.cpp 的 ImportDungeonScript 读取六字段、用副本号登记 DAILY_SCHEDULE_DUNGEON；CDailyScheduleManager 按键发布选角及切换通知。CBossTower::checkStartGameCondition (0x8142FA6) 的拒绝顺序为时段、等级、门票；错误包含 32 位原因，缺票还附队伍位置。
- NativeDailySchedules 在每代 PVF 初始化时从原生 dungeon.lst 读取 DGN 的日程，复用已有日期、星期、时分秒、事件解析和调度。NativeDungeonCatalog 保留首领塔类型，ServerHost 单人选择入口在实际世界地图上核对 DGN 日程、最低等级及门票。选图时绑定的旧规则和当前对外通知分别验证。NativeDailyScheduleSelfTest 用真实门票、入口城镇、移动、CMD15、CMD16、CMD132 和持久化读回进行验证：新选角收到 0/3505 开放，59 级返回 14，关闭后返回 21，60 级缺票返回 17 和位置 0；拒绝没有扣票。选图后热改截止时间，当前通知 554 报重新开放，已打开的选择按其旧快照拒绝，退出重选才按新快照检查等级。
- 红测 boss-window-red 缺少 0/3505 选角通知，boss-admit-red 未按首领塔返回等级门槛。中间测试以过低等级无法进入入口城镇，改用满足城镇条件但低于入塔一级的角色；已选图状态使用 CMD439 等待当前请求完成。test.ps1 boss-gate-level -Tests daily-schedule,death-tower 和 boss-snapshot -Tests daily-schedule,wire 全部退出 0，Release 零警告零错误；上述标签对应隔离目录的 -build.log 及各专项日志。未部署或提交，未启动客户端。后续：合格角色的实际扣票、按万分权重构建首层地图、542/543 通知、楼层推进和结算还待贯通。当前工作只验证入场拒绝与日程，不能认定首领塔可通关。

### 12 月 7 日　首领塔单人成证入场、首层地图与加载

- 恢复时核对 HEAD d00ae49、工作区差异及上一批记录。使用唯一业务基线 _tmp/vm85-server-reference-20261206/client.pvf（Run 隔离副本，SHA-256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF）。boss-enter-red 复现 60 级角色从入口区域经 CMD15/16 持票选塔后未收到 NOTI542。原生 CBossTower::handleStartGame 0x81434F4、CBossStage::randomMapIndex 0x814F4FC、SendMapInfoPacket 0x814CE12、handleFinishLoading 0x8143F6A。现有客户端 IDB 隔离副本中，0x58F8B0 注册 542→0x587830、543→0x58D280；后者怪物记录读取 I32、U16、U16、四个 U8，区别于死亡塔的 I32 怪物编号。当前 31 个候选地图的怪物均为 fixed/normal，首层 25044 有 64524、64530、64524 三个 68 级怪。
- NativeDungeonCatalog 保留本代各楼层按脚本顺序排列的地图和权重；NativeDeathTowerStages 的地图编排复用于首领塔，按万分累计区间抽图，首领塔地图种子清除 0x40000 位。NativeDeathTowerStore.EnterTower 与 ServerHost 在付票前先构建与序列化地图，门票和选角归属在同一 SQLite 事务内检查；首领塔不使用死亡塔专属背包标记。入场发送专用 542/543，支持首层加载确认、90 秒单人加载时限、正常退出和回城。后续层尚未接入 CMD45。
- NativeDailyScheduleSelfTest：真实城镇入口发两张票，以数据库触发器使第一次购票事务失败，确认没发开场包且两票仍在。撤销触发器后同帧重试成功，重放、CMD37 加载、CMD42 回城后仅消耗一票；验证 542 的总层数和模式、543 的种子、地图、怪物顺序、UID、等级及完整报文。八层各用固定种子抽取一个候选，对照 PVF 累积权重、地图登记和怪物记录。隔离命令 test.ps1 boss-transaction -Tests daily-schedule,death-tower,wire、boss-enter -Tests daily-schedule,death-tower,tower-settlement、boss-floors -Tests daily-schedule 均成功，Release 零警告零错误。日志位于上述 PVF 同目录，对应标签-专项名.log。git diff --check 通过。未提交、部署或启动客户端，正式存档未改。
- 待继续：首领塔击杀应走 boss_tower_stage_kill_runtime.cpp 的专属经验、任务和独立掉落入口，随后处理清层、换图和终局奖励。不能套用死亡塔的 [death tower item] 掉落和结算规则；已验到首层加载及手动回城，尚未证实通关。

### 12 月 7 日　首领塔单人八层击杀、碎片归属与跨版本结算

- 续做时核对 HEAD d00ae49、工作树和上一批记录。仅使用 _tmp/vm85-server-reference-20261206/client.pvf，SHA-256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF。当前首层 64524、64530 的独立掉落配置含单人一份 2749094。boss-clear-red 在已加载首层击杀没有 NOTI38 处失败。boss-pay-red 在八层最后击杀没有待发奖励凭据处失败。
- 正常入口为普通城镇 CMD15/16、加载 CMD37、击杀 CMD39、拾取 CMD43、换层 CMD45。NativeBossTowerRun 持有本次入场的 DGN、楼层、存活 UID、独立地面物品及最后已提交的序号。NativeDeathTowerStages、NativeDungeonEconomyRules 和 NativeTutorialMonsterDropGenerator 对照 CBossStage::KillMonsterGetExp、killMonsterDropItem、independent_drop_generator_runtime.cpp 复用独立掉落和宝物实例生成，按角色等级取基础经验、怪物类型倍率及该塔表中的 EXP 权重。与 ServerHost 的提交顺序一并验证：数据库故障时经验回滚、怪物仍可重试、不发掉落；重放成功的击杀不再增加经验。清完所有存活 UID 才能按原快照抽下一层，进入新层后重新加载才接受战斗。隔离角色首层拾取三份碎片，八层依次验证 NOTI543 的层号、候选地图、真实怪物和 NOTI38。
- 终局依据 CBossTower::_onPrepareFinishTower、onClearBossTower、CBossPlay::generateRewardExp / generateRewardItem、CBossTower::SendRewardPacket 与 InsertRewardItems。NativeDeathTowerStore / NativeDeathTowerSettlement 在末次击杀或角色死亡事务内写入本次已生成的奖励和 PVF hash；首领塔不写死亡塔排名。NativeDeathTowerRules 和 DeathTowerReward 使用 etc/towerlist.lst 指向的 Global_BossTower.etc 经验、黄金倍率、概率和逐层张数；成功或失败按实际楼层结算。5 秒后发 544 预览，核对经验、背包/金币与 545，再过 20 秒回城。首层死亡有一格，八层终局十格。复用选角时的幂等补发服务，与旧死亡塔存档兼容。满包道具调用系统邮件入库，使用原生 4 表的 chn_game_server_msg_21 / 22。满包验收在真实失败凭据上设置确定的装备实例，核对邮件物品身份、背包无该身份和二次重登无重复。
- 相关文件另含 NativeDailyScheduleSelfTest、ServerHost 和新增 Runtime/NativeBossTowerRun.cs。test.ps1 boss-eight -Tests daily-schedule,wire、boss-recover -Tests daily-schedule,wire 和 boss-mail -Tests daily-schedule,death-tower,tower-settlement 全部通过。对应证据位于上述隔离目录的 标签-专项名.log；boss-mail-build.log 零警告零错误。选角、入场、领奖、返回均经隔离加密连接，未操作游戏画面。未提交、部署或发布；日常 PVF 与存档未改。
- 余项：首领塔达到金币上限时的专用提示、导师和势力战经验附加的来源尚待独立核验。当前验收为单人流程，未覆盖多人或客户端动画。持续目标另有 186 线六人匹配、房间加载与结算差异要核对。

### 12 月 7 日　首领塔金币上限提示与升级顺序

- 续做核对 d00ae49 工作树及上节记录。仅用 Run 新版 PVF 的隔离副本 client.pvf，SHA-256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF。timer_boss_tower_runtime.cpp 先 InsertRewardExp 再 InsertRewardItems；逐格 gain_money，少发时 SendMoneyFullReason(0,应发,实发)。原生 CUser::SendMoneyFullReason (0x867C844) 输出 NOTI51 的 U8、I32、I32。
- NativeDeathTowerSettlement.PayTower 返回本次已提交的角色及各格受限金额，ServerHost 在定时结算、提前回城和选角恢复路径发送通知；没有凭据的重复选角不会补发。对首领塔先按绑定版规则结算 EXP，再按新等级和同一归档的 goldlimitbylevel 限额入金币，全部仍在原 SQLite 事务中。NativeDailyScheduleSelfTest 通过真实失败凭据和隔离钱包复现了“到账 3、0 而没有收到提示”；进一步在绑定 PVF 中将 61 级上限提高 100，60 级距升级仅 1 EXP、距旧上限 3 金币，换回当前 PVF 后重登依次收到应发/实发 110/103、7/0，最终余额为绑定 PVF 的 61 级上限。再重登没有第二份提示。
- 验证目录 _tmp/vm85-server-reference-20261206，test.ps1 tower-cap-red、tower-cap -Tests daily-schedule,tower-settlement、tower-bound-cap-red、tower-bound-cap -Tests daily-schedule；两次业务红测在缺通知和实发金额断言处失败，修正后通过。读取当前参考中 gainPowerWarRewardExp 实现返回 0；导师经验使用已连接上级与关系等级，仍待对照本地关系/在线数据核验。一次随机塔奖励在宠物装备 64505 处触发普通包插入错误，继续单独核对该奖品的库存和满仓领取。
- 12 月 9 日恢复时确认中断前最后一批已落盘：NativePreparedInventory、NativeMailStore、NativeDeathTowerSettlement、ServerHost 和 NativeDailyScheduleSelfTest 支持 64505 进入宠物装备栏，满页邮寄、腾出空间后领取，再次领取不重复。tower-artifact 的 daily-schedule、tower-settlement、wire 日志和 tower-payout-final 的 daily-schedule、tower-settlement 日志均已核验，Release 构建成功。未部署或发布。接续玩家反馈表 33 项。

### 12 月 9 日　玩家反馈表：GM 指令、材料快捷栏与普通副本回房

- 核对桌面工作簿的 33 项反馈及 27 张附图。本批输入为日常 Run 新版 Script.pvf 的隔离副本，SHA-256 为 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF。以下日志位于 _tmp/player-feedback-20261209/，命令入口为该目录 test.ps1。正式档、部署和发布未操作。
- #1、5、20：NativeGameMasterStore、NativePvpGrades、ServerHost、NativeNetworkDungeonReturnSelfTest 及 GM 指令表。截图的 27500 是低级装备，GM 路径原先错误沿用普通增幅门槛；现使用本版 PVF 的属性权重抽取未净化红字。pvprank 超过 pvp_ref.etc 的上限 30 时提示范围，保持原段位与会话。durable 10 对应已装备的武器实例和更新槽 11。gm-red -Tests wire 复现武器耐久断言失败，gm-fix -Tests wire 通过；加密 CMD176 检查低级装备实际属性及段位拒绝后继续发命令。
- #14：原生 CInventory::move_item 以 GetSlotItemType 判定手动交换的双方。NativeInventoryStore 曾额外限制可堆叠材料进入快捷槽。NativeInventorySelfTest 通过真实拾取 3037、拒绝货币槽、拖放至槽 8 和拖回材料分页，分别重读存档核对完整实例。quick-red -Tests inventory 在拖放断言失败，quick-fix -Tests inventory 全部通过。自动拾取仍按客户端 PVF 对应分页。
- #23、24、27：原生 CBattle_Field::MoveMap 在普通坐标房间离开时设置 visited_goto_，缓存命中不再 ConsistMap。MakePacket(29) 的回访分支只有坐标、原种子、活动与任务字段、复用标志、骑乘对象数和座位。当前客户端 sub_58A7C0 在标志 0 时跳过地图编号、对象和掉落创建。先前 ServerHost 与 NativePartyDungeon 两条回访路径都发了首次建图报文；WorldPackets 现单独写回访短包。只在已有房间实例命中时使用。NativeSecretShopSelfTest 单人实际往返、保留已召唤的商店、重读两项 SQLite 疲劳；revisit-red -Tests secret-shop 失败，revisit-fix -Tests secret-shop 通过。更新 NativeNetworkDungeonReturnSelfTest 和 NativeRecruitmentSelfTest 的协议读取，后者此前把短包校验尾当成怪物数导致测试超时。revisit-final 的 party-dungeon 已通过。建筑动画、深渊柱及实际可见的掉落拾取尚无客户端复测。

- 回房最终验证 revisit-final -Tests party-dungeon,wire 均通过，Release 零警告零错误。#24 在修前存档计费已经只统计新房；本次改正的是客户端用来区分新房和回访的通知。
- #3、26 普通单人副本：CParty::dungeon_clear 在翻牌结算后注册默认 60 秒回城，神秘商店开启时改为 PVF 配置分钟数，并通过 NOTI260 通知是否允许再战。模拟端此前漏掉这两步；手动点击回城的计时已有实现。NativeSecretShop、TutorialRun、ServerHost 和 NativeNetworkDungeonReturnSelfTest 接入与当前副本实例匹配的结算通知，历史补发不触发回城。settlement-red -Tests wire 在洛兰尚有疲劳但缺少 NOTI260 处失败，settlement-fix -Tests wire 通过。实收普通洛兰原因 9、已耗尽门票原因 2；另一轮单人洛兰在可控时钟下没有确认回城也收到城镇入场，手动确认及重放仍通过。界面点 F10 后的完整第二局尚未实测，组队再战尚未验证。

### 12 月 13 日　玩家反馈新表与前一批中断检查点

- 复核桌面 12 月 12 日新版反馈表，现为 40 项。校验日常 Run/Script.pvf 和 _tmp/player-feedback-20261209/client.pvf，SHA-256 均为 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF。以下日志均在该隔离目录，每组通过 test.ps1 标签 -Tests 专项名执行。没有部署、提交或改动正式存档。
- #9 原生 inter_monitor_notify_new_mail.cpp 在新投递时发 99。ServerHost 原先选角无条件重复发，现按投递事件推送。NativeNetworkDungeonReturnSelfTest 通过 mail-reselect -Tests wire 复现，mail-fix -Tests wire 确认首次通知、重选后无重复且附件在。前置试验 mail-select-red -Tests services 在已有商城商品 10905 金币购买断言中断，后续单独核验。
- #17 NativeGameMasterStore 和 ServerHost 将副职业经验改用正常制作的 AwardExperience 和 SendExpertProgress。原先的 Detail 与专业配方列表都不含经验，Minimum 携带经验。NativeProfessionSelfTest 的 expert-red 复现，mail-reselect-red 的 profession 日志显示就职、经验、换版、双树升级和重登通过，后续 NativeScrollCraftSelfTest 第 63 行固定抽取世界掉落找不到指定卷轴，整组未通过。
- #18 ServerHost 将无尽祭坛 game_server_msg_110 从客户端 PVF 的 CP950 解码后按 UTF-8 聊天发送。NativeOrdinaryHellMapSelfTest 的 altar-text-red -Tests blood-entry 复现，avatar-red -Tests blood-entry 通过并验证首房只扣一次；BP 的客户端入口待核对。
- #2、22 NativeGameMasterStore 在相同期限有多种选项时选带孔最多的一项，ServerHost 按正常购买入口发单格 NOTI14，已孵化宠物先发详情。NativeNetworkDungeonReturnSelfTest 的 avatar-red -Tests wire 在 40921 失败，avatar-final -Tests wire,avatar,pet-equipment 均通过，确认 40921 和 41311 的 S/C/C 孔与 63006、63229 的入包增量。当前客户端 PVF 中 /avatar/weapon/ 下 60 份定义未找到显式孔型，未自行添加。实际界面提示与闪烁待验。
- #36、37 当前客户端表的 20013 / 22010 / 24012 / 440000 / 450000 耐久为 0。原版 item_upgrade_condition.cpp 只对比耐久相等；item_upgrade.h 的名称数组 129 字节，PacketBuf::get_str 要求长度小于容量。NativeEquipmentUpgradeWireSelfTest 的 equipment-red -Tests town-wire 五件均报 19，128 字节显示名缺少回包。NativeTownEconomyStore、NativeTownEconomyPackets、ServerHost 修正条件与长名称边界。equipment-fix 被手动中断后已确认锁 PID 17604 退出并保留该锁副本，续跑 equipment-resume。
- equipment-resume -Tests town-wire 通过，12 个职业强化、增幅及锁定流程通过；新增验证 128 字节名称成功、129 字节拒绝后同连接继续强化五种无耐久装备，重读属性及强化等级。
- #38 NativeGameMasterStore、ServerHost、NativeNetworkDungeonReturnSelfTest、GM 指令表：itemseed 对背包中已有一叠的材料补到目标总量，保护已锁定、交易中、缺少原堆和超当前 PVF 上限情况，原装备查询分支保留。topup-red -Tests wire 在 3037 补量失败，topup-fix -Tests wire 通过，核对同槽总量 9999、重复帧、过低、超限及缺少 3051 的情况。
- #34 NativeTownEconomyStore、NativeTownEconomySelfTest：原 SellNpcItem 每次重写整个 character_items。sale-red -Tests town 只卖一件观测到 8 次 UPDATE，sale-fix -Tests town,town-wire 通过，正常部分出售只更新目标行，全部出售删除该行，金币、回购及世界文档仍同事务。旧档索引不匹配时按世界文档重建。玩家机器实际耗时尚未测量。
- 最新表格共 43 项，追加 #41 死亡之塔 APC 胜点、#42 商城赠送提示错误、#43 蜜蜡。两张内嵌图为 100×75 的缩略图，无法可靠读出报错文字。
- #43 NativeReseal、NativePvfResources、NativeItemCatalog、ServerHost 和 NativeEquipmentUpgradeWireSelfTest 接入原生 Dispatcher_ModItemAttr::dispatch_sig / _SendResult 的 CMD81。读取 etc/reseal.etc 的品级、稀有度和追加次数权重。14 按原版脚本身份识别，2660835 使用 action type，2660238 另按一次性脚本与其说明消耗一个并保留次数。690000113 带 [disable] 且动作段不完整，未伪造可用标记。wax-red -Tests town-wire 复现未应答；wax-fix 和 wax-final -Tests town-wire 通过。20016 保留强化 3，第二次封装消耗 7，验证材料不足、已封装、七次上限、隔离库写入失败回滚与同连接重试、NOTI14 和重载。wax-final -Tests death-tower 亦通过。
- #41 当前 Run 的 aicharacter.lst 共 716 条，只有两个 [pvp win point]，均为 0、0。原生 ai_character_script_runtime.cpp 的缺省两值为 0，death_tower_die_mob_runtime.cpp 仅给敌对/中立 APC 取该字段。NativeDeathTowerWireSelfTest 在隔离版给二层 APC 600 配置 17 至 17，apc-points -Tests death-tower 实测 CMD39、NOTI14 货币槽 2、重读 SQLite 均增加 17，重放未复发。隔离版 SHA-256 59ABDE3E355F0D0AF6C37D895AF1C5DE7C5B39A375AFF85769524821A915B40E。日常客户端尚无非零奖励依据，未更改其数值。
- #42 NativeMailStore、NativeCeraStore、NativeNetworkDungeonReturnSelfTest：gift-red -Tests wire 复现默认 GM 账号向同账号其他角色购买 10012，实收 00005A00（90）。原版 inter_mailbox_check_receiver.cpp 屏蔽 GM 收件；单机默认账号下的其他角色也因此全部被拦。仅为商城给同账号其他角色赠送开放此项，保留自己给自己、黑名单、已删除和跨账号 GM 收件检查。gift-fix -Tests wire 完整通过，中文角色收到唯一附件，重放无重复。第 42 项图片分辨率不足，尚不能证明玩家报错就是 90。
- #28 NativeDungeonCatalog、NativeSoloDungeon、NativeDungeonSceneLoader、NativeOrdinaryHellMapSelfTest：grandine-red 复现 104 普通路线被 4589–4592 专用路线标签阻断。grandine-fix 定位地图 42005 的 8 怪 11 个 normal AI；grandine-ai 定位最后一条动作只有结束标记；grandine-object 定位 42006/42007 的场景对象 13097 无独立脚本。原生 map_runtime.cpp 在地图层读取普通对象坐标，AI 按存在的怪物行设置，procSpecialPassiveObject 缺少字符串时保留未指定动作类型。对照后 grandine-map -Tests normal-hell-maps 验证格兰迪 104 普通选图与首房加载，以及原 36、44、龙之路剧情回归通过。任务路线随机对象、艾恩葛朗特仍待独立核验。未部署。
- #6 NativeScriptStrings、NativeMailPackets、NativeCeraStore、NativeGameMasterStore、NativeDeathTowerSettlement 和 NativeQuestSelfTest、NativeNetworkDungeonReturnSelfTest。mail-text-red -Tests wire 复现 GM 信件编码错误。商城赠礼先转 UTF-8 再插入玩家名；旧系统信件发包时转换，已是 UTF-8 的系统信与玩家信保留原字节。mail-text-fix 的 wire 通过，quest 在 4106 原始字节断言处失败，已将任务信的转码移至发包位置。mail-text-final -Tests quest,daily-schedule,wire 全部通过；final-check -Tests town-wire,death-tower,normal-hell-maps 通过。未操作游戏或正式存档。
- 2026-12-13 用户指定以后收到新反馈修复请求时直接查看 [腾讯文档 85Abug反馈](https://docs.qq.com/sheet/DTGVrRFhKR2tLb2h5?tab=BB08J2)，按编号及实际内容核对，修好后在工作表1的 F「修复情况」和 G「修复时间」直接回填并确认自动保存。日期按验证通过日，部分修复写明范围，未修复不填修复日期。首轮写入并逐格读回编号 1、2、3、5、6、9、14、17、18、20、22、23、24、26、27、28、34、36、37、38、42、43；41 只写核查结论。在线表当时共 43 项，最后为蜜蜡，新增反馈及原行补充以在线表为准。
- #7 NativeAltarRun、ServerHost、NativeAltarEntrySelfTest：对照 advance_altar_runtime.cpp 的 dieCharac、Manager::eplp 和 packet_dispatcher_eplp_command.cpp。原 CMD72 在菜单预选就回城，且缺少克雷泽死亡路由。altar-menu-red -Tests altar-clear 复现预选失败，altar-menu-fix -Tests altar-clear,altar-waves,altar-stages 通过。验证预选保持菜单、通关领取后再进第二关、CMD40 重放仅一次失败通知、未获通关奖励、确认回城。使用上述 Run 隔离副本，腾讯文档 #7 已回填并自动保存，未部署。
- #16 NativeQuestStore、ServerHost、NativeNetworkDungeonReturnSelfTest。截图中重复材料任务剩余 0/10，交付框默认 0。原手册外接取走普通资格限制，CMD34 在判定 GM 资格前丢弃 0 次。先按普通任务 QuestType=3 纠正测试选取，quest-gm-entry-red -Tests wire 复现手册外 GM 接取失败；quest-gm-fix -Tests wire,quest 通过。验证普通角色仍被拒绝，GM 手册外接取、已标记就绪的材料重复任务收到 0 次时只结算 1 次。保留先决数据有效性、任务槽、重复交付和奖励事务检查。在线 #16 已回填，待实机确认窗口会发送 CMD34。
- #25 锻造：依据 Dispatcher_UpgradeItemSeparate、item_upgrade_separate.cpp 和 genuine_upgrade_table.cpp，NativeForging、NativePvfResources、WorldState、LocalStore、WorldPackets、InventoryPackets、ServerHost 和 NativeEquipmentUpgradeWireSelfTest 接入 CMD436、etc/upgrade_separate.etc 材料及倍率、单独锻造等级的存档与背包显示。forge-red -Tests town-wire 未收到锻造回执；forge-fix、forge-final -Tests town-wire,inventory 通过，覆盖 +7 强化武器锻造、失败扣料、概率边界、重复帧和重读。沿用上文新版 Run 隔离副本，未部署。高阶公告与实机表现待验。12 月 13 日使用腾讯文档连接器在 BB08J2 工作表 F27:G27 补录，读回内容和日期一致。用户指定后续优先通过腾讯文档连接器查表和回填。
- #29、39 武斗大会翻牌：原版 CParty::_putItemIntoUser 对大会满包使用 game_server_msg_250 和 game_server_msg_104 投递。NativeTournamentStore 原先在堆叠已满时另开新格，背包满时会清掉未到账的奖励。改用 TryInsertPreparedItems 和本次奖励绑定 PVF，在清除凭据的同一事务内发附件。NativeTournamentSelfTest 的 tour-overflow-red -Tests tournament-wire 复现满堆重开第二格；tour-overflow-fix -Tests tournament-wire,tournament-bracket 通过，验证 3329 快捷栏满堆、唯一邮件、满堆拒领、腾格后正常领取和拒绝重领。已回填 #29 部分修复，#39 其他来源及大会击杀掉落待核。日志和 PVF 同上。
- #39 NativeInventoryStore、NativeInventorySelfTest：stack-pick-red -Tests inventory 在 3037 拖至快捷栏后再次拾取另开一堆。修正普通拾取和发放的快捷栏合堆查找，首个相同属性、有效期的兼容堆容量不足时返回失败，交由发放者处理。不同有效期沿用独立实例。stack-fix -Tests inventory,town,quest,tournament-wire 全部通过，确认 4+4 在同格、满堆不另开一格、普通任务和武斗大会溢出邮件，腾讯文档 #39 已回填部分修复。仍待核对其他发放者的邮件策略。未部署，输入和日志同上。
- #10 WorldState、ServerHost、NativeGuildCommunitySelfTest：原生 cuser_basic_info_runtime.cpp 从公会资料发等级。角色基础资料过去一直为 0，CMD73 成功后也没有向同公会成员刷新信息。guild-update-red -Tests guild-growth 复现，guild-update-fix -Tests guild-growth,guild-info,guild-roles 全部通过，覆盖成员和会长重读二级、升级通知、经验和资金不足、事务回滚、资格变更和重放。已在腾讯文档标为部分修复，博肯交互按钮仍需实机验证。日志和 PVF 同上。
- #11 NativePowerWar、ServerHost、NativeNetworkDungeonReturnSelfTest 修正选角前网吧权益读取。WorldPackets.Enter 时角色尚未 EnterWorld，原先会丢失 12 型账号和服务组标志。pc-reselect-red -Tests wire 复现账号权益有效但重新选角首个 Minimum 不符；pc-reselect-fix -Tests wire,effect-bonuses 通过。已用连接器回填 #11，其他特权仍待逐项核实。
- #4 NativeMultiBox、NativeLotteryPot、ServerHost、NativeLotteryPotSelfTest：原生 DisPatcher_MultiBoxLottery、CUser::process_use_locked_multibox 和 CStackableItem::get_multibox_lottery_item。box-208-red -Tests lottery-pot 复现 896 无应答。box-208-check、box-reward 均核对 CMD208 两份奖、单次扣 896 和 900、重放及无钥匙拒绝成功。原有 CMD27 缺时装和宠物蛋发放也已接入。当前客户端 47176 缺少 usable period，与旧专项要求的 15 天不同，保留旧断言和实际 PVF 的期限。仅用隔离副本 period15.pvf 添加 15 天（B9D1D06228F51EA86911AF059FE014E80452B2D40B75D6AC388B4D317A00F504），box-period15.log 整项通过，日常客户端未动。#4 已通过连接器回填。尚未覆盖加倍活动和稀有奖公告。
- #13 NativeAvatarEmblems、ServerHost、NativeAvatarEmblemSelfTest：CMD660 读取填充石和装扮槽，按 etc/emblemrenewal/avatar_recharge_jpn.etc 中的 2675899 增加 30 点，按有效孔位乘 50 封顶，原版 arad_avatar_packet_dispatchers.cpp、avatar_recharge_fatigue_runtime.cpp、arad_internal_return_avatar_recharge_compound_convert.cpp 对照。recharge-red -Tests avatar-emblems 无回执，recharge-fix -Tests avatar-emblems,avatar-sockets 全部通过。覆盖同包重放、满值拒绝、不多扣石头、末次差额与重读装扮。已通过连接器回填 #13，未部署。
- #21 ServerHost、NativePartyDungeon、NativeSecretShopSelfTest。此前图内 GM 只发 276，通关后才发 277。merchant-red -Tests secret-shop 复现，merchant-fix -Tests secret-shop,party-dungeon 均通过，验证 CMD176 shopnpc 1003 在首领死亡前按当前绑定 PVF 发 NPC 及商品、通关购买限购及重放。已回填，游戏内 NPC 可见性仍待实测。未部署。
- #31 NativeItemFactory、NativeTutorialMonsterDropGenerator、NativeNetworkEquipmentPickupSelfTest。客户端 etc/independent_drop.etc 有怪物 50066 → 项链 20129。原生 CItemList::create_item 以最大耐久计算，不排除零耐久。accessory-drop-red -Tests sealed-drop 复现命中奖项仍不掉落；accessory-drop-fix -Tests sealed-drop,object-drops 通过，隔离包 167385D17E9771937F06BC2BCED49381805B2B94E03DF002C3F3AC880CFEB2A7。已回填部分修复，金币差异未定。另核对客户端 0x583060、0x58F0F0、0x57E350 的读取顺序，未证实 #12、30、35、40 闪退原因。进程日志只有旧版连接记录，未运行游戏。
- #15 NativeInventoryStore、ServerHost、NativeNetworkDungeonReturnSelfTest：原生 packet_dispatcher_delete_item.cpp 对类型 2、3、4 分别记录晶体消耗。模拟端只接受 0。cube-red -Tests wire 复现类型 2 被拒。cube-fix 的 wire 和 inventory 通过，分别扣 3037 并验证重放不重复扣，premium-contract 中已过晶体契约分角色、过期、续期，随后停在商城 30050 达人礼包预期。已回填晶块扣除路径，客户端契约实际触发时机待核验。正式 PVF、正式档未改。
- #33 NativeOrdinaryHellMapSelfTest、ServerHost：原版 cparty_blood_clear_reward_runtime.cpp 在发奖后发再战状态并接受 EPLP 回城。ultimate-red -Tests blood-battle 完成七轮后缺失再战通知，旧 CMD72 也没有祭坛已结算分支。ultimate-fix -Tests blood-battle,blood-settlement 全过，验证 11007 地图 17030 选择困难、七轮实际 UID、结算记录及 CMD72 回城，11006 也通过 15 轮和重启补款。腾讯文档 #33 已回填。日志仍位于 _tmp/player-feedback-20261209，未部署。
- 新增 #48 NativeAvatarEmblems、NativeAvatarEmblemSelfTest：对照 AvatarRechargeServer::UseEmblem 读取 [recharge use emblem info]，按本次嵌入的徽章品级累计填充并受实际孔数限制。inlay-red -Tests avatar-emblems 复现只写徽章未加填充，inlay-fix -Tests avatar-emblems,avatar-sockets 通过。当前 PVF 2675850 增加 50，重放不重复增加。已通过腾讯文档连接器回填并核验。上次读表共 52 项。
- #44 NativeBooster、ServerHost、NativeBoosterSelfTest：随机宠物蛋此前被普通装备入包校验拒绝。pet-box-case-red -Tests booster 复现。pet-box-fix-booster.log 首项 PASS，验证 2660836 唯一宠物、开盒扣除、重放、NOTI14 宠物栏更新。其后旧技能确认券购买返回 17，修前 pet-box-red 同样失败。表内未给立顿盒编号，已写 F46:G46 并标明待实测。隔离输入 _tmp/player-feedback-20261209/client.pvf，SHA256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF，未部署。
- #47 NativeTitleBook、WorldPackets、ServerHost、NativeTitleBookSelfTest。对照 inventory_equip_list.cpp，完整列表即使为空也写 GetForInventory，客户端 0x5A3D0F 共用动画设置。clone-reselect-red -Tests clone-title 复现重登 NOTI339 覆盖。clone-reselect-fix 的 clone-title 及 clone-equipment 的 equipment-set 通过，检查三份列表、同 ID 拒绝和清除。另 title-book 在读取 26710 固定页签前提失败，和克隆存档不同，未放宽。腾讯表 #47 已回填并读回。PVF 与隔离日志同上，未部署。
- #45 NativeAvatar、LocalStore、WorldPackets、InventoryPackets、NativeAvatarSelfTest。按 MoveClearAvatar、inventory_equip_list.cpp 使克隆覆盖普通时装时保存外观 ID，选角用投影，城镇保留实际装备及投影，卸下清除。clone-wear-red -Tests avatar-compound 复现 42601 覆盖 601550000 重载后丢失，clone-wear-fix -Tests avatar-compound,avatar,avatar-sockets 全过。旧存档未记录被覆盖 ID，需再次穿戴。已回填并读回，未部署。另核对新版 etc/titlebook.etc 无 26710，此前旧称号簿专项配置前提不成立。
- #49 NativeGameMasterCommands、NativeGameMasterStore、ServerHost、NativeCreatureNameSelfTest、Program、85A-GM指令。gm-pet-red 复现 //creature evolution 151 1 缺 NOTI106 和 14，gm-pet-fix 暴露旧会话比较不可靠，改用事务结果。gm-pet-store -Tests creature-evolution 通过，覆盖无参数唯一分支、显式种类、任务 9569、四分支、重放和身份保留。已回填并读回，未部署。连接器可读写表，导出含图文件的 poll 接口返回 HTTP 405。
- #46 第一步 NativeRandomOptionGive、NativeOptionReset、ServerHost、NativeOptionResetSelfTest。按 packet_dispatcher_random_option_modify.cpp 及 change_option 读取 modified option type、modified option selection、option modification。seal-change-case -Tests option-reset 复现 CMD435 无回执，seal-change-final -Tests option-reset,option-give 均通过，覆盖金币不足、锁定变换位置、重放、重登和卷轴。后续核对 CMD404。隔离路径同上。
- #46 第二步 NativeOptionRegeneration、NativePvfResources、NativeRandomOptionGive、ServerHost、NativeOptionResetSelfTest。对照 Dispather_RegenerationRandomOption、RegenerationROI 和 RegenVer_choose_item。seal-combine-red -Tests option-reset 无 CMD404 回包，seal-combine-fix 通过。15 级两件选择枪手部位 2、模式 101，扣 250 金币，封装次数向上平均，校验同槽拒绝与重放。入包失败保留原料。已回填读回。隔离路径同上，未实机，未部署。
- 12 月 14 日 #52 NativeBloodRun、ServerHost、NativeOrdinaryHellMapSelfTest。对照 CBattle_Field::kill_monster 0x830D279 与 kill_blood_monster，原来只有 CMD255。blood-single-red 复现 CMD39 无死亡通知，blood-single-fix -Tests blood-battle,blood-settlement 全过，混合上报、重复 UID、15 轮及结算补发。NOTI213 已按原生只宣告类型，未修改。尚无玩家粉色怪报文，待实测，已按此范围回填。隔离日志和 PVF 同上。Release 0 警告 0 错误，git diff --check 通过。
- #46 复查 NativeRandomOptionCatalog：将部位名表与全量装备池加载分开，防止新合成逻辑在构建资源时主动扫描所有装备。seal-lazy -Tests option-reset,option-give,wire 全过，含全职业出赛丽亚、GM 连续清房、重选和奖励。#12 仍无客户端崩溃证据。#44 后续旧用例根因定位到 etc/newcashshop.etc 商品 9503 原数量为 100，测试只把道具 ID 换为 195，单张确认券校验正确拒绝，不放宽。#32、50 单机发放方案待定。未动客户端和正式档。
- #4 追补 NativeMultiBox、NativeLotteryPot、ServerHost、NativeLotteryPotSelfTest，去除前后角色对象差集，按发奖及消耗槽位去重通知。box-delta-red -Tests lottery-pot 复现最后一把钥匙消耗无清空包；box-delta-fix 中 896 和 900 增量通过，仍停在 47176 旧期限预期。相同构建 --selftest-lottery-pot _tmp/player-feedback-20261209/period15.pvf 全过，日志 box-delta-period15.log。无部署。
- 12 月 14 日 #32 NativeStackableUseCatalog、NativeInventoryStore、ServerHost、NativeInventorySelfTest、NativeNetworkDungeonReturnSelfTest。当前 Run PVF 的 690000428/690000461/690000462/690000658 均为活动 [waste]，以当前本地化 [name] 唯一面额为准，排除交易材料 2681762 和购买兑换券。dpoint-red -Tests inventory 复现 690000428 无入账；dpoint-fix、dpoint-commit -Tests inventory,wire 通过。测试四种面额、写档异常道具和钱包及流水同时回滚、CMD44 重放只入账一次及 NOTI53。已回填腾讯表，仅覆盖现有活动道具，无新增掉落、未部署。隔离日志 _tmp/player-feedback-20261209/，client.pvf SHA256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF。
- #50 NativeGameMasterStore、ServerHost、NativeNetworkDungeonReturnSelfTest、85A-GM指令.md。当前 PVF 的 medal.stk 编号 2 即决斗胜点，GM 原发放走了普通物品。medal-red -Tests wire 复现，medal-fix -Tests wire,town 通过，//item 2 加胜点、//itemseed 2 10000 补量不降余额、同帧重放、槽位 2、NPC 7 的 1055 按 [medal] 成交或拒绝。未调整单机掉落及价格。已回填为部分修复。日志和 PVF 同上，未部署。
- #12、30、35 TutorialRun、ServerHost、NativeOrdinaryHellMapSelfTest。当前 PVF 首领坐标 (0,3) 对应 221/222/240，(4,1) 对应 880，都有 [special passive object] 的 [monster] 触发器。CMap::set_map 预留 UID，check_grid_clear 不要求这些实体死亡。原生 OnTimeoutBossDie 枚举队伍非零的目标，模拟端没有区分物件触发前后的状态。此处采取保守差异，GM、首领自动清场不主动对预留 UID 发死亡或奖励，仍接受真实 CMD39，不改变普通怪物动画。boss-object-red -Tests normal-hell-maps 在 221 复现；boss-object-fix -Tests normal-hell-maps,wire 通过。四张地图隔离测试无物件怪时补固定触发样本，非实机复现，根因未定。已回填具体范围，日志和 PVF 同上。
- #28 NativeDespairTower、NativeMapAiCharacters、WorldState、NativePvfResources、ServerHost、NativeDespairTowerSelfTest。当前 worldmap/Towers.wdm 3600、etc/sao_towerofdespair.etc 映射百层，10086504 为入场券。sao-red 缺票时返回未开放 21，sao-entry 首层加载扣票一次、过关断线重登第二层。sao-floors 发现 62 层缺 APC 1682，按原生 CBattle_Field::add_monster_APC_AI 0x8301D76 记日志并跳过该行保留 4 个 1631。sao-apc -Tests despair-tower,tower-apc,death-tower 全过，检查全部 100 层战斗房组装，活动每日次数取配置 3，按每次入场扣票处理，进度与普通塔隔离。活动专用 CMD71 与奖励未接入，暂不发普通塔奖励，格兰迪任务线仍待查。已回填部分修复，未实机或部署。#40 对照 EXE 0x5A1720 的 NOTI86 case 3 与 CMD215 0x57E350，字段顺序与原生一致。#8 0x5847D0 调用 0x9FA590 写缓存未证实更新本地 HP，#19 0xBAE2E0 本地处理，#51 缺具体命令效果。未改客户端，IDA 已释放。
- #11 LocalStore、NativeMonsterDropRandom、NativeTutorialMonsterDropGenerator、TutorialRun、ServerHost、NativePartyDungeon、NativeNetworkEquipmentPickupSelfTest。按 battle_field_die_mob_runtime.cpp 和 item_generator_mgr_runtime.cpp 对活动 22、48 各追加一次独立网吧掉落，22,1,0 开放普通账号，48 限网吧。pc-drops-red 缺两表奖励，pc-drops-fix -Tests sealed-drop,party-dungeon 及 pc-drops-check -Tests sealed-drop 通过，隔离 PVF BC97C854A348BE9B3D0ED5888DDDF2C667053216593C03ACB18D3E80C5137608，验证活动开关、账号范围及 7455/8461。已回填部分修复，未部署。
- #31 NativeTutorialMonsterDropGenerator、NativeNetworkEquipmentPickupSelfTest、Program。CBattle_Field::_MakeDropItems 将 monster_level_ 写入 character_level，金币和随机装备都读此字段，持金比例仍用角色等级并改宽乘法。low-gold-red 复现同种子下 3 级和 85 级角色击杀 3 级怪的金币不同。low-gold-current -Tests object-drops,party-dungeon,sealed-drop 前两项及独立掉落和等级对照通过，旧 SealedDrop 在原 PVF 的 1 级教程怪上要求 15 级封印装备失败，原断言保留。另用 NativePvfFixture.ChangeAfter 在独立 monster15.pvf 将 61022 第一只怪相对等级设为 14（基准 1），SHA256 A6FBE9F9ABDF5B2ED88CFD4A4E44CDA22501C3DD7F2B455FCB2E6324C16D7BFA，完整 --selftest-sealed-drop 通过，日志 low-gold-15.log。已回填，未部署。
- #29 NativeTournamentRun、NativeTournamentStore、NativeTutorialMonsterDropGenerator、ServerHost、NativeTournamentSelfTest。原版 ConsistTournament 写两种掉落次数均为 1。旧实现固定空掉落，拾取也不接受大会地面物品，逐轮不发经验。tour-kill-red -Tests tournament-wire 复现，tour-kill-fix -Tests tournament-wire,tournament-bracket 及 tour-both -Tests tournament-wire 通过，黄龙原版及黄龙、青龙确定性掉金夹具 300BB302E1E76FA82A63F167EB0C7BA5511BD10AA3E3B8833C3FA467B320FCCA 验证四轮、逐轮经验、拾取、重复击杀及拾取拒绝、翻牌、邮件。已回填。Release 无警告错误，git diff --check 通过，未部署。
- 12 月 14 日 #28 格兰迪任务线。NativeDungeonCatalog、NativeRidableTable、NativeSoloDungeon、NativeTutorial、NativeDungeonSceneLoader、TutorialRun、NativePartyDungeon、WorldPackets、ServerHost、NativeOrdinaryHellMapSelfTest。依据 CMap 输入、CRidable::SetRidableObject/CheckAppearRidableObject/SetRidableObjectState、Dispatcher_OperateRidableObject，接入 NOTI28、29 与 CMD313，物件选择绑定本局，房间加载后置状态。grandine-q-red -Tests normal-hell-maps 复现迷宫 1 拒绝。grandine-q-state2 -Tests normal-hell-maps,party-dungeon 均通过，任务 4589–4592 各抽两个不同房间、检查对象编号与队伍、交互及旧房不重生。未测试游戏内显示，未部署。PVF 及目录同上，已读回腾讯表。
- #28 艾恩葛朗特 NativeAincradRewards、NativePvfResources、NativeDespairTower、TutorialRun、ServerHost、NativeDespairTowerSelfTest。分析输入 CD5D4B9D…，0x4EA166 将 673 注册到 0x4E98F0，解析两组 8 席位、ID/数量和中间 I32/U16，0x55C5D4 见单字节 CMD71。sao-card-red 复现仍走普通塔 347；sao-card-fix -Tests despair-tower,tower-apc 通过，读取 etc/sao_clearreward.etc 上排权重，清层事务同次入账，单人 CMD70、71 不重复领。按塔的时间/层数和下排票号/数量解释字段，缺实机证实；下排扣票和首通条件未确定，未发放。IDA 已释放，未部署。
- #51 NativeWorldChat、NativeRecruitmentSelfTest。用户确认 /re 为重发上一条内容。repeat-red -Tests world-chat 复现把指令当成普通消息，repeat-fix -Tests world-chat,item-links 均通过。支持当前选角内重发最近成功聊天，保留原私聊、队伍和公会范围，过滤及限频继续生效。CMD17 是否会从游戏输入框发出仍需实测。已通过连接器回填。
- #40 NativeVendingMachines、NativeWorldSessions、ServerHost、NativeVendingSelfTest。玩家确认 GCA 网咖贩卖机，即 7454、etc/pcroom.vm。EXE 0x5A1F85–0x5A1F96 依次压入数量、道具名、角色名，Run/plugins/string.txt 46000 却要求 %s、%d、%s。多件奖改用五秒后发送的 UTF8 NOTI12 文本，单件 46002 正常。gca-notice-red 复现危险通知，gca-notice-fix 通过 GCA，随后旧测试要求第三台 26526 有效期但当前 PVF 缺 [usable period]。隔离 gca7.pvf 增加 7 天（AE9CD73BC23853F5C1FB0DE81AD4182393DEA2242C0D0E5C2E49488C64210A90）vending、town-disguise、global-effects 均通过，gca-7-*.log。单件 COS 移动尚待定位。未改客户端。
- #39 NativeCardReward、NativeDungeonClearStore、NativePreparedInventory、NativeDungeonClearStoreSelfTest、NativeDungeonSelfTest、Program。普通翻牌在预览及结算阶段直接丢弃同类超限奖励。改为保留奖项，满堆时发与本局同一事务的邮件并把邮件 ID 写入回执，普通装备满包行为保持。card-overflow-case -Tests inventory 复现，card-overflow-fix -Tests inventory,tournament-wire 通过，验证快捷栏 8474 满堆、重复结算、邮件唯一、装备满包旧断言及事务回滚。已回填。
- #10 NativeGuildRoster、ServerHost、NativeGuildCommunitySelfTest。Birken.npc 有 [guild]，原版 Dispatcher_CallGuildInfo 0x8200448 与 Inter_MonitorCallGuildInfo 0x84CC006 处理 CMD74。guild-lookup-red 复现升级后公会摘要请求无应答。guild-lookup-fix -Tests guild-growth,guild-info,guild-roles 通过；按现有 NOTI70 和 STGuildDBInfoOnly 初始位生成标记，0 号拒绝。博肯 UI 是否引用该查询待实测。无部署。
- #8 ServerHost、NativePartyDungeon、NativeDeathTowerWireSelfTest、85A-GM指令.md。原先仅 tutorialRun 能发 NOTI136，tower-hp-red 复现塔内无回包，tower-hp-fix -Tests death-tower,wire 均通过。补已加载塔、祭坛、大会、组队场景，重复帧不重发，未进入战斗显示提示。客户端 0x5847D0 和 0x9FA590 更新 UID 资料及缓存，普通战斗血条仍未确证，表内标部分。无部署。
- #40 追加 NativeInventoryStore、ServerHost、NativeTitleBookSelfTest。用户确认公告结束后移动也会闪退。EXE 0xBC772C 的长 CMD211 以类型 2 调用怪物外观，0xA042B0 的待机 0xAA6BA0、移动 0xAA6D50 都使用当前模型，0x5AD5F0 收到自己的位置时不对远端演员执行移动。当前 PVF 7457–7462 关联的六个模型都有待机与移动资源。gca-move-red 复现重复扣道具，gca-move-fix -Tests town-disguise,inventory 通过，验证 7457 真实入包、使用、变身、移动保存、同帧拒绝、旁观者和取消。已有崩溃日志均早于玩家反馈，未证实游戏内崩溃。保留原版客户端，未部署。
- #11 NativeCeraCatalog、NativePremiumContract、LocalStore、NativeGameMasterStore、NativeTownStore、TutorialProgress、NativeDungeonEconomyRules、NativeSoloClearPlan、DeathTowerReward、NativeTournamentStore、ServerHost、NativeVendingSelfTest。对照 user_premium_load.cpp、wongwork_cuser_premium_mutation_batch026.cpp 及 CUser::getCurCharacTotalMaxFatigue。pc-bonus-red 首次用文件较早的 50/10 断言，实查末尾重复 [type] 12 为 21/5，以原版最后赋值为准。pc-type12 -Tests effect-bonuses,wire 及 pc-expiry -Tests effect-bonuses,tournament-wire,death-tower 通过，当前 188 与 5%，隔离 ABA9D5A564E710C10946FD32188E769A9461963D9DF632EE0B7D403069B97A81 为 234 和 10%，过期后恢复原值。已回填。其他历史 23 条凭原通过日志补日期，未改正式档和客户端。
- 12 月 14 日 #11 网吧租赁检查点。_tmp/player-feedback-20261209/test.ps1 pc-rent-red -Tests dimension-rental 复现有特权仍回 8，491 回包含密文填充，使用 PacketReader 逐字段及尾部校验。pc-rent-fix -Tests dimension-rental,effect-bonuses,town 运行中。
- #11 NativeDimensionRental、NativePvfResources、NativeTownStore、NativePremiumContract、NativePowerWar、ServerHost、NativeRentalSelfTest。原生 Dispatcher_PcRoomRentItem、pc_room::GetSelectionIndex 及 VM 0x8402060、0x8083660 按段位查 PcBangRentalService，契约 22 另加 5 段，未用 tw_rentalweapon。pc-rent-fix 三项通过，20 段 +7、0 段无档、换租、重复帧、到期和次元装备隔离均通过，PVF 同上。选角、到期清理按特权资格实现，未实机或部署。
- #11 组队经验 pc-party-red -Tests party-dungeon 复现双人 NOTI35 的 offset 29 应为 342 实际 0，pc-party-fix -Tests party-dungeon,effect-bonuses 运行中。
- #11 NativeDungeonEconomyRules、NativeSoloClearPlan、NativePartyDungeon、NativeRecruitmentSelfTest。原生 CParty::existSamePCRoomUser、cparty_clear_reward_runtime.cpp 和 server_parameter_script.cpp。单机同区的网吧成员按同一网吧处理，双人倍率当前为 0，隔离改为 1 后两人各加 342，pc-party-fix 两项通过。CUser::check_quest_monster 只对 79 型成长契约先除 100 再乘，未给 12 型另加掉率。#44 已据 stackable.kor.str 补充腾讯表，未部署。
- #2 NativeAvatarSocketSelfTest。装备表 100 个 [weapon avatar]，60 个有 [avatar type select]，未发现孔型。weapon-look -Tests avatar-sockets 通过，101600001 真实 PVF 无孔，隔离 B4CEC3737B7397CB90216B49357E354D924C571487E37B725C48EFC94A345ACE 增加 [emblem socket default] 后 A/C 均入库且原实例不变。未加固定孔型，未改客户端。
- #39 扩展检查点。extra-mail-red -Tests tower-settlement 复现塔奖励丢失，extra-vend-red.log 验证贩卖机拒绝满堆奖品。extra-mail-fix -Tests tower-settlement,inventory,vending 运行中。
- #39 WorldState、NativeCardReward、NativeDungeonClearStore、NativeDeathTowerSettlement、NativeVendingMachines、NativeDeathTowerWireSelfTest、NativeVendingSelfTest。塔结算先前只有首领塔失败寄信，贩卖机入包失败换第一项或拒绝。extra-mail-fix 的 tower-settlement、inventory 通过；vending 3055×7 满堆寄信及重放通过，仍停于旧 26526 期限断言。extra-vend-7.log 用 gca7.pvf 验证完整 vending 通过。当前存档未动。
- #28 WorldState、NativeDespairTowerSelfTest。跨日 AtFatigueDay 仅清普通塔，活动塔按入场时日期另判，旧计数仍留在档。sao-daily-red 夹具局部名冲突，改名后 sao-day-red 复现。sao-day-fix -Tests despair-tower,tower-apc 通过，保留层数和结算凭据，当天三次后拒绝，次日可进第二层。原 EXE 0x59CF90 读两个整数，但所写偏移也被普通结算使用，未据此猜 672 字段。#19 NOTI476 原生 monster_move_system.cpp 是推车等实体移动，排除当作通用控制权重设。IDA 已释放，零警告错误，未部署。
- #11 pc-weight-red -Tests effect-bonuses 复现未增加负重。pc-weight-fix 的 effect-bonuses 通过，wire 运行中。
- #11 NativeCeraCatalog、LocalStore、NativePremiumContract、WorldPackets、ServerHost、NativeVendingSelfTest、NativeNetworkDungeonReturnSelfTest。依据 CUser::make_charac_stat、WongWork::CUserPremium、GameWorld::IsCharacterStatRevisionChannel 与 [inventory limit]，属性块 +58 按当前契约加负重，仅修改发包副本，14–16 修正频道排除。pc-weight-fix -Tests effect-bonuses,wire 全通过，20% 和隔离 35%（37A9074BD2388E1B713619739A5BC381CE7604980DA6B02FA4C6794B27543338）、过期还原、GM 即时刷新。Release 0 警告错误，git diff --check 通过。Run 与 _tmp/player-feedback-20261209/client.pvf 均为 SHA256 03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF。未操作游戏、未部署。
- #39 GM 发放，gm-mail-red -Tests wire 复现满堆 3037 未收到 //item 的 100 个，gm-mail-fix -Tests wire 运行中。
- #39 NativeGameMasterStore、ServerHost、NativeNetworkDungeonReturnSelfTest。GM //item 满堆走同事务 GM 邮件并通知。gm-mail-fix 的 3037×100 邮件通过，因新夹具先占满配方 5003 的材料导致后续旧断言失败，完整保留断言与输入，新增测试移至配方之后、清包之前。gm-mail-isolated -Tests wire 完整通过。已回填，未部署。
- #11 NativeDimensionRental、ServerHost、NativeRentalSelfTest。pc-swap-red 复现租用 27164 后穿戴、切换套装、换租保留旧租赁武器。CMD491 只写背包和当前穿戴，备用栏按 WorldPackets.ExpandedEquip 发 NOTI339，换租及到期刷新。pc-swap-fix 新增检查误以为初始无其他装备，改为按换装前持有的非租赁装备逐件核对；pc-swap-keep -Tests dimension-rental,equipment-set 通过。客户端、正式档和部署均未动。
- 12 月 14 日更正参考基线。D:/网单/DNF/85A/85A虚拟机版本/同步说明.txt 指向客户端目录内 df_game_r 和 Script.pvf。汉化客户端和 Run 主程序 0E58B9E6…、15 个 DLL、plugins/string.txt、上述两份同步文件 SHA256 均一致。以 _tmp/player-feedback-20261209/paired-game.elf（5F47F3C76D7DDEB406BE0946BC0790B3612B4F11B0F95247547A798C0F29297B）和 client.pvf（03723A4C32A742BBDA85A3AADD500EAEEBFC208DC8C14812BD10512FE61F62CF）隔离分析，镜像内 D3FF496D… 过旧。未覆盖镜像或运行目录。新程序 0x8669910 仍只读 CMD211 种类和外观，0x843C600 仍按段位及 22 型加 5 选档。#28 新 0x849EB00/0x849ECA0 全服共用层数，0x849F010/0x849DC60 首通队伍，0x849EB30/0x849EBE0 通知 672 两个 I32，0x849DD50 读 PVF 首通奖励。WorldState、NativeDespairTower、NativeAincradRewards、ServerHost、NativeWorldSessions、NativeDespairTowerSelfTest。paired-sao-red -Tests despair-tower 复现首通漏发；paired-sao-fix -Tests despair-tower,tower-apc 通过，双角色同层只有推进者得到 10086514，另一人收到新层和普通奖励。用现有角色 JSON 记录全服推进序号，与发奖同事务，旧存档以最高已过层衔接。新版 0x8568790 用普通 35 和金币卡，原 673 路径尚待对齐。
- #28 配套版 0x843F3D0、0x849DF50、0x843F890，3600–3699 用 [SAO coin] 对应 10086507，无石 17，成功扣石后 NOTI14 及免费标志。NativeDespairTower、TutorialProgress、ServerHost、NativeDespairTowerSelfTest。paired-stone-red 复现塔内死亡无响应，paired-stone-fix -Tests despair-tower,party-revival 通过，无石拒绝、有石重生、清槽、相同帧只扣一次、普通币不变。未部署。
- #28 新版配套 df_game_r 5F47F3C7… 0x85679E0/0x8568790 走评分和 35，0x856CA22、0x855EDCF 两段限时 2/3 秒，0x849DD50 仅读物品号，0x80CC330 对应 get_rand_int。paired-card-red 复现未走 31/34/35；paired-card-fix 定时测试提前读取，核对隔离库 phase 5 后改等实际 69/70/71 和 14。paired-card-timers -Tests despair-tower,tower-apc 通过。paired-card-recovery -Tests despair-tower,wire 已过断线恢复，wire 运行中。日志 _tmp/player-feedback-20261209/，PVF 同上。
- #28 NativeAincradRewards、NativeDespairTower、NativePvfResources、NativeTutorial、NativeDungeonClearStore、NativeDungeonCardRound、NativeSoloClearPlan、TutorialRun、ServerHost、NativeDespairTowerSelfTest。以配套程序为准替换旧 673 单字节选牌假设，普通牌 get_rand_int(4)+1，金币牌 get_rand_int(5)+2，费用读副本基准等级，首通仍按上轮清层事务即时发放。paired-card-recovery -Tests despair-tower,wire 通过。2/3/4 秒手动及自动结算、重复扣费、第二层评分后断线恢复、跨日、12 职业回归通过。客户端未实测，断线在评分前时仅保存层数和首通，普通奖励仍需评分。已回填。
- #41 NativeDeathTowerStore、NativeDeathTowerWireSelfTest。原生 death_tower_die_mob_runtime.cpp:262 及 CDeathTowerWinPointEvent::getBonusRate、配套 0x846DF90，补活动 39 生效倍率。tower-wp-red 复现，tower-wp-fix -Tests death-tower,tower-settlement 通过 17→25→17，零仍为零。原始 PVF 无自然胜点。#40 新配套 0x8616E00 对应 0x860F6D0 字节 3890/3891，0x869EE70 与 0x868F260 按 UID、X、Y、方向和上下文广播，和现有相符。#12、30、35 0x856B480、0x841AEA0 核实首领清场，普通死亡尾字段一致，仍缺崩溃现场。未改客户端、未部署，日志和 PVF 同上。
- #39 NativeMultiBox、NativeLotteryPotSelfTest。box-overflow-red -Tests lottery-pot 复现 896 两池同时抽中 3055×3 时，第二次超限换成默认奖。box-overflow-fix 合堆、邮寄、消耗和重放验证通过。当前 PVF 仍停在旧 47176 期限断言，隔离 period15.pvf 全过，box-overflow-15.log。未部署，未改实际数据。
- #28 ServerHost、NativeDungeonClearStore、NativeDespairTowerSelfTest。配套 0x85520D0、0x849EB00 接受活动塔各层号并按共享层重新定位。paired-selector-red 复现请求第 100 层号被拒，paired-selector-fix -Tests despair-tower,tower-apc 通过，实际进入共享第 2 层，未跳关。3 秒时限在事务回执与存档保持一致。构建零警告错误。#8 复核 0x846B010/0x847FF10 是突袭 HP，#18 0x8424430 NOTI212 尾字节为 0x85598D0 随机增益类型，排除写 BP。未改客户端或正式数据，IDA 已释放。
- #41、50 用户确认死亡、迷惘之塔敌方 APC 无正数配置时基础 1 胜点，39 活动默认关闭。NativeDeathTowerStages、NativeDeathTowerWireSelfTest。_tmp/player-feedback-20261209/test.ps1 tower-default-red -Tests death-tower 复现 11000 得 0，tower-default-fix -Tests death-tower,tower-settlement 验证 11000/11001 均 1→10→1、友方 0，保留 PVF 正值 17 按 150% 取 25。已回填。
- 12 月 14 日手测选角崩溃。_tmp/manual-crash-20261214/ 下独立 Server/Data，初始备份 initial.db、首次故障 failed.db 和 crash1/。SeedManual.cs 创建默认 GM 账号角色 Berserk20，20 级狂战士，10 件紫装均通过穿戴校验，跳过引导、清至 19 级主线。正式档未改。首次 20:29:45 先发 320，后发角色 2 和 24。equip_inlay_crash.log 首异常 0x126FAFE，EXE 0x1272323 注册 320 到 0x1271B10→0x1271280→0x126FAA0，读到第 18 条 32 类连招任务 134，角色指针空。ServerHost、NativeRentalSelfTest：含 31/32 类型时等首次成功城镇位置或区域请求后发完整列表。combo-entry-red 复现时序，combo-entry-fix 局部变量声明顺序错误已修，combo-entry-town -Tests dimension-rental 通过。离线 PVF 03723A4C…，实机 D:/网单/DNF/85A/DNF/Run/Script.pvf 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7。备份后仅停止本轮 PID 11696，重启测试服 26692 与 Run 客户端 3664。手测已过频道、选角、进城、移动，20:57:21.930 NOTI124，22.104 CMD35，22.154 NOTI320 长度 141，后续移动及心跳正常。_tmp/manual-crash-20261214/Server/logs/server.log。未接管窗口，未更改客户端或正式部署。测试服运行期间由监督进程持锁。
- 12 月 14 日实测德利拉 CMD23。测试服存档快照主背包 22 件、穿戴 10 件，21:09:16.705 修理全部扣 290 后发送 NOTI13 和 USERINFO，配套 df_game_r 0x858EF70、0x864F080、0x8647B40 则发单槽通知和余额回复。ServerHost、NativeNetworkDungeonReturnSelfTest：repair-red -Tests wire 复现，repair-fix 查到 SendInventorySource 将装备空间硬编码成 0，修正后 repair-space -Tests wire 全过，保留主背包并按空间刷新穿戴、快捷栏和修理券。日志 _tmp/manual-crash-20261214/repair-shop-skill/，Script.pvf SHA256 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7。用户已退出，备份 before-restart.db 和原 DLL，停止测试服 26692。
- 黑钻 10207 实测两笔购买回执 group=9/error=17。商品 690017004 是 [booster]，内含 [cera] 3017951×30，premiumlist_new.etc type 12 日契约。NativeCeraCatalog、NativeCeraStore、NativePremiumContract、ServerHost、NativeVendingSelfTest 放行有可用契约的该组礼包，开盒刷新负重、疲劳和身份。diamond-red 初始资金夹具误用 CERA，实际为 1 金币，diamond-price-red 复现 17，diamond-open -Tests effect-bonuses 通过购买、重放、开盒、30 日重读。PVF 与日志同上。
- 自动加点按用户要求跳过。当前 EXE 0x72F410 处理 1000–1003，PVF ui/skill/skillshopwindow.ui 按钮 1004 走默认分支，实测无 CMD488。未改客户端。仅重启上述两项的隔离服 PID 25596、客户端 22932，保留 Berserk20，核对 DLL 与 Release 一致，频道列表已回。日志 _tmp/manual-crash-20261214/Server/logs/server.log，实机修理与购买待确认。git diff --check 通过。
- 黑钻按用户要求调整为付款直接生效。NativeCeraStore、NativeVendingSelfTest。仅对 9 组单奖池单次确定的 type 12 契约直接激活，原有箱可开。_tmp/manual-crash-20261214/diamond-bag-cos/direct-red 复现，direct-fix -Tests effect-bonuses 付款、重放、30 天、重读及旧箱续费通过。PVF 866CC9D9…，已备份 before.db、DLL 及日志，用户已退出，停本轮 25596。
- 背包显示：实测 22 件与货币分开存档，重复 CMD20 后均收到 805 字节 NOTI13。EXE 0x59F3E0→0x9A97B0 从 3 格清空，0x5A00F0 按槽更新。ServerHost、NativeEquipmentSetSelfTest 改整理时按空出和现存槽发 NOTI14，不发货币行；首次城镇移动补一次主包。bag-red 复现无补发，bag-fix -Tests equipment-set 验证 121 收到 3012，130 清空，金币未变。未实测客户端画面。玩家确认本次没有进行 COS 变身，退出日志不归因于 COS。
- 12 月 15 日 #5。原生 db_update_pvp_grade.cpp 有五档，db_load_etc.cpp 及 cuser_pvp_result_write_runtime.cpp 分别读写 5/23 字段。EXE 0x50E500 上限 34，加 1207 对应 Run/plugins/string.txt 1237–1241 达人至斗神。NativePvpGrades、NativeGameMasterStore、NativePvpResult、ServerHost、NativeNetworkDungeonReturnSelfTest、85A-GM指令.md：//pvprank 30–34 以最高积分区间写等级和五档标志，普通战斗不重算排名，未实现每日排名结算。rank34-red 复现 30/0，rank34-fix -Tests wire 通过，0 警告错误。PVF、日志同上。
- 12 月 15 日：隔离服 PID 26620、日常客户端 PID 24200 启动，已返回频道列表。保留测试存档，未动正式存档或客户端组件。cos-current.log --selftest-town-disguise 验证服务端变身后移动和取消；第 40 项专指已变身后移动闪退，缺该场景客户端堆栈，未标为已修。背包及段位显示、黑钻购买待客户端复测。
- 12 月 15 日发布。main eecd9fbf5354392bee30ca70bc47788d400f7ef2，Actions 49415679676 两个作业通过，v1.0.10 已确认为最新正式版，较 v1.0.9 的变更及已知问题写入包内 CHANGELOG 和发布页。下载 ZIP SHA256 7F461B97466D7FAB26050733EE4A4658048FBFE32D34085E320457E16DE3610A 与 GitHub 一致。_tmp/release-eecd9fb/verified/Server 下运行 --check-runtime、--selftest-effect-bonuses、--selftest-equipment-set 通过，PVF 866CC9D9…，日志 diamond.log、bag.log。已停止空闲测试 PID 26620。正式目录 D:/网单/DNF/85A/DNF/Server 已由 v1.0.8 更新至 v1.0.10，备份 _tmp/release-eecd9fb/backup-v1.0.8/。仅更新 EXE、GM 表、版本及变更说明。17 个包内服务端文件逐一校验通过，原库存档 SHA256 6CBA8DE6B880B955EC85768CDD7E20773639DE764EAEB61090A4B667FA646C83 未变，未替换 Run，未启动正式服。
- 12 月 15 日协作续接。新增 docs/handoff/ZCode与Codex协作续接.md，在 AGENTS.md 和协作看板添加入口。ZCode 按任务隔离、逐次留痕，Codex 验证后合入。_tmp/zcode/codex-rollback-check-6b68cf43/ 对既有看板和新增文档演练 git apply --check --index、应用、比较树、反向检查及撤销，原件 SHA-256 恢复，验收副本干净，链接及 PowerShell 语法通过。当前汉化客户端目录内 df_game_r SHA256 C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68，与历史分析副本 5F47F3C7… 不同，后续逐项复核地址。两份客户端 PVF 一致。文档批次未构建、未部署、未改存档。
- 2026-12-25 此轮 37 条空日期反馈。_tmp/vm-fixes-1215/paired.elf 为用户指定 df_game_r 副本 SHA256 C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68，Script.pvf 取自 Run，866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7。日志均在此目录。#34/57 ServerHost、NativeEquipmentSetSelfTest，0x86957E0 移动不发物品，0x858D2F0 整理后发清单。bag-red --selftest-equipment-set 复现首次 CMD35 重发全部道具，bag-fix 验证选角清单、移动不重发、整理和换装。保留整理增量方式。未改正式存档与部署。按用户要求移除 reviews/incoming/README.md 和 .gitignore 跟踪例外，git check-ignore、git diff --cached --check 通过，未提交。
- #53、56 NativePremiumContract、NativeMailStore、NativeMultiBox、NativeLotteryPot、ServerHost、NativeLotteryPotSelfTest、NativeVendingSelfTest。当前 896 中 690001354 [booster] 单奖为 10000391，1 天；260... 混合或随机不自动打开。mailbox-red 和 896-red 复现漏开与发件人错。term-fix -Tests effect-bonuses,lottery-pot 通过直发、30 天箱、重复领拒绝、两池各 3 天只计 6 天、满堆发件人；后续旧 47176 期限断言仍失败。原 250 文本为武斗大会奖励，按用户要求仅调整 896 发件人。PVF 与日志同上。
- #33、61、60 死亡路径。新版 0x8441050、0x85570F0、0x8557310，PVF 11007 限 7 次，绝望之塔限 3。NativeBloodRun、TutorialRun、NativePartyDungeon、ServerHost、NativeOrdinaryHellMapSelfTest。blood-red -Tests blood-battle 复现 CMD40 被忽略，blood-fix 修正异常日志引用后 blood-life -Tests blood-battle,party-revival 均过。两祭坛死亡通知、重放、扣币及七轮胜利，11006 阵亡超时回城，组队旧路径通过。未操作客户端。
- #60 NativeDespairTower、NativeDespairTowerSelfTest。新版 0x84A043D 首次入场亦校验票并缺票返回 19。tod-red 复现免费进入；tod-fix 次日测试误以为无补给，隔离档发现 4473 仍有 2，核对 chn_server_limititemusageinfo.etc 每日补至 3，修正为严格校验入场前 3 后 2。tod-refill -Tests despair-tower,tower-apc 通过无票拒绝、重发、扣票、死亡计时回城不发奖励、动态层及结算。首领回血与右上角实际画面未确认。
- #29 0x8542960/0x8542AC0 双字节选牌，0x855D410 按实际入包发 14，0x855E120→0x85560F0→0x8548D60 再战状态。NativeTournamentStore、ServerHost、NativeTournamentSelfTest。tour-red 复现全包重发且缺 260。tour-fix -Tests tournament-wire,tournament-bracket 通过两大会获奖、满堆、失败结算后有票 9、无票 2，实际按键待测。
- #66 配套 0x8561170 将大于 1 的键盘选牌类型映射为付费行，牌号仍限 0–3。0x85560F0 及 0x8548D60 发再战原因。DungeonRewardPackets、ServerHost、NativeDespairTowerSelfTest。sao-key-red 拒绝 [2,1]；sao-key-fix -Tests despair-tower 通过键盘解析、重复扣款保护、根据下一层真实资格发 260、超时恢复。仍需游戏画面确认。
- #13、48 新版 0x83B6440、0x83B5FB0→0x8573F20 写道具偏移 +15，inventory.h +13 extend_info 高 16 位，旧逻辑误占 +11 avatar_select。NativeAvatarEmblems、NativeAvatarEmblemSelfTest。emblem-red 复现，emblem-fix -Tests avatar-emblems,avatar-sockets 通过 30、50、封顶、重放、保留低位与重选时装列表。原有存档不猜测受损的历史属性。
- #70 NativeAuctionStore、NativeOptionResetSelfTest。新版 0x828E320 复制 14 字节 RandomOption，复用公会仓库的固定 DnfItemInfo 布局，保留挂单封装位及合法性校验。auction-red -Tests option-reset 对 2200103 返回 145（PVF 有索引且可寄存），auction-fix 同项通过封装假紫、变更词条、附魔、保证金、重放、撤拍和邮件领回实例核对。同上隔离 PVF、日志和运行边界。
- #68 NativeInventoryStore、NativeTownEconomyStore、ServerHost、NativeTownEconomySelfTest。0x859CCE0 城镇 CMD18 类型 1 调用 0x8688E00，按原回购过滤，丢弃价 0、回购价 1000。discard-red -Tests town 复现拒绝，discard-fix -Tests town,inventory 均通过，6 片苎麻叶丢弃 2、金额不变、回购扣款恢复 6，含事务回滚与后续消耗。同上隔离资源，限普通背包。
- #11 NativeDimensionRental、NativePremiumContract、NativeTownStore、ServerHost、NativeRentalSelfTest。0x843FEF0→0x843E430→0x843E3A0 取 +44 段位，非 0x8640500 人物等级；按反馈让网吧租赁按角色等级套用 pcbangrentalservice.etc 1–65 级分档，保留契约 22 加 5、异次元独立。pc-level-red -Tests dimension-rental 复现 65 级领 27164。pc-level-fix 重选已可租，末条旧断言仍指定旧武器 27361，改为精确核对租赁前后整件对象相同，保留 0/20 分档边界。pc-level-instance 同项通过 27169、27366、重选回收、零段再租、备用与过期。网吧其他图标、组队待实测，日期保留空。
- #59 NativeCollectionBox、NativeCollectionBoxSelfTest。0x8513FF0、0x8514DEE、0x85134B0、0x82C9DC0 校验 693 和 674。box-red -Tests collection-box 原包 10088964 确实延长 86400 秒且扣券，隔离附加绝对期限到期前一秒被误拒 21，改复用 IsExpiredDailyItem。box-fix 同项通过实际 PVF 入库和隔离期限、即时通知、重登、取回；原包道具无到期字段，未复现玩家界面问题，不填日期。
- #67 NativeVendingMachines、NativeMultiBox、NativeLotteryPot、ServerHost、NativeVendingSelfTest、NativeLotteryPotSelfTest。0x85CC930 的 CMD215 槽位仅描述入包物品。保留真实行数，满堆寄信成功后向抽奖者单发 NOTI12，标出名称、ID、数量和去向。draw-red -Tests vending 复现无结果，draw-fix -Tests vending 与 draw-fix-multi --selftest-lottery-pot 的满堆/混合/重放专项通过。后续两条旧期限断言失败，实查当前 PVF imseria_cast_7.equ 26526 和 ahat_47176.equ 均无期限，未改测试或添加业务期限。
- #64 ServerHost、NativeAltarEntrySelfTest。ReturnToTown 释放祭坛界面后按存档单发六个 NOTI14（3–8，含空格），不覆盖金币、胜点或整页背包。altar-return-red -Tests altar-clear 复现第 3 格无刷新，altar-return-fix -Tests altar-clear,altar-slots 通过成功、死亡两条回城路径、领信、下关和槽位持久化。画面待实测。
- #12 TutorialRun、ServerHost、NativeOrdinaryHellMapSelfTest。0x8468630/0x8464B10 核对首领 UID 与 NOTI115。gm-confirm-red -Tests normal-hell-maps 复现地图 221 留下 1004。gm-confirm-fix 同项通过地图 3、6 各清房模式、真实 UID、仅最后一次耗尽、重放与物件跳过，普通击杀链通过。普通 GM 按所有 NOTI38→确认→通关顺序，保留教程及特殊塔路径。未进行游戏画面测试。
- #43、55 NativeReseal、ServerHost、NativeEquipmentUpgradeWireSelfTest。0x859A170、0x859A0A0、0x80CC390、0x80D25D0 按材料区分 CMD81 模式 1 封装/2 品级，后者只更新 add_info；一次性蜜蜡也增加次数并封顶 7。grade-case -Tests town-wire 复现 15 拒绝码 17。grade-red/grade-fix 为局部命名冲突，grade-fix2 复现错误限制封装词条，恢复并强化回执断言。grade-modes -Tests town-wire,option-reset 通过 15/897/690000114、两种活动蜡、七次封装、回滚、重放、词条不变与拍卖。2675022 当前 PVF 缺失，690000113/114 有 disable，客户端是否允许操作待实测。
- 跨模块 batch-wire --selftest-wire 通过 12 职业首关、单人结算、回城、GM 教程、普通复活及背包协议。#58 配套 0x861BFC0、0x8691150 及 ZombiMode.twn。NativeTownCatalog、NativeTownStore、ServerHost、NativeChannelReadinessSelfTest。zombi-red 复现选角仍普通城镇，zombi-location 通过选角；zombi-selector-red 复现选图沿用旧村，zombi-selector -Tests zombie-channel 通过 186、入口 594/234、跨区、移动、选图返回、离线后普通位置不变。未实现 3101 多人比赛。fair-skill-reset 旧夹具在 environment>=0 失败，待核对固定目录。
- #73 NativeComboSkillSelfTest 的旧夹具只能定位 type9/10 引用名，本次 PVF 是 type7 直接名，改为复用 ChannelCatalog.ReadRow，仍修改隔离 11 线环境为 15 并严格校验。fair-town -Tests fair-skill-reset 验证公平场城镇 10、独立技能树、段位与 52 普通场，当前目录 52=13 自由场，53–56=8，未自行指定新增频道。
- #62 NativePartyTravel、NativeRecruitmentSelfTest。配套 0x8465DC0 以 CParty 管理传送，本地无招募时 CurrentParty 为空。aura-red -Tests party-teleport 双人正常，单人 42700 返回 19。aura-solo 同项通过无招募单人直接按既有装备、区域、角色状态及冷却校验移动，NOTI378、重放 22、双人拒绝及同意后到达均通过。
- #65 LocalStore、NativePremiumContract、LobbyPackets、WorldPackets、ServerHost、NativePrivateStore、NativePrivateStoreGoods、NativePrivateStoreSelfTest。配套 0x85BCE30 / 0x864B590，购买 31100 后许可类型 8 与 0xffff 匹配，普通人偶仍校验并消耗。permit-red -Tests private-store 返回 63，permit-fix 同项通过原人偶交易、契约重选、开摊、货架第 7 格、撤摊及到期拒绝。premium-contract 后续 30050 大师礼包断言失败。驴子图标待实测。
- #42 NativeCeraStore、NativeVendingSelfTest。cerashop_transactions_runtime.cpp 组 2/7/9 赠送走 _processItemGift。gift-red -Tests effect-bonuses 复现 30045 收件人通过但错误 17，gift-fix 同项通过实际扣费、单封、收件人领取生效及重放拒绝。仍遵守禁赠/过期/堆叠限制，未覆盖玩家未指明的其他商品。另确认 30050 在该 PVF 指向 2660012 contract_monarch30.stk，已在此前 12 月 13 日记录过大师礼包旧测试失败。
- #71 NativeQuestCatalog、NativeInventoryStore、NativeAchievement、ServerHost、NativeAchievementSelfTest。现用 PVF 6532 [use item] 1 3037 1 / [check count] 10000，称号 26648。title-cube-isolated -Tests achievement 复现扣二不计，title-cube-count 同项新增专项通过，隔离改目标为 3，扣料、进度、奖励同事务，丢弃不计、CMD18 重放和 CMD414 回报不重复、单次 359。旧 6701 测试仍因 titlebook.etc 不含活动称号 26711 而失败，未改旧断言。
- #28 NativeDungeonSceneLoader、NativeSoloDungeon、NativeDungeonCatalog、NativeQuestCatalog、NativeDungeonEconomyRules、NativeSoloClearPlan、NativeOrdinaryHellMapSelfTest。ancient-red 复现 5611 [zone defence]，依据 0x8195194、map_runtime.cpp 消费区域和巡逻点；ridge-ai 通过 40、50，33 被古代标记拒绝；ancient-entry 修正路径 API 后 ancient-table 通过 33、1500/1501/1502/1504/1506，门票首载前后断言。risk-red 又复现 81 级且完成 4540 后角色选择失败，PVF 唯一超范围 90001 无法写入 NOTI21 的 U16 和 30000 完成位，明确记录并不提供此任务。risk-quest 过选角后魂图拒绝；0x818ABEF、0x854F2E4、cparty_clear_reward_runtime.cpp 的魂图免等级惩罚及仅翻牌装备限制到角色等级上限。risk-entry -Tests normal-hell-maps 通过 200–205 首载、4830 扣票与击杀经验，14 个新入口通过。特殊地图和完整通关待核，未部署。
- #28 续。defence-red → defence-gate，0x8189947 具名怪位置与 checkClearedNamedMonsterMap，根特防御战走 17036 死路折返，首领房仅排除已访问对应的 59015。cartel-red → cartel-layer，按 checkLayeredMap 将同格 CMD45 层切换下发 NOTI29 completed=1；1507、206、3902 依序两层、3901 普通首房。hamelin-red 意外复现 63501 掉落未接入已有宠物装备分支，NativeItemFactory、NativeTutorialMonsterDropGenerator、NativeObjectDropSelfTest 接入。0x8189B2C 和 SetGridPath、choose_random_bossmap_from_dummymaps 对照 51 两次假首领及回访真首领。hamelin-setup 复现未支持 51，hamelin-junction 揭示世界树 TowerOfDeath.tbl 有三种修正类型，hamelin-revision -Tests normal-hell-maps,object-drops 全过。NativeDungeonCatalog、NativeDungeonSceneLoader、NativeSoloDungeon、NativeTutorial、TutorialRun、ServerHost、NativePartyDungeon、WorldPackets、NativeOrdinaryHellMapSelfTest。累计 20 个新入口通过，层切换无重复疲劳。抉择之沼、领主塔继续核对。
- #73 用户要求观察 VM 数据库。只读离线查看 VMDK，_tmp/vm-fixes-1215/channel-ref 的 d_channel.ch_server_data 聚簇叶页 7–10 与 is_use 索引页 6 共 475 行，3 组 52/13、53–56/8；98/99 两组各 121–122/14、131–152/15、161–163/16，is_use 均 1。ibdata1 页 1486 ch_gc_info 的 siroco 上界 4000，first 上界 100000。taiwan_cain.game_channel 页 3–5 留有 3011、3012、3052、3056、3186 注册记录，均为组 3，不能据此判断在线。/root/run 仅启动 siroco11 和 zombie1，siroco56 被注释。df_bridge_r/src/mysql_repository.cpp 过滤 is_use，bridge_core.cpp 以实时注册组装列表。0x834F050 CMD195 仅追加学校，0x8691150 判断 14–16。未写镜像、未启 VM、未将 52 改为公平场或虚构监听。
- #28 根特 defence-red→defence-gate、cartel-layer 和 hamelin-revision 后续。tower-current 在等待城镇角色前检查 320，NativeDailyScheduleSelfTest 改先发首个位置后按原断言验证，tower-town -Tests daily-schedule 通过含 3505 八层和结算。抉择之沼 swamp-red 确认现用 WDM 无按钮，用户要求允许玩家自行恢复 PVF。swamp-wdm、swamp-event 复现模式和仅用于门美术的 12010/12011 无原型；配套 0x8468AB0 校验 WDM，cparty_after_dungeon_start_runtime、cuser_event_dungeon_clear_reward_runtime、choose_random_bossmap_from_dummymaps。NativeDailySchedules、NativeDungeonCatalog、NativeDungeonClearStore、NativeDungeonSceneLoader、NativeSoloDungeon、NativeTutorial、NativePartyDungeon、NativeSoloClearPlan、ServerHost、TutorialRun、NativeOrdinaryHellMapSelfTest。swamp-gate -Tests normal-hell-maps 通过，在隔离的 GranFlorisHillside.wdm 增加 3500–3502 后选门、首次入场消耗 690001146、重复评分只得一把 690001148、过期拒绝。门美术告警保留，未改 Run。
- #69 NativeSoloDungeon、NativeTutorial、TutorialProgress、WorldPackets、ServerHost、TutorialRun、NativeOrdinaryHellMapSelfTest。指定 VM 0x8468AB0 把 CMD16 flag 1 写入 party+3288，0x854D6D0 练习通关发 254，原生 checkFreeRevivalCondition、UseEquip、DeleteItem。practice-red 复现拒绝，practice-mode 修复声明顺序，practice-run 发现洛兰右上无南门，按地图现有连通路线行走，practice-lorien 等待首领清场时序，practice-life -Tests normal-hell-maps 通过单人练习选图、换房、免费复活、不掉落、不结算、不减疲劳/耐久、回城与正常模式对照。保留 PVF 禁练标签。未测组队练习。
- #63 NativeFatigueRules、NativePvfResources、WorldState、NativeDailyItems、NativeTownStore、NativeExperience、TutorialProgress、LobbyPackets、WorldPackets、NativeAccelerationSelfTest。0x8297EE0、0x80DC350、0x865ADA0、0x865AD20、0x865AF60、0x865B090，serverparameter.etc。battery-red 复现 30 级前日使用 6 后跨日 0 而非 61，battery-fix -Tests acceleration,daily-schedule 和 battery-burn -Tests acceleration,death-tower,wire 通过登录/在线日切、同日防重、房间扣减、经验同类不叠加、CMD4 与 NOTI36、活动 15 从 121 回补到 77 及关闭，556 状态切换。当前配置 10–69 级转成长增益、70 级不充，按参考实现，未改活动默认值。#41 同批原包双塔 +1、开关 1000% +10、关闭 +1 与 600 号隔离 +17、重放均通过，未复现玩家现象。
- #72 NativeChampionBreak、NativePvfResources、NativeTutorial、NativeSoloDungeon、TutorialRun、ServerHost、NativePartyDungeon、WorldPackets、NativeSoloClearPlan、NativeDungeonClearStore、NativeDungeonCardRound、DungeonRewardPackets/Notifications、WorldState、TutorialProgress、NativeDungeonEconomyRules、NativeTutorialMonsterDropGenerator、NativeDungeonClearStoreSelfTest、NativeOrdinaryHellMapSelfTest。0x8428030 只数 kind 1/2，champion_break_runtime.cpp 和 championbreaksystem.etc/variousbufflist.etc。champion-red 复现山脊关闭，champion-enable 验证入口；champion-cards -Tests inventory 通过双排、免下排费用、手动/超时、-1 增益标记、重复结算；champion-next -Tests normal-hell-maps,party-dungeon 通过下一场 484、一次消耗及组队通关。练习测试改用 CMD72 并强制检查立即返回，原 CMD132 被忽略后要等 60 秒。增益按结算准备时为各角色预抽，入库与领取同事务，武器临时强化由原版 484 客户端应用，画面未验。
- #10 NativeGuildInvitations、ServerHost、NativeGuildCommunitySelfTest。0x80DEF40 只给申请人回复 345，本地增加提交成功后给同公会有审核权限的在线管理者发送 12。officer-red 复现会长无通知，officer-fix -Tests guild-applications,guild-growth,guild-info 全过，重复申请不二次通知，资金、经验、权限、重试及技能可见性通过。尚未核实博肯的交互按钮。
- #21 0x83AE5C0 的韩文原句为更换秘密商人。NativeSecretShop、NativePartyDungeon、ServerHost、NativeSecretShopSelfTest。merchant-notice-red -Tests secret-shop 复现没有消息，merchant-notice 同项通过。按指定 VM 补发商人切换说明，支持 1000、1002、1003、1004，保留 276/277 与购买限制；战斗中原地生成实体无原生入口。
- #41 NativeDeathTowerStore、ServerHost、NativeDeathTowerWireSelfTest。tower-notice-red -Tests death-tower 复现胜点无文字提示。tower-notice -Tests death-tower,tower-settlement 通过，按事务返回的真实增量与余额发送 NOTI12，保留 NOTI14 第 2 格。原包 1、活动 1000% 加 10、测试变体 17、重放、离塔保留及结算通过。原反馈的未入账未能复现，留空日期。
- #10 再核当前 EXE 解包分析库 CD5D4B9D… 的 0x5AF57C→0x5ADB10→0x5ADDF7/0xB5ECF0，NOTI70 需要已创建的本地人物及其公会键。guild-actor-red 和 officer-login-red 复现发包过早和离线申请未提醒。NativeGuildApplications、ServerHost、NativeGuildCommunitySelfTest；guild-actor -Tests guild-info,guild-applications,guild-growth,guild-community 全过，改到 NOTI24/124 后并给有审核权限角色登录提醒。当前 Run/VM 同 EXE 0E58B9E6…；两个博肯 npc/birken.npc 有 guild 和 200/201，birken2.npc 只有商店。实机按钮待测。
- #73 续验 pvp-final -Tests manual-pvp,quick-pvp,fair-skill-reset,wire 均通过。#28 现用 PVF 仅 3500、3501、3502 带 [event dungeon]，日程均为 2011-01-01 至 2030-01-01，ALL 全天。上述 swamp-gate 隔离测试只需改 WDM，保留有效期和票检。
- #11 继续。pc-reconnect-red -Tests dimension-rental 复现重新登录后选角列表 0/0，pc-reconnect 发现 CMD8 选角前尚无 SelectionId。NativeRentalSelfTest、LobbyPackets、ServerHost、NativePowerWar 正在验证 pc-selection -Tests dimension-rental,effect-bonuses,wire。
- #11 pc-selection -Tests dimension-rental,effect-bonuses,wire 全过。配套 0x86162C1 写 type 12 与网吧编号，沿用 Minimum 的本地编号 1。断开重连 CMD8 模式2、CMD4、直接 CMD491、网吧装备归还与异次元保留均通过，未进副本。腾讯说明回读，特权 1、4 和组队仍留空日期。
- #73 pvp-village-red -Tests zombie-channel 复现 52 线发 1/1 普通村庄。VM 0x861BFC0、0x8690FC0、cuser_character_info_runtime.cpp 220、242、5990、6082，普通决斗读 pvp_village_ 2。NativeTownCatalog、NativeChannelReadinessSelfTest 复用频道位置投影，正在验证 pvp-village -Tests zombie-channel,manual-pvp,quick-pvp,fair-skill-reset。
- #73 pvp-village -Tests zombie-channel,manual-pvp,quick-pvp,fair-skill-reset 全过，52–56 返回赫顿玛尔入口并在本频道移动，不污染普通城镇存档，186、手动和快速对战、隔离公平技能正常。尚未提供 98/99 组独立公平场，未做客户端画面验收。
- #10 guild-roster-red -Tests guild-applications 复现会长选角公会 ID 1 被写为 0。0x86162C1 +3590，cuser.h guild_id_ +0xe06 及 cuser_basic_info_runtime.cpp:1238。LocalStore、LobbyPackets、NativeGuildApplications、NativeGuildInvitations、ServerHost、NativeGuildCommunitySelfTest 合并查询实际公会，申请同事务取审核者，提交后不再持世界锁逐人查库。guild-roster 已过申请、资料、成长，社区及网吧回归进行中。
- #54 复核当前 stackable/mileage.stk 仅 [waste] 0，无效果或面额。配套 0x8647640 AddMileage 直接调用 0x85D9690 和 0x85D9F40 分别按商品消费、奖励百分比入账，未见该物品使用入口。未改钱包。
- #10 guild-roster -Tests guild-applications,guild-info,guild-growth,guild-community,dimension-rental 全部通过，含选角公会 ID、申请审批提醒、经验和资金、技能列表，客户端按钮仍未验。
- #69 配套 0x8559AA0 练习不启动全灭倒计时。NativeOrdinaryHellMapSelfTest 增加练习死亡保持、禁止换房、重复死亡拒绝与复活恢复的断言；practice-timeout-red 复现仍安排失败计时，TutorialRun 分离失败计时和死亡状态。正在验证 practice-timeout -Tests normal-hell-maps,despair-tower,altar-entry。
- #69 practice-timeout -Tests normal-hell-maps,despair-tower 通过，含三档抉择之沼、练习复活与正常绝望之塔超时。追加 altar-entry 原断言失败 Altar admission 1：NativeAltarEntrySelfTest.Clock 为 2026-11-28 12:59，旧断言预期未开放，当前 etc/chn_servercheckschedule.etc 4/10 为 ALL 00:00:00 至 23:59:59，CMD641 进入等级判断。未改旧测试或日程，现有 tower-town-daily-schedule、altar-return-fix-altar-clear 已通过日程变更和通关。另查 #60 调用 0x84A7460 属于 instantreinforceinfo.etc 的复活强化，限定 18212、18213、18217、18219、18102、18101，并非绝望之塔首领回血指令。
- #72 NativeDungeonClearStoreSelfTest 新增满背包手动与超时对照。champion-capacity-red 编译发现局部变量重名，改名后 champion-full-red -Tests inventory 复现仅超时仍预告无法入包的装备。NativeDungeonCardRound、NativeDungeonClearStore 抽取 PreviewPaid，仅新自动分配席位在事务内按当前容量预览，手动选过的席位维持原选择。正在验证 champion-capacity -Tests inventory,party-dungeon。
- #72 champion-capacity -Tests inventory,party-dungeon 都通过。满包两种选牌路径都不展示放不下的下排装备，金币及下局增益保留，领奖、存档重放、组队通过。
- #28/#72 增加 NativeOrdinaryHellMapSelfTest.VerifyEventReload，从原包运行中换入截断的 [name]，再换入恢复 WDM 的隔离包。event-reload-red -Tests normal-hell-maps 复现 NativeChampionBreak 数组越界。按 PVF 边界检查编号、文本、参数闭合与重复效果，正在验证 event-reload。
- #28/#72 event-reload -Tests normal-hell-maps 全过，日志 _tmp/vm-fixes-1215/event-reload-{build,normal-hell-maps}.log。隔离 PVF 损坏候选按 InvalidDataException 拒绝，换入带入口的地图后仅发布一代，旧租约地图不变。三档首图 25012、25025、25038，选门、门票、钥匙防重及练习回城通过。复核日常 Run/Script.pvf 与隔离包 SHA256 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7，指定 df_game_r C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68。各标签使用 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-专项 _tmp/vm-fixes-1215/Script.pvf，最后构建 0 警告 0 错误。
- 本批检查点。腾讯表回读 73 条，37 条空日期中本轮回填 24 条。仍空 #8、10、11、18、19、21、28、41、54、59、60、61、73。原版客户端本地 HP、BP、怪物控制、商人实体无可核实的服务端实现，另需实测公会按钮、网吧特权、领主塔、胜点、收集箱、死亡与塔首领表现及公平场入口。旧断言未过 vending、lottery-pot、premium-contract、achievement、altar-entry。DSH 交付入口三文件独立暂存，其他源码未暂存，含新增 Data/NativeChampionBreak.cs。两份 IDA 库已释放，_tmp/.running 不存在，未提交推送、部署、操作游戏或正式数据。
- #61 续修，HEAD eecd9fb，沿用 _tmp/vm-fixes-1215/Script.pvf（与 Run SHA256 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7 一致）和 paired.elf。0x8677330→0x8559AA0→0x855E8A0、cparty_dungeon_fail_runtime.cpp、packet_dispatcher_use_coin.cpp；120/121 [coin limit] 3。tourney-life-red -Tests tournament-wire 复现死亡即入库结算。NativeTournamentSelfTest、NativeTournamentRun、ServerHost 接入 CMD40/41 与 10 秒失败定时，正在验证 tourney-life -Tests tournament-wire,tournament-bracket。
- #61 tourney-life 两次定位手动时钟等待：最终一次 CMD439 前已收到 NOTI388，不能再等第二条。tourney-expire -Tests tournament-wire,tournament-bracket 通过。原包黄龙、隔离变体黄龙和青龙，9999 毫秒可复活、原倒计时取消、同帧重发不扣、三次后返回 22、全灭 10000 毫秒只结算一次、结算后拒绝 19、剩余门票再战。三个大会对阵表和胜利奖励通过，黑龙未跑完整网络场次。
- #11/#28 配套 0x8558FC0、0x863A910 及 cparty_dungeon_fail_runtime.cpp，活动、异次元、远古地下城和 type 12 不应因放弃而虚弱。NativeOrdinaryHellMapSelfTest、NativeDungeonCatalog、ServerHost。weakness-red 复现 200 虚弱，weakness-pc-red 复现 50 带网吧也虚弱；普通 51 正常惩罚。正在跑 weakness -Tests normal-hell-maps,dimension-rental,wire。
- #11/#28 weakness -Tests normal-hell-maps,dimension-rental,wire 全过。50 持网吧、200 魂图、1500 远古退出后体力 100 且无虚弱通知，普通 51 仍为 10。套用相同退场入口的抉择之沼与异次元按 DGN 标志豁免。未改变练习、等级、轻量服或 GM 判定。
- #61 异次元活动。0x8441050、0x8557000、0x8557280、0x8529FF0，pcbang_dimension_script.cpp。dimension-life-red -Tests normal-hell-maps 复现哥布林王国中等难度第 9 次复活开启 94 后仍拒绝。NativeDungeonCatalog、NativeDimensionRental 共用 [coin info] 读取，TutorialRun、NativePartyDungeon、ServerHost 取本局 PVF 和当前活动，普通难度免费优先，活动开启时取消次数限制，费用按活动难度。NativeOrdinaryHellMapSelfTest、NativeRentalSelfTest 检查原包启停和隔离改中等免费。正在验证 dimension-life -Tests dimension-rental,normal-hell-maps,party-revival,tournament-wire,blood-battle,despair-tower。
- #61 dimension-life 六项均通过。原包 62 中等付费八次，第九次拒绝，活动中同一死者可付费复活，结束后恢复限制，退场无虚弱。隔离把活动中等免费标记改为 0，验证中等免费、困难付费、远古不受影响，组队代付、两祭坛、大会与绝望塔回归通过。
- #61 城镇入侵。VM 0x8677330→0x8559AA0、0x855E8A0 读取村庄怪物标识，3 秒计时；0x8555A20→0x847D660 NOTI389 两个 30。NativeWarRoomSelfTest 的旧频道定位只读引用名，修为 ChannelCatalog.ReadRow 定位同一个 11 线同一权重，仍断言原值、人数和成功流程。village-life-red、village-row 局部变量同名已修，village-death-red 缺少测试频道，village-ready 复现死亡通知缺失。NativeTutorial、TutorialRun、ServerHost 接入入侵战死亡、扣币、超时释放和幽灵倒计时通知。village-life -Tests war-rooms 进行中。
- #61 village-life -Tests war-rooms 入侵战通过，0 币 17、2999 毫秒正常复活并扣 1、全灭 3 秒无虚弱回城、389(30,30)、重入成功及原入侵胜败重置通过。尚未扩展幽灵外观与持久化。原专项后半段等南部溪谷 29 超时，隔离存档在区域 2/7，势力点 10，无 2680738。当前 DGN 比 12 月 6 日基线增加门票与日程等，另作正常入口回归。
- #28 同类活动南部溪谷。dale-red -Tests normal-hell-maps 复现 DGN 配置被拒。当前 worldmap/GranFlorisHillside.wdm 已列 100，Grimseeker.dgn 新增 [schedule] 与 [clear reward item]，缺少 [event dungeon]，按 cparty_after_dungeon_start_runtime.cpp 和 cparty_clear_reward_runtime.cpp:564 仅前者日程及实际门票生效，不能仅凭奖励段额外发物品。NativeDungeonCatalog、NativeSoloDungeon、NativeDailySchedules、NativeOrdinaryHellMapSelfTest。正在验证 dale-window -Tests normal-hell-maps,daily-schedule。
- #28 dale-window -Tests normal-hell-maps,daily-schedule 通过。10 势力点无票拒绝 17，有票进入 12000，加载前保留、首次加载扣票、日程关闭拒绝。原 war-rooms 的无票南部溪谷成功断言未改，当前 PVF 不满足该前提。
- #60 100 层 DGN 全部 [coin limit] 3、[required item] 4473。tod-life-red 局部变量重名修正，tod-notice-red -Tests despair-tower 复现死亡无倒计时文字。NativeDespairTowerSelfTest、NativeRentalSelfTest、TutorialRun、NativePartyDungeon、ServerHost 统一限额为剩余次数，空值表示无限制；普通绝望之塔阵亡后增加个人 NOTI12，按实际可用次数与到期时间显示。右上角专用显示和首领回血仍缺依据。正在跑 tod-revival -Tests despair-tower,dimension-rental,party-revival,blood-battle,tournament-wire,normal-hell-maps,wire。
- 本轮复核。tod-revival -Tests despair-tower,dimension-rental,party-revival,blood-battle,tournament-wire,normal-hell-maps,wire 全通过，绝望之塔第 2 层三次复活与重复请求、次数耗尽、超时回城、楼层和奖励不变，SAO、活动切换、普通及组队流程通过。日志 _tmp/vm-fixes-1215/tod-revival-*.log，锁脚本 _tmp/channel-delay-check/lock.ps1，dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 零警告零错误，逐项 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-专项 _tmp/vm-fixes-1215/Script.pvf。无新依赖。腾讯表 11/28/60/61 仅更新 F 并回读，G 仍空，13 项待验。war-rooms 原南部溪谷无票断言与当前 PVF 冲突，上一批 5 个旧断言未重跑；尚有原包任务 90001 越界、SAO 062 APC 1682 缺失告警。正式 PVF 和 df_game_r 与隔离版 SHA256 对齐，IDA 已释放，未操作正式数据、游戏、提交或部署。
- 腾讯 #2 H4 独立反馈（保留原镶嵌孔结论及 G4）。HEAD eecd9fb，日常 DNF.exe 0E58B9E6…、隔离 Script.pvf 与 Run 一致 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7，paired.elf 与指定 df_game_r 一致 C9AAF13C…。配套参考 packet_dispatcher_debug_command.cpp:402、cuser_runtime_state_accessors.cpp:2385，EXE 解包分析库 0x59F3E0 全包关闭标记，0x5A00F0→0x9A7700→0x99E790→0x8F3ED0 新格触发时装页标记，0x58EBB0→0x11C45E0 的 NOTI465 按数量显示奖励。单件本已有 NOTI14，avatar-notice-red -Tests equipment-set 证实缺独立获得列表；套装此前全量 NOTI13。NativeGameMasterStore、ServerHost、NativeEquipmentSetSelfTest 只向 GM 发新增时装槽和一次获得列表，正在验证 avatar-notice -Tests equipment-set,avatar-sockets,avatar,wire。
- #2 备注 avatar-notice -Tests equipment-set,avatar-sockets,avatar,wire 全过。限时与永久同编号各新增一个格，八件套新增八个格，NOTI465 每次仅一份，错误物品和重发无新增；原套装容量拒绝、孔位、装备、换角回归通过。仅腾讯 F4 增补备注进度，原日期与玩家备注不变。尚无画面验收，单件在修前已有启动标记的单格更新，不能认定单件按钮已实测修复。
- #59 复核客户端 0x421050→CMD693（箱号/0/槽/道具），0x422670 回执、0x424BA0 NOTI674 秒数和永久标记、0x426AB0 除以 86400 和 3600，collect_box_dispatcher.cpp、db_collect_box.cpp。当前原包 10088964 配置 1 天，基础 1986738528，最大 2036081499，UI 文本仍写 2014 年；未发现依据改变报文格式。保留当前 PVF 入账逻辑与未实测标记。
- #41 确认显示被经验包覆盖。旧验证只看单格和入库。cuser_send_noti_packet_runtime.cpp:53 的 values[22] 即 gainWinPoint 的余额，客户端 0x5990C0、0x59923D→0x9A6160 读取偏移 21 的整数并覆盖主包第 2 格，正差才显示增量。NativeDeathTowerWireSelfTest 新断言、WorldPackets.Experience、ServerHost。tower-exp-wp-red 局部变量重名已修，wp-packet-red -Tests death-tower 复现期望 17 收 0，顺序为 14→37。改为先发 37 当前余额再更新格子。正在验证 wp-balance -Tests death-tower,tower-settlement,wire,party-dungeon,inventory。
- #41 wp-balance -Tests death-tower,tower-settlement,wire,party-dungeon,inventory 全部通过。双塔当前 PVF 1、活动 1000% 10、关闭 1，隔离 APC 600 改 17，NOTI37 余额 17 后 NOTI14，后续经验和回城 NOTI13 第 2 格与库相同。腾讯 F43/G43 回读，未实机。
- #10 客户端 0xA78EBD 本地人物职级初始化 5，0xA4A030 从 +0x5628 读取，0x11E1660 在 1/2 时才发 CMD73，0x12196F0/0x12199C0 决定公会技能窗口入口，0x12A59E0 的职级判断相同。0x5A7700 的 NOTI127 是 0xA4A020 唯一调用者，NOTI70 的会长标记不写该字段；参考 inter_guild_member_return_dispatchers.cpp:250、guild_member_packet_runtime.cpp:49。guild-rank-red -Tests guild-info 实际缺 127。NativeGuildRoster、ServerHost、NativeGuildSelfTest、NativeGuildCommunitySelfTest 改同一次查询下发职级和资料，建会、入会、登录及刷新更新，离会清除。正在跑 guild-grade-sync -Tests guild-info,guild,guild-departure,guild-roles,guild-growth,guild-applications,guild-messages。
- #10 guild-grade-sync 七项全过。会长和新会员分别收到 127(1/0) 再收 70，确认建会、邀请加入、职务交接、退会清除、申请提醒、技能学习与资金经验校验。腾讯 F12/G12 已读回。角色职级和普通成员不可升级均已验证，博肯菜单画面由用户验收。
- #11 旧反馈原图 _tmp/player-feedback-20261209/bug-11-9.png 确认条目 1/4/6 分别为每日祝福卷、GCA 代币交换券掉落、结算经验。当前 PVF pcbangbenefitlist.ui 是另一版清单，不能混用。0x876C30 CMD697 发送 8495/8496，0x8762E0 NOTI654 剩余 byte，0x877840 回执；配套 0x84B9A20、0x8227C80、0x8469970；db_pcroom_daily_reward.cpp 按账号/疲劳日 4 次。pc-daily-red -Tests dimension-rental 复现无响应，pc-daily 局部变量重名，pc-scroll 测试数据库与会话时钟不同步，改共享同一时钟。NativeDimensionRental、NativeRentalSelfTest、ServerHost 复用 event_ingame_history 负命令号记录日和次数，不改 schema。pc-scroll-use 验证领取和实际使用。
- #11 pc-scroll-use 复现城镇使用拒绝 19，配套 0x82AC730 本就限制城镇。pc-battle-red 在图内仍拒绝 19。NativeInventoryStore 依据当前客户端 0x91BF20→0xBC6600，8495/8496 的战斗效果由 EXE 特判，PVF 无 [stat change] 但 [stat change duration] 为 1800000。pc-scroll-battle -Tests dimension-rental 通过两种选择、叠加拒绝、图内使用、重登 174(8495,1800)、跨日。pc-quota 增加事务故障回滚与过期清零，dimension-rental 通过；sealed-drop 前半验证 7455/8461 通过，后半旧测试的 1 级教程怪要求掉 15 级假紫，既有记录 2936 已定位。只读 VM d_taiwan/dnf_event_log.ibd 第 3/4/5 索引页均零行，按 battle_field_die_mob_runtime.cpp，仅活动 22 开放交换券独立池，不默开全服活动。NativeNetworkDungeonReturnSelfTest 增加 GM 账号当场次数刷新。pc-realm-red -Tests dimension-rental 继续核对服务组临时开启。
- #11 pc-realm-red 复现 //pcroom on 只更新人物标志，已在线角色次数为零；NativePowerWar、ServerHost 用会话队列单独发 654，避免持世界锁查询数据库。pc-verified -Tests dimension-rental,effect-bonuses,party-dungeon,wire,inventory 全过，含失败回滚、共享四次、过期清零、GM 即时激活、双人同网吧奖励率变体。pc-verified-sealed-15.log 用 _tmp/player-feedback-20261209/monster15.pvf（A6FBE9F9ABDF5B2ED88CFD4A4E44CDA22501C3DD7F2B455FCB2E6324C16D7BFA，旧隔离变体）跑完整 --selftest-sealed-drop 通过。当前 stackable/Stackable.kor.str name_7455 对应 GCA 网咖贩卖机代币交换券，原包 [pc room party exp bonus rate] 为 0，账号 type 12 的 [exp] 为 5，不能套旧截图的百分比。
- 本轮检查点。腾讯表读回 #2 F4 增补、#10 与 #41 写入情况和日期、#11 补领取与交换券活动说明保留空日期，余 11 条空日期 #8、11、18、19、21、28、54、59、60、61、73。各批使用 _tmp/channel-delay-check/lock.ps1 串行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-专项 _tmp/vm-fixes-1215/Script.pvf，日志 _tmp/vm-fixes-1215/标签-专项.log，最终构建 0 警告 0 错误。两份 IDA 库已释放，未运行游戏、修改正式库或客户端、部署、提交、推送。
- #61 续核战场。HEAD eecd9fb，Run/Script.pvf 与隔离包 _tmp/vm-fixes-1215/Script.pvf SHA256 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7，指定 df_game_r 与 paired.elf C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68。客户端 0xA4D3C0 CMD92、0x583FE0 NOTI95，配套 0x84A29D0、0x84A4520、0x84A5680、0x84A5550，war_room_die_character_runtime、war_room_use_coin_runtime、war_room_timer_state_completion_runtime。war-death-red -Tests war-battle 三人开局未收到死亡通知。NativeWarField、NativeWarRoomSchedule、NativeWarRooms、ServerHost、NativeWarRoomSelfTest 接入战场死亡/复活、按付款者计次、全灭十秒及重入限制。war-life -Tests war-battle,war-finish,war-points,war-seats 进行中。默认固定表权重为零，测试用已有隔离频道夹具。
- #61 war-life 首次读到开场前一笔 CMD439 回执，先消费该帧再逐笔核验。war-life-sync 四项通过。war-coins -Tests war-battle,war-finish,war-seats,war-points,party-revival 均通过，含无币/无效目标、三次代付和重放、写入失败回滚、换波自动复活、9999/10000 毫秒全灭、禁入及按 etc/wararea.etc 300000 毫秒解除、七波实际击杀结算。腾讯第 61 项补充范围，未确认原图故保留空日期。
- #28 客户端 0x13ACCA6 / 0x5DA900 发送选图难度字节。配套 0x8468AB0 领主塔分支将编号和模式传入 0x8434DD0→0x8434A80，不传普通难度；0x8434710 校验日程、等级、票。原自检只发 3505 固定难度 3，NativeDailyScheduleSelfTest 补发合法默认难度 0，tower-default-red -Tests daily-schedule 实际未入场。ServerHost 保留非法模式/越界拒绝，使用本局 DGN 指定难度；正在验证 tower-default -Tests daily-schedule,death-tower,tower-settlement。
- #28 tower-default -Tests daily-schedule,death-tower,tower-settlement 均通过，新增默认难度 0 实际进入首图、扣票和回城；原难度 3 仍通过完整八层和结算。此差异原来触发 19，不能将它直接等同于 21 未开放提示，腾讯仅更新 F。
- #60 复核：配套 cparty_giveup_state_leaves.cpp 和 cparty_state_machine_batch028.cpp 阵亡发 NOTI32，失败是服务器定时器。当前 EXE 0x585D80 按 0xB57BB0 座位 UID 处理，0xB575E0(1) 全灭且无结算窗口时 0x700920(2)，0x5869C9 在本地按副本 +936/+948、敌方 100 和本地控制权等条件回满 HP。无依据额外造怪或改 HP 包。NativeDespairTowerSelfTest 增补与选角 NOTI2 的独立核对，tod-uid -Tests despair-tower 进行中。
- #60 tod-uid 首次试验取到了同服在场其他人的第一份 NOTI2，ServerHost 选角先发 existingUsers。按角色名定位本人并交叉比对 CMD4、NOTI2 城镇及选图信息。tod-uid-own -Tests despair-tower 通过，含 SAO 阵亡和普通塔四次阵亡、三次付费复活，目标 UID 均正确。未确认客户端实际座位表、回血和 UI。
- #61 VM 0x84A5600 仅计时到期置 +16，0x84A29D0 以该标志决定立即复活和一次 342；0x84A4DF0 进入 4 时复活，5 时等 0x84A54B0 计时结束再复活。NativeWarRoomSelfTest 补普通清场后再死、结算死亡、超时两次死亡。war-phase-red -Tests war-finish 进行中。
- #61 war-phase-red 编译遇外层同名 mark，修正后 war-phases-red -Tests war-finish,war-points 复现正常清场后新阵亡收两条状态、超时后无扣分通知。NativeWarRooms 区分超时与主动清怪，保留换波复活，正常结算时改为 24 秒到期统一复活，使用本局 WP 惩罚配置。war-phases -Tests war-finish,war-points,war-battle,war-seats 验证中。
- #61 war-phases 四项通过。第一波清场当刻复活，间歇再阵亡无币拒绝 17，末波结算阵亡到 24 秒复活；超时换波连续死亡两次立即复活，惩罚通知一次。保留实际七波排名、经验、代付与全灭禁入断言。默认频道权重未动。
- #73 配套 df_game_r 0x84941B0 对 14、16 的胜点位写零，16 追加两个零 short；客户端 0x593EE0→0x93F330 对 14、15、16 都读两 short，避免预选场读取错位按客户端对齐。15 另取训练印章。NativeMatchingQueue.PublishResults 向 NativePvpRoomPackets.End 传已有本场规则，NativeManualPvpSelfTest 对照非零余额和尾字段。fair-result-red -Tests manual-pvp 进行中。
- #73 fair-result-red 复现类型 16 结算错误返回普通胜点 789 和 76 字节（期望 0、80）。修正 14/16 胜点字段和印章位，未改变玩家钱包和 52–56 线。fair-result -Tests manual-pvp,quick-pvp,pvp-room-settings,fair-skill-reset 进行中。
- #73 fair-result 四项通过，普通 8/13 字段和接力实战、隔离 14/16 双人结算体 80 字节、切换地图、房间设置与公平技能重登均验证。原版 EXE 0x593EE0 在接力数后还读取一个 int，配套 VM 发送至接力数为止，无已核实来源，保留待查。#73 的 15/16 创建和加入在 MakePVPRoom、PvP_Room::join_room 都检查 GetGiveItem 和 [pvp item give]（当前 0、10、15），CMD403 0x1394920→0x7CB190 上报选择。15 需要独立印章计数，14 走预选赛。尚未开放这些入口，不替换 52 或擅改固定表。
- #59 NativeCollectionBoxSelfTest 原包 10088964 叠放四张，独立角色账号走 CMD693→674、选角、重放、重登、上限前一秒和已满期。客户端 0x424310→0x421050 和 0x424AE0；db_collect_box.cpp:591–618。box-wire -Tests collection-box 验证中。
- #59 box-wire -Tests collection-box 通过。原包叠放券使用两张，分别延长 86400 秒，重复帧拒绝并重登对齐，最大期限前 1 秒只延长 1 秒，已满拒绝 18 无额外扣券。未复现使用失败，不标实测成功。
- #21 客户端 0x581280 将 1000 转为 0，0xB0AB80 只登记编号，0x58E620 在已有商人实体加载商品。配套 0x83AE5C0、SECRET_SHOP_DATA::IsOpen 同样以 1000 关闭。etc/secretshop.etc 的 1004 仅部分副本有普通库存，洛兰配置数量为 0。NativeSecretShopSelfTest 增加从空货单到关闭后重新开启的校验，shop-empty-red -Tests secret-shop 进行中。
- #21 shop-empty-red 复现 1004 在本图无货但提示通关出现。NativeSecretShop、NativePartyDungeon、ServerHost 共用已绑定本局的实际商品，分别提示 1000 关闭、无货或通关出现。同步 docs/85A-GM指令.md 对应行。shop-choices -Tests secret-shop,party-dungeon 验证中。
- #21 shop-choices -Tests secret-shop,party-dungeon 通过，验证洛兰 1004 空单、1000 关闭、1003 重新开启，通关购买、重放、限购、德利拉和组队回归。战斗时原地刷出实体仍无可用服务端入口。
- #61 教程。客户端 0xA4D3C0、配套 0x8677330→0x8559AA0 与 character_runtime_dispatchers.cpp、packet_dispatcher_use_coin.cpp 未排除教程，普通教程和 GlobalTutorial 的 DGN 均无免费/限次字段。当前 ServerHost.CMD40/41 只处理普通、塔和入侵三类 TutorialRun。NativeNetworkDungeonReturnSelfTest 与 NativeNetworkGlobalTutorialSelfTest 补选角 UID、教程进度、付费扣币、重放、超时及技能还原。intro-life-red -Tests wire 进行中。
- intro-life-red 在职业 0 地图 61000 完成加载后，收到 CMD40 后只有屏障 CMD439 回执，没有 NOTI32。ServerHost 改为对实际存在的 TutorialRun 复用 RecordDeath 和 Rules，保留房间加载、清关状态和付费校验。intro-life -Tests wire,despair-tower,party-revival 进行中。
- #61 intro-life -Tests wire,despair-tower,party-revival 通过。12 职业初始图均返回本人阵亡状态，不误完成教程。职业体验第 9999 毫秒正常付费、重复帧不多扣、旧期限取消，再阵亡 10000 毫秒回城，无奖励且恢复技能；职业初始任务、普通副本、绝望塔和组队代付整链回归通过。原反馈未指明地图，保留待实测。
- 本轮核验与断点。#8 0x5847D0→0x9FA590 只确认写角色 HP 缓存；#18 0x5957A0 的 212 末位为随机增益，不能当作 BP；#19 0xBAE2E0 由本机处理怪物控制，未找到服务端恢复入口。#54 stackable/mileage.stk 无使用动作和点数，VM 和客户端 1999 常量未指向兑换，CUser::use_stackable 通用消耗无红利入账，未改变兑换规则。#11 保留活动 22 开关。腾讯表 #21、28、59、60、61、73 更新说明并回读，G 仍空 11 项 #8、11、18、19、21、28、54、59、60、61、73。#73 固定表与 #11 活动默认值等用户决定。
- 命令与产物：_tmp/channel-delay-check/lock.ps1 串行，dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore（末次 0 警告 0 错误），dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-专项 _tmp/vm-fixes-1215/Script.pvf，日志 _tmp/vm-fixes-1215/上述标签-专项.log，隔离 PVF 与 D:/网单/DNF/85A/DNF/Run/Script.pvf SHA256 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7，paired.elf 与指定 df_game_r 的 SHA256 C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68。旧 war-rooms 南部溪谷无票及 sealed-drop 等既有失败项未重跑，任务 90001 既有告警保留。两份 IDA 已关闭。未操作游戏、改正式 PVF 或存档、部署、提交、推送。
- ZCode 复核 C1215-ZR。交付标识 ZC-20261227-018-01/r01（eecd9fb）、ZC-20261227-073-01/r02（aeb9684，取代 r01），均在 _tmp/zcode/codex-review-aeb9684-1215/ 对应独立副本核对补丁、基线 Git LF 内容、变更后 CRLF 文件 SHA256 与索引反向检查。隔离原包同上；018 altar-gauge、blood-entry，073 zombie-channel、manual-pvp 通过。正在补查真实 11006 与公平自由场建房。
- C1215-ZR 两个交付均退回。核对 018 补丁 SHA256 0D892F9ACF38D2C533426FAA8C435230E0CF096DF71421DD55344F92B540B3A7、073 r02 AFEED1F3ED78E612AACFD15F909EE9EAD95E7BBEFC5918F7462BA9725E5FDD66。补测夹具首次局部名冲突和更名范围错误已修，check3-018-blood-entry.log 中进入真实无尽 11006（NativeBloodRun）后 //bp 5000 仍回未进场，补丁错误修改 NativeAltarRun 的守护者槽位能量；check3-073-zombie-channel.log 中 98/99 各 161 选角城镇 10 后 CMD50 均收到 00 13。另 environment.cpp:69–70 的 first1/first2 为 99/100，非 98/99，不能放开共库或猜端口。两份审查附加用例仅存隔离目录 *-review.patch；还原用例再 git apply --reverse --index 后两副本 git diff HEAD、status 均干净。无主线合入。
- #73 C1215-73F。0x13C01A3 注册 NOTI353→0x1394870，0x1394920→0x7CB190 发 CMD403；VM 0x8475420、0x82A5A20、0x8469C40→0x8467D10，select_item_dispatcher.cpp、pvp_room_create_runtime.cpp。当前 PVF [pvp item give] 0/10/15，fairpvpequipment.etc 有 10 个职业，9/10 无包。NativeManualPvpSelfTest 补独立 16 类型会话，保持固定表。fair-free-red -Tests manual-pvp 进行中。
- fair-free-red 在选角后收不到 353。新增 Data/NativeFairPvpEquipment.cs（基线不存在），NativePvpChannelRules、WorldState 记录角色已领段位+1，ServerHost 给 15/16 发 353 和受角色、段位、资源代绑定的 CMD403，16 自由场检查后接入普通建房、加入和匹配。fair-free -Tests manual-pvp 进行中。
- fair-free -Tests manual-pvp 通过。两名角色各得一件与一份物品，越界无发放，重放拒绝，重登后正常组局并结算。补充 11 段、满装备栏、切包、旧帧重放及事务回滚，fair-gift-red -Tests manual-pvp 进行中。
- fair-gift-red、fair-stale-red 调整夹具定位鬼剑士同名物品及关闭隔离文件句柄，fair-generation-red 复现更换资源后相同选择帧第二次被新列表接受。ServerHost 将选择序号绑定提示，WorldState 校验存档范围。fair-generation -Tests manual-pvp,quick-pvp,pvp-room-settings,fair-skill-reset,zombie-channel 进行中。
- #73 fair-generation 五项均过。发现 game_world_transition_runtime.cpp:135 与 cuser_character_info_runtime.cpp:197 使用当前频道位置，而模拟端在手动房、匹配及退房取普通位置。fair-town-red -Tests manual-pvp 验证结算、拒绝再战、退房当前城镇坐标。
- #73 fair-town-red 复现 10→1→1；free52-red 复现 52 自由场 2→1→1。ServerHost 的 CMD50/51/98、匹配确认、NativePvpReturn 使用 ChannelView 当前坐标，保留普通存档。free52 -Tests manual-pvp,quick-pvp,pvp-room-settings,zombie-channel,wire 进行中。
- #73 free52 -Tests manual-pvp,quick-pvp,pvp-room-settings,zombie-channel,wire 全过。52 线与分段场实际入房、打完、退出回到赫顿玛尔 2，隔离 161 回到公平大厅 10，坐标一致。重载变体改鬼剑士 10 段第一件 2220001→2221001，旧选择及重放不发，新选择满包邮件、第二组 1262 入包、写库故障无邮件无物品。固定 22 线未改，未对外启用 14/15/16。#18 继续查 0x12875B0→0x14E4180 按分类/轮次取点→0x12872C0 写本地窗口 +536，0x1287330 判按钮。214/215 仅倒计时附带分，其他直接调用依赖战场座位，不能伪造入场或轮次。客户端分析进程曾异常退出，重新打开同一隔离 IDB 后核验。
- 公平领取档新增可选 JSON 数值，使用 free52 已编译 Release 追加 --selftest 和 --selftest-pvf-runtime 隔离检查，日志 free52-full.log 和 free52-pvf-runtime.log。
- free52-full 与 free52-pvf-runtime 失败，已在撤销 ZCode 后干净 aeb9684 上 --no-incremental 重建复现相同失败（_tmp/zcode/codex-review-aeb9684-1215/base-*.log）。Program.cs:997 要求 channel_info_cname_11，当前 PVF 内联名称，三组 31/31/37；NativePvfRuntimeSelfTest.cs:721 要求 [gift disallowance] 中存在 31200，当前为空。未放宽。C1215-73G 复核 data_manager_full.cpp:670 按精确组/线取上限，pvp_channel_info_t.cpp:13 初始上限 0，不能借用其他线路最大值。fair-cap-red -Tests manual-pvp 进行中。
- #73 fair-cap-red 复现隔离 161 无行仍允许 11 段进入，NativePvpChannelRules、ServerHost 修为按组及频道精确读取 [PVP CHANNEL INFO] 第三个整数字段。fair-cap -Tests manual-pvp,fair-skill-reset,zombie-channel 验证中。
- #73 fair-cap 三项通过，确认原包未列 161 时 11 段返回 13，独立变体给 161 配置上限 11 后同一角色正常快速进入。Fair 15 的排名训练印章/预选赛 14 未接入，9/10 职业无装备表不虚发。两份交付无合入，主线自行修复，不发布额外频道。腾讯表 #18、73 已写 F 回读，原 G/H 不变。待验 #8、11、18、19、21、28、54、59、60、61、73。#11 活动 22 按原服开关保留。
- 本轮验证用 _tmp/channel-delay-check/lock.ps1 串行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-专项 _tmp/vm-fixes-1215/Script.pvf；隔离包与 D:/网单/DNF/85A/DNF/Run/Script.pvf 的 SHA256 均 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7。末次 0 警告 0 错误。日志 _tmp/vm-fixes-1215/{fair-generation,free52,fair-cap}-*.log，ZCode 副本和干净基线复验用本地 NuGet 缓存，目录 _tmp/zcode/codex-review-aeb9684-1215/，无外部依赖变更。两库 IDA 已释放。未操作客户端、日常存档、正式 PVF、部署、提交或发布。
- C1215-61D #61/#28，aeb9684 + 前批差异，原包 SHA256 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7。VM 0x85570F0→0x85598F0 在实际复活座位 +140 计次，0x856A430→0x856A270 依次核对 UID、受击、成员计数，0x83531C0/D0/E0 取三个 PVF 评级阈值。原端 cparty_clear_reward_runtime.cpp:1141–1194、cparty_giveup_state_leaves.cpp。NativeOrdinaryHellMapSelfTest 新增哥布林王国 62 困难双人隔离通关及重新选图，revive-rank-red -Tests normal-hell-maps 进行中。
- revive-rank-red 初版自检缺少组队金币分配，补用 GenerateClearGold 原入口。revive-threshold-red 复现 62 在 90 分受击 50 次错误拒绝，NativeDungeonRankRules、NativeSoloClearPlan 改按类别取 [rank grade] 与受击上限。revive-member-red 复现代付者一并失去资格。TutorialRun、ServerHost、NativePartyDungeon 改为成功后按复活目标 UID 登记，扣费配额仍全队共享。revive-member -Tests normal-hell-maps,party-revival,party-dungeon,dimension-rental,despair-tower,tournament-wire,blood-battle 验证中。
- revive-member 七项均通过，含 62 两人结算按个人入库、重载选图和现有代付请求失败回滚、重放。追加免费复活与付费限额分开以及满评级仍不得解锁检查。revive-verified -Tests normal-hell-maps,wire 进行中。
- #61/#28 revive-verified 两项通过，免费复活者失去本人最高难度资格但不增加扣费次数。原生配套 0x8441170/0x8441050 无单独 [character coin limit] 判定，未改 11006 扣费规则。联机自检验证代付请求，另用两个隔离角色将困难哥布林王国执行至通关、结算、重载与 CheckEntry 复核。
- C1215-28H。现用 worldmap/GranFlorisHillside.wdm 明列 100、3557 封印的藏宝地、3700 牛头怪乐园。3557/3700 同时配置 [ancient dungeon] 1、[schedule]、[no fatigue]、固定 2 与门票，非 [event dungeon]。补充 NativeOrdinaryHellMapSelfTest，hillside-red -Tests normal-hell-maps 进行中。
- hillside-red 在牛头怪乐园复现“远古地下城 3700 未支持配置 [schedule]”。NativeSoloDungeon 允许远古脚本附带日程，NativeDailySchedules 与南部溪谷共用现有日程状态校验，不改活动标记、门票或奖励。hillside -Tests normal-hell-maps,daily-schedule 进行中。
- hillside 日程专项通过，但 normal-hell-maps 在抉择之沼 3501、地图 25019 偶发 CMD46 事务中断，隔离日志 Native85Server-tests/8a4f3a3e43744966ba59547c64420272/swamp/normal-mode.log 两次提示“成品物品须由独立时装或宠物背包处理”，无实际编号。C1215-28P 先固定同等级 ClearPool 的宠物装备及饲料重现；cparty_dungeon_clear_rewards.cpp:354 按 GetItemSpace 分包。card-pet-red -Tests inventory 验证中。
- card-pet-red -Tests inventory 复现同一异常。3501 等级 41 的普通装备池含 9 种宠物装备，取 63510 和 24 饲料测试。NativeCardReward、NativeDungeonClearStore、DungeonRewardNotifications 共用 InsertCreatureArtifact/TryInsertCreatureSupply，按实际背包预检、发放、查回执及恢复，金币保持主背包。card-pet -Tests inventory,normal-hell-maps 进行中。
- card-pet inventory 通过，普通图跑到 3700 首房 26000，实有 100 怪，批量发送后超过测试端 ReadUntil 单次最多读取 100 帧。改为逐个验证实际击杀 UID，保留完整清关要求，补同编号主背包格、满宠物装备页和回执写入回滚。card-pet-route -Tests inventory,normal-hell-maps 进行中。
- card-pet-route 局部变量 full 重名已修正；card-pet-path -Tests inventory,normal-hell-maps 通过。原包实际 3501 同等级 63510 强制复现、宠物装备格 140 和饲料 189、同号主包材料不变、回执写失败整笔回滚、重放、延迟通知、满页预览。另验原包两处 WDM 和 UI 入口 3700/3557 首图 26000/25313、无票拒绝、首次加载扣一票、按 PVF 寻路击杀、发送 31、全程零疲劳、过期关闭。抉择隔离恢复入口后三档均过。card-space-wire 复用该 Release 运行 wire,party-dungeon,tower-settlement,despair-tower。
- card-space-wire 复用 card-pet-path Release，wire、party-dungeon、tower-settlement、despair-tower 均通过，daily-schedule 已在 hillside 通过。原日志未记录抽中编号，不推断必然为 63510。未更改当前客户端的 WDM/UI 或日程，抉择仍需玩家恢复 WDM/UI，原资源门图 12010/12011 缺失。
- #11 C1215-11W。反馈原文 //add item - 1，PVF clientonly/gmcmdmap.co 36 为 //add item -1。NativeRentalSelfTest 增加玩家原写法、未启 GM 和错误参数、重登 20 级武器。pc-space-red -Tests dimension-rental 进行中。
- pc-space-red 复现第 11 项原写法未激活。NativeGameMasterCommands 仅为 PVF 第 36 号末尾 -1 加空格写法，不修改其他负数参数，更新现有指令表。pc-space -Tests dimension-rental,effect-bonuses,wire 进行中。
- pc-space -Tests dimension-rental,effect-bonuses,wire 全过。两种写法、非 GM 模式、错误 - 2、当场 4 张、重登直接租到 20 级档 27164、原 65 级及归还通过。原服 rental_machine_pc_room_runtime.cpp 在删除旧装备前检查容量，保留现有顺序。未改变活动 22 默认状态。
- C1215-61L。配套 0x8554550 第一次选图读取 getManager() 的历史记录，0x8554360 与 cparty_dungeon_start_runtime.cpp:370。当前 TryEnterPartyDungeon 在每个座位重复检查个人历史，实际队长可处于非零座位。NativeOrdinaryHellMapSelfTest 续测上批 62 队员 0、队长 2 组队进最高难度，leader-grade-red -Tests normal-hell-maps。
- leader-grade-red 复现已解锁队长 2 携未解锁队员 0 入场错误 19。NativePartyDungeon 传当前 ManagerSeat，TutorialProgress、NativeSoloDungeon 只把历史检查限于队长，所有队员的固定难度、等级、门票、疲劳和入场次数照旧。NativeDungeonMetadataSelfTest 对已有队伍传队长 0，新增换位对照。leader-grade -Tests normal-hell-maps,party-dungeon,party-revival,party-hell,otherverse,quick-party 进行中。
- leader-grade 的 normal-hell-maps、party-dungeon、party-revival、party-hell、quick-party 通过。otherverse 原验证要求 2 人必须拒绝，现用六份异界 DGN [necessary party] 均 1；同包干净 aeb9684 的 _tmp/zcode/codex-review-aeb9684-1215/base-otherverse.log 同样在 NativeDungeonMetadataSelfTest:151 失败。保留原断言；另补当前包每人配额扣完后拒绝队员的硬性验证。leader-quota -Tests normal-hell-maps。
- leader-quota 通过。当前 PVF 62 允许 1 人，个人每日次数 2，队长 2 已解锁时未解锁的队员 0 可随队进入且个人权限不变，交换队长拒绝 19，队员个人次数用尽拒绝 173，队长个人仍可进入。
- C1215-73R。配套 0x8475420、0x81D8C90、0x81DB6A0、fair_pvp_score_runtime.cpp:171–219：15/16 首登按角色一次发 3312 印章、职业成长段位礼品。客户端 0x13C0090 注册 338→0x13BF0A0 读 u16。当前 serverparameter.etc 为 200 枚、2660232、50 次。补普通 52 不触发、首登、换线和重登验证。fair-first-red -Tests manual-pvp。
- fair-first-red 缺少公平场首登礼包。NativeFairPvpEquipment 读取印章和职业首登奖励表、复用满包邮件。WorldState 新增角色级 JSON 首次领取标记 FairTrainingReceived，NativeTownStore 与选角同一事务写入，ServerHost 在装备选择前发 338。仅 15/16，当前未开放 15 排位战，16 不消耗额外次数。fair-first -Tests manual-pvp,fair-skill-reset,zombie-channel 进行中。
- fair-first 三项通过，普通 52 不发、16 首次发放 200 个 3312 和一个 2660232、跨线重登无重复。fair-first-live -Tests manual-pvp,wire,inventory,party-dungeon 验证切换 PVF 到 123 枚、37 次、11 段读取 14 档物品 1264 及选角写库失败后回滚。
- fair-first-live -Tests manual-pvp,wire,inventory,party-dungeon 均过，原角色 200 枚，热更新后新角色 123、额外次数 37、首次职业奖励 1264，写库失败选角回滚后恢复，重登不重复。腾讯 #11、28、61、73 写 F 已回读，未写 G。复核 #60，客户端 0x737640→0x736A10→0x734990→0xB57E70 在创建本地用户时已把本人写入座位 0，排除为单人另造组队包；0x9E7FE0 核本地对象归属。IDA 释放。腾讯回读新增 #74–81，转查。
- #81 C1215-81。0x558980 case 17 读取座位字节，再按客户端当前选图、座位及道具显示，找不到会提前退出。服务端塔分支仅回两个字节，当前 DGN 票 10086504 妮亞的庇護。NativeDespairTowerSelfTest 增加本人提示、拒绝未进场验收。sao-msg-red -Tests despair-tower。
- sao-msg-red 复现缺少明确提示。ServerHost 补 CMD16(0,17,0) 与本人 NOTI12，按当前共享楼层读取门票金额、物品名称，复用 NativeVendingMachines.PrizeName。sao-msg -Tests despair-tower,tower-apc。
- sao-msg 局部变量 name 重名修正为 ticketName。sao-ticket-msg -Tests despair-tower,tower-apc 通过，原包缺票收到本人 17/0 与妮亞的庇護提示，不下发地图、不计次，补票后进入及重登、两层奖励与恢复不变。
- C1215-74。原包两售货机 7456、10000540 均无时限或日切删除，均带 [use action packet]、[action type] [add fatigue]。EXE 0x923190→0x921D60 CMD513、0x920460 回执，stackable_script.cpp:602、packet_dispatcher_stackable_action_use.cpp、stackable_action_runtime.cpp:146。NativeDailyScheduleSelfTest 独立改权重确保抽到两种原奖品，验证两种日切、使用与热更新，potion-day-red -Tests daily-stacks。
- potion-day-red 夹具数据库名改用同一隔离 native85.db，potion-use-red 两种药跨日及重登仍在，复现 CMD513 无回执。StackableUsePackets、ServerHost、NativeStackableUseCatalog、NativeInventoryStore 接入动作 55，用当前道具配置代替旧编号表。potion-action -Tests daily-stacks,inventory。
- potion-action inventory 通过，daily-stacks 选角处在赛丽亚房间，按 [action usable place] 只能在村庄用。保留房间拒绝 19 并走 CMD36 到村庄再断言 95，potion-village -Tests daily-stacks 通过。原表两种售货机药在线跨日、离线日切、重登仍在；40 点恢复和 10000540 从 1 隔离改 7 实际恢复 7，累计已用不变。未复现玩家所说的跨日删除，待明确机型及物品。
- #78，0x11997E0→CMD25 直传编号，0x575DE0 读取材料及产物，cuser_compound_item_runtime.cpp:308,536。npc/npc.lst 29 Roger.npc [role] [product item] 20→itemshop/itemproduct1.shp，共 37 个配方。NativeCraftSelfTest 增加 5057×2、缺料与非生产图纸，roger-red -Tests craft。
- roger-red 普通图纸通过，直传 5057 缺材料应为 21 却拒绝配方。NativeCraftPackets 区分直传和格子，NativeNpcShopCatalog 据 NPC 的 [product item] 解析生产清单，NativeRecipe 复用材料和金币事务。roger -Tests craft,profession。
- roger -Tests craft 通过，输入 5057×2，收 3030×2 及金币 100，产出 3134×2、无图纸扣费，不在生产表的 5003 拒绝，原图纸路径通过。profession 前半学习、批量、给技能及放弃通过，NativeScrollCraftSelfTest.cs:63 的旧固定掉落种子未命中，待干净基线复验。
- roger profession 的固定掉落断言在干净 aeb9684 同样失败，见 _tmp/zcode/codex-review-aeb9684-1215/base-profession.log，未改断言。用户确认 #74 为 7456。C1215-74B，NativeDailyScheduleSelfTest 补实发 CMD19 移至消耗品 65、重复中奖、重登包与邮件领取及冷却，bag7456 -Tests daily-stacks 进行中。
- bag7456 -Tests daily-stacks 全过，NOTI14 无单槽冲掉、重登 NOTI13 含 65 格，重复中奖转邮件可领取，冷却拒绝 19 不扣药、次日使用恢复 40 点。未复现跨日消失。腾讯 #74 仅改 F 并回读。
- C1215-79。配套 calchemist_stackable_runtime.cpp:147 和 character_expert_job.cpp:121 学习只检查职业和等级并置位，重复时 set_recipe 返回值不参与判定。NativeInventoryStore、NativeRecipe、NativeCommissionEnchant、NativeGameMasterStore.GmRecipeMaterials 核对，GM 只给材料。NativeCraftSelfTest 补三职业学习、缺一整批拒绝及扣费后重试。cost79 -Tests craft,commission-enchant,expert-modifiers。
- cost79 三项全过，2600149、2600083、2600222（含 2610041×3）无材料学习只扣图纸，缺 1 不扣任何材料与经验，补齐后一次扣两份，重试拒绝。委托附魔包含卡、费用、失败回滚和重放。按用户决定保留配套规则，腾讯 #79 以核实结项，未改业务。
- C1215-77，EXE 0x7789E0 两字节职业/部位，0x560C40、0x779300 先查格。对照 arad_avatar_packet_dispatchers.cpp、arad_internal_return_avatar_roulette.cpp、data_manager_init.cpp:641/819、equip_item_accessors.cpp:363。NativeAvatarSelfTest 补无币失败回执，roulette-red -Tests avatar。
- roulette-red 确认 CMD657 无答复。VM 0x83CDAE0 职业至 11，0x816EC90/0x816EF20 仅普通和上级，0/9 上衣按职业，0x83B7970 发送 14、658、657。新增 Data/NativeAvatarRoulette.cs，NativeAvatar 记录技能职业、NativePvfResources 快照解析、ServerHost 绑定。roulette -Tests avatar,avatar-compound。
- roulette 构建及 avatar-compound 通过。avatar 无币、回滚、11 职业与重放通过，替换测试 PVF 时仍有洛兰经验测试的 rewardResources 读句柄，拒绝访问。提前释放该句柄，并补测 12×9 组合和 105 格满包。roulette-live -Tests avatar,avatar-mail。
- roulette-live 两项全过。真实 CMD657 职业 11 帽子、9 上衣，14→658→657，余额 2→1→0，切换普通权重至 0 后上级上衣双 C 孔，12×9 各一次抽取，105 格满包拒绝 4 并保留余额。腾讯 #77 已回读。原件 C1215-77，回退时另移出新增的 NativeAvatarRoulette.cs。
- C1215-80。escort-old -Tests escort-cargo,escort-rooms：旧专项第 217 行无地图，房间通过。现行 worldmap.lst 101→golden_road 已含三图，golden_load 却是 3101，方向与旧夹具相反。未改旧输入。npc/joann.npc 146 [golden commerce] 在 (r)Hendon.map 2500,172，town 2/0。NativeTournamentSelfTest、Program 的 escort-rooms 补不替换世界地图的进图和免费货，escort-stock 验证。
- escort-stock -Tests escort-rooms 通过。赫顿玛尔 village 2 / area 0，频道 11，最低级 40/61/75，难度 1/2/2，CMD36、15、16、37、546、547，收到 27/28/476/30/479/480 且各扣一次不扣疲劳。0x644230/0x644780 已是装货阶段，不能据此认定 Joann 点击已修；需玩家点击前后的 CMD36、15、16 日志。#80 仅写 F。
- #76。现行 etc/newcashshop.etc 的 [mileage item] 为空。NativeCeraCatalog.cs:334 读组 11，ServerHost.gmMileageShop 初始 true，命令仅反转结账门槛。EXE 0x93B020/0x93EC80 中 NOTI 198、427 为 0xFF9EF0 空处理，0x5AD7E0 只读余额，不能当作分页开关。#54 原凭据不变，未另行赋值。#76 仅更新 F。
- #75。stackable/professional/puppet/gsd.stk 2600051 召唤 418 级别 55，aicharacter/swordman/gsd_awaken/gsd_awaken_doll.aic，Action.ai→GSD_CombatPattern.ai→wave_pattern.ai 技能 20，Event.ai→ice_wave_combo.ai 及命中 20 后触发 22。calchemist_stackable_runtime.cpp:120、156 和 NativePartyDungeon 负责冷却，未见服务端选招。未改 AI 或安装。#75 仅写 F。
- C1215-77B：补奖池错职业（鬼剑士帽子换为女鬼剑士 612550038）的快照拒绝断言。roulette-bad-red -Tests avatar。
- roulette-bad-red 成功复现错误职业进入候选。NativeAvatarRoulette 在资源构建时解析奖品、部位、可用职业、属性与孔位，抽取复用当前快照，权重溢出按坏 PVF 拒绝。roulette-valid -Tests avatar,avatar-compound,avatar-mail,wire。
- roulette-valid -Tests avatar,avatar-compound,avatar-mail,wire 全部通过，含候选错职业拒绝、原包 1188 个奖位解析和 12 职业协议链。两个隔离 IDA 数据库均已释放。
- 本批验证统一在 _tmp/channel-delay-check/lock.ps1 锁内运行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/Script.pvf。日志 _tmp/vm-fixes-1215/<标签>-build.log、<标签>-<专项>.log。最后构建零警告零错误。隔离输入与 D:\网单\DNF\85A\DNF\Run\Script.pvf SHA-256 同为 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7。另核对旧疲劳表九项皆为 [add fatigue] 同原值。未操作正式客户端、未部署、未改玩家库或正式 PVF，未提交推送。实机频道、建角、选角、进世界、击杀换房与领奖均未人工验收。
- 腾讯表 D3:H160 回读，#77/78/81 服务端修复、#79 保留原规则核实结项；G 空仍有 #8、11、18、19、21、28、54、59、60、61、73、74、75、76、80。#73 公平自由场正式频道、#54 物品 1999 额外兑换规则待决定。#74 日切删除、#80 点击 Joann 与客户端界面类现象未复现；已知旧断言 otherverse、profession、escort-cargo 和前述全量、自检 PVF 仍需分开评估。
- C1215-82。腾讯新增 #82、83。EXE 0x1156460→415、0x56B700、0x91B6A0→0xBD1600、0x56EF20；配套 VM 0x8542F90、0x8659D50、0x865F360。当前 PVF 与隔离副本同摘要，2675388、10000915 缺索引。Program、NativeLevelTicketSelfTest 增加升级券原包测试。tickets-red -Tests inventory。
- tickets-red 复现 415 无回执。NativeStackableUseCatalog 识别原生动作和旧券、NativeInventoryStore 使用 NativeBooster、NativeExperience、SaveDungeonCharacter 和等级任务邮件事务，禁止通用 CMD44 吞券。ServerHost 复用 CMD30 的成长同步、按 415 写回物品空间。tickets -Tests inventory。
- tickets inventory 全过。tickets-list inventory 加现行 41 张券列表逐个真实入包、走事务并读回，两个 0 型券按配套暂拒 99，隔离替换 10012995 的十项权重进行 49→59 验证。
- tickets-list -Tests inventory 全过。43 项含 41 个在表编号，39 个成功、10000213/10000215 server type 0 在普通 1 拒 99 并保留，2675388/10000915 在 stackable.lst 和包内均未找到。690001540 按用户反馈和 PVF 一等级说明接入旧券，EXE 0x91B6A0、0xBD1600 只看到至 690001071，不能保证该券右键发包。VM CMD415 未见额外全任务清理，10014839 的说明待核。腾讯 #82 仅 F。回退还需移出新增 Verification/NativeLevelTicketSelfTest.cs。
- C1215-82B，用户新决定仅 10000213/10000215 类型 0 可用于单机。原测试对应需求改为必须实际扣券并升 1–10 级，超过 45/55 仍拒 3，热改为类型 2 明确保留拒 99 和不扣断言。tickets-zero-red -Tests inventory。
- tickets-zero-red：10000213 等级 1 返回 99。NativeInventoryStore 只在两张券且 ServerType==0 时放开。tickets-zero -Tests inventory。
- tickets-zero inventory 全过。10 旧券和 31 动作券逐项通过，46/56 拒绝、49→59 SFP+10，服务器类型改 2 拒 99 无扣。#82 F/G 回读，日期代表现行 PVF 所有在表券的服务端升级事务，不含缺脚本或 UI 保证。
- C1215-83。EXE 0x12047F0 发送 CMD99，0x56CC30 读回。配套 VM 0x81738DE 加载 tw_compoundavatar.etc，0x80A2DD0 三组为稀有、普通、高级，0x83C7260 指定和随机，0x83C7820 检查同等级，0x83C8180 额外赠送，0x83C7E60 回执后刷新全时装。PVF 六种道具说明仅 2660548 必稀有。NativeAvatarSelfTest.TaiwanCompound 加零概率、指定、六种材料和热更新。tw-merge-red -Tests avatar。
- tw-merge-red 复现普通 21 零稀有权重仍产 601550095。NativeAvatarCompoundCatalog、NativeAvatarCompound、ServerHost 跟 VM TW 主结果同级、稀有独立赠送、克隆、899 替代材料及 Kind5，CMD99 后全时装。tw-merge -Tests avatar,avatar-compound。
- tw-merge avatar 通过六种合成器、CMD99 和 NOTI13。旧 avatar-compound 停在 sparse key，旧夹具 601550000+601550001 指定 601550095 天空违反配套同品级规则，未改其输入或断言。另测指定同品级 601550023 稀疏键 97、跨品级拒绝、触发器失败后两件原物和材料保留。tw-merge-final -Tests avatar,avatar-mail,wire。
- tw-merge-final avatar、avatar-mail、wire 全部退出 0，涵盖 12 职业登录到城镇、经验书、复活、首领清场、翻牌结算和重放。腾讯 #83 F/G 回读。现行 12 职业共 96 个部位，第一池 96 个品级3稀有度2，第二池864个品级1，末池2157个品级2，古代池456个品级3稀有度2。配套 0x83C7160 替代扣 899，0x12047F0 大师发送5，0x83C8180 大师 2/5、黄金1、达芙妮3、古代4。
- C1215-76。EXE 0x5AD7E0→0x432BD0 只在余额通知更新里程。GM 142 两个别名，现行 [mileage item] 空，不能提示已开分页或改变后续购买权限。NativeRentalSelfTest 复用现有 GM 测试入口，mileage-empty-red -Tests dimension-rental。
- mileage-empty-red 收到 Mileage purchases disabled。ServerHost 仅当当前 PVF 有组 11 商品才切换并报数量，空表说明路径。85A-GM指令.md 同步。mileage-empty -Tests dimension-rental,services 加热切一件商品的两条别名验证。
- mileage-empty dimension-rental 通过，空表提示后热加载，showmileageshop 禁用 1 件再 showmgs 启用 1 件。services 在 10905 历史商品断言失败；git ls-tree/hash-object 比对 aeb9684 的 073 基线 .cs 后用其构建运行相同 --selftest-services 失败同处，_tmp/vm-fixes-1215/base-10905.log。四个商城脚本均无 10905，未改旧断言。腾讯 #76 仅 F，页签尚未核实。
- C1215-82C，VM 0x86483C0→0x857F020/0x857F2D0，使用地点和动作服务器另行检查。新增 10000215 热改为仅副本、城镇 CMD415 拒绝 17 原券保留。tickets-place-red -Tests inventory。
- tickets-place-red 复现不合地点升级。ServerHost 在 CMD415 入口检查物品空间并传入现有 IsSeriaRoom 计算的地点；NativeInventoryStore 按地点和 [action usable server type] 核对，保持 0 型例外只作用于 [usable game server type]。tickets-place -Tests inventory,daily-stacks。
- tickets-place inventory、daily-stacks 全过。配套 CMD415 未调用 questAutoClear，cuser_quest_auto_clear_runtime.cpp 为原生空实现，暂不按道具文案直接改任务。
- C1215-82D，690001540 未命中 0x91B6A0 和 0xBD1600 专用编号，0x9ADC40 通用分支在 0x9AE520 发 CMD44 的第二个 int 是物品编号。补精确格子物品号匹配、升级经验和重复请求。tickets-generic-red -Tests inventory，客户端是否触发需实测。
- tickets-generic-red 原回执 0/23 等级仍 20。NativeInventoryStore.UseStatusItem 同一事务核对 expectedItem，ServerHost 复用旧券逻辑并发送 37 同步实际等级、经验和技能点。tickets-generic -Tests inventory,wire。
- tickets-generic -Tests inventory,wire 过。提取 SendItemLevelUp 复用两个入口，追加背包槽换成 8049 时旧请求拒绝。tickets-end -Tests inventory,wire 进行中。
- tickets-end inventory、wire 均退出 0；690001540 通用请求 20→21、37 经验同步、旧帧重放及换格拒绝通过。腾讯 #82 已补充回读。#74 配套 VM 常量 7456 仅定位 0x82ACE5E、0x8663D09 消耗恢复 40，未见日期删除入口。#80 当前日常 Server/logs/server.log 无相关进图记录，原客户端 NPC 入口仍待实测。#76 分页和 #54 兑换、#73 默认公平场不改。两份 IDA 工作副本均已关闭。
- 此轮复核 aeb9684 + 已有差异。上文 <标签> -Tests <专项> 用 _tmp/channel-delay-check/lock.ps1 串行执行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 及 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/Script.pvf；_tmp/vm-fixes-1215/<标签>-build.log 与 <标签>-<专项>.log。输入和 D:\网单\DNF\85A\DNF\Run\Script.pvf SHA256 均为 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7。Release 零警告零错误，git diff --check、暂存检查通过。专项失败保留见 tw-merge-avatar-compound、mileage-empty-services、base-10905。#82/#83 结项指服务端覆盖，不代替人工复测。G 空仍 15 项。未开游戏，未部署或修改玩家数据、未提交推送。
- 2026-12-15 C1215-59B。原客户端 0x424310→0x421050、0x422570 仅显示提示，0x424BA0→0x424AE0 写剩余时间。配套 db_collect_box.cpp:230、collect_box_script.cpp:311、collect_box_dispatcher.cpp:687 拒绝不在现行 PVF 窗口的存档；当前服务端把旧值钳到新窗口再扣券。NativeCollectionBoxSelfTest 加边界两侧旧值、重登及恢复。box-legacy-red -Tests collection-box。
- box-legacy-red 正常窗口和上限通过，旧 1986738527 错误接受。NativeCollectionBox 拒绝旧日期不在窗口的操作并保留原物，ServerHost 选角不发送虚构时间，记录已存时间和可接受窗口。box-legacy -Tests collection-box。
- box-legacy collection-box 通过。两侧超界旧日期均可选角，693 返回 1 不扣券不发 674，恢复后正常扣一并增加 86400 秒，原上限/叠加/重登/取回回归通过。腾讯 #59 仅 F，正常包界面反馈仍需实测。
- C1215-80B。0x644A00 读取选货、0x6433B0 关闭 UI 494、0x5F5D00→548、0x5F5DD0 读 481。golden_commerce.cpp:2855/2876/2965 发车冲突应先推关闭再回 23，结束后拒绝 546/547。cparty_dungeon_start_runtime.cpp:355 不应绕过固定难度。NativeTournamentSelfTest 在未改原包的赫顿玛尔三入口续测。escort-late-red -Tests escort-rooms。
- escort-late-red 3054 已发车后冲突只收到 546。NativeEscortRun、NativePartyDungeon、ServerHost 在发车冲突先回 480 再拒 23，结算后屏蔽装货与重启，正常装货继续由 LoadEscortCargo 检查线路。escort-late -Tests escort-rooms,party-dungeon。
- escort-late 两项退出 0。原包 3054/3056/3057，CMD36、15、16、37、546、547、541、45、548 和 481、34、35，三场车况 73% 下 36500/73000/146000 各一封金币邮件，发车冲突关闭且完结后拒绝迟到包。组队共享副本通过，未直接联机验证组队装货。腾讯 #80 仅 F，Joann 点击仍需实机证据。
- C1215-60B。当前配套 0x84A0240 先核对当前层门票，0x84A05E0→0x849F190 缺票发送本人 NOTI12 后拒 19，0x84A0589 数量不足显示需要和持有量，再判已通关重入 245。0x84A08D0、0x84A0980 与 0x59CF90 第一项对应普通 TOD 次数或广播 0，排除改为 SAO 次数。NativeDespairTowerSelfTest 新增原包 4473 缺票消息顺序，tod-missing-red -Tests despair-tower。
- tod-missing-red 原无票确实拒绝但未发提示。NativeDespairTower.Admission 传回实际首栈数，ServerHost 复用门票名称，普通塔先提示再回 19、SAO 保留 17/0 后提示。新增 GM 和已通关无票判断。tod-missing -Tests despair-tower,tower-apc。
- tod-missing 两项退出 0，含普通塔无票、普通玩家已通关和 GM、首入扣一次、重复加载、三次复活与超时、次日、动态 APC、SAO 100 层与跨角色领奖。#60 仅 F，右上角与回血依赖本地 0x585D80 的存活队员数、地城标志及本地对象所有者，0x5918E0 的 228 仅关闭复活药状态。#19 0x593A30 NOTI26 是 UDP 主机座位，CMD121 是切换队长，不能恢复客户端怪物控制。#8 CMD149 属于 PvP 袭击，非设置角色血量。
- C1215-54B。用户明确单机 1999 每件兑换 1 点账号里程。stackable/mileage.stk [waste]，客户端 0x9AE520 通用使用、0x5AD7E0 读取 CERA、里程、D 点。Program、NativeInventorySelfTest 增加隔离测试，mileage-item-red -Tests inventory。#11 附查 event 92 仅为 2012 年外部点卡活动，配套 0x851ADE0 转发 monitor，未伪造点卡。
- mileage-item-red 确认 1999 未入账。NativeInventoryStore 复用 D 点事务的账号余额及流水，增加里程、物品号校验和溢出拒绝。重登按原协议主动请求 CMD63→NOTI53。mileage-item -Tests inventory。
- mileage-item inventory 通过。真实 CMD44 跨数据库写失败回滚、原帧重试、两件变一件、账号里程 3→4、点券 9/D 点 5 不变，重发不再扣、流水与账号隔离、重登 63/53 及余额上限验证；原 D 点路径通过。#54 F/G 回读。
- C1215-73C。用户同意保留 52–56 后新增独立公平自由场。VM 98/99 组 161–163 类型 16；按单机结构在现用希罗克 3 组加 161，etc/etc.kor.str 731 是自由练习场。NativeChannelReadinessSelfTest 补默认频道精确列表、脚本、监听与人口、11 段实际领装和进入房间。fair-directory-red -Tests zombie-channel。
- fair-directory-red 证实目录、脚本或监听无 161。ChannelCatalog、LocalChannelTable、NativePvpChannelRules 使用显式单机全段位上限 34；如 3/161 有专属行优先用其值，其他未配行保持 0。Program 与 NativeChannelReadinessSelfTest 精确校验 23 线；NativeManualPvpSelfTest 改从正式固定表进场，旧隔离未配置 161 测试单独保留原条件和断言。fair-directory -Tests zombie-channel,manual-pvp,quick-pvp,fair-skill-reset。
- fair-directory -Tests zombie-channel,manual-pvp,quick-pvp,fair-skill-reset 四项通过。23 线、30161 注册、名键 731、11 段入场选装和建房，人口 0→1→0，52 战斗回 2，161 战斗回 10，独立 PVF 行上限改到 11、生效及其他缺行不继承、首登/技能重置通过。README 写明源码与旧发行包区别。#73 F/G 回读，未实机确认客户端列表，未部署。
- C1215-74C。发现原测试对赛丽亚房间的假定不符配套，0x8666850→0x86483C0→0x857F020 和 cstackable_item_verify_usable_place.cpp 明确允许村庄动作在房间用。0x8666850 冷却先于动作；0x1869662→0x920460 在失败也读 U16 格及 byte 空间供 0x10D26C0 提示，配套 0x86665A0 失败仅发空间。NativeDailyScheduleSelfTest 按 reader 精确核对失败 5 字节，满疲劳应拒 95，保留冷却拒绝 19 并增加同时条件，房间实际恢复验证。potion-room-red -Tests daily-stacks。
- potion-room-red 首次跨日与重登已过，房间中未回预期 95。NativeInventoryStore 在动作请求中接受村庄包含赛丽亚房间、先校验冷却；StackableUsePackets 失败回执带原格子。potion-room -Tests daily-stacks,inventory。
- potion-room daily-stacks、inventory 都通过，复核 7456 房间实际恢复 40，满疲劳 95 带格 65，冷却 19 优先，在线和离线跨日保留及重复转邮件，更新 #74 F；日切丢失仍未证实。
- C1215-61B。packet_dispatcher_use_coin.cpp:77 血之祭坛状态 >2 时拒 19，cparty_blood_clear_reward_runtime.cpp:288 结算开始即进入 3。NativeOrdinaryHellMapSelfTest 补极限祭坛最后一轮角色阵亡，随后已在场最后一批敌人死亡，迟到复活不得扣币。altar-late-red -Tests blood-battle。
- altar-late-red 原服代码复现返回成功 01 01 00 00，第二枚币被扣至 0。ServerHost 在进入血之祭坛胜利阶段后，CMD41 与大会结束一致拒 19。altar-late -Tests blood-battle,blood-settlement,tournament-wire,party-revival,wire。
- altar-late -Tests blood-battle,blood-settlement,tournament-wire,party-revival,wire 全部退出 0。极限祭坛最后一轮倒地后击杀、迟到复活拒绝 19 余额保持、七轮结算及回城通过。#61 F 回读。
- 本轮复核 aeb9684 + 已有差异，均在 _tmp/channel-delay-check/lock.ps1 锁中串行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/Script.pvf。标签对应 _tmp/vm-fixes-1215/<标签>-build.log、<标签>-<专项>.log。隔离 PVF 与 D:\网单\DNF\85A\DNF\Run\Script.pvf 同为 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7；paired.elf 与 85A汉化客户端(再次伟大)/df_game_r SHA256 C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68。Release 0 警告 0 错误，锁和 IDA 两库已释放。未改正式客户端、PVF、存档或部署，未提交推送。隔离选角、战斗结果及扣费不代替实机验收。腾讯 #54、73 写 F/G，#59、60、61、74、80 仅 F。G 空 #8、11、18、19、21、28、59、60、61、74、75、76、80 仍待对应入口和实测证据。既有 avatar-compound、services 等历史断言未改未重跑。

- 2026-12-28 · 发布 v1.0.11。服务端提交 `390af11c402e6c6c3ab61fdd5a59a371e8dce8c3`，GitHub Actions `52229557972` 的 Windows 构建与 Release 作业均通过。ZIP `DNF-85A-Server-win-x64-v1.0.11.zip` SHA-256 为 `C805C5320CC3FB6433CEAC4B373A81A0935BBFF07B57BD139B1DCDD55F9EC617`。下载包 `VERSION.txt`、`--check-runtime`、Server/Data/dproto85 五项文件和 Run 四项组件已回读校验。文档同步提交不改变该发布包。
- 2026-12-28 · 续接剩余反馈。表 D3:H160 现存 13 个空修复日期：#8、11、18、19、21、28、59、60、61、74、75、76、80。#54、73、77、78、79、81、82、83 日期为 2026/12/28；#82/#83 回填时由本机写入助手曾硬编码 2026/12/15，后已更正并回读。#54/73 按用户授权已更新记录但尚待原版客户端实测。
- 2026-12-28 · #28B。NativeDailySchedules.EventDungeonOpen 对 [event dungeon] 活动本不再强制读取过期活动日期；南部溪谷、远古副本等普通日程门仍保留。NativeOrdinaryHellMapSelfTest 在隔离 PVF 为 3500–3502 恢复 WDM 入口，并将 DGN 日程结束日期置 2020，2031 运行时全部实际入场、选首领房、通关及奖励回执通过。标签 event-open，Release 0 警告 0 错误；日志 _tmp/vm-fixes-1215/event-open-{build,normal-hell-maps}.log。腾讯 #28 已补 F，G 空，因为反馈名单其余副本和原版客户端仍待验证。原件 _tmp/vm-fixes-1215/C1228-28B。
- 2026-12-28 · event-open 单项专项之外复跑第 11 项：Release build、dimension-rental、effect-bonuses、party-dungeon、inventory、wire 全部退出 0。日志 _tmp/vm-fixes-1215/final-residual-{build,dimension-rental,effect-bonuses,party-dungeon,inventory,wire}.log。网吧合同等级、重选收回、到期、权益刷新及组队协议回归通过。#11 尚有玩家所述具体机器/图标实测缺口，未伪造修复日期。
- 2026-12-28 · #11 回归复核：dimension-rental、effect-bonuses、party-dungeon、inventory、wire 均通过。腾讯 F 列同步了租赁归还、祝福卷和组队结算的验证范围，G 保留空白；玩家报告的网吧特权1/4具体显示效果及组队场景 7455 实际掉落仍需原版客户端实测。
- C1228-28C，续查 #28。更正 28B，旧夹具实际复用了 2011 起点为结束时间，2031 仅调用布尔判断。配套 0x80AA580、0x80AA606/0x80AA722 与 daily_schedule_manager.cpp 要求 554 状态 2/1/0，单人和组队原先绕过全部活动日程。补 2020 实际到期、未开始和未恢复入口的断言。swamp-window-red -Tests normal-hell-maps。
- swamp-window-red 确认旧逻辑允许进图但当前活动列表没有 3500。NativeDailySchedules 按 PVF 代绑定世界地图，只对已挂入口且全部历史窗口都结束的活动放宽日历截止日，保留开场、星期、时间和重复活动开关；CMD16 复用同一结果。swamp-window -Tests normal-hell-maps,daily-schedule,party-dungeon。
- swamp-window 三项全过。隔离真实截止日为 2020-01-01，选角状态 2/0 唯一，三档首房、扣票、通关、重复评分唯一钥匙通过。2010 和 2031 日程断言、改开关/每日日程与旧代不变、领主塔及组队入口通过。#28 仅 F 已回读。仍缺原版游戏内按钮，未修改客户端。
- C1228-11B。VM 0x846FA30/0x8470030 默认 100 或指定 Word，0x8569CC0 普通除 100.0、0x84B8B50/0x854FDC0 塔和祭坛先整数除 100，cparty_boss_tower_reward_exp_runtime.cpp 与 0x855AEB0 事件 8 优先于 3，只有 type 12。现有代码写死 0。NativeVendingSelfTest、NativeRecruitmentSelfTest 加对照与双人 CMD46→35。pc-burning-red -Tests effect-bonuses,party-dungeon。
- pc-burning-red 自检局部名 rate 重名，修为 pcRate。pc-burn-red 两项复现，双人应加 702 实际 0 类型 0。配套 0x8470070 限 type 12，未将仅网吧会话标志等同账号契约。LocalStore、NativeClearRewardEvents 接入活动首参数，NativeSoloClearPlan 和 DeathTowerReward 区分倍率，NativeGameMasterCommands 区分省略和显式零，GM 表补用法。pc-burn -Tests effect-bonuses,party-dungeon,tower-settlement,blood-settlement。
- pc-burn 组队、塔和祭坛结算通过。新单人自检对照误用固定评级 0，基准由 GenerateMember 按评分查表。统一走相同入口，另断言未开活动时两组基准相等，保留原经验全额和倍率断言。pc-burn-verify -Tests effect-bonuses。
- pc-burn-verify effect-bonuses 过。补齐 #11 第四项，按 battle_field_die_mob_runtime.cpp:354 活动 22 用隔离 worlddroppcroom.etc 设置 7455 权重 100001，组队同帧掉落、拾取、对方重复拾取拒绝，保留活动 8 的双人结算。pc-party-coupon -Tests party-dungeon。
- pc-party-coupon 与 pc-diagnose 首房 1 级怪 1 只落 3055。配套 0x841D587 将怪物等级同时写入两个字节，0x8140F02 第一字节为 1 走战场表，0x841D92B/0x841D95F 事件 22 用生成器 5。保留首怪实际等级、掉落并断言无券，同一队伍后续房间追加首个非 1 级怪的掉落、共享和防重复验证，隔离随机流固定种子。pc-coupon-route -Tests party-dungeon。
- pc-coupon-route 编译时跨 await 的 Span 改为 Enumerable.SequenceEqual；pc-coupon-route2 party-dungeon 通过。两人所见 38 一致，后续房间 7455 仅一人入库，重复拾取 21，活动 8 两名队员结算均通过。腾讯 #11 F 已核对，未填 G。pc-final -Tests wire,effect-bonuses,party-dungeon 串行复核中。
- pc-final wire、effect-bonuses 退出 0，party-dungeon 换房后出现未标行号失败，继续 C1228-11B，备份沿用原件。C1228-21B 只加自检，暂不改实现。pc-lines -Tests party-dungeon,secret-shop。
- pc-lines 定位 624，洛兰随机路径可能全程无非 1 级怪。保留洛兰 1 级不出券验证，让已有 60 级双人 36 图承担完整正例，只有一人持有契约，另一人报告击杀，不调整怪物等级、断言或掉率。pc-quick -Tests quick-party,party-dungeon。商人预览扣款已复现。
- pc-quick 通过。原洛兰关卡和 36 图共用隔离活动 22 和普通表权重，以同一个 PVF 修改覆盖两种等级表，不让未开活动干扰负例。pc-tables -Tests party-dungeon,quick-party。
- pc-tables 两项退出 0，双人 36 图及四人结算均通过。#21 NativeSecretShop 分离 277 预览与通关营业，拒绝提前交易和登记购物，重开按角色减已购量。保留 GM 预览，不将 CMD294 单独当作通关。merchant-check -Tests secret-shop,party-dungeon。
- merchant-check 提前购买已拒，但重开余量断言失败。原来切商人会清空已抽列表，隔离配置是抽 1 件而非仅有 1 个候选。配套 0x83AE5C0 无重抽动作，按本局角色与商人缓存货单，关闭后不可读旧货，保留既有按物品限购。merchant-stock -Tests secret-shop。
- merchant-stock secret-shop 退出 0。验证 1004 无货、1000 关闭、1003 预览不扣款、通关后扣 30、重放及超限拒绝、关店后旧单拒绝、重开余量 1，德利拉单间使用和售卖通过。merchant-check 组队进图结算已过，未实测队员切换。#21 腾讯 F 回读通过，G 留空。
- #61 C1228-61E。虚拟机 0x856CEE0 全灭逐人调用 0x863A910，0x8558FC0 提前退出，cparty_dungeon_fail_runtime.cpp:77，客户端 0x5816D0 消费单字节体力。当前只对单人处理，组队全灭走取消选图。以 36 图两名 60 级角色验证 9999/10000 ms 及单人网吧豁免，party-weak-red -Tests quick-party。
- party-weak-red 复现普通和网吧均 100。NativePartyDungeon 全灭通知保留本局副本号，主动退出在移除成员前判断是否未通关；ServerHost 区分全灭和选图取消，复用单人体力事务、原副本资源和豁免条件。party-weak -Tests quick-party,party-revival,party-dungeon。
- party-weak 编译报旧重试日志引用单人 run，改为区分组队与单人并记录副本号。party-defeat -Tests quick-party,party-revival,party-dungeon,wire。
- party-defeat 通过双人全灭体力及通知断言，party-revival、party-dungeon、wire 退出 0。quick-party 后段四人翻牌未完成，冻结时钟尚未走到结算期限，在 943 行超时。精确时点验证结束后恢复单调计时，不改超时、库存与结算断言；另加同队重新选图后 CMD42。party-clock -Tests quick-party。
- party-clock quick-party 退出 0，同队全灭、回城重进 CMD42、网吧豁免、普通体力 10 仅一次 33、四人翻牌及落库均通过。#61 仅更新 F 并回读。NOTI33 是体力变化并非首领回血；VM 0x85570F0 允许 EPLP 复活，0x8557310 和 0x8553640 的额外地狱门槛 +898 初始化 -1 未见生效值，不推测新限制。客户端 0xA4D482/0xDAF733 写两短、0x9A9641 写目标短、0x557750 读目标与免费位，复活协议无需改。
- C1228-11C。NativeQuickParty.StartQuickPool 自行取 For，绕过 ServerHost 的 tutorialDropGenerator，导致 7455 测试权重端点随机。NativeRecruitmentSelfTest 增加匹配、重进、四人匹配共 3 次创建计数。quick-owner-red -Tests quick-party。
- quick-owner-red 复现三局只有手动重进 1 次经过指定生成器。ServerHost 给 NativeWorldSessions.QuickPartyDrops 传同一函数，仍取匹配池绑定的资源，生产默认 For 不变。quick-owner -Tests quick-party。
- quick-owner quick-party 退出 0，计数 3。只给隔离用例固定掉落流，正式服保持 NativeTutorialMonsterDropGenerator.For。双人收券、9999/10000 毫秒、个人豁免、回城重进和 CMD42、四人结算全部通过。
- C1228 批次静态止点。腾讯 D3:H160 回读，#11、21、28、61 更新 F，以上及 #8、18、19、59、60、74、75、76、80 共 13 条 G 仍空。#8 0x5847D0 以 UID 写 HP 缓存，配套 0x846CDB0 的 149 走 assault；#18 无尽祭坛 212 不是 BP，#19 0xBAE2E0 本地控制，均缺原版可用入口。#60 VM 0x84A0240→0x8579100 从 3–8 后查分类栏，0x849F190 消息头与现有 12 一致；0x585D80/0x5869C9 阵亡 UI、怪物回血需实机。#59 原包唯一 1 日券 10088964，db_collect_box.cpp:591 按到期日加秒，等待实际请求及 674。#74 7456 仅 86400000 ms 冷却、堆叠 1，无到期字段；NativeDailyItems、NativeDailyItemRules、SortInventory 未找到当前原包随疲劳清除的分支，需前后槽号、存档或日志。#75 418 的 AI 对技能 20 要求距离及可用性，22 要求连招，配套服务器无下招接口。#76 配套 0x835E40E 商品定义、0x85D82C0 结账类型，未找到分页指令。#80 npc/joann.npc 的 [golden commerce] 0 为客户端菜单，需点击时是否发 36/15/16。无实机依据不改客户端逻辑或虚构服务端响应。
- 本轮基线 2e4aec8。使用 _tmp/channel-delay-check/lock.ps1，dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore；dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/Script.pvf。日志 _tmp/vm-fixes-1215/<标签>-{build,专项}.log；swamp-window 的 normal-hell-maps/daily-schedule/party-dungeon，pc-burn 的 tower-settlement/blood-settlement，pc-final 的 effect-bonuses，merchant-stock 的 secret-shop，party-defeat 的 wire/party-revival/party-dungeon，quick-owner 的 quick-party 均通过。后续仅快速匹配接通指定生成器，未重复跑全量。最终 Release 0 警告 0 错误。隔离 Script.pvf 与 D:\网单\DNF\85A\DNF\Run\Script.pvf SHA256 均为 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7；paired.elf 与同步说明指定的 85A汉化客户端(再次伟大)/df_game_r 均为 C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68。IDA 两库和锁已释放。日常 Server/VERSION.txt 仍 v1.0.10，未部署、未操作正式存档或客户端、未提交推送。
- C1228-61F，#61/#75。腾讯表仍 13 项未填日期。配套 df_game_r 0x8677330 由 0x867741A 调祭坛 0x8559C50，仅置死亡、重复拒绝 18、全灭计时 10 秒；普通 0x8559AA0 才有 0→2 和清空人偶时间，见 cparty_death_runtime.cpp。NativeOrdinaryHellMapSelfTest 补 11006/11007 装药、召人偶、死亡、付币、拒绝第二只人偶。altar-bless-red -Tests blood-battle。
- altar-bless-red 11006 复现普通副本祝福自动触发。ServerHost 的 CMD40 分流保留祭坛复活币入口及人偶占用，普通副本仍沿用原祝福规则。altar-bless -Tests blood-battle,blood-settlement,inventory,party-revival。
- altar-bless 四项退出 0。11006、11007 仅 0 状态、扣币一次、重放不扣、第二人偶拒绝 7，超时回城或七轮结算通过。普通洛兰仍发 0/2、清占用，组队代付通过。腾讯 #61 更新 F 并回读，未将 #75 的 G.S.D 招式问题标为已修。
- C1228-80B，#80。VM 0x8400270 发完成绩/奖励后调用 0x8547D10(2)，计时器 21 等待 60 秒。0x84B4C20 队长选择广播、返回 1 或 3 秒。golden_commerce.cpp:1996/2066 以在线成员结果齐全为准。模拟端只设置 60 秒，不存在普通翻牌记录，CMD72 被忽略。NativeTournamentSelfTest 三路线结算后加 2/2 选择更新、主动返回、迟到与超时验证。escort-menu-red -Tests escort-rooms。
- escort-menu-red 原包 3054 已发奖但无返回菜单回执。NativeEscortRun 记录已发结果的在场成员、60 秒菜单和已提交选择，NativePartyDungeon 同步广播期限与 CMD72，ServerHost 在 481/34/35 发完后进入菜单。escort-menu -Tests escort-rooms。
- escort-menu 编译局部名 menu 重复，改为 escortNotice。escort-menu-solo 三线 1000/3000/60000 毫秒回城通过，未新增虚弱或邮件。追加原包 3054 普通组队、免费及付费货物、两份结果再放行、非队长 8、队长广播与回城重载。escort-menu-duo -Tests escort-rooms。
- escort-menu-duo 单人三图已过，双人测试等待邀请超时。新账号选项 6 默认 0x7fff，ServerHost 1424 检查非零拒绝邀请。按已有组队测试走 CMD197 明确接收组队邀请，保留原有回城及结算断言。escort-menu-invite -Tests escort-rooms。
- escort-menu-invite 退出 0。原包三图 73% 一封金币邮件，回城时点准确；双人 3054 实际加入、付费货物与免费货物、仅一份结算时不接受返回、非队长 8、队长广播、两人各一次 481 和回城入账均通过。
- C1228-80C，#11/#80。0x8400270 调 0x8569CC0、0x855AEB0，golden_commerce.cpp:1846–1877 的奖励明细含同网吧经验，模拟端 SettleEscort 缺少参数。NativeTournamentSelfTest 保留原包双人组，隔离副本参数同网吧倍率 1，双契约实际击杀后检验 35 及重载经验增量。escort-pc-red -Tests escort-rooms。
- escort-pc-red 旧双人测试在 554 等待 24 超时。手动时钟推进时服务端可能尚未注册计时，沿用单人验证的 439 同步，增加双人 999 ms 不提前回城断言，仍要求 1000 ms 两人实际收到 24。escort-pc-sync -Tests escort-rooms。
- escort-pc-sync 原包双人通过，隔离 3054 击杀后 NOTI35 应有同网吧 45、实际 0。按 cparty_member_state_batch026.cpp:335、cparty_clear_reward_runtime.cpp:368，NativePartyDungeon 复用普通副本判断，至少本人及一名在场队友同时符合；NativeEscortRun、NativeGoldenCommerce 透传至 ClearExperience，单人 ServerHost 明确 false。escort-benefits -Tests escort-rooms,party-dungeon,quick-party。
- escort-benefits 三项退出 0。原包和修改倍率副本均通过双人护送，修改副本真实击杀、NOTI35 偏移 29 与基础相等、回城读库经验增量等于各明细之和（组队子项不重复计入）。普通双人经验、快速匹配掉落和失败虚弱及四人翻牌也通过。腾讯 #11 更新 F，G 仍空。
- C1228-80D。配套 0x8406B6D 调 0x83FE750 逐座位比对车况，相差最多 1，golden_commerce.cpp:2279、2775 已完成会话保留报告。追加原包双人场景，先领 73% 的队长离开，队员报 75% 后改报 74%，检查存档、金额、重复与自动回城。escort-late-red -Tests escort-rooms。
- escort-late-red 确认 75% 被错误接受。NativeEscortRun.Leave 仅在首次结算前移除未生效的报告，结算后离队仅改变在场名单。escort-late-bound -Tests escort-rooms,wire。
- escort-late-bound escort-rooms、wire 退出 0。73% 先领奖人离队后 75% 冲突拒绝，74% 按 73% 一次结算、余下成员超时回城。腾讯 #80 F 回读相同，G 留空，未借用直接发选图请求的验证代替 Joann 首次点击。
- 2026-12-28 续接 C1228-61F/80B/80C/80D。基线 2e4aec8 加既有未提交工作，改动在 Runtime/ServerHost.cs、NativePartyDungeon.cs、NativeEscortRun.cs，Data/NativeGoldenCommerce.cs，Verification/NativeOrdinaryHellMapSelfTest.cs、NativeTournamentSelfTest.cs。各批原件位于 _tmp/vm-fixes-1215/C1228-对应编号。通过 _tmp/channel-delay-check/lock.ps1 串行执行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/Script.pvf，日志 _tmp/vm-fixes-1215/<标签>-build.log、<标签>-<专项>.log。最终构建零警告零错误。altar-bless 的 blood-battle、blood-settlement、inventory、party-revival，escort-benefits 的 party-dungeon、quick-party，以及 escort-late-bound 的 escort-rooms、wire 均过。未改旧 escort-cargo 覆盖世界地图的夹具，付费货物在现行 3054 验证。
- 复核隔离包与 D:\网单\DNF\85A\DNF\Run\Script.pvf 同 SHA256 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7，paired.elf 与同步说明指定 85A汉化客户端(再次伟大)/df_game_r 同 SHA256 C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68。#59 复核 0x8512780、0x8513FF0、0x8513BE0 和 collect_box_dispatcher.cpp:643–662，村庄状态与物品更新、回执和 674 顺序未发现新偏差。腾讯表 #11、61、80 只补 F，13 项仍待实测，尤其 Joann 146 初次交互、原图阵亡和 G.S.D 客户端选招。未改正式安装、客户端、PVF 或存档，未部署、提交或推送，日常 Server/VERSION.txt 仍 v1.0.10。
- C1228-11D，续查 #11/80 的经验叠加。VM 0x8556B70 用 Word 参数，0x8556C70 限多人且除 100，0x8548D30 返回 0，0x854EDC1、0x856ACE8、0x8400C21 各在击杀、普通通关、黄金之路给原 PVF 队伍权重加活动 24。cparty_exp_bonus_event_runtime.cpp、cparty_clear_reward_runtime.cpp:815–831/938、cparty_die_mob_runtime.cpp:89。NativeVendingSelfTest 补双人对照、单人不变、关闭和参数上界。party24-red -Tests effect-bonuses。
- party24-red 双人通关应 337 实际 270，击杀 18→18。LocalStore/NativeClearExperience 读取事件 24，TutorialProgress 和 NativeDungeonEconomyRules 加入浮点击杀权重，NativeDungeonKillStatistics、NativeSoloClearPlan 通关计算及组队子项保留双精度，NativeGameMasterCommands 和 GM 指令表约定 Word。party24-check -Tests effect-bonuses,party-dungeon,escort-rooms。
- party24-check 三项通过，双人洛兰击杀 18→23、基础通关 270→337、关闭复原及单人不变。追加独立黄金之路双人组，经 CMD176 实际开启 24，对照同 PVF 的未开组，验证击杀后结算与网吧叠加及读库。party24-wire -Tests escort-rooms,quick-party,wire。
- party24-wire 首轮编译 GM 起始名称为可空，遇测试包缺少该指令显式拒绝。party24-gm 的 escort-rooms、quick-party、wire 退出 0。隔离 3054 双契约和改版同网吧倍率，CMD176 开 24、实际击杀、两份 NOTI35 明细和存档经验相符；原包与活动关闭对照均过。原服默认未开，无需调整 PVF。
- C1229-60C，#60。VM 0x84A0240 在确认当前层 4473 和数量后才允许入场。首房 CMD37 二次验票和计次事务与普通入口的错误处理不一致。NativeDespairTowerSelfTest 追加隔离库拒绝写入、票和进度不变、禁止 30/虚弱、回城同连接重新选层。tod-debit-red -Tests despair-tower。
- tod-debit-red 复现 SQLite 19 直接结束当前处理。ServerHost 仅捕获 EnterTowerFloor 的 SqliteException，事务退出后按失败回城，不发送加载完成或自动重试；入场条件变动也先同步本次读到的角色。tod-debit -Tests despair-tower,tower-apc。
- tod-debit 两项退出 0。首房故障未扣票、未计次、未放行、未触发虚弱，原连接回城重进和后续正常扣票通过。含动态层、三次复活、超时回城、断线领奖和艾恩葛朗特。并非确认玩家当时遇到数据库错误。
- C1229-61G #61。VM 0x8677330→0x8434E90 state 12 虚表 0x87B9D98→0x843AEC0→0x843A120；0x843A1F1 核对有效期，清祝福、清人偶、恢复存活。boss_tower_typed_lifecycle_runtime.cpp:303。NativeDailyScheduleSelfTest 领主塔 3505 新增 2600020、两种人偶、重发旧死亡和再次真实死亡。lord-bless-red -Tests daily-schedule。
- lord-bless-red 复现祝福药已扣、仅状态 0 且出现失败结算。NativeBossTowerRun 保留已复活死亡帧序号，ServerHost 先处理 0→2、清祝福和占用，不写失败凭据。祭坛和领主塔共用 NativeRevivalPotionSelfTest.GrantAndUse，保留不同复活断言。lord-bless -Tests daily-schedule,blood-battle,inventory,party-revival。
- lord-bless 四项退出 0。领主塔 3505 使用 2600020 后死亡 0/2、复活币不变、重放拒绝 18，原先受阻的第二只人偶可用，再次真实阵亡产生唯一失败奖励。八层通关、两种祭坛、普通副本复活药、组队代付及物品事务通过。
- C1229-28D。配套 0x80AA580 与 infra/concurrent/timer/daily_schedule_manager.cpp:93 状态变更向全服发 1/0，选角才用 2。当前 GM 命令按选角刷新，关闭没有通知且抹掉已发状态。NativeDailyScheduleSelfTest 隔离将 3500 日程绑定 22，两个会话分别检查重复开启和关闭只更新一条 554。schedule-gm-red -Tests daily-schedule。
- schedule-gm-red 复现 3500 预期一次状态 1/36059，实际两次选角状态 2/0。ServerHost 改用与定时刷新一致的当前资源和增量计算，NativeWorldSessions/NativeDungeonPublication 在活动写入生效后通知同大区其他角色重读，按选角标识过滤迟到消息。schedule-gm -Tests daily-schedule,normal-hell-maps,escort-rooms,wire。
- schedule-gm 的 daily-schedule、normal-hell-maps、escort-rooms 均过。双连接 3500 日程发开 1/36059、关 0/0 各一次，重复开关不重发选角状态；领主塔日程、抉择之沼三档、黄金之路 CMD176 活动 24 叠加通过，wire 运行中。腾讯表 #11、28、60、61 仅更新 F 并回读，G 保持原样。
- schedule-gm wire 退出 0。C1228-11D、C1229-60C/61G/28D 基于 2e4aec8 与上批未提交差异。用 _tmp/channel-delay-check/lock.ps1 串行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/Script.pvf。12 项去重回归通过，日志 _tmp/vm-fixes-1215/<标签>-build.log 及 <标签>-<专项>.log，标签 party24-check、party24-gm、tod-debit、lord-bless、schedule-gm。备份与任务编号同名，回退时按看板从新到旧逐项检查差异。最终构建 0 警告 0 错误。未运行全量，日志既有任务 90001 超范围提示未改。
- 隔离 Script.pvf 与 D:\网单\DNF\85A\DNF\Run\Script.pvf SHA256 均 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7；paired.elf 与同步说明指定 85A汉化客户端(再次伟大)/df_game_r 均 C9AAF13C8BA3C2A3896347402DFE7D3FDB62D451AE21ACA97014610FAF232F68。#74 复核 chn_server_limititemusageinfo.etc 无 7456 重置或补给记录，未证实日切丢药。#75 G.S.D 的 d.key/g.key 与 20/22 快捷位一致。#60 按当前 PVF 100 层均为 4473 ×1，缺少实机 UI 和回血证据。其他客户端相关缺口延续前批。腾讯仍 13 项空日期；未操作客户端、部署、提交、推送或改正式存档，日常 Server/VERSION.txt 仍 v1.0.10。
- C1229-82B 用户要求以实际道具描述补足配套服缺失行为，明确 23 张同名强化券清当前史诗、一般任务与前置，690000372 清到 15 级史诗，均只发金币、QP；690000627、普通和随机券不清。EXE 0x593210 收 355 后按完成位更新任务和移除活动任务，0x56B700 收 415，NativeLevelTicketSelfTest 增加原包任务、回滚、重发和通知检查。ticket-quest-red -Tests inventory。
- ticket-quest-red 直升 15 后 101、97、金币、QP 全为 0。NativeStackableUseCatalog 按同名及直升说明解析，NativeQuestCatalog 按 NPC 可接条件迭代解锁前置，排除活动、转职及特殊功能任务。NativeInventoryStore 同事务落库，QuestPackets/WorldPackets/ServerHost 复用 355 并发 348、14、21。ticket-quest -Tests inventory。
- ticket-quest 存档检查通过，通知检查混入选角自身 348。按会话惯例先收完选角帧，仍严格要求使用后各一份 355 和 348。ticket-quest-sync -Tests inventory。
- ticket-quest-sync inventory 过。追加 41 份分类、普通和随机券不动任务与金币 QP、改名及直升说明热更新、旧代不变。ticket-quest-verify -Tests inventory,quest,quest-shop。
- ticket-quest-verify inventory、quest、quest-shop 全过，腾讯 #82 更新并回读。当前 41 份，2675388 和 10000915 仍缺资源。适用范围遵守职业和互斥条件，转职、功能解锁任务不由强化券代选。
- C1229-86。用户确认 GM、邮件、购买直接生效 1 天，旧背包卡手动使用。48 的 explain_48 全商城 20%，etc/premiumlist.etc 28 型 [cerashop discount rate] 20、[term] 1，当前 premiumlist_new 未列 28。cerashop_transactions_runtime.cpp:514 与 premium_mutation_batch026.cpp:120 采用生效中的最高比例逐行减整数折扣。NativeCeraSelfTest 追加 48 用例。card48-red -Tests premium-contract。
- card48-red 复现 GM 入包未激活。NativeCeraCatalog 识别 28 型，NativeCeraStore 在报价前统一单行实付，NativeGameMasterStore、NativeInventoryStore、ServerHost 处理 GM 和存量卡。card48 -Tests premium-contract。
- card48 新增优惠用例通过，后续既有 30050 台湾大师礼包断言失败，旧日志 permit-fix-premium-contract.log 同样失败；当前 30050 仅 2660012 霸王契约，保留断言。追加隔离商品表直接购买 48 与重复回执。card48-list -Tests premium-contract,effect-bonuses,limited-shop。
- card48-list 的 48 号购买、续期、余额不足原价但可支付优惠价、重放与到期验证通过，effect-bonuses/limited-shop 通过，premium-contract 整组仍在后续 30050 断言失败，未改旧断言。腾讯 #86 回读成功。现有背包卡使用 CMD44，EXE 右键是否发送仍待确认。
- 用户更新 Run 与同步服。隔离 _tmp/vm-fixes-1215/updated-1229，Script.pvf SHA256 8ED943FFDB6286B1FB9A42BE3A6B124094EDC6C1E0F1ED563DF2187DB78F5D08，DNFServer.dll 61F58A164E9742C2E6BAD877D92532F063725FE6DD9F69F68CA91567F3738730，paired.elf E1C483D81AF89F22B2A3A1313BA718FA987DD0139D839B05A8F7869593FE5F76。36 个条目变化，含 418 人偶、商城、任务，仍无 2675816–18 等新索引。重验 updated-ticket -Tests inventory,quest,premium-contract,effect-bonuses。
- updated-ticket 的 inventory、premium-contract、effect-bonuses 在构造 NativePvfResources 时均因 G.S.D 对话误报截断，quest 只读基础目录通过。C1229-PVF。quest_script.cpp:182 读取 7 个整数、ScanStr、尾标记。NativeQuestDialogs 兼容直接文本与原有 9+10，保留类型和尾标记校验。NativeMapAiCharacters 已支持两种名称。updated-dialog -Tests inventory,premium-contract,effect-bonuses,normal-hell-maps。
- updated-dialog 新资源 inventory、effect-bonuses、normal-hell-maps 全过，48 专项通过，premium-contract 后续 30050 已知旧断言仍失败。G.S.D 418 变更主要为直接中文文本。未替换客户端 DLL。
- C1229-84。新 VM 0x8691010/0x8691300 检查 17 级以下含 17，觉醒同账号需 >59；0x83CDE30 扣 2675816/17 后转职 20 或一觉 55，0x83CD980 补低等级职业史诗，0x83CDC00 礼物依赖当前包缺少的 [Jumping Gift]。EXE 0x7B34EF 写两个字节、槽 short 和 int，0x5610F0 错误 8/17/18。NativePvfFixture 仅在隔离索引给缺少的材料映射现有物品外形，验证不修改正式包。jump-red -Tests inventory。
- jump-red CMD656 空槽无拒绝。StackableUsePackets、NativeJumpingTicket、NativeQuestCatalog 和 ServerHost 实现扣券、等级节点和职业技能、史诗 QP 和角色同步。jump-use -Tests inventory。
- jump-use inventory 通过，两个隔离角色 2675816 20/3、2675817 55/19，当前存档和请求重发均验证。腾讯 #84 写明需玩家补 PVF 及礼包缺口。
- C1229-85。新版 VM 0x83B8FD0/0x83B92B0 判断既有选项或脚本标记，0x83B95B0/0x83B8E40 按等级累加权重，0x8576640 写低 16 位，0x83B9C40 回执。EXE 0x7B1A34 发 CMD659 两个 ushort、0x55BF90 读时装格及新选项。NativeAvatarSocketSelfTest 加隔离索引、EQU 标记、固定第一和最后一项、旧帧及事务回滚。hidden-red -Tests avatar-sockets。
- hidden-red 复现 GM 发放标记时装潜能为 0。NativeAvatarHiddenOptions 读取 2/3 池及神秘圈编号，NativeItemCatalog/NativeAvatar 在共用生成入口落库。ServerHost 接 CMD659，保留扩展高位、槽位及徽章；无有效池不扣料。hidden-change -Tests avatar-sockets,avatar,avatar-mail。
- hidden-change 发放断言通过，替换测试 PVF 时测试自身持有旧文件，Windows 提示拒绝访问。复用既有关闭初始资源后替换再读库的方法，avatar、avatar-mail 已过。hidden-reload -Tests avatar-sockets。
- hidden-reload avatar-sockets 通过。隔离补 2675818、101500533 的 [hidden option]，首发 1、热替换 63、空槽 22、SQLite 回滚重试只扣一件、重放拒绝、UID 与孔不变，原武器/时装开孔仍通过。腾讯 #85 已更新。
- 统一回归。新包已修复 G.S.D 直接对话、升级券、优惠卡、越级和时装潜能。updated-final -Tests wire,quest-shop,avatar-emblems，随后旧包核对同一版源码仍可加载文本引用。
- 2026-12-29 续接收尾，基线 2e4aec8 加既有工作区差异。C1229-82B 变更 NativeStackableUseCatalog、NativeInventoryStore、NativeQuestCatalog、QuestPackets、WorldPackets、ServerHost、NativeLevelTicketSelfTest。C1229-86 变更 NativeCeraCatalog、NativeCeraStore、NativeGameMasterStore、NativeInventoryStore、ServerHost、NativeCeraSelfTest。C1229-PVF 变更 NativeQuestDialogs。C1229-84 变更 NativeJumpingTicket、NativeQuestCatalog、StackableUsePackets、ServerHost、NativeLevelTicketSelfTest、NativePvfFixture。C1229-85 变更 NativeAvatarHiddenOptions、NativeAvatar、NativeItemCatalog、ServerHost、NativeAvatarSocketSelfTest。原件备份 _tmp/vm-fixes-1215/同名任务号，回退时从最后一批向前逐项比对，两个新增 Data 文件在看板注明。
- _tmp/channel-delay-check/lock.ps1 中串行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore 和 dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/updated-1229/Script.pvf。日志 _tmp/vm-fixes-1215/<标签>-{build,专项}.log。更新后通过 updated-ticket 的 quest，updated-dialog 的 inventory、effect-bonuses、normal-hell-maps，jump-use 的 inventory，hidden-change 的 avatar、avatar-mail，hidden-reload 的 avatar-sockets，updated-final 的 wire、quest-shop、avatar-emblems。旧包 _tmp/vm-fixes-1215/Script.pvf 866CC9D922740D0582D0D1CE950EEBD80240EB14CD23CA43F50F6329EA6B95B7 的 dialog-legacy-effect-bonuses.log 退出 0，验证引用格式未回退。Release 0 警告 0 错误。premium-contract 的新 48 号用例通过，后续既有 30050 失败，未改断言。未跑全量。
- 结束复核 Run/Script.pvf、Run/DNFServer.dll 与用户指定新 df_game_r 均与 updated-1229 对应摘要一致。对比新旧 G.S.D 418 的 minimum info 名称后至 speech on situation 前各战斗 token 一致；新 DLL 静态可见时装潜能界面相关记录，未运行、修改或部署。腾讯表 #82、84、85、86 日期回读为 2026/12/29，#8、11、18、19、21、28、59、60、61、74、75、76、80 仍空。#84/85 需玩家脚本提供 2675816–18，#84 缺职业礼包表，#86 原商城未上架 48，旧背包卡右键仍需实测。未操作客户端、存档、正式服务端（仍 v1.0.10）或 Git 提交/发布。
- C1229-11E：#11。新版 VM 0x8442540→0x8440A80→0x84409F0 与 pc_room_public_abi.cpp 均用 22 型固定 +5；当前物品 2660012 的说明允许高 5 级，实际穿戴按 premiumlist_new.etc 的武器组。新增 25 级角色购买 30050 后 CMD491 租赁，同连接降为 +2 后必须从 27165 降到 27164，旧快照不变。rent-weapon-red -Tests dimension-rental。
- rent-weapon-red 在隔离包霸王契约武器加成 5→2 后应租得 27164，实际仍为 27165。NativeDimensionRental 使用同一数据库事务查得的当前武器穿戴加成，异界租赁仍走原分支。rent-weapon -Tests dimension-rental。
- rent-weapon dimension-rental 已过，25 级角色原始契约租 30 级武器，改为 +2 后租 20 级武器。继续核对 wongwork_cuser_premium_mutation_batch026.cpp:97，_CheckApply 应先于装备和技能等级。新夹具只开放明天，检查今天租赁及明天重新读库穿戴。rent-day-red -Tests dimension-rental。
- rent-day-red 非生效日仍给 27165。NativePremiumContract 将穿戴和技能等级纳入同一个 [apply date] 过滤。rent-day -Tests dimension-rental,daily-coins,effect-bonuses。
- rent-day dimension-rental、daily-coins、effect-bonuses 退出 0，原包、缩小武器加成、仅次日允许越级、领取上限、换角色、在线日切与结束权益均通过。原包 22 型仍是 +5。
- C1229-59D，第 59 项。客户端 0x424BA0/0x424AE0 读秒，0x4213B0 剩余秒数为零视为失效。NativeCollectionBox 只判断存档日期、未判断使用时间是否已到最大日期，过期箱可能扣券后仍为 0。新增最大日期拒绝并原样留券。box-cutoff-red -Tests collection-box。
- box-cutoff-red 复现最大日期当秒仍回成功并扣券。NativeCollectionBox 新增最晚使用时刻判断，仅约束有限期券。box-cutoff -Tests collection-box。
- box-cutoff collection-box 退出 0。最大期限当秒返回 18，不扣 10088964，存档和期限不变。
- C1229-74C，#74。旧包和新版的 7456 均无主动清理日期；另查到客户端 0x9AE520 的普通 CMD44 携带原物品号，PlanStackableUse 对已换格物品未比对。NativeDailyScheduleSelfTest 在原包抽奖、65 格、双日切后验证旧 10000540 请求不能使用 7456。potion-stale-red -Tests daily-stacks。
- potion-stale-red 通知跨日后 7456 存在，但错误物品号触发成功、扣掉整瓶并将疲劳 61→21。NativeInventoryStore 在主背包普通使用入口对照正数物品号，保留 CMD513、宠物、传送及 GM 内部参数。potion-stale -Tests daily-stacks,inventory,dimension-rental,party-revival。
- potion-stale 四项退出 0，旧物品号拒绝 23，库存、疲劳和冷却不变，正常 CMD513 恢复 40，跨日、邮件和组队道具仍正常。腾讯 #74 F 更新回读。未证实单纯日切删除。
- C1229-61H，#60/61/75。新 VM 0x82AE8D0、0x8463590、0x84A2030，use_stackable_dispatcher.cpp 和 death_tower_stage_runtime.cpp。限制塔按 PVF [tower limit of stackable item] 判断，死亡塔额外允许 6500–6999，绝望/SAO 还允许 10086505/07，武斗大会拒绝 subtype 2。用 CMD44 保留拒绝回执避免客户端一直等待。tower-use-red -Tests despair-tower,death-tower,tournament-wire。
- tower-use-red 三项均复现，塔内 2600020 和大会 2600051 错误成功。ServerHost 用绑定的地图定义，经 NativePartyDungeon 传递至 NativeInventoryStore；以事务内真实格中物品按 PVF 和配套限制判定，不让拒绝请求设置祝福或占用。tower-use -Tests despair-tower,death-tower,tournament-wire,daily-schedule,blood-battle。
- tower-use 的 despair-tower、death-tower、tournament-wire、daily-schedule、blood-battle 全部退出 0。错误 19/255 不扣道具，既有领主塔与祭坛复活路径仍通过。未实测塔内血条、普通副本人偶选招。
- tower-follow -Tests wire,inventory,party-revival,daily-stacks 在跑，腾讯 #60、75 F 已回读，G 保持空。C1229-59E，#59。按一日券含义及原测试截止前一秒应成功的约束，拟在过期后从使用时起算，保留 PVF 有限期上限，未获额外规则确认。NativeCollectionBoxSelfTest 新增过期两天、一秒封顶、库存与 674 校验。
- tower-follow 四项退出 0，覆盖主协议、升级券、普通祝福药、人偶冷却与跨日、组队复活和售货机疲劳药。box-late-red -Tests collection-box。
- box-late-red 返回成功但剩余 -86400 秒，674 将发 0。NativeCollectionBox 有限期券从原到期日和使用时间中的较晚者起算，仍按 PVF 延长天数及最晚日期截断，永久券及异常存档规则不变。box-late -Tests collection-box。
- box-late collection-box 退出 0，正常叠放、重登、重复请求、异常存档、过期两天恢复 86400 秒、只剩 1 秒即封顶全部通过。腾讯 #59 更新 F，未将过期场景当成当前原包界面无变化的确诊。
- C1229-11E/59D/74C/61H/59E 收尾。基线 2e4aec8 加原有工作树，备份 _tmp/vm-fixes-1215/同名编号，回退时按编号的反向施工顺序逐文件对照。11E 改 NativeDimensionRental、NativePremiumContract、NativeRentalSelfTest，59D/E 改 NativeCollectionBox、NativeCollectionBoxSelfTest，74C 改 NativeInventoryStore、NativeDailyScheduleSelfTest，61H 改 NativeInventoryStore、ServerHost、NativePartyDungeon、NativeDespairTowerSelfTest、NativeDeathTowerWireSelfTest、NativeTournamentSelfTest。VM 0x8442340→0x8440820 先查空位再由 0x8442540 归还旧租品，满包 203 符合配套流程，未移除空位判断。死亡塔允许 6501 及 SAO 复活石 10086507 专项通过。
- 本批用 _tmp/channel-delay-check/lock.ps1 串行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore、dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/updated-1229/Script.pvf（SHA256 8ED943FFDB6286B1FB9A42BE3A6B124094EDC6C1E0F1ED563DF2187DB78F5D08，与 Run 一致）。日志 _tmp/vm-fixes-1215/<标签>-build.log 和 <标签>-<专项>.log，标签 rent-day、box-cutoff、potion-stale、tower-use、tower-follow、box-late。去重 13 项通过，最终构建 0 警告 0 错误，git diff --check 通过。未跑全量，保留原有任务 90001 提示与上一批 premium-contract 第 30050 项失败记录。
- 腾讯 D3:H160 再读，#11、59、60、74、75 已补 F，G 空仍为 #8、11、18、19、21、28、59、60、61、74、75、76、80。#59 未过期箱界面、#74 自然日切消失未复现，#8/18/19 本地控制、#21/28 入口、#60/61 阵亡显示和原图、#75 选招、#76 分页、#80 首次 NPC 交互、#11 实际掉落仍缺实机证据。两份 IDA 工作库已关，运行锁已释放。未操作客户端、日常服务端 v1.0.10 或正式存档，未提交、推送、部署、发布。
- C1229-80F #80。现用 Run 对比隔离包 SHA256 8ED943FFDB6286B1FB9A42BE3A6B124094EDC6C1E0F1ED563DF2187DB78F5D08 未变，VM E1C483D8…、DLL 61F58A16… 未变。golden_commerce.cpp:1364、2492、3063，monster_move_system.cpp:236–262，终房绑定和方向移动可以先后到达，车况允许挂起，动作 5 不能证明到达。NativeTournamentSelfTest 增 3054 先加载终房、报 73%、错向再正确方向的协议验证，原三档和组队保留。escort-last-red -Tests escort-rooms。
- escort-last-red 在前三档均通过后复现 3054 收到终房 37、548 先于最后 541 时漏结算。monster_move_system.cpp:369 启动包继续以当前房为准，NativeEscortRun 单独保留进终房前的货车位置，仅用于尚未确认的终点方向步。保留车 UID、队长、相邻方向、三个零值和重放校验。escort-last -Tests escort-rooms。
- escort-last 的 escort-rooms 退出 0，3054 先到终房车况 73% 恢复发放 36500 一封；错向不发，迟到重发不再发，原三档、付费双人组、离队和活动叠加均通过。旧 escort-cargo 用 golden_load 覆盖 golden_road，与现包 101 的实际方向相反，未改旧测试或正式包。
- C1229-80G。golden_commerce.cpp:3035–3088 明确 CMD548 为一次性车况，终点方向已提交时不应因加载丢失。NativeTournamentSelfTest 新增 3054 的 45→541→548→37，检查加载前无移动广播、无发奖，加载后按已报车况发奖一次。escort-loading-red -Tests escort-rooms。
- escort-loading-red 前四场过，第五场复现。NativeEscortRun 在 45 后 37 前仅接受移入当前终房的第一条合法方向，保留步骤并等待加载时正常发 476→30；结算仍需车况、终点步及加载三者。escort-loading -Tests escort-rooms,party-dungeon。
- escort-loading 的 escort-rooms、party-dungeon 全过。含加载中最后一步、车况、先收到 476/30 后一次发奖，原三档及双人回归。腾讯 #80 F 更新回读，G 未填，尚未把终点时序问题当成 Joann 146 首次点击未响应的原因。
- C1229-21D。#21 的 1002 材料兑换，secret_shop_data_runtime.cpp:268–294 取 GetInvenData，cinventory_front_runtime.cpp:543–579 先分类再快捷；NativeSecretShopStore 直接取最小槽。现包 etc/secretshop.etc 有 864 条材料行，均用 3300。NativeSecretShopSelfTest 隔离将实际 22163 兑换摆到洛兰，快捷 1、材料栏 601、要求 600，查报价、应答、重复购买和重载。shop-page-red -Tests secret-shop。
- shop-page-red 复现错误 10，足量材料被快捷栏 1 个遮挡。NativeSecretShopStore 用 FindDailyStack 复用分类栏优先和仅取一堆，保留锁定、扣料、入包和限购。shop-page -Tests secret-shop,daily-stacks。
- shop-page secret-shop、daily-stacks 退出 0，材料栏扣 600，快捷栏不动，293 回报余量 1，重复 95，重读装备一件、金币不变。腾讯 #21 F 已回读，G 仍空。排除护送材料，golden_commerce.cpp:1591 走 check_item_exist，cinventory_front_runtime.cpp:503 明确快捷优先，未改。
- C1229-61I #61/#80。golden_commerce.cpp:2213 和 1999 的 completed、result_ui_complete 独立于普通副本。TutorialRun.TryComplete 对护送总返回 false，PartyDefeatAt 及单人 DefeatDue 仍只看普通通关标记。NativeTournamentSelfTest 加 3056 结算后 CMD40、3057 发奖前阵亡和发奖后 CMD41、10 秒及 60 秒界限、双人先领奖成员迟到死亡。escort-life-red -Tests escort-rooms。
- escort-life-red 3056 发奖后仍收到 32 阵亡。TutorialRun.BattleEnded 合并普通通关和护送已发奖，用于 NativePartyDungeon、ServerHost 的死亡、失败及退出判断。仅护送发奖后另拒绝 CMD41，普通 EPLP 保留原版复活规则。escort-life -Tests escort-rooms,party-revival,quick-party,wire。
- escort-life 的 escort-rooms、party-revival、quick-party 已过。验证 3057 原版 60 秒回城和另场先阵亡后结算，10 秒不提前回城、41 拒绝不扣币，3056 与双人首领奖成员迟到 40 不产生阵亡。双人正常复活、重放、扣币回滚、组队虚弱及四人结算无回归。wire 在跑。
- escort-life wire 退出 0。基线 2e4aec8 加既有差异，_tmp/vm-fixes-1215/ 对应编号原件，按 C1229-61I→21D→80G→80F 逆序比对回退。80F/G 改 NativeEscortRun、NativeTournamentSelfTest，21D 改 NativeSecretShopStore、NativeSecretShopSelfTest，61I 改 TutorialRun、NativePartyDungeon、ServerHost、NativeTournamentSelfTest。_tmp/channel-delay-check/lock.ps1 串行 dotnet build src/Native85Server/Native85Server.csproj -c Release --no-restore、dotnet src/Native85Server/bin/Release/net10.0/Native85Server.dll --selftest-<专项> _tmp/vm-fixes-1215/updated-1229/Script.pvf，摘要见 80F。日志 _tmp/vm-fixes-1215/<标签>-build.log 和 <标签>-<专项>.log，escort-last、escort-loading、shop-page、escort-life 共 7 项去重通过。最终构建零警告零错误，未跑全量。既有任务 90001 提示、旧包夹具 escort-cargo 及 premium-contract 30050 的既有失败保留。
- 腾讯 D3:H160 回读，#21、61、80 仅补 F，仍有 #8、11、18、19、21、28、59、60、61、74、75、76、80 共 13 项 G 空。配套服活动 8 仍只认 12 型权益，未擅改 //pcroom 会话开关；#60/61 普通复活与 EPLP 不套用护送规则。日常 Server/logs/server.log 无新增实测；#80 首次点击、#21 客户端出现时机、#61 原反馈所在副本等实机缺口延续上轮。未操作客户端、存档及日常 Server v1.0.10，未提交、部署、推送或发布。
- C1229-REL12。用户授权 Git 提交、发布新版、随包公开 Run 中的 DNFServer.dll 并同步源码构建。main 与远端基线 2e4aec8，上一版 v1.0.11，Actions 运行编号 11。四件套仅 DNFServer.dll 更新，SHA256 61F58A164E9742C2E6BAD877D92532F063725FE6DD9F69F68CA91567F3738730。build.bat 分离旧缓存，tools/restore-dproto85.ps1 固定从 v1.0.12 提取客户端四件套，README 同步。_tmp/release-v1.0.12/before 保留构建脚本和文档原件。隔离导出暂存树，构建和包验证中。
- 隔离 build.bat 经 PowerShell 7→cmd→Windows PowerShell 5.1 首次失败，cmd 继承 7 的模块目录导致 Get-FileHash 不可用。两次只读 Get-Command 对照确认，build.bat 在 setlocal 内清除 PSModulePath，保留 5.1 的系统模块和完整校验，未改系统设置。
- C1229-REL12。服务端提交 797bcccb33ed4b57d50713ec7cb5dc7609d4e72f，Git 树 a87e369f8ee6c6012ade6e1aa902b62d6f693c60 与隔离导出一致。_tmp/channel-delay-check/lock.ps1 内从 _tmp/release-v1.0.12/source 运行 build.bat --ci 通过，使用经哈希验证的五个 SDK 文件和 Run 原有四件套。Native85Server.exe --verify-pvf _tmp/vm-fixes-1215/updated-1229/Script.pvf 共 412627 项通过，SHA256 8ED943FFDB6286B1FB9A42BE3A6B124094EDC6C1E0F1ED563DF2187DB78F5D08。核对 21 项白名单、VERSION、CHANGELOG、GM 表和所有组件，中文空格目录解压执行 --check-runtime、--selftest-secret-shop、--selftest-escort-rooms、--selftest-wire 均退出 0。日志 _tmp/release-v1.0.12/{build,verify,runtime,package-*}.log。未改旧夹具失败项，未跑全量及客户端。
- GitHub v1.0.12 指向 797bcccb33ed4b57d50713ec7cb5dc7609d4e72f。先推标签并上传本地验证包，核对草稿后发布；Git 直连 main 中断，复核远端父提交后用 gh api 非强制快进 main。云端 52468129546 Windows 构建从已发 ZIP 还原组件，windows-x64 与 release 均 success，仍为同一版 ZIP，附件大小 50682507 字节，GitHub 和本地 SHA256 均为 98C2F2AF1ED5A47F92214054AE53488D1C9C4EAB0ED8C8CEE31D250A4D8269C6。发布页和包内 CHANGELOG.txt 列明相对 v1.0.11 的差异与已知限制，v1.0.11 仍可下载。日常服务端仍为 v1.0.10，本次未部署或改动正式客户端、PVF 和存档。
