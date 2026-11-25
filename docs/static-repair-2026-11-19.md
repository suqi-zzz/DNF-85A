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
| Z 键及流心姿态限制 | 二阶段教程技能操作 | 未修正。 |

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
