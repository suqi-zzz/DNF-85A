# 2026-11-19 全功能静态修复批次

用户要求修复已报告问题后继续使用全部现有参考推进静态可完成的内容；本批次不启动客户端，不用逐项实机试错代替可静态完成的工作。前一批部署与用户存档保留，构建和隔离回归串行并使用运行锁。

## 持续目标与续做入口

持续处理所有能通过静态证据和离线回归确认的在范围内问题，逐一核实相关参考的适用性，直到参考无法支持进一步进展。先读工作区 `AGENTS.md` 和本记录，再核对 Git 差异与测试日志。记录每批改动文件、依据、验证结果、未解决事项和参考的局限，避免再次分析已证实的问题。

受支持的 PVF 设置从当前归档动态读取。新配置被识别、验证并发布后，新业务请求采用新快照。已开始的副本和已提交的账务保留原配置语义。EXE 决定的行为使用可用的现有入口，并记录规则归属。待证实的行为留作缺口。期间保持客户端关闭，验证使用隔离数据。

## 范围与证据

| 问题 | 当前入口 / 拥有文件 | 本轮进展 |
|---|---|---|
| 商城不能购买 | `NativeCeraStore` | 普通商品扣款和发货、无效输入、回执重放与回滚已通过离线验证。专属库存商品、服务、赠礼仍未完成。 |
| 装备不能卸下 | `NativeInventoryStore` | 空背包槽换出装备、锁定槽拒绝与保存已通过 12 职业的隔离回归。 |
| 拖技能播放升级音效 | `NativeSkillStore`、`ServerHost` | 删除拖动后的全量技能刷新。槽位保存和点数不变已通过 12 职业的隔离回归，实际音效待验证。 |
| 邮箱不能用 | `NativeMailStore` | 单件普通附件与金币的寄送、领取、过期、保存信件、重复请求与跨连接并发领取已通过离线回归。批量寄送、时装与宠物附件仍未完成。 |
| 女鬼剑教程对白不冻结 | `native_tutorial_dialogue_owner.js` | 已有暂停方案通过模拟生命周期测试，实际游戏表现未验收。 |
| 决斗场点击无反应 | 决斗场入口 | 未实现。 |
| 拍卖行不能用 | `NativeAuctionCatalog` | 工作区已有未接入的数据读取文件，挂单、检索与交易未交付。 |
| 扩展技能栏点击无反应 | 额外六槽的账号设置 | 定位到设置入口，界面问题仍未解决。 |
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
