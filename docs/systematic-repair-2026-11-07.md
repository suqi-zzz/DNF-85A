# 系统复核与实施记录（2026-11-07）

用户要求改为按完整流程核对 EXE、原生服务端与 PVF，先把可静态确认的实现完善，再统一实测。不得继续以零散人工测试代替完整流程核验；窗口仍由用户操作。本记录的“离线通过”不代表实机通过，更不代表整个模拟端完成。

## 当前运行与构建状态

运行目录仍是上一版 `C1F21C...`（20:54 部署）。用户 21:00–21:07 的会话已正常退出；这轮在再次确认没有客户端/连接后备份并停止了明确身份的服务端 PID15480，当前 `_tmp/native-session.json` 的 serverPid=0。新的修改正在离线完成，尚未部署，不启动客户端或请求用户逐项试错。

最近完整 Release 构建、原生 PVF 自测、真实加密 TCP 回环和兼容层真实回调测试通过；阶段证据保存在 `_tmp/tutorial-gate-validation-*.log` 和 `_tmp/tutorial-inventory-offline-validation.json`。编译 0 warning/0 error。库存与任务测试使用隔离数据库，运行角色库摘要保持原样。

## 客户端 reader 全编号映射

IDA 将 `0x93EC80`/`0x93ECF0` 的 opcode 错推为 char。汇编注册参数与内部 map 键均为完整 dword（`0x1150980`、`0x69D940`），导致原先反编译把 287 显示为31，混淆回调。已修正这些函数及 `0x93B000/0x93B020` 的类型，调用 `ida_hexrays.mark_cfunc_dirty` 刷新调用方缓存，保存分析数据库。仅改声明而不刷新会继续返回旧的截断伪代码。

完整初始化文本在 `_tmp/registry-full-0x*.c`。`python tools/audit_native_protocol.py` 将完整 opcode、客户端 reader、85A 原生 dispatcher 和当前主线 case 对照到 `_tmp/native-protocol-audit.json`。当前包含745个命令定义、282个客户端 ACK reader、392个通知 reader；这只是目录，不把有 case 算作业务完成。

已核对的实际消费者：CMD31 `0x576D20`、CMD32 `0x56BEA0`、CMD34 `0x57C580`、CMD44 `0x571DF0`、CMD48 `0x557CE0`；NOTI31 `0x5828E0`、NOTI34 `0x582DA0`、NOTI115 `0x5817C0`、NOTI170 `0x581A10`。CMD143 在 `0x137DAB0 → sub_93B000` 动态注册 `0x137DA00`，不能拿通知143的 `0x58C410` 作奖励 reader。

## 这轮已写入且离线通过的修正

1. 只发布/监听原生希罗克组3的36个频道，频道文本也过滤其他组。角色库新增独立 `native_realm(1,3,'siroco')` 归属；不改已有角色身份、物品和进度，不迁用其他工程数据。登录 ACK 按 `Inter_MonitorLoginOK` 在组3写 mobile-auth 豁免1；实际用户这轮本来就连接3/11，弹窗不是选错组，而是漏了这一位。
2. CMD143 奖励先发原生回调，再发清空/重建语义的 NOTI13 库存；原来顺序会让 `0x137D710` 给已发布的新物品再次加数量。`ItemGrant` 独立记录本次增加数量，不能使用堆叠后的总量；已覆盖原有7瓶+发1瓶→库存8/回调1。
3. BOSS 所在终点房清空后只发送一次空 NOTI31。保存真正已死亡 BOSS 的 ID/UID，按 CMD117 的 u16/u16/u32 读取并回原生 NOTI115，未知 UID 不成功。
4. 原生 `Dispatcher_ChangeTutorialFlag` 在首次 flag31 写入后调用 giveup_game，原来漏了这一副作用。现统一按 Area gate重新插入→USER_STATE0→完整四个u16 FATIGUE→疲劳加速→最小USERINFO返回原城镇。CMD42 同用此路径；原生模板的 base send() 为空，不发送虚构的成功ACK。
5. CMD48 真实装备槽请求扣减实际装备耐久并同事务保存，ACK后同步实际详细装备。CMD123 六个dword统计、CMD587 u16安全状态按原生规则读取，无业务ACK。加强角色创建、重复选角和删除的会话状态校验。
6. 客户端教程标识 `0x13781E0` 左朝向分支额外减去精灵宽度一半，右朝向只减15。兼容层仅在 `0x1378864` 的已核验 SHR/ADD 指令前清零临时 EAX，去掉这一额外补偿；不改怪物位置、Y、动画或其他绘制。签名 `d1e883c00f8d4dd08945e8`。实际显示待最终实测。

真实加密回环现已遍历八房、发药/消耗、扣耐久、终点清房与 BOSS ACK、flag31回城、首房主动跳过、CMD42从选图阶段放弃，并验证幂等和错误状态。不能只验证清怪/下一房就把整个教程算完成。

## 已推进的通用物品与任务基础

`NativeItemCatalog` 通过 equipment/stackable.lst 到实际定义，读取堆叠、耐久、职业、最低等级、分类和原生槽位。十二职业全部初始装备已核验。真实起始任务奖励1055×3、1004×3、100260012鞋子×1在隔离库存验证，鞋子正确为槽16、耐久20。CMD19 不再仅允许模板送的那几件装备。未知物品、缺定义和未核验分页仍拒绝，不能造默认资源。尚未覆盖 avatar、其他分页、全套成长/转职装备条件、通用货币限制。

继续跟进 `CUser::exchange_interspace → CInventory::move_item` 后确认，CMD19 主背包到主背包是 `SwapItemValues`，同种两堆也互换；它不是合堆或拆分 owner。已纠正旧的同种自动合堆分支，独立持久化回归验证3瓶与8瓶交换后仍分别为8和3，物品总量不变。发奖时的原生合堆由 `InsertNativeItems` 独立处理；不能因为 source_add_info 看起来像数量就给 CMD19 猜一套部分转移业务。

`NativeQuestCatalog` 解析完整3429项定义，读取职业/成长目标、等级、前置OR组（组内AND）、互斥、类型、初始九位计数、奖励原始字段等。当前基础资格检查明确排除尚未实现的时间/训练/称号/专业上下文；还不能把这个可接受列表当作全量 NOTI21 权威结果发布。

`WorldState.ActiveQuests` 保存实际20槽的 slot/id/trigger。CMD31/32已按嵌入的u16命令及u16任务ID绑定真实归属，检查重复、职业、等级和前置，事务接受/放弃。CMD4会从真实槽位重发，偏移22开始，每槽6字节。接受时需依赖发奖的任务目前明确拒绝且不改进度，待通用插入/回收事务接入，不假报成功。

CMD33 已按原生 reader 消费可选触发字节，支持原生直接允许的基础类型。九位计数按真实 `stQuestTriggerState_t` 处理；flags0减的是前两个物理u16字而非简单27位packed减1，第三字借位行为已有回归。条件归零不直接标记领奖完成。真实活动任务也用于 CMD191 type0 的 PVF dialog匹配，不伪造女剑任务4637属于教程10003。

CMD34 基础物品领奖现已接入原生 `questparameter.etc` 的难度权重、奖励经验/金币、等级差惩罚，以及 `GoldLimitByLevel.etc` 的携带上限。任务条件、倍率与选择项先校验，生成完整新状态后在同一事务保存物品、金币、EXP、等级/SP/SFP、QP/任务碎片和完成标志；ACK按真实 reader 写入 trigger type、EXP、reward type和完整17字节插入记录。普通装备 add_info 为0，堆叠/货币为本次增加量。包含条件扣物、选择/复杂奖励的分支仍明确拒绝，不能用基本奖励路径伪造成功。

起始女剑任务4634验证结果：156经验、1055×3、1004×3、100260012鞋子×1，并真实解锁4635；随后4635按难度P权重发936经验、10金币、10QP，角色升到2级。未通过条件的请求、重复领奖和装满56个装备格后的领奖均不能获得奖励。满包失败同时保留任务槽、完成标志、等级、经验、SP、QP和先尝试插入的两种堆叠物品。真实加密回环也通过了CMD31/32/33/34及持久化重载。

经验/成长抽出共用原生 owner：未转职角色按`CCalcCharacStat::CalcStat`将已舍入的0x52成长整数逐级相加，而非浮点总和最后舍入；跨等级50按原生边界发1 SFP，各级SP读取真实表。三级与五十级属性、一次跨49级的SP/SFP已有独立数值回归。普通转职/觉醒成长和自动技能升级仍须继续接入。

城镇CMD35已按原生7字节 reader读取X/Y/方向/context，在已核验的真实起始入口区域事务保存并发NOTI22，方向也从真实状态写入NOTI23/24。已通过加密回环及数据库重载；区域CMD36和通用城镇地图/NPC路由仍待下一步。

暂停证据进一步纠正：`0x1330E30`及对象+0x384 bit4属于动画对象，不能把旧日志中的`actors/mismatches`当作怪物AI/玩家输入已暂停。真正活动角色 owner 是 `0xABE980`，它遍历 group+12 的checked vector并调用每个角色的virtual+376(mode3/-1/0)，随后暂停另外两个全局timer。已纠正IDA的thiscall类型，并增加只读活动角色集合数量/是否包含本地玩家的观察，旧动画计数字段改名`animations`。这些观察未在新客户端运行，暂停问题仍未修复。

## 继续顺序与未完成项

- 扩展 CMD34 的条件扣物、选择/条件奖励、转职/技能/称号等类型，以及完整任务列表、NPC上下文与自动技能成长；基础物品领奖及回滚已通过上述离线验证。
- 通用任务依赖发奖与取消回收；原生 `inventory_slot_planning_runtime.cpp::erase_repeated_item` 只统计真实所属页，需按 owner 规则处理已有数量与残量。
- 普通结算 CMD46 当前已按原生可变结构读取并保存会话报告，但尚未发 NOTI34/35 或处理结算奖励。要对照 `CParty::SetPlayResult/clear_reward`、rank PVF 与 reader，不能把当前 case 当作结算完成。教程本地结束标志来自 NOTI31，之后仍需完整审查领奖及状态清理。
- 城镇 CMD36 区域衔接、NPC/后续地下城链。女剑原生 .chr 与 `character_dispatchers.cpp` 确认 start town17 SaintHorn；不得因看着奇怪强改成城镇1。
- 对白暂停仍未修复。实机日志证明 NOTI170 reader确实进入，原生Pause与timer也调用；旧bit4采样仅证明动画冻结，不证明AI/输入冻结。继续核对真正活动角色与控制入口，不能强写未知字段。
- 这轮实际请求中其他缺口还包括 CERA63、成员79、黑名单120、性能统计194/250/278、活动点数580。按原生owner判定业务/无ACK遥测/外部查询，不以填空包消除UNSUPPORTED日志。

下一阶段仍进行离线分析、实现和验证，不要求用户立即重建角色或重跑整段教程。

## 2026-11-08：PVF 代际、地图选择与城镇区域

当前仍未部署、未启动客户端；新实现继续在独立临时目录和隔离角色库中验证，运行库保留原样。

### 纠正怪物字段判断

交接摘要将 [monster] 的 enabled/position_x/summon_count/respawn_delay 命名直接当成运行时含义，判断为误解析，这个结论不成立。CMap::insert_monster 复制到 _mapMonster 后，CBattle_Field::add_monsters_current_map 确实用 enabled 决定相对等级、raw_08 计算等级，用 raw_10/raw_14 作为 specific/random drop count。故保留最终消费者的解释；不能仅按恢复出的字段名改成怪物出生坐标。已去掉怪物阵营表和 AI 表必须存在的内容门槛：原生 STAssignMonster::Clear 默认阵营100、普通AI，显式表覆盖默认值。

### PVF 更新和副本一致性

NativePvfRuntime 现在使用文件变更观察器和完整 SHA-256 内容摘要，取代只 hash 前4096字节。没有通知的情况下每30秒重新校验完整文件；正常通知或 metadata 变化触发下一次 Acquire 校验。复制时禁止同文件原地写入，仍允许编辑器原子替换路径；发布前后完整摘要验证防止混合快照。更新无效时不把新请求偷偷交给旧规则。

NativePvfSession 在 CMD15 选图时 retain 当前代际，整次选图/副本的地图、怪物、物品定义、奖励、任务对话、疲劳规则来自同一快照；回城、返回选角或断线释放，随后请求采用新代。最后一个读者退出才删除退休快照。并发 retain/release、运行中更新和副本退出后的切代已有隔离回归。

真实加密 PVF fixture 已覆盖：同一更新改变奖励数量、堆叠上限、怪物基础等级、角色成长属性、疲劳标记；保留文件长度和时间戳的替换；前4096字节完全不变、仅破坏后部被引用 .mob 的原地修改及修复；坏文件拒绝；已选副本继续读完整旧代。文件通知不是对客户端资源热更新的承诺：客户端仍须有匹配资源，本轮未做实机验收。

### 地图候选与入口

[map specification] 实际是 X/Y 后跟整组地图ID，不是固定三整数表。现在完整保留普通/Boss候选。起始地图来自地图 [dungeon]、[greed] 成对 area/direction 与 [dungeon start area] 的 width，按原生 insertStart(area,map) 查询。Boss没有显式规格时，从原生 Boss 类型、所属地下城、area 集合查找。

新房按 get_invade_direction 与 CMap::CheckEntrance 的方向位筛选；返回已访问房间先复用原 map/seed/怪物UID，不重新选图。迷宫 grid_type 用作目录选择键，不额外推定源房门必须满足另一套未见于原生 MoveMap 的位检查。地图 [time line] 内部也有 [type]，目录解析跳过该嵌套时间线，避免覆盖顶层地图类型。真实 fixture 给第二格加入61022和61023两个候选，确认跳过入口不匹配的61022并选择61023；原八房与往返回归继续通过。上述是静态协议/状态修正，不宣称原用户实机换房问题已解决。

### 城镇基础链

新增 NativeTownCatalog，按原生 .twn 读取区域类型、地图资源声明、默认权限及整组职业例外。例外权限独立于默认条件，所有 required quests 均须实际完成。不会通过任务未完成而伪造成功。

CMD36 reader 的旧 MSG 成员名有误导：GameWorld::move_area 实际接收 village:u8/area:u8/X:u16/Y:u16/direction:u8/gateVillage:u16/gateArea:u16。现按此读取并检查实际城镇/区域、角色等级和真实任务进度，同事务保存位置，普通区域发送 NOTI23→NOTI24，入口区域仅 NOTI24，不发虚构成功ACK。CMD35不再只允许创建入口区域；重新选角、教程返回也能为保存的普通区域生成原生区域通知。

加密回环已验证圣者之鸣号入口3→普通区域0、位置持久化、返回选角再选仍恢复区域0、缺女剑前置任务的艾尔文防线拒绝、未知区域拒绝且不改位置。当前不宣称跨用户广播、钓鱼/阵营/公会等特殊区域、城镇NPC业务或地图路线图完成。.twn 声明的 Sainthorn/Gate_Sainthorn.map 与实际 (r)/(f) 文件变体尚需继续追客户端/原生资源选择 owner，未猜一个文件作为默认。

### 暂停实体 owner 的新证据

IDA已确认女剑构造器 0x4AB710 安装主虚表 0x18E63AC。virtual+376 = 0x9EAEA0，virtual+384 = 0x1394AF0；前者将暂停类型写入实体+0x1A8（非动画对象+0x384），后者返回该整数。类型3暂停角色控制计时器并处理附属动作对象；sq_SetPause/GetPauseType wrapper 分别为 0x7CE250/0x7CE230。0xABE980 确实使用 group+0x0C checked-vector 调用该虚函数。证据导出 _tmp/ida-actor-pause-owner-20261108.txt。

仍缺运行现场的活动实体集合/本地玩家归属，不能把已观察到动画bit4或NOTI170进入当作控制暂停生效。未据此盲写内存或替换原生暂停逻辑。IDA在目标暂停后实例退出；经ASCII目录别名 D:\devtools\native85-ida（仅 junction 到本工程 _tmp）重新打开同一分析库，绕过MCP中文路径编码错误，当前 instance为 78af442c20d3。

### 通用装备条件与专业职业经验

继续沿 common/manager/equipability_helper.cpp 的 IsEquipable 核对，而非凭标签含义追加限制。[suitable job] 是偏好集合，原生穿戴 owner 检查的是 [usable job]。现补入账号绑定装备的 [maximum level]、[required skill]、[control index] 和 [expertjob only]；保持首个匹配专业职业条目的原生判断顺序。CMD19 在目的装备不满足条件时返回原生17/14，交换两边都先验证再落库。

NativeExpertJobCatalog 读取 character/expertjob.lst 对应 .exj 的 [expertness exp] 和 character/expertjob.etc 的 [expertjob level limit]。WorldState 保存真实专业类型/经验而非派生等级；GetCurExpertJobLevel 在恰好等于经验阈值时还要应用角色等级门槛。更新 PVF 后同样经验可得到不同等级，已加入实际加密PVF替换回归。专业职业获取/升级业务和相应客户端通知尚未实现，不能据此宣称专业系统已完成。

真实物品回归使用30201拳套（必需技能34）、10194账号上衣（PVF最高等级85）、22234炼金手镯（专业等级5）。人物上下文均为明确标注的隔离合成测试，不写入运行角色库。十二职业检查改为实际创建并加载各自初始技能后核验，不能继续给需要初始技能91的缔造者武器传入“无技能”上下文。装备没有 [durability] 时按原生 Clear 默认0，不强制要求饰品提供该标签。

2026-11-08 01:07 最新完整离线检查已通过：Release 0 warning/0 error，原生PVF/装备/城镇/任务/八房及真实加密回环自测通过，兼容层回调自测通过，运行库 dataUnchanged=true。证据为 _tmp/tutorial-gate-validation-build.log、_tmp/tutorial-gate-validation-selftest.log、_tmp/tutorial-gate-validation-compat.log 和 _tmp/tutorial-inventory-offline-validation.json；备份在 _tmp/pre-tutorial-gate-validation-20261108-010709。没有部署或启动游戏。当前仍有大量可静态推进的普通结算、任务、技能和通用城镇链路缺口，目标保持 active，尚未进入等待用户实测阶段。

## 后续离线推进：任务依赖、选择奖励与技能槽

### 任务依赖和收集回收

已对照 UserQuest::accept_quest、erase_repeated_item、CheckNeedItemList、delete_event_items 与 CUser::quest_action：

- 接受任务只按物品自己的普通分页统计已有依赖，排除快捷栏和已穿戴装备；只插入不足量。CMD31 的成功体现在包含实际 slot:u16/item:i32/add_info:i32 三元组，先回调、后发布权威背包，防止客户端重复加数量。
- 放弃任务按原生回收顺序计算实际删除，发 NOTI14 的绝对剩余数量或 -1 空物品，再发 CMD32 成功。已被消耗的依赖不再被假装删掉，也不把玩家锁死在无法放弃的任务中。所有成功删除和释放任务槽在同一数据库事务中提交。
- 完成 seeking/seek-n-meet 类型时，即使客户端计数已为0，仍验证服务端实际持有的物品/金币/胜点。计数检查不把多个堆叠简单相加；删除也保留原生快捷栏和分页的不同优先级。材料删除、奖励插入、金币、EXP、SP/QP和完成标志整体预演后原子落库；缺材料回17、奖励分页满回4，不丢材料。
- CMD34 对 type0/type25 在 EXP 后写真实删除记录（space:u8/slot:u16/count:i32），再写 reward type 和奖励。IDA已核对当前客户端 0x57C580 的这条分支；NOTI14 reader 为0x5A00F0。
- Stackable 没有 [stack limit] 时使用 STStackableScript::Clear 的原生默认9,999,999，不能拒绝真实任务材料3080。

NativeQuestDependSelfTest 使用真实任务201/物品3080验证发放、重复接受、已有库存、回收、缺物、满分页、收集领奖和幂等。所有角色等级/库存变体明确限制在自测临时库，不改运行数据。加密 TCP 回环现也实际完成创建男剑→隔离等级fixture→刷新角色表→接受201→NOTI14放弃回收→重新接受→CMD33→CMD34扣物/金币/完成持久化。不能把纯序列化单测代替这条生产 dispatch 回归。

### 类型化奖励和选择编号

NativeQuestCatalog 现在按 ScanRewardItems 读取包含 [job]/职业/转职/数量的完整奖励行，保留普通奖励、选择奖励和 collision 条件替换奖励。角色 GrowType 按原生访问器拆为低四位转职和高位觉醒，不再把打包字节直接当作转职。

普通奖励和选择项按真实职业/转职筛选；客户端 selected_reward 是筛选后列表的编号。任务28的原始表有24项，而男剑实际只有27516/27061两项，选择1必须发27061，不能发原始索引1的29961。错误选择回21且完全不改库存或任务；装备分页满回4并保留50个4033材料、EXP、金币和任务。基础金币是否存在按原生基础奖励表判断，再按实际交付的每个金币行及携带上限计算。

原生 PVF 当前有197条非空选择奖励表；本轮验证了实际任务28的完整选择/收集/回滚链，没有据此宣称所有197个任务的前置、事件和特殊奖励均已完成。collision 替换按原生 and/or 与已完成任务状态解析；当前PVF没有实际非空记录，这条扩展的运行效果仍未得到真实资产验收。邮件、特殊职业/觉醒/称号/事件技能、时间/每日资格等仍有缺口。

PVF 代际回归新增实际归档编辑：任务201依赖数量1→3，任务28某职业选择奖励数量1→2，确认更新后的库存计划/类型化奖励同步变化，旧副本读者保留旧配置。

### 技能目录和 CMD28

新增 NativeSkillCatalog，沿 skilllist.lst→职业技能列表→实际 .skl 读取主动/被动及原生 reform_ui_group_no 分组，创建角色和技能槽移动共用此目录。CMD28 reader是三个字节 tree/source/destination，成功回1/tree/source/destination（IDA 0x571A40）；失败保留原生错误码。移动只交换真实已学技能，不增加技能等级或扣改SP。

原生初始 skill_tree_index 为-1，客户端映射到第0棵；独立第二技能树尚未建模，不让tree1请求操作第一棵数据。普通栏0..5和198..203都是快捷栏；6..53/54..101/102..137/150..197按原生分组，138..149为不可按普通技能移动的保留组。新增角色按原生先找两排快捷栏，魔剑士job9创建时为连击栏保留0..5，遵守其原生移动限制。这里只修新建布局，不擅自改已有角色保存的自定义排列。

NativeSkillSelfTest 覆盖扩展快捷栏、源空反向交换、同槽幂等、被动技能拒绝、错误分组、不可用树及魔剑士限制；加密回环已实际将第0槽的已学技能移到198再移回，随后继续完整教程。新增归档变体验证 .skl 主动→被动修改后，实际 MoveSkillSlots owner 立即拒绝放入空快捷栏，而旧资源读者仍读取主动定义。

学习技能 CMD29 的 reader/批量预演/ACK 与 CanLearnSkill/SkillCost 已定位，尚未实现成功业务。后续须完整接入 required level/range、职业与觉醒适性、前置技能、SP/SFP及脚本命令数据；公会、退款、偷学和多技能树不能用普通学习路径假报成功。普通副本结算、完整任务列表和城镇NPC/路线/资源变体仍继续静态推进，目标未完成，当前不需要用户实测。

本批最终证据：_tmp/quest-skill-offline-validation.json；Release构建零警告/零错误，完整自测、加密回环和PVF实际归档修改回归全部通过。另用只读SQLite对运行库与010709备份的七张表执行全列/全行摘要比较（包括accounts.created_utc），确认完全一致。没有部署、启动客户端或进行实机验收；实验锁已释放。不能把该结果扩大解释为整个模拟端或全部任务、技能业务已经完成。

## 普通技能学习与退款（继续离线推进）

CMD29 已接入普通技能学习和 kind1 退款，不再只定位 reader。字段依据当前客户端0x56E520和原生 DisPatcher_BuySkill：tree:u8/count:u8，逐项 skill:u8/kind:u8/amount:u8；原生 amount=0 按1级处理。回调包含当前树、实际剩余SP/SFP、逐项 slot/id/最终等级和已保存指令标记；未实现自定义指令持久化，所以实际不存在的保存记录写0，不拿PVF默认按键冒充保存数据。

NativeSkillLearning 直接读取 .skl 的等级/间隔、SP或SFP表、前置技能、转职和觉醒上限及适性、偷学配置。按 ImportSkillScript 用基础转职最大等级修正脚本 maximum，并将非空费用表的末项补足；觉醒上限大于0时优先于基础上限。费用逐级累加后应用原生适性和偷学倍率。没有费用表不假报免费学习；正常角色也不获得未拥有的契约等级加成。旧任务355的真实完成标记可参与原生偷学资格检查，新任务 MissionList 路径仍未接入，不能据此宣称偷学系统全部完成。

所有批次在内存影子状态按请求顺序预演，后项可读取前项刚学会的前置技能；任何后项失败均不提交先前扣点、返还点或技能变化。成功后技能和SP/SFP同事务写入实际角色数据。学习不足等级/前置回18，不足点数回22，未知技能/不可退款回21，不可用树或公会路径不伪造成功。公会权限、PvP修正技能树和独立第二树仍有单独缺口。

退款共用真实费用和适性计算，先检查 .chr 初始/转职/已达到觉醒阶段的赠送下限，再检查已学习的后续技能依赖和专业职业赠送技能。减到0的可选技能从保存槽移除，回调仍报告原技能ID和等级0；免费赠送等级不产生可退款点数。NativeCharacterSkillGrants 解析真正的数字转职段，避免把 growtype name 当成技能段。首次觉醒主动技能按固定等级策略归一化下限，角色55级/一觉的真实GigaBlade下限为2级。全部十二职业已核验初始技能赠送下限，相关高级上下文测试明确为隔离合成数据，没有改动运行角色。

回归覆盖女剑DarkSlash的15SP逐级费用、新学Guard的20SP、等级和点数拒绝、后项失败回滚、普通退款、赠送下限保护、DarkSlash10→强化技能210的前置依赖，以及先退强化再退前置时SP/SFP分别恢复。真实加密连接也已在实际男剑已学技能上完成升级→退款→数据库重载，核对回调和点数守恒。PVF实际归档变体将费用15改7，验证旧代仍为15、新代两级为14；不写死技能费用。

已定位的独立道具退款 CMD424 还未实现：原生 town 状态要求、普通/PvP退款道具2660294/2660295、实际拥有量及逐级扣除均须进入同一个退款事务，不能套用CMD29制造免费道具退款。其客户端reader为0x573E10，分析导出 _tmp/skill-refund-reader-latest.c。普通副本结算、职业成长、任务列表、城镇资源路线和其他既有缺口继续保留，目标仍为active，不进入等待用户实测。

本轮最终证据为 _tmp/skill-learning-offline-validation.json，详细日志 _tmp/skill-buy-build.log 与 _tmp/skill-buy-selftest.log：Release零警告/零错误，完整离线自测、加密学习/退款和PVF改价回归通过。运行库七张表与010709备份再次逐列逐行比对一致，未部署、未启动客户端，实验锁已释放。这里证明的是本批已覆盖链路，不代表全部技能、付费/公会/PvP业务或整个模拟端完成。

## 道具退款与普通结算参数（继续离线推进）

### CMD424 道具退款

已将普通学习/退款提取为无数据库副作用的 PlanSkillActions；CMD29 在计划成功后提交，道具退款则在同一事务中同时提交真实道具扣除、技能变化和SP/SFP返还，不先调用一个已经落库的普通退款。

当前客户端0x573E10/原生 Dispatcher_RefundSkill 的请求为 item:i32/tree:u8/skill:u8/count:u8；成功体为 success/special/tree/point:u16/slot/skill/level/item:i32/count，共13字节。普通固定道具编号2660294是原生dispatcher约定，其定义、类别和背包分页仍从PVF读取，真实资产属于 [etc]。保留原生按所属分页优先、再查快捷栏的首个匹配堆叠规则，不因该堆叠不足而改用后面另一个堆叠。

赠送下限、后续依赖和专业赠送保护复用真实技能计划，但保留本接口的原生错误原因：下限/禁止退款回7，后续依赖回20，材料不足回22，无效数量/树回19。回调的SP/SFP类别依据实际技能，不能把技能槽编号当技能编号查类型。只在普通城镇状态处理；PvP道具2660295及独立PvP技能树业务仍未接入。

客户端成功回调会按道具ID自行减数量，因此先发成功回调再发布完整权威背包，避免提前同步导致再减一次，也修正多堆叠时客户端按ID搜索顺序可能不同的问题。SQLite提交失败返回失败包，事务回滚后保留已验证TCP连接；普通学习也加入相同数据库错误处理。

NativeSkillTokenRefundSelfTest 覆盖缺材料、真实扣除、赠送下限、后续依赖、首堆叠规则、快捷栏优先级、SFP标志和提交失败。数据库失败通过明确隔离的SQLite触发器模拟，测试结束只移除本轮创建的触发器。加密回环已实际完成学习→拥有道具fixture→重选发布库存→CMD424→提交失败→继续请求→重试成功，核对道具、技能、点数以及回调/库存顺序。所有合成角色、等级和道具均在自测临时库，不给运行角色补造任何物品或权限。

### 普通结算评级资源

继续追 CParty::SetPlayResult → set_play_result → 时间/评级 → SendResult → clear_reward → clear-state2/领奖计时器。尚未把普通结算业务接入成功路径，不能仅发NOTI34或空奖励包称作完成。

NativeDungeonRankRules 已按 importRankSystemScript 读取 etc/RankSystemInfo.etc：平均时间记录为 dungeon/party_count/五个难度列，时间奖励为顺序阈值/bonus对，评级阈值来自实际 [rank grade]。原生 getRankIndex 返回匹配的阈值分数，而 getNewRankIndex 返回0..8序号，已用明确命名 GradeScore/GradeOrdinal 分开；当前98分分别为90和1，低于10分分别为0和8。不能凭函数名把阈值字段当等级图片编号。

IDA当前NOTI34 reader0x582DA0消费首字节后，将实际rankPoint和timeBonus分别交给0xAD88C0/0xAD86D0；首字节在该reader中没有参与后续UI调用。完整导出 _tmp/settlement-reader-0x582da0.c。现有恢复出的原生平均时间getter只处理难度0..3，PVF第五列已完整保留供后续核对，不猜一个新的难度4消费逻辑。不存在平均时间时的0遵守原生缺键行为，不伪造平均记录。

评级资源基准和实际PVF归档替换回归已加入：阈值99→97、时间奖励0→4，验证新代采用修改值、旧代仍保留原值。当前教程流程没有因此被强行套入普通结算；普通地下城会话、服务端通关依据、整段计时、奖励准备/持久化和后续选择仍须继续完整闭环。

本轮证据 _tmp/skill-token-offline-validation.json：Release零警告/零错误，完整自测、加密道具退款、SQLite回滚后连接续接及PVF评级更新回归通过；日志 _tmp/skill-token-build.log、_tmp/skill-token-selftest.log。运行库七张表与010709备份全列/全行摘要一致，未部署、未启动客户端，实验锁已释放。目标继续active，当前不要求用户实机测试。

## 普通地下城资源、计时与结算记录基础（2026-11-08 继续推进）

### 世界地图与公共地下城定义

新增 NativeWorldMapCatalog，读取实际23个 WDM，并通过 .twn 的 [dungeon gate] 第一个参数解析所在区域的世界地图。完整保留同一副本的多条条件记录与内嵌 [in progress] 标记。第二整数目前保留为 ConditionId；原生 CWorldMap::set_world_map/hasDungeon 只检查有效 dungeon.lst 成员，客户端可见性消费尚须继续定位，不能仅按旧结构的 area_index 名称把它当地图坐标，也不能直接拿这列增加未证实的服务端任务限制。

新增 NativeDungeonCatalog。全部451个原生 DGN 的公共等级、经验倍率、固定难度、入场材料、队伍上限、门对象、完整迷宫序号、多个起点/Boss候选、普通/Boss/分层地图声明和任务连接已完成读取回归。任务迷宫按 GetAppropriateMaze 的“正在进行→已完成→普通”顺序产生单人候选；迷宫保留整个 DGN 中的原序号。普通副本的特殊玩法仍须自己的运行时 owner，公共字段可读不代表其玩法完成。

扫描真实资源时纠正三处过严假设：1x1城镇攻防允许 (-1,-1) Boss哨兵，普通坐标选图仍单独拒绝该形状；ScanFloat接受经验倍率的整数写法（实际20020为整数4）；僵尸模式的 [limit party count] 实际为8，不能以普通队伍四席为由拒绝整个定义。

教程现经公共目录和 NativeDungeonSceneLoader 读取，移除独立重复的 DGN 尺寸/坐标解析。普通洛兰1已离线验证两起点×两Boss共四种组合的真实地图候选、入口方向、怪物表、击杀和移动。其右上格不能直接向下走，测试必须沿真实门连接走左列，不能因为相邻坐标存在就把它当可通行边。

生产 ServerHost 的 CMD15/CMD16 目前仍是教程入口。普通入场、冠军怪、动态等级、掉落与完整领奖尚未开放；下一批必须继续接通这些业务，不能把上述资源/模拟房间验证当成完整普通副本上线。

### 整段副本计时

NativeDungeonClock 已接入实际 TutorialRun 与 CMD37。依据 CParty::dungeon_start、changeBattleDataOnMoveMap、check_allmember_loading、ClearDungeon，使用服务端单调计时，累计整次副本、扣除初次及每次换房加载区间，在确认通关时冻结。重复加载确认不能再次扣时；成功换房计数包含回访。此处只处理加载耗时，不宣称对白控制暂停已修好，也没有无证据地额外扣减对白时间。

手动时钟回归覆盖四种普通迷宫组合，初次加载5000ms、逐房加载2000ms均排除，逐房实际经过时间累计，通关后再推进9000ms保持冻结值。既有八房教程和真实加密 TCP 回环继续通过。

### 翻牌配置与最佳时间

NativeClearRewardRules 完整读取 etc/ItemDropInfo_ClearReward.etc 与 ItemDropInfo_Common.etc：六类分等级掉落概率、随机/指定类型权重、四类物品权重、六个稀有度阈值、五难度掉落/金币倍率、队伍金币倍率、200级物品/金币范围、金币浮动、翻牌费、空牌保底表与房间数概率缩放。MapMoves+1 是原生 clear_reward 的最终房计数；超过配置的房间数按原生零值规则，不补造一条最大值。评级新增 RewardBonusIndex（4..0/-1），与 GradeScore 阈值及 GradeOrdinal 保持分开。

NativeDungeonResult 从已确认清空的 run 和冻结计时生成结果，报告中的 ReportValue/ClaimedBossClear 不充当通关耗时。新增最佳时间 JSON 持久化与事务，按副本/难度分别保存；较慢/相同成绩不替换已有最佳，任务迷宫不改普通记录。隔离合成测试库中验证首次、重复、更快/更慢、不同难度、重载和SQLite写入失败回滚。测试专用成绩与角色均未写入运行库。

DungeonResultPackets 已按当前客户端 NOTI34 0x582DA0 与原生 SendResult/makeBestClearTimePacket 构造完整单人成员记录。该结果/最佳时间 owner 目前尚未由普通生产 CMD46 发布；应在真实奖励生成准备完成后接入，不能只发结算画面或空奖励当成功。

PVF实际加密归档替换回归新增：WDM1成员1→3、DGN1最低等级1→4、一级金币翻牌费100→77、默认首段概率9000→3333。新代采用变更，已选旧代继续保留原值；教程继续走公共解析器，未因新增普通目录破坏旧代隔离。

### 后续精确入口

- 普通入口：world/region/packet_dispatcher_world_business_043.cpp 的空业务字段 CMD15 → CParty::game_start；CMD16 世界地图成员检查在 dungeon/instance/dungeon_pvp_dispatchers.cpp。
- 选迷宫/坐标：pvp/battlefield/battle_field_select_helpers_runtime.cpp 的 GetAppropriateMaze，battle_field_set_grid_path_runtime.cpp；单人普通随机回退参考 PVF/legacy_datamanager/dungeon_move_select_providers.cpp。
- 奖励生成：PVF/data/item_generator_aux_drop_runtime.cpp 的 CClearReward，item_generator_drop_types.cpp 的 CItemGenRateTable；还须接物品生成率、稀有度/等级池及生成属性，不能用随手挑一件物品代替原生抽样。
- NOTI35 reader 0x58F0F0 已导出到 _tmp/clear-reward-reader-0x58f0f0.c：先21个i32经验分量（前4个之后插一个事件类型u8），再任务物品表、8槽普通牌、金币牌费i32、两组独立8槽牌、深渊百分比i32和末尾三个u8。原生 clear_reward 源与此对齐，旧注释的“18 EXP components”不能当包长度。
- CMD70/71：social/party/packet_dispatcher_group_business_043.cpp 的 Dispatcher_Card_Select_Right_State / Dispatcher_Select_Card；牌号/费用/容量副作用在 cparty_card_selection_runtime.cpp，实际插入与清空奖励对在 cparty_dungeon_clear_rewards.cpp。
- CMD72：dungeon/instance/packet_dispatcher_eplp_command.cpp，request:u8/command:u8。普通回城/重试有EPLP状态与商店校验，特殊教程分支直接 ReturnToVillage，不能统一回一个恒成功。PVF/etc/global_script_tutorial.cpp 的 IsGlobalTutorialDungeon 实际只匹配3506；当前10003不能套用这一状态豁免。
- 暂停补充只读导出 _tmp/dungeon-pause-static-20261108.c；NOTI170通过0x26531F3壳进入后续代码，仍需活动实体的实际归属证据。对白暂停保持未修复状态。

本批最终离线入口 tools/verify-native-offline.ps1 -Label dungeon-result-foundation，证据 _tmp/dungeon-result-foundation-validation.json、对应-build.log与-selftest.log：Release零警告/零错误；451项公共DGN、普通地图候选/计时/记录、原有全自测、真实加密回环、实际PVF更新均通过。tools/snapshot_native_data.py 在只读事务中比较所有表的所有列与schema（包括accounts.created_utc和sqlite_sequence），运行库保持完全一致。没有部署、启动游戏或重启正在测试的服务端；实验锁已释放。目标继续active，普通奖励链仍有可独立推进的静态工作，当前不请求用户实测。

随后刷新了全opcode审计（745条命令定义、282个ACK reader、392个通知reader）；CMD70/71/72仍明确标记没有生产dispatch。再次使用完整只读快照与010709基线比较，包括全部字段、表schema及sqlite_sequence，差异为空：_tmp/dungeon-result-baseline-comparison.json。下一步EXP入口已定位 PVF/legacy_datamanager/data_manager_init.cpp 的 mob_rewards_ 加载；get_mob_reward/BaseExpPenalty 在 PVF/data/data_manager_full.cpp；完整bonus经验在 social/party/cparty_boss_tower_reward_exp_runtime.cpp，参数源在 cparty_clear_reward_runtime.cpp::set_clear_reward_exp_parameter。需沿实际账号/事件/频道上下文计算，不能预置所有奖励分量或跳过真实资格。

## PVF include、全物品掉落池与 EXE 默认值（继续离线推进）

### 编译脚本并非全部固定五字节

全量扫描在真实文件 equipment/character/swordman/avatar/face/601570061.equ 暴露旧 Tokens 的错误：文件长438、B0D0头和CRC均有效，但存在一字节 DNF_TOK_INCLUDE(11)，后跟 STRING(7)+u32字符串索引。固定五字节切片会从该处错位并拒绝合法资源。原生 owner 为 PVF/common/dnf_lex.cpp 的 CompiledDNFLex::getToken / PushInputStream：展开 include，保存父文件游标，子流结束后继续父流。

NativePvfArchive 已按此实现真正的 include 展开，支持原生 include 子流的可选B0D0头，保留每个 token 的真实资源路径、物理字节偏移和原始编码类型；十六进制整数按 ScanInt/ScanFloat 的共同整数语义提供给类型化读者。共享 include 只在同一个不可变归档中缓存；缺文件、循环引用、未知token和截断仍拒绝，不转到其他版本资源。根脚本仍要求原生编译头。

上述真实438字节父文件在 include 后继续读到偏移423的 [equipment type]、[face avatar] 和最后的整数0，已加入回归。NativePvfFixture.ChangeAfter 改为依 token 的真实来源/偏移修改文件，不再假定“逻辑 token 索引×5”就是字节位置；目标属于子文件时明确要求修改实际子源。

实际加密PVF更新回归同时修改父文件最后一个字段与 equipment/character/swordman.lay 中的真实整数，验证新代展开新内容，旧代已缓存子流及父文件尾部都保持原值。所有改动只在临时合成归档内，原始/运行PVF未改。

### 完整物品等级目录与翻牌权重池

新增 NativeItemDropCatalog，按原生 equipment.lst→stackable.lst 载入顺序读取全部92,864项（装备72,143，堆叠20,721），保留 [grade]、[creation rate]、[rarity]、类型、随机词条和特殊怪物掉落标记。实际有4,387项声明生成率，2,716项为正权重；未声明生成率遵守 STItemScript::Clear 的0，不补造权重。Grade 是掉落等级，不等于 [minimum level]，真实物品22234分别为44和40。

按 CItemGenRateTable::generateTable 建立全部4类型×6稀有度×200等级=4,800个翻牌池，其中615个非空，实际覆盖2,308项物品。保留等级区间上界不含、等级/ID顺序、生成权重累积和 CMTRand 包含两端的 lower_bound 选择。真实相邻权重边界、首尾选择、全部非空池及等级0空池均通过回归。

分类不是互斥的：原生 MatchesDropType 使 recipe 同时进入type1/type3，creature类装备（type23..26）同时满足type2/type4；堆叠物始终先走stackable分支，不能把这条规则扩给宠物饲料等堆叠物。随机词条和特殊怪物掉落物品从普通翻牌池排除。需要纠正前期摘要的推断：CRandomOptionItemHandle::choose_item 在 disable_drop_ 时立即返回；CClearReward 构造器已经 set_disable_drop，因此翻牌不会走其后“低等级rarity2降到0”的分支，不能给普通翻牌另外降稀有度。

真实归档fixture给原本无生成率的30201显式加入41权重，确认新版物品池总权重增加41、条目增加1，并能按真实累计权重选到该物品；保留的旧池不出现该条目。只验证了输入目录与权重选择，尚未将这些条目伪装成已生成、已插入玩家背包的奖励。

### 装备解析与当前 EXE 默认值

修正称号类型为原生 [title name]→槽12，实际称号定义已纳入装备回归。STItemScript 的可用职业标志缺省为全0，与 suitable-job 默认全职业集合分开；没有 [usable job] 时保留空权限而不擅自授权。minimum level 的原生缺省是0，允许合法材料定义缺省该字段。

IDA 当前 EXE 确认 equipment-script clear 0x1570F90 在 +0x228 写85；ImportEquipmentScript 0x1572840 也从整数reader写此字段。参考Linux源码 STEquipmentScript::Clear 仍初始化70，因此主线缺省最高等级已按当前85A修正为85。显式PVF [maximum level] 仍覆盖缺省：加密归档中将账号上衣10194的85改50，实际 CanEquip 资格新代随之变化，旧代保持原判断。

证据导出：_tmp/equipment-script-owner-0x1570f90.c、_tmp/equipment-script-owner-0x1572840.c、_tmp/item-script-defaults-0x1548700.c。基类构造器确认 grade1、生成率/稀有度0、可用职业标志清零；未因为反编译局部变量名字推翻实际字段写入。

### 经验与后续真实生成链的输入归属

重要纠正：CDataManager::set_mob_reward 在 PVF/legacy_datamanager/data_manager_init.cpp 通过数据库 `monster_reward_ref(level,exp)` 读取基础怪物经验；它不是PVF经验等级表。不能拿角色升级所需经验或怪物自身经验倍率代替。当前已展开85A源树和本机“源码.zip”未附该游戏表；rednf-master.zip 的SQL候选只有第三方MySQL系统/测试文件，没有可据此导入的85A游戏经验记录。尚未因此给运行库补造任何经验行。

真实稀有度还依赖 CLuckPoint::GetItemRarity（PVF/data/item_generator_aux_drop_runtime.cpp）和 CParty::GetLuckPoint（cparty_clear_reward_runtime.cpp）；角色 luck_point 由 old_data/db/character/db_load_charac.cpp 从 charac_stat 读取。后续需接真实幸运点/掉落上下文、CMTRand独立流、指定奖励项、金币生成、生成物品属性、结算经验、翻牌及回城，不能把概率表/池可读等同于普通奖励链已完成。

本批最终证据 _tmp/pvf-equipment-defaults-validation.json（日志同前缀-build.log/-selftest.log）：Release零警告/零错误；全92,864项物品与4,800池、真实include与物品权重更新、EXE/PVF装备上限、现有全自测和真实加密回环全部通过；所有运行表及全列、表schema前后相同。没有部署或启动游戏，没有重启人工测试服务。目标保持active，仍继续可静态推进的生成和业务链，不请求用户实测。

最终另与010709原基线做所有字段、表schema和sqlite_sequence比较，差异为空：_tmp/pvf-item-owners-baseline-comparison.json；实验锁已释放。

## 原生翻牌选择、幸运点与背包归属（继续推进）

### 真实选择 owner 已从目录层推进到生成请求

新增 NativeMt19937 / NativeRewardRandom，按 common/manager/mt_rand.cpp 的 initialize/reload/temper 和包含两端的 bounded draw 实现。CClearReward 的五个独立流与 CItemGenRateTable 的独立流保持分开，seed及生命周期由调用方持有。自测用独立 MT19937 已知向量验证至第1248项、跨两次reload，并验证limit0仍消耗一个随机值及不同流不相互消耗。本实现尚未伪称已经绑定普通生产CMD46的全局生成器生命周期。

NativeLuckRules 直接读取 serverparameter.etc 的 [luck point]、rare/unique deduction与等级差表，保留文件顺序及原生“最大阈值>=输入”的查找。扣点gap只保留原生导入器保存的前三个第二列值11/6/-5，最后一对仍消费但不加入第四gap。CLuckPoint::GetItemRarity 使用真实成员平均幸运点、party rare/unique上下文和原生32位整数语义；GetTenThousandPercentage 的乘法及后续阈值修正按原生低dword保留，不擅自扩大精度改变结果。稀有度lookup包含阈值端点；unique阈值>999999时遵守原生清除该修正的分支。

角色幸运点目前没有生产数据 owner：原生 db_create_charac.cpp 的 charac_stat INSERT 没有显式设置luck_point，由数据库缺省值负责；db_load_charac.cpp 从真实列读取。NativeLuckContext 对缺失值明确报错，未给现有或新角色补造0。自测中的成员数值均为明确隔离的合成上下文，未保存到运行角色。

NativeClearRewardGenerator 已完成“随机/指定分支→分等级概率→难度加成→成员死亡惩罚→物品类型→幸运点稀有度→实际权重池→原型ID”的调用顺序，保留原生 standard_drop_rate/100 整数因子以及各阶段截断。输出为 CItemList::create_item 的真实输入请求，不把它冒充已经生成/插入的库存物品。当前PVF的kind阈值10000仍遵守随机上端10000可进入指定分支的语义。

NativeDungeonCatalog 新增 [item] 指定翻牌表，按 CDungeon::set_dungeon/get_clear_item 使用累计阈值、跳过item0、重复累计键保留首项及lower_bound(random+1)，超出表返回-2。当前451个原生DGN没有实际 [item] 记录；该可选分支通过明确隔离的定义和真实CRC/加密有效归档fixture验证，不能据此宣称现有普通副本已经有指定奖励。

加密PVF更新同时将第一档幸运点修正率3000→2500，并给DGN1加入1004/1055指定表。在同一组合成参与者和相同随机输入下，真实 CreateClearRewardGenerator 路径从旧代rarity2/旧原型切到新代rarity1/新原型；指定分支旧代空、新代请求创建1004。旧代数据和生成器绑定保持隔离。没有向运行背包发放任何测试物品。

### 修正真实背包分页

继续追 CStackableItem::make_item → CInventory::GetItemType → CSlotBoundChecker::init 后，发现此前把 [etc] 映射到233起分页不符合原生消费 owner。[etc] 是stackable subtype11，实际归category2消耗品页65..120，空快捷栏优先；233..288属于 [material expert job] 的category10。已修正标准堆叠子类的category映射，并补recipe等消耗品、专业材料及emblem分页；未核验的特殊子类和独立宠物背包仍明确拒绝相应业务。

CMD424原有生产查找逻辑复用修正后的真实所属页。退款回归改用65/66页槽并保留“所属页先于快捷栏、首匹配堆叠不足不换后续堆叠”的原生行为；另验证把道具放在233职业材料页时不能被当作合法退款材料。真实加密回环的库存插入、退款、失败回滚和连接续接继续通过。没有迁移或重排运行玩家库存。

### 下一步：实际 make_item 与结算事务

生成选择仍须接 CItemList::create_item 和 prototype make_item。已确认：ENUM_ITEM_CREATE_TYPE_DEFAULT=0（item_list.h），普通翻牌因此走默认创建；CreationParameter=1不是成品装备add_info，CEquipItem::make_item 会用 get_rand_int(0) 生成附加信息，ResetItemAttr、取原生耐久、设置封装/期限，并生成必要唯一ID。common/manager/server_utility.cpp 的 get_rand_int(0) 返回全局 ::rand()，与本轮 MT bounded-draw(limit0) 的语义不同，不能复用“limit0返回0”替代装备附加信息。

实际工厂入口为 PVF/data/item_list_pvf_runtime.cpp::create_item（virtual slot2）；属性在 item_prototype_lifecycle.cpp 的 CEquipItem::make_item / CStackableItem::make_item。生成后的pet/avatar需其独立库存owner，普通库存记录/协议也须携带真实附加信息、属性与期限；不能把现有简单WorldItem或全0尾部当作全部生成属性完成。

基础经验仍须真正的 monster_reward_ref 数据，幸运点仍须真实持久化缺省/加载依据。还有物品创建、金币/经验结算、生成奖励对、卡片费用/容量、领奖/持久化和回城等生产链工作；CMD70/71/72仍未开放成功dispatch。此批完成的是生成选择和实际数据更新，不是普通副本完整上线。

### 验证与长期实验资源

新增 NativeSelfTestWorkspace，记录每次自测的新GUID目录，成功后校验其绝对父目录、标记和重解析路径，关闭本进程SQLite池，再仅清理本轮拥有的临时树；失败现场保留。旧实验目录未批量删除。这样持续的真实PVF变体回归不会继续留下每轮数百MB的成功临时归档。

最终证据 _tmp/reward-generation-live-rules-validation.json（同前缀-build.log/-selftest.log）：Release零警告/零错误；随机流向量、真实PVF幸运点与生成选择更新、92,864项物品/4,800池、原生分页与退款整链、既有自测和真实加密回环全部通过。日志确认本轮临时目录已清理；运行库所有字段和表schema前后相同。未部署、未启动客户端、未重启人工测试服务，目标继续active，当前仍有可离线推进工作，不请求实机测试。

另与010709基线比较所有表、所有字段、schema和sqlite_sequence，差异为空：_tmp/reward-generation-baseline-comparison.json；实验锁已释放。

## 默认物品创建与真实库存记录（继续推进）

### 容量边界按保存的扩展码处理

追 CSlotBoundChecker::insert/init 后，纠正此前把所有普通分页当作56格的假设。WorldState.InventoryCapacity 保存的是原生扩展码0/8/16，分别对应每页40/48/56格；原生普通角色当前为0。NativeItemDefinition.StorageSlots 改为显式接收实际容量，插入、移动、任务依赖/收集和退款所属页查找均传角色状态；emblem固定289..351独立于普通扩展。

旧“满56格”自测没有证明未扩展边界。现在满页fixture按实际40+扩展值建立，增加0/8/16三种边界以及未扩展装备页第49槽拒绝且不改库存的验证。没有给运行角色补造扩展权限，也没有重排未知旧物品。

### CItemList::create_item 的实际默认流程

新增 NativeItemFactory，已接到现有任务/教程 InsertNativeItems 的新物品创建路径。普通装备的 add_info 来自原生全局 ::rand() 31位流，独立于上一批 CMTRand 五路选择流；NativeLibcRandom 移植GNU libc的degree31/separation3流程，以seed1的独立已知向量校验。创建参数1只作为原生工厂输入，装备make_item覆盖它为随机附加信息，堆叠物仍按数量保存。

工厂遵守默认create-type0：ResetItemAttr，PVF耐久，AttachType=[sealing]封装，usable-period/expiration-date编码，usable-period-after-unsealing的延后起算，stackable trade-limit高三位，以及原生装备类型mask指定的十字节标识（server_id/i32秒/ushort序列，序列到59999后归0）。本地standalone server_id1是单实例部署身份（native_realm元数据记录1），不充当账号/角色ID或业务奖励；工厂仍可显式构造其他实例/时钟用于隔离验证。

独立宠物/时装库存与随机词条创建owner尚未完成，工厂对这些分支明确保持未开放状态，未用普通物品冒充。默认create-type没有走受损掉落/污染增幅分支；后续其他create-type仍需单独接入。

### 持久化与客户端记录不再抹掉实例字段

WorldItem新增 AdditionalInfo、Attributes、SealState、Identity，随既有native85-world-v1 JSON保存。旧记录继续保留其原值/缺省0/null，未给历史装备重新随机属性或伪造标识。原字段Durability承载原生avatar_select：普通装备用耐久，限时实例则为编码日期；原型最大耐久仍从PVF单独读取。

NOTI13、NOTI14和详细装备信息开始发送实际附加信息、属性及原生字段；任务CMD31/34、教程CMD143回调对装备发送真实add_info，对堆叠物发送本次增加量，CMD34的末尾日期字段只对堆叠物写avatar_select，依据cuser_quest_reward_runtime.cpp::PutInsertedItemData。强化/附魔/随机词条等缺省尾部仍只对应本工厂实际创建出的普通无附加选项实例，未据此宣称高级实例全支持。

移动按 CUser::exchange_interspace 的普通包/装备分支调用真正交换owner，source_count在这些分支不作数量转移或装备seed校验。成功穿戴清封装，按原生owner处理解封后期限；正反交换都保留附加信息和标识。use_equip也检查PVF原型确有耐久，不把所有非零avatar_select一律当成可扣耐久的原型。

IDA ParseEquippedItemDetailList 0x5A3610导出 _tmp/equipped-detail-reader-0x5a3610.c；对照 appearance/equipment writer后确认compact记录的4是avatar-expansion负载长度，随后4字节是该负载，不是装备seed，故没有因字段名字猜测而改坏列表/最低信息。

### 实际事务与配置更新证据

NativeItemFactorySelfTest验证默认装备的独立随机附加信息、PVF耐久、十字节身份、封装、trade-limit bit、编码期限、JSON往返及NOTI13/14和回调字段。角色、原型变体、时钟/实例17均为明确隔离计算上下文。

真实任务4634在隔离数据库中创建100260012靴子，CMD34回调seed与落库/重载一致，穿戴后seed/身份保持。真实加密TCP回环也实际收到对应seed，并验证在character_world_state提交阶段注入SQL失败时，经验、任务标志和新物品整体回滚；生产QUEST_FINISH捕获SQLite错误返回失败，同一已验证连接上移除本轮fixture触发器后可以重试成功，未关闭服务来掩盖错误。

真实加密PVF归档更新增加/修改耐久、封装、期限和交易次数设定：靴子耐久20→31、封装状态0→1；HP道具设3日期限及5次trade-limit。相同隔离随机输入下旧/新装备seed相同，创建结果的PVF字段按新代变化，旧代保持旧值。所有归档变体仅在本轮临时目录，运行PVF未改。

本批最终证据 _tmp/native-created-item-transactions-validation.json（同前缀-build.log/-selftest.log）：Release零警告/零错误；原生容量、物品创建/字段、真实任务提交/失败回滚/穿戴、加密回环、PVF实际修改与已有全回归通过；成功自测临时树已按本轮标记清理。运行数据全列/表schema前后一致，未部署、未启动客户端或重启人工测试服务。

目标仍active。尚需普通副本生产入口/生成奖励对/金币与经验、真实monster_reward_ref与luck_point初始化依据、独立pet/avatar与随机选项/其他创建类型、卡片和回城等后续owner；初始角色装备的完整新建工厂链也尚须独立审查，不能把历史缺少附加信息的记录自动随机改写。当前还有可静态推进工作，不请求用户实测。

最终另与010709基线比较所有字段、表schema和sqlite_sequence，差异为空：_tmp/native-item-creation-baseline-comparison.json；实验锁已释放。

## 2026-11-08：经验公式、成品入包与击杀计数

### 经济公式与PVF更新

NativeMonsterRewardTable只读加载已有SQLite的monster_reward_ref，保留显式0及内部缺口，仅按当前85A原实现延伸最高等级以上的未配置尾部；缺源不创建文件，不拿角色升级经验/PVF倍率代替基础经验。NativeDungeonEconomyRules从当前PVF读取队伍、难度、评级和结算倍率，复现原生等级惩罚及金币整数阶段/双重倍率/libc闭区间浮动。后续对照`PrepareGoldRewardReference`和`CClearReward::generateSpecificItem`确认其将`get_member_count()`原值写入后直接索引`party_member_drop_bonus_[member_count]`；该原生数组只有4项，四人索引越界。模拟端保留可证的1..3索引，并明确拒绝4人金币准备，不将其擅自改为`count-1`或补造第五项。

NativeClearExperience需要真实owner显式传入23个会员/队伍/事件/死亡上下文，产生21个NOTI35分量及独立实际总EXP；party显示分量不重复入账。uint32与binary32缩放保留原生有效位后截断。尚未宣称金币/经验生产入账完成。

加密PVF变体把common金币一级基础19改39，固定原评级上下文和libc输入的金币计算26→55；修改难度倍率1.7→2.5使相同隔离基础参考上下文1020→1500，并验证评级倍率0.2→0.4。旧代归档、计算器和已选副本继续保持旧规则。monster_reward_ref的测试行明确标记ISOLATED SYNTHETIC，只在本轮临时目录验证公式，未进入运行库。

### 已生成物品保持其原实例

新增LocalStore.TryInsertPreparedItems，独立于任务现有按数量创建helper。它接收已执行make_item的WorldItem，保留装备add_info、标识、耐久、封装与属性，不再次随机创建。按原生CInventory先查快捷栏首个同ID堆叠、再查所属分页；首个匹配堆叠超过整笔容量即拒绝，不拆分去其他堆叠。新category2先快捷栏再所属页；其余普通类别先所属页再快捷栏。保留实际0/8/16容量。批内后项失败返回原状态及空回调，不暴露半份计划；本helper尚不等于生产领奖事务。

_tmp/native-prepared-items-economy-live-validation.json：Release零警告/零错误、全部现有自测及真实加密TCP回环通过，运行库所有字段/schema前后一致。未部署、未启动客户端或重启人工测试服务。

### 击杀统计接真实run

依据cparty_die_mob_runtime.cpp、BattleData及checkMoveMapHackCnt，新增NativeDungeonKillStatistics并接入TutorialRun有效死亡和成功换房。APC角色5..8映射0..3；角色1/3单独计数，其他角色累计普通候选。只有通过PVF每房上限的普通候选增加金币权重；EXP保留全部有效击杀。金币投影保留原生低16位。重复/无效死亡不累计，换房只重置本房候选而保留总数。APC Boss8同样进入已死Boss记录。

NativeDungeonKillRules从serverparameter读取[max monster drop per map]，非零地图[max monster count exception]优先；缺标签时的0来自原生clear默认，未硬写现有地图上限。地图规则与run一起固定在所选PVF代际。真实原生归档没有这两个可选标签，因此隔离更新fixture同时扩展真实字符串表、保持旧索引并加入标签，再以有效CRC/加密归档核验新代读取及旧代隔离。_tmp/native-kill-reward-counters-validation.json记录完整构建、自测、加密回环和运行库不变验证。

### A21参考核查与剩余工作

已按用户回复核查86S4A21数据库、安装源码及两个原始源码包，见docs/a21-economy-reference-2026-11-08.md和_tmp/a21-economy-reference-inspection.json。A21基础经验为源码固定数组，不是原生monster_reward_ref；库中没有角色luck_point，账号幸运星/赛丽亚幸运值不能充当该字段。未迁用A21运行数据。

目标继续active。普通副本CMD15/16生产入口仍只开放女剑初始教程10003；普通奖励准备、真实基础经验/初始幸运点、金币/经验入账、完整NOTI35及CMD69/70/71/72、领奖持久化/回城尚需接通。对白控制暂停也未因此修复。当前继续可静态推进工作，不请求用户逐项实测。

## 2026-11-08：完整结算展示与普通选牌状态计划

复用当前EXE 0x58F0F0、0x55C480、0x557000及原生clear_reward/SendEachCardInfo，新增DungeonRewardPackets：完整NOTI35的21项经验、第四项之后的event字节、15字节任务物品记录、8槽普通牌、真实费用、两个独立8槽分组及深渊/队伍/死亡尾部；CMD70成功体的8个u16权限；CMD71两字节请求和完整8行归属成功体。空展示NOTI35 body为121字节。不存在成员与真实零金币卡片保持不同编码；装备add_info保持成品随机值，堆叠add_info为数量。

本轮重新从IDA汇编检查0x1377240：它检查客户端运行模式/等级，不消费packet字段，不能把NOTI35前的调用误认作额外ACK字节。Hex-Rays对该小函数返回None，已直接按汇编确认，没有据此修改EXE或重新创建分析库。

NativeCardReward.Preview沿_makeRewardItemInfo使用真实成品入包预检，容量失败只清除返回pair中的物品、保留金币；不改实际库存、不再次生成物品。调用者后续必须保存这个已清除的pair，不能展示时丢弃而领奖时恢复。

NativeDungeonCardRound沿CParty::SetCardNumber/HaveAlreadySelectedCard/IsCompleteCardSelectOfMembers/CheckRecvFromAllMember和TimerCardSelect实现不可变状态计划：只从已完成run进入phase2；真实四席接收屏障；score→3、rights→4及4000ms deadline；普通/付费两组位置归属、首占与重复检查、余额/实际费用；付费时真实容量预检和显式事件上下文；全部选择与屏障共同到5；超时按card/member顺序只补普通牌，绝不自动买付费牌。奖励归生成时的成员，点击位置不重抽。ChampionBreak state9保持独立，未套用普通逻辑。

隔离回归验证两个成员重复收包不能冒充另一席、余额不足不改归属、碰撞/重复不扣费、原pair与卡位分离、两组完成后的屏障、未到期不超时、超时不买付费牌、只有一空装备页格时的双格要求，以及明确溢出事件上下文保留物品交其邮件owner。所有费用/余额/成员排列只在标明ISOLATED SYNTHETIC的上下文中使用，没有向运行玩家授予资格或财产。

证据：_tmp/native-clear-reward-protocol-validation.json、_tmp/native-card-round-validation.json及各自build/selftest日志，均为Release零警告/零错误、完整现有自测及真实加密TCP回环通过，成功临时目录按标记清理。运行库全列/schema前后一致；另与010709备份的完整比较也无差异：_tmp/native-card-round-baseline-comparison.json。全opcode审计已刷新，生产CMD70/71/72没有dispatch的状态保持真实。

**未完成边界**：完整包编码和选牌状态计划已通过离线验证，但没有把它们接成生产恒成功dispatch。NativeDungeonCardRound返回的Round与ChargedOwner还必须在同一持久化事务中提交后才可发回复；它当前没有数据库receipt/schema或可恢复序列化DTO。直接JsonSerializer.Serialize该类的internal属性不能当作持久化实现。下一步需实现按真实run/成员绑定的准备、扣费/状态、领奖/重放事务，并保留已生成WorldItem，不得用InsertNativeItems重新创建翻牌装备。EXP应按原生先在准备后、选牌前入账，不能只在领奖时入账；普通入口和实际基础EXP/幸运点owner仍未完成。对白暂停、独立宠物/时装/随机选项和完整转职成长也仍有缺口。

目标继续active；当前仍有可独立推进的源码工作，无须用户此时逐项实测。没有部署、重启运行服务或启动客户端。

## 2026-11-08：结算准备、扣费与领奖的真实持久化事务

上一轮为实际进展。本轮新增Data/NativeDungeonClearStore.cs并继续保持普通生产入口关闭，没有用离线绿色结果替代客户端验收。

### 实例、PVF与序列化绑定

TutorialRun现有独立InstanceId；NativePvfArchive.ContentHash在只读文件句柄上计算完整SHA-256并保留原游标，已加载场景记录ArchiveHash。准备必须匹配已完成run、冻结耗时、DGN/任务迷宫属性和同一PVF内容。结算持久化记录使用真实run标识，不能因重新传输另抽一份物品。换代后不能用新归档解释旧记录。

NativeDungeonCardRound新增显式NativeCardRoundSnapshot和Restore校验，保存四席、两组归属、接收位图、阶段与截止时间，不直接序列化internal属性。选牌状态的Json重开已由实际LocalStore验证，成品WorldItem的随机附加信息、封装、属性、耐久和标识继续由原记录保留。

LocalStore新增native_dungeon_rounds、native_dungeon_round_members、native_dungeon_reward_receipts三个独立85A表，主键/成员外键与修订号保护同一结算。当前仅在隔离测试库创建；没有打开运行库执行这些schema变更。

### 按原生时序提交

PrepareDungeonClear在一个SQLite事务中读取真实角色归属、调用NativeExperience.Add写入经验/等级/SP等、执行普通/特殊卡容量预检、保存生成好的pair及卡阶段2/经验凭据。重复同一准备意图返回既有记录，不重复经验；同一run带不同成品/经验意图直接拒绝。经验没有推迟到点牌或最终领奖时才入账。

AdvanceDungeonCards每次在单一事务内重新读取当前角色与已存卡状态，执行纯状态owner，再一起保存ChargedOwner和卡修订。SQLite实际写锁与修订号支持两个LocalStore实例同时请求；仅成功占位的一次扣费。返回结果必须在commit后才可用于网络回复。

PayDungeonClear要求卡阶段5，按成员逐对处理普通、特殊及已选付费pair。金币使用当前已选归档的真实每等级上限；物品使用TryInsertPreparedItems而不是重新调用工厂。普通非邮件情形若准备后背包又满，按原生_putItemIntoUser仍入金币、记录未插入的物品，不伪造插入成功，也不把整对金币悄悄丢弃。每席receipt和全部角色状态、完成标记在同一事务提交，重开和重复调用返回原凭据，不再次入账。独立溢出邮件owner尚未完成，AllowOverflowMail上下文在准备前明确拒绝，不先扣费再假称邮件已发。

### 真实回归与金币表缺省

NativeDungeonClearStoreSelfTest使用实际已通关的DGN1 run、原生PVF物品及工厂；所有账号、余额、给定经验/奖励与故障触发器均明确标为ISOLATED SYNTHETIC，均在本轮独立临时库。覆盖：准备SQL失败回滚经验/等级；选牌SQL失败回滚金额/归属；receipt失败回滚全部发放且保留原已付费选择；重新打开数据库后重放；独立连接并发选同一牌只扣一次；并发领奖只发一次；准备后背包满；金币触及真实携带上限；两个实际隔离账号共同结算时第二席失败连同第一席一起回滚，再重试分别拿到各自原成品。

核对importGoldLimitByLevel后修正NativeGoldLimits：原实现明确清零0..99区间，角色有效等级缺项应为0；重复项是后项覆盖。没有把未经初始化的高等级尾部猜成最大已配置值。当前原生PVF已只读核查为100条0..99记录。实际加密归档变体将一级键改为重复二级，验证新代一级为0、二级保留后项，而旧读取器不变；同一变体不能读取旧结算的持久化记录。

证据_tmp/native-clear-transactions-party-validation.json（对应build/selftest日志）：Release零警告/零错误、全部自测及真实加密TCP回环通过，成功临时目录已按标记清理，运行库全列/schema前后一致。另与010709备份比较也无差异：_tmp/native-clear-transactions-party-baseline-comparison.json。全opcode映射已刷新，CMD69/70/71/72未开放生产dispatch的状态不变。实验锁已释放，没有本轮后台实验进程。

### 下一条完整链的缺口与入口

结算数据库owner已不再只是纯内存计划；但生产普通入口、真实基础经验表/初始幸运点、完整事件/会员资格、任务通关物品、通知发布/回城仍须连接，当前不能宣称普通副本结算已经上线。跨进程重开已验证记录/费用/凭据，**不等于已经实现跨进程定时恢复或旧PVF持久快照保留**；生产接入前需明确旧内容获取与到期驱动。持久化调用的deadline需使用可恢复的同一毫秒时间域，不能将一次进程的Stopwatch数值当作重启后仍有效的时钟。

接下来可直接推进的原生任务通关owner：

- cparty_clear_reward_runtime.cpp::AppendQuestClearItems在经验后、NOTI35卡预检前走20个真实活动任务槽，要求quest ID和trigger均非零；调用check_clear_item(dgn,authen_data.clear_count)，随后get_clear_itemlist(dgn)，生成并实际入包后才写15字节任务记录。
- authen_data.clear_count由cparty_dungeon_start_runtime.cpp约749行的set_authen_data(condition0,dungeon_index,dungeon_difficulty)写入，不能凭字段名当作通关次数。
- PVF/n_quest/quest_script.cpp的[clear reward item]每行六个int：当前结构名reward_type/dungeon_index实际上分别被用作DGN ID与难度过滤(-1通配)，后跟物品ID、尝试数、概率阈值、保留值。Quest::check_clear_item一旦发现任意匹配行即通过；随后get_clear_itemlist对同DGN全部行抽取，不能自行逐行再次过滤难度。
- quest_runtime.cpp::get_clear_itemlist：堆叠物逐尝试比较threshold>=get_rand_int(100)，非堆叠物一次比较后数量1；不存在的原型跳过。装备发放后还须CLuckPoint::UseLuckPoint，所以不能在缺少真实幸运点owner时静默省略该副作用。
- common/manager/server_utility.cpp的正limit get_rand_int不是简单一次rand()%limit：通常先取一个rand，若first>limit再取第二个rand取模；小first分支使用三次32位LCG位拼接，且value<=limit原样返回。现有NativeLibcRandom仅覆盖raw及Range，尚未移植这个正limit入口。实现任务通关抽样前必须补齐，不能复用金币单drawRange。

NativeQuestCatalog当前尚未解析[clear reward item]。当前NativeDungeonClearStore尚未调用这一任务通关owner；生产接入必须先补，不以序列化一个空任务表替代真实任务业务。对白暂停、宠物/时装/随机词条和完整转职成长等原缺口也仍在。目标继续active，当前不需要用户实测。

## 2026-11-08：任务通关奖励、幸运点副作用与结算通知

### 已读取实际生效的任务表

NativeQuestCatalog已解析[clear reward item]六列，保留DGN、难度过滤、物品、尝试次数、概率阈值、保留值；按原生最后同名块取值。目录缓存改为每个不可变NativePvfArchive实例独立持有，资源路径统一分隔符。原生归档共有5个含此表的脚本，但quest.lst只注册4个：203、2105、8402、8404。Seria-ring的旧脚本未注册，没有将它虚构为可运行任务。4个生效奖励原型以及未注册脚本原型都已核查为堆叠物品。

NativeQuestClearRewards按真实20槽活动任务和非零trigger生成计划。check_clear_item先通过任意匹配DGN/难度行，再对该任务同DGN全部记录抽样，保留原生不再次逐行过滤难度的行为；-1是难度通配。堆叠物逐尝试判断threshold>=get_rand_int(100)，装备始终只判一次并生成1件，即使该行Attempts为0。每个任务先完成整张物品列表抽样，再逐件make_item，再处理下一任务。不存在的原型跳过，不补造原型。

NativeLibcRandom.GetRandInt已移植正limit的双draw及小first三次uint32 LCG分支；它与Range保留不同语义。独立已知向量：seed1连续Bound100得到86/15/35，下一raw为719885386；大上界分支1640212158后下一raw846930886。任务抽样和装备make_item通过同一工厂的libc流连接，未错用CMTRand或一次取模替代。显式隔离测试中的装备附加信息783368690也核对了前置概率draw数量。

### 成品计划进入真实准备事务

任务成品计划记录角色、DGN、难度、完整PVF hash、真实任务槽/trigger及原始行序号。Apply只使用保留的成品，事务重试不重新抽样；活动来源改变或PVF版本不符即拒绝。NativeItemFactory新增仅供插入尝试使用的默认创建入口，允许保留超过stack-limit的待插入堆叠，而TryInsertPreparedItems仍拒绝实际入包，未拆分或放宽拥有物校验。

NativeDungeonClearStore现按经验入账后→任务物品插入→卡片容量预检的原顺序准备；若真实活动任务需要通关物品却没有计划，则整笔拒绝，不序列化空任务段冒充完成。成功任务记录同时保存原始CreatedItem和插入后的StoredItem，NOTI35使用原始增加量，而不是背包当前总量。回归中的真实事务验证998+2→1000后，普通牌同物品1件预检被清除，证明预检使用任务发放后的状态。

WorldState新增可空LuckPoint，null不序列化、不当作0，也没有给运行角色初始化点数。原生CLuckPoint::UseLuckPoint只在成功插入的rarity2装备上扣点；按实际PVF的等级/grade差率、低dword百分比和原生setter计算。缺原始点数时整笔准备拒绝；插入失败不扣点。明确隔离的50000点场景验证了升级后等级参与扣率、装备/点数/经验原子提交、重开与重放不再扣一次。没有把测试点数写到运行库。

记录格式升级为native85-dungeon-clear-v3，包含任务receipt和各奖励对到账后的余额/物品快照；未给旧格式记录伪造新凭据。当前没有向运行库部署任何新表或记录格式。

### 按当前EXE发布已提交结果

重新通过IDA读取NOTI14的0x5A00F0和NOTI51的0x5946C0，及辅助reader 0x93E2B0/0x93B040/0x59E160，已导出_tmp/reward-reader-0x*.c。主背包space0不读宠物/特殊装备的附加分支；普通记录保持32字节，批头space:u8/count:u16。NOTI51读取reason:u8及两个i32。

新增DungeonRewardNotifications，只接收已提交的准备/选牌/发放结果。InitialPresentation从真实任务receipt和预检后的pair生成完整NOTI35；Created=false返回null，避免其增加量任务段重复应用到客户端。选牌扣费后按实际余额发单行NOTI14；最终发放按每个奖励对保留的中间余额和物品总量分别发布，而不是在每一包都写最终总余额。金额被携带上限截断时先发NOTI51(reason0/requested/admitted)，再发该对的NOTI14。Applied=false的领奖重放不重复发布增量到账通知。

对照CInventory::MakeItemPacket还纠正了普通货币更新：0/1/2槽分别读取真实Money/Coins/WinPoints，零余额保留货币物品ID，不能发-1当作删除记录。未用整背包重同步替代原生奖励对通知。

### 证据和继续推进边界

最终证据_tmp/native-quest-reward-notifications-validation.json及对应build/selftest日志：Release零警告/零错误；任务六列、随机顺序、成品/幸运点、实际准备事务/故障回滚/重开/重放、结算通知顺序/金额、旧全回归和真实加密TCP回环全部通过。实际PVF变体和live generation更新覆盖任务奖励新增/数量/稀有度，旧缓存保持旧值；成功临时树已清理，实验锁释放。

运行库全列/schema前后一致；与010709完整备份比较也无差异：_tmp/native-quest-reward-notifications-baseline-comparison.json。全opcode映射已刷新，生产CMD69/70/71/72仍未打开。没有部署、启动客户端或重启正在测试的服务。

任务准备、持久化和通知owner现已连通离线真实事务，**生产普通副本仍未上线**。接下来仍须接真实monster_reward_ref/初始luck_point与事件/会员/队伍上下文、奖励对生成服务、普通CMD15/16/46以及69/70/71/72的生产时序；上级税金、AP/统计和成功通关回调、独立邮件/宠物/时装/随机属性owner不能遗漏。旧PVF跨进程保留、持久定时恢复及断线后的通知恢复也尚未完成。对白控制暂停、完整转职成长等原缺口继续存在。当前仍可静态推进，无须用户逐项实测，目标保持active。

## 2026-11-08：持久PVF版本与独立进程结算恢复

### 保留实际选中的内容

新增NativePvfHistory，LocalStore在奖励准备提交前将对应完整PVF保存在数据库同级Pvf/History/<SHA-256>.pvf。NativePvfArchive.CopySnapshotTo从已经打开的只读句柄复制并恢复游标，而不是再次按Path打开，避免编辑器已将同名文件替换成新设置后保存错版本。临时文件使用独立GUID、落盘flush、完整SHA-256核验后发布；同hash只存一份。已有错版文件明确拒绝且不覆盖，只清理本次创建的partial临时文件。当前未自动裁剪任何历史归档。

PendingDungeonRounds可查询全部待恢复记录或实际账号/角色归属记录；OpenDungeonArchive只按已保存hash打开对应归档，文件缺失、损坏或内容不符均不拿当前PVF/A21/默认数据替代。恢复期间按hash复用归档与原生职业模板，批次结束关闭读句柄，持久文件继续保留。

### 原生全阶段截止时间

核对cparty_set_play_result_runtime.cpp的真实准备后交接：clear_reward后置state2，并insert_time_clear_dungeon_reward_msg(30)。TimerClearDungeonReward在state2到期后发布score阶段、置3并再等30秒；TimerClearDungeonScoreScoll在3到期后置4并启动4秒选牌计时。NativeDungeonCardRound现同时保存StageDeadlineMilliseconds和CardDeadlineMilliseconds，支持原生2→3→4→5的到期计划，收包屏障及付费逻辑保持原先owner。第一段30秒从归档I/O、经验和任务物品处理完成后开始，不提前消耗等待窗口。

持久化使用UTC毫秒时间域，记录格式native85-dungeon-clear-v4；缺少期限的旧格式不被当作已有期限恢复。NativeDungeonRecovery依原截止时间边界补进度，停机超过整段时间时不会重启一份30+30+4秒等待。未到期不推进；已有付费归属/扣费保留，超时只补普通牌；已到5但尚未入账时继续同一receipt事务，既有经验/任务准备不重复执行。

### 维护入口与实际子进程验证

新增--recover-dungeon-clears <已有85A数据库路径>。先只读校验native85-local-v1基线与待恢复数量；无待办时不实例化LocalStore，不补schema、不创建空数据库或备份。确有待办时通过SQLite BackupDatabase建立Backups/native85-before-clear-recovery-*.db一致备份，再实例化恢复owner；输出待办、推进、实发及逐条失败JSON，不启动客户端或端口监听。当前没有在实际运行目录执行该入口，也没有将它自动接入正在测试的服务。

NativeDungeonRecoverySelfTest在明确标为ISOLATED SYNTHETIC的独立数据库内准备奖励，实际替换同名PVF，将新金币上限改成10；历史恢复仍按旧上限100000和原成品发26金币，余额1000→1026，没有用新上限截成10。Windows对打开目标的MoveFileEx覆盖曾返回访问拒绝，测试改用编辑器合法的rename/publish序列，不改变共享或Windows安全设置；同名路径已变更但原句柄保持旧内容的断言继续成立。

测试使用独立Native85Server子进程执行维护入口，检查旧期限30/30/4三次推进、备份中的未结算状态、原装备实例、第二次进程调用不再发放/备份。额外覆盖未到期保留、部分付费选择后重启、阶段5提交后入账前停机、精确历史文件缺失、有效但不同归档被放在旧hash名下的拒绝与原文件恢复后的重试。只启动并等待本轮明确记录PID的子进程，不操作DNF/人工测试服务。

当前仍没有把普通入口、真实基础EXP/初始幸运点、完整资格/事件、税金/AP/成功回调及网络恢复接成生产服务。数据库恢复不等于客户端结果画面或通知已恢复，旧缺口与目标完整范围保持不变，当前继续离线推进。

最终证据_tmp/native-durable-pvf-recovery-validation.json及对应build/selftest日志：Release零警告/零错误、独立子进程恢复、持久归档/期限、旧全部自测与真实加密TCP回环通过；本轮成功临时树已按所有权标记清理。运行库全列/schema前后一致，与010709备份比较也无差异：_tmp/native-durable-pvf-recovery-baseline-comparison.json。全opcode审计已刷新，普通生产dispatch的未完成状态不变；未部署、未修改Windows安全设置、未启动或重启人工测试进程。实验锁已释放，目标继续active，当前无需用户实测。

## 2026-11-08：网络会话接入已提交结算恢复

### 单一会话循环保留TCP收包与加密状态

新增NativeGameInbox，实际ServerHost.ServeGame不再在等待完整TCP帧时阻塞所有本会话到期处理。它始终只保留一个未完成的原始读包任务，定时或到账消息唤醒不取消该读任务；余下头/体继续进入同一帧。读任务不接触GameWire，解密、派发、加密和写流仍由单一会话循环串行执行。退出时只取消/等待本连接的读任务和通知入口，没有后台并发写同一加密上下文。

NativeDungeonRecovery支持实际账号/角色过滤；PendingDungeonRounds读取已存阶段/截止时间。未到期时不反复重载整份历史PVF和职业模板。当前角色按下一期限安排唤醒，恢复失败保留记录并延后重试；ServerHost.Run的后台循环也可推进已到期记录，不依赖客户端继续发操作包。

### 选角归属、重连和在线路由

NativeWorldSessions为同一账号维护真实已选角色及连接租约。CMD4先取得唯一选角归属，再恢复该角色的已到期结算，随后调用原LoadCharacter/世界加载流程；第二连接不能抢占正在使用的选角归属。返回选角或连接结束仅释放对应租约，不清除其他连接的身份。世界UID仍由原16位分配器独立管理。

已提交Applied=true的恢复结果按账号/角色投递到各自会话队列，而不是由恢复线程直接编码发包。派对两席在一个实际数据库事务到账时，两条真实连接分别接收自己的消息。当前角色和消息成员不匹配时不发给新选角色。

新增ReconcileRecoveredPayout：排队恢复可能晚于另一笔合法物品使用/移动，故只对该次奖励涉及的槽位读取**当前实际拥有状态**并发布NOTI14绝对值，不用旧receipt总量覆盖已消耗后的数量，不重播NOTI35的任务增加量。正常即时奖励仍使用此前逐对快照发布owner，未用恢复协调替代其原生时序。真实事务回归验证发2药后实际使用1，再消费迟到恢复通知时仍发送1而不是旧2。

### 新增真实加密回环

NativeNetworkRecoverySelfTest使用实际ServerHost、两个真实TCP连接、原版加密、SQLite和已完成DGN1证据；账号/余额/给定奖励/时钟均明确为ISOLATED SYNTHETIC。验证两名成员初始未到期时分别加载1000/700金币；保留第一客户端仅发6字节的合法头后推进隔离时钟，仍收到各自1026/751余额，再补齐同一头能继续处理原命令439及其序号/密文状态。没有为了定时器丢弃半包、开启新读任务或接管桌面。

额外验证同账号第二连接选角被拒绝、原连接断开后其租约确实释放、重连加载原已提交库存；另一角色在选角前就已到期时，先恢复再进入世界，初始库存直接为1026且不重放NOTI35。初始ITEM_LIST同时含多个空间，测试只取space0主背包，不将其他空间当成重复世界加载。此前错误的Single(opcode13)断言已按实际空间布局纠正，没有修改服务器来迎合该断言。

普通CMD15/16/46的完整真实奖励准备服务、CMD69/70/71/72生产时序以及完整资格/事件/税金/AP/成功通关等owner仍未接全，当前恢复路径仅消费实际已提交的结算记录。没有用缺失monster_reward_ref或未知初始luck_point补造一轮普通奖励。目标仍为完整独立85A流程，尚未达到完成条件；继续离线推进，当前无需用户实测。

最终证据_tmp/native-network-recovery-validation.json及对应build/selftest日志：Release零警告/零错误、新加密网络恢复回环、迟到通知后的真实消耗、旧全部自测/独立进程恢复/动态PVF回归通过；成功临时树已按本轮标记清理。运行库全列/schema前后一致；与010709备份比较亦无差异：_tmp/native-network-recovery-baseline-comparison.json。全opcode审计已刷新，普通副本/选牌dispatch未完成状态保持真实。未部署、未启动或重启人工测试的客户端/服务端；实验锁释放，目标保持active。

## 2026-11-08：A21经济字段对照与原生结算边界复核

按用户授权只读检查了 86S4A21 安装源码、SQLite schema、安装 `inventory.db` 的 schema，以及两份 A21 源码压缩包的对应实现。A21 的 `MonsterRewardTable.GetMobReward` 来自源码内固定100项数组；角色累计经验是 A21 自己 `characters.level/exp` 的进度状态。`accounts.lucky_star` 是货币，`accounts.seria_luck_value` 是独立 Booster/幸运道具账户值；数据库没有85A `monster_reward_ref` 或 `charac_stat.luck_point` 对应数据。没有把A21数值或数据迁入85A。详情见 `docs/a21-economy-reference-2026-11-08.md`。

IDA MCP 已打开工作区既有 `DNF-unpacked-analysis.exe.i64` 并只读取函数。客户端 `0x55C480` 读取8个u16权限状态；`0x557000` 消费8行卡槽归属与可选付费奖励。85A原生CMD46 dispatcher还会校验副本状态/模式，读取受限队伍成员报告与完整尾字段，等队伍接收屏障后才允许 `CParty::SetPlayResult`；正常流程先计算评级并发送NOTI34，再执行`clear_reward`。原生clear_reward按共享金币→每成员普通/付费/PC房牌顺序抽样，并在卡片定时器前立即计算/入账EXP与NOTI35。当前没有真实party成员接收屏障、会员/事件/掉率owner、`monster_reward_ref`行或数据库幸运点缺省值，故普通生产CMD46仍未安全接通。

85A金币源复核发现边界：`PrepareGoldRewardReference`写入原始`get_member_count()`，`CClearReward::generateSpecificItem`再直接按该值索引四元素`party_member_drop_bonus_`。可表示的下标是1..3，四人队读取越界；NativeDungeonEconomyRules现明确拒绝该输入，不改用count-1或补造第五项，并有隔离自测断言。

验证：Release构建0警告/0错误；完整`--selftest runtime85/Data/Pvf/Script.pvf`退出码0，含该新边界、既有事务/重启恢复、加密TCP、半包与动态PVF替换/旧代隔离回归。日志为`_tmp/native-clear-economy-selftest.log`。测试临时工作区已由自测清理，`_tmp/.running`已释放；未部署或启动客户端/人工测试服务器。

## 2026-11-08：CMD46头校验与CMD45换房副作用复核

重新接入IDB后，核对客户端 `sub_9C4680` 与85A `DisPatcher_MoveMap::read/process`：客户端CMD45按坐标u8/u8、两个dword、layer u8、trap bits u16、8个clear counter u16、8个map time u32、map clear count u16和尾dword构造；服务端 reader当前与这些真实宽度及偏移一致。CMD45正常结果由 `CBattle_Field::MoveMap` 选择地图后发送START_MAP；85A不在 `CParty::move_map` 中逐房扣疲劳。静态回归可覆盖有效PVF门图和换房状态，实际客户端在到门后是否发出CMD45仍只能由实机日志/行为确认。

发现模拟端在每次CMD45前再次调用 `ConsumeDungeonFatigue`，违背85A副本入口一次扣费、换房不扣费的owner；已删除换房重复扣费，并在完整加密TCP八房遍历中断言进入第一房后的疲劳值贯穿后续换房不变。CMD46 `DisPatcher_SetPlayResult::dispatch_sig` 另要求前两个报告保护字段分别为u8=1与u16=1，成员记录数只限制最多4；解析器已精确执行这三条边界，不将队伍报告误限成单人，并覆盖0/1/4个成员与非法头/五个成员。

修正后Release构建0警告/0错误，`--selftest runtime85/Data/Pvf/Script.pvf` 全量通过，包含加密CMD45八房回环及CMD46成员计数边界；测试工作区自动清理。没有部署、重启客户端或服务端；PID 29884正式服务保持原样。普通奖励生产CMD46仍须真实85A `monster_reward_ref`、luck_point缺省值及完整成员/事件上下文，未因 reader 验证而打开生产领奖。

## 2026-11-08：加密换房清房门控

在实际 `ServerHost` 加密TCP回环中新增清房前的正常坐标CMD45请求：原生PVF首房仍有活怪时必须返回 `[0,20]`，且不得发布下一张 `NOTI29`；随后按原流程击杀并发送同一目标，才发布下一房 `START_MAP`。全量Release构建和 `--selftest runtime85/Data/Pvf/Script.pvf` 通过，独立临时库由测试自动清理；未部署或重启PID 29884。该测试证明模拟端网络处理器的清房门控，不证明客户端到达可视门触发时实际发出了CMD45。

## 2026-11-08：普通结算来源与评级公式再核

检查本机 `D:\网单\DNF\85A`、85A源码包目录和 `runtime85` 的数据库文件名后，没有找到85A SQL/SQLite导出；`源码.zip` 仅有MySQL访问实现，没有 `monster_reward_ref`/`charac_stat` 建表文件，运行库目前只有模拟端 `native85.db`。因此普通结算的基础经验和新建角色 luck_point 缺省值仍缺原生数据，不从 A21 复制或由PVF其他字段推算。

对照 `data_manager_full.cpp::calRankPoint/getRankIndex`：原生总分为 `clear_time_bonus + result.raw_09`，`getRankIndex` 按PVF `[rank grade]` 原序返回第一个不高于总分的阈值，低于全部阈值时为0。`NativeDungeonResult.FromCompletedRun` 与 `NativeDungeonRankRules.GradeScore` 当前保持该算法；这一轮未为追求改动而修改已吻合的评级公式。普通生产CMD46仍因基础经验来源及成员/事件上下文未齐而未接入。

## 2026-11-08：账号热键设置闭环

依据原生 `Dispatcher_SaveGameOption_2`、`DB_SaveGameOption_2` 与 `CUser::LoadCharacTypeHotKey` 接通 CMD198/NOTI452。CMD198读 `length:u32 + UTF-8文本`，上限0x500，允许空文本；非空文本按原生 I01..I90/C00/J00/J01/C01 标签、每键唯一、tab分隔的有符号16位数值和结尾换行验证。热键表属于账号并按 `key_type` 分两份，`GetCharacHotKeyType` 只有职业10 Creator Mage 使用type1，其余职业用type0。首次选角或同会话切换到另一热键类型时，模拟端在 CMD4 成功应答前发 NOTI452（type:u8,length:i32,text），返回选角后再次选同类型不重复下发。

`LocalStore` 在既有 native85-local-v1 中增设 `account_hotkey_options` 子表，按 `(account_id,key_type)` upsert 原始有效文本；没有写入当前运行库。实际加密TCP回归提交 CMD198 后重开隔离数据库读回同一文本，并核对选角通知顺序。Release构建0警告/0错误；完整 `--selftest runtime85/Data/Pvf/Script.pvf` 通过，覆盖截断、过长尾、超容量、重复/非法标签及数值。未部署或重启服务端，正式PID 29884保持运行。未实现 CMD197 的 ETC 设置及其可见成长外观副作用；CMD198/NOTI452亦未做客户端实机验证。

最终回归补充验证 NOTI452 的解密body会包含最多15字节块填充，断言只核固定原生字段与有界尾部，不假设加密填充为零。CMD198 请求边界覆盖字段截断、声明长度超过0x500及16字节非法尾；隔离TCP路径确认有效文本经生产dispatcher保存，并由另一个 LocalStore 实例重载读取。完整 selftest 退出码0，临时树自动清理；`_tmp/.running` 已释放。构建输出更新于 2026-11-08 21:10，本地运行DLL仍是上一版且未部署。

## 2026-11-08：CMD197 ETC 设置与角色外观可见位

按 85A `CETCOption`/`CGameEtcOptionPayload` 复原 CMD197 固定38个有符号u16与 NOTI173 的 `length:u32 + 76字节ETC + 300字节quick-chat + 300字节quick-chat`。登录通知默认值为 `0x7fff`，以 `account_game_etc_options` 单独按账号持久化，缺行只用源码明确的默认值，不覆盖或迁移其它账号/角色数据。CMD197 只在数组变化时提交。

选项index1变化时按 `get_charac_visible_grow_avatar/set_charac_visible_grow_avatar` 仅修改 visible flag bit1，保留其他位；先给本角色发送NOTI446，再发送携带UID与整字节可见状态的NOTI356。后续城镇/教程 USERINFO detail、最小外观和回城包都读取当前会话visible byte。NativeWorldSessions补充账号选角区域绑定；NOTI356在当前单频道世界内只排队给同村庄、同区域的其他已选角色，接收者会在自己的单线程会话循环发送，不并发写GameWire。角色移动区域后立即更新绑定，测试核实旧区不再收到而新区域收到。副本状态的多人Party路由仍未建模；本模拟端教程为独立单人run，当前连接仍直接收到自己的NOTI356。

全量构建通过；完整 `--selftest runtime85/Data/Pvf/Script.pvf` 退出码0。实际加密TCP回环验证登录默认NOTI173布局、CMD197更新并重开数据库持久化、NOTI446/356、后续教程USERINFO与会话可见位一致；独立路由fixture验证同区/跨区/跨频道接收者和移动后成员更新。本轮未操作运行数据库、未部署运行DLL，也未启动或重启客户端/服务端。CMD197本地成长外观与NOTI173客户端消费尚待实机验收；quick-chat具体内容、其持久化与NOTI173历史值恢复尚未实现。

随后接入原生 CMD365 quick-chat 两段状态机。每段为 `type:u8,length:u32,text[0..300]`；type0/1分别替换固定300字节区域，只有 dirty 状态下收到末段 type1 才将完整600字节对写入账号存储并清 dirty。CMD365本身无 ACK。type1无变更但前段留有dirty时仍 flush；数据库写失败会保留dirty，等待后续type1重试。NOTI173现回填两段保存内容，未保存账号保持原生clear后的零值。隔离加密TCP验证首段单独发送不落库、末段flush、另一个LocalStore重载读取完整两段；还覆盖改动后恢复原 pair 时的 no-op flush 以及 NOTI173两个300字节偏移。Release与全量selftest退出码0，临时测试库清理。本地运行数据库/DLL未改动；服务端在最终核查时未运行，未启动或部署。

## 2026-11-09：快捷表情闭环与 CMD44 普通消耗品使用

### CMD470 / NOTI411

根据IDA EXE `sub_6F7340` 及85A `Dispatcher_SaveGameOption_ChattingEmoticon::read/process/send`，请求为 `count:u16 + repeated(slot:u16,length:i32,text[length])`，无额外业务字段。CMD470 writer以产生的runtime positive key作为arg1类字段的做法不适用于该包；纯ASCII文本测试证实客户端窄字符串writer长度语义。NOTI411固定发送24行：`count:u16 + repeated(slot:u16,icon:u16,length:i32,text[length])`。数据库ABI为24个22字节槽（文本20字节、资源索引u16），全量配置528字节。

新增 `NativeChatEmoticonCatalog`，每个不可变PVF generation都读取 `chatemoticon/ChatEmoticon.lst` 与其 `.emo`，不硬编码资源索引。普通等级型表情依原生 `ReCalc` 被整理到18..23，事件/付费型保留资格类型和0..5/6..17槽位分组；当前模拟端未提供会员资格owner，因此不伪造活动/付费表情拥有权。账号表 `account_chat_emoticons` 保存原生528字节配置；登录/角色入场后重算并发NOTI411，CMD470事务保存后先发成功ACK再发通知，等级变化后重算。教程 CMD481的二级提升也刷新该通知。

最初 loopback 未ACK的原因是测试给15字节业务包体先补11字节，再由块密码扩到32字节，解密reader留下19字节，超过通用最大15字节cipher尾。按真实帧块填充补1字节后，CMD470加密链通过。实际PVF解析36个资源定义、基础24槽布局与NOTI411偏移通过断言。完整离线证据 `_tmp/cmd470-emoticon-complete-validation.json`：Release 0警告/0错误、`git diff --check`通过、全量selftest成功、运行库全列/schema快照不变；未部署/启动客户端。

### CMD44 / NOTI172

IDA EXE `sub_9ADC40`、ACK reader `sub_571DF0` 与85A `DisPatcher_UseStack::dispatch_sig` 对齐确认请求为 `slot:u16,item_space:u8,arg1:i32,arg2:i32,checksum:i32`。arg1是客户端运行时产生并登记的opaque positive key，服务端只在arg1/arg2均正时建立UI映射；checksum不匹配只计hack、不拒绝。普通主背包菜单从真实物品slot发送 `item_space=0`，PVF消耗品slot来自实存物品；mock测试使用插入结果给出的slot而不写死65。

新增 `NativeStackableUseCatalog`，自测遍历PVF全部20,721条stackable定义，并按原生token读取HP/MP恢复、`[cool time]`、`[cooltime maintenance]`、`[effect maintenance]`与`[action usable place]`。原生实例 `stackable/tutorial/tutorial_8474.stk` 为 `+300/1000ms/myself`、cooltime 10000ms但maintenance未启用；不登记或伪造服务端cooldown。仅冷却维护开启、无持续效果维护的PVF item2600027 (`stackable/professional/potion/protection_god.stk`) 用于验证30分钟服务器冷却。item1148 (`stackable/test_consumption1.stk`) 同时开启effect maintenance；当前没有NOTI174与timer owner，CMD44暂拒绝该类道具，避免扣物后遗漏服务端持续效果。服务端没有通用角色HP/MP状态owner；85A `CUser::use_stackable`主要校验、扣一件、维护持续道具并ACK，IDA EXE成功reader另走本地item虚函数路径；当前IDA追踪没发现reader直接读取recovery块或写服务端HP/MP字段，最终客户端恢复函数仍未定位，不在此处伪造回血。

新增CMD44的普通主背包状态事务：验证活跃角色/允许状态、space0、快捷槽3..8或真实消耗槽65..120、stackable资源、PVF usable-place和原版村庄例外；启用cooltime maintenance时将角色冷却到期以UNIX秒写入同一角色JSON/SQLite事务，并在选角时按NOTI172布局发布。疲劳恢复道具调用PVF/已核原生的ID扣减表，疲劳通知先于成功ACK。冷却拒绝码19，背包槽错误4、缺物品23；过期边界采用原生 `now < expire_tick` 判断，恰好相等时允许再次使用。cooltime毫秒按原生整数除1000。

NOTI172命名为 `ENUM_NOTIPACKET_LOAD_COOLTIME_ITEM_INFO`，初始空列表在选角加载阶段发送；过期 `expire_tick == current_sec` 的记录按原生Load清理边界不再发送。85A `IsSeriaRoom` 的旧映射明确列出 `(village,area)`：`(1,1),(2,5),(3,2),(4,1),(5,1),(6,4),(9,2),(11,3)`；新PVF village>=12时使用实际 town gate area。本地CMD44按此在 `[village]` 与 `[seria room]` usable-place间区分，不将所有城镇区域都当Seria room。

隔离库存自测覆盖实际PVF item2600027的扣物+1800秒期限、提前使用拒绝、到期等值重用、冷却条数恰为原生50条时第51条只保存在当前会话并阻止同会话重用，以及SQLite触发器故障完整回滚。角色记录与NOTI172持久段仍只保留50条；断开/返回选角清除第51条会话临时冷却，与原生该条冷却不落DB的边界一致。effect-maintenance item1148在无对应owner时拒绝且不扣物。`[unlimited waste]` item1143依原生type18行为成功使用但不减数量。隔离真实加密TCP覆盖教程8474单件消费（不造server cooldown）、maintenance-only项冷却、原生ACK字段、重用失败及后续教程奖励链无夹具污染。最新完整离线证据 `_tmp/systematic-20261109-current-validation.json`：Release与全套 `--selftest` 通过、全部20,721项stackable脚本通过reader、运行数据库完整快照不变；未部署/启动客户端。


最终联合证据 `_tmp/systematic-20261109-current-validation.json`：Release 0 warning/error；完整 `tools/verify-native-offline.ps1` selftest通过；运行库表数据与schema的前后快照一致；`git diff --check`通过，锁与本轮子进程已清理；未部署或启动客户端。Seria Room静态分类按源码旧区映射和PVF gate area完成；现代每个村庄可能存在多个gate/隐藏门的结构仍需检查。当前仍缺原生炼金party APC状态、security protection和item lock owner、多角色副本/塔/竞赛限制、NOTI174/continuous effect timers以及HP/MP最终客户端效果函数；这些保留为后续静态主线缺口。

## 2026-11-09：并行静态审计与世界区域可见位

三个只读子任务并行审计教程进房、Boss结算/回城和新角色装备。教程 CMD15/16/45/CMD191 的字段及主要顺序与85A源码一致，未发现可静态证实的换房/对白暂停协议差异；仍需客户端消费 NOTI3 或对白期间 CMD191/NOTI170 的会话证据。新角色武器由85A CreateCharac 写入装备数组索引0（武器槽11），本地按PVF创建装备栏11并有所有职业可穿戴自测及 CMD18 装备/背包往返事务测试；未发现当前源码的明确装备缺陷。

Boss结算审计确认当前生产 CMD46 只保存报告，尚未连到评级、NOTI34、奖励准备及翻牌状态机。85A基础EXP依赖 `monster_reward_ref`，建角 luck_point 缺省依赖原生 MySQL schema；86A21只提供其自身固定经验数组和等级/经验事务机制，其 lucky_star/seria_luck_value 均不是85A luck_point，不可迁作85A业务数据。普通结算生产入口继续保持关闭，直到真实数据与会员/事件/队伍owner齐备。

追加核查证明 solo CMD46 的clear校验、服务器副本计时、PVF评级和单成员接收屏障可独立实现，但这只可先作为状态owner回归，不能越过缺失的 `monster_reward_ref`、luck_point 与真实资格/奖励副作用开放生产结算。原生 DGN10003 没有 CMD46/CMD72 快捷分支；GlobalScriptTutorial仅认3506，10003 的唯一源码命中是EXP-keeping禁用名单。女剑开场对白来自 `etc/tutorialinfo.etc`，原生 CMD191 type0要求真实活动任务 `[dialog]` 匹配DGN/地图；教程没有此类任务，因此不伪造任务状态。暂停是否失效仍须对应对白时段的请求与 NOTI170 客户端消费证据。

协议覆盖审计定位 CMD43 `GET_ITEM` 为下一条高影响链：原生包体含drop UID、routing/rarity、校验与坐标记录；必须认领当前地图服务端掉落UID，先完成拾取/库存副作用再发布NOTI50及命令ACK。当前 `TutorialRun.TryKill` 只移除怪物，NOTI38写 `drop_count=0`，也没有 CMD43 handler。原生 CMD39 会在 `CParty::kill_monster -> CBattle_Field::kill_monster/_MakeDropItems` 中按PVF掉落数、怪物/地下城/队伍参数、幸运点和事件状态生成并登记 `map_item`，并将实际掉落随NOTI38发布；仅增加 CMD43 ACK不成立。已静态检查 DGN10003 各房怪物条目及资源，结果见下文；通用动态掉落生成器仍需补齐。

该DGN10003检查现已完成：八张实际教程地图中所有怪物行均是 `randomDrops=1,specificDrops=1`。相关怪物62246/64005没有可识别的静态物品表，62525的 common-champion 列表为空；第三房61024只有怪物62525，计数也是各1，不会从房间记录直接得出HP药。PVF `[escalade tutorial reward]` 明确配置 `(flag=38,item=8474,count=1)`，85A在CMD143收到带reward标志的flag请求时会按该行发放。IDA客户端 `sub_137C599` 检查 map ID `0xEE60`（61024）后启动教程事件、清零 `dword_1E68C38`；后续 `sub_137BA80` 在该计数到2且防重复位未置时发送 `CMD143(flag=38,reward=1)`。客户端事件计数的两次具体交互尚未完全命名。模拟端将flag与奖励receipt放在同一数据库事务，重复flag只发一次；真实加密TCP回归发送两次flag38，库存仍为1。

完整怪物掉落表均存在PVF。后续实现了按generation动态读取normal/hell/extra、common gold、普通/战区/PC-room world-drop表，普通/特殊 item-rate pools，以及 `.mob` 指定掉落/catch和independent-drop输入；对应完整离线回归详见下方 2026-11-09 后续记录。剩余缺口已从“PVF未读取”变为 runtime generation/context：真实初始LuckPoint和recipient、原生独立随机流/装备额外属性、market/party/event/PC-room状态、NOTI38 map_item和CMD43领取副作用。

按85A `get_charac_visible_values()` 语义，修正 `WorldPackets` 的初始区域用户、城镇 USER_AREA/AREA_USERS、教程入口和回城区域包，统一携带当前会话可见位；此前区域包固定写1会丢失成长外观 bit1。增加初始/普通区域/教程入口 bit1 回归，以及加密TCP角色设置变化后的现值断言。Release和完整 `tools/verify-native-offline.ps1` 通过，运行库快照未变，未部署或操作客户端。证据：`_tmp/visible-bits-20261109-r3-validation.json`。

## 2026-11-09：普通怪物掉落 PVF reader

新增 `NativeMonsterDropRules`，按不可变 archive generation 加载原生 `ItemDropInfo_Monseter` normal、hell、extra 表、共享普通金币等级表，以及普通/战区/PC-room/PC-room2 world-drop 200行可变物品权重表。保留原生 probability 行、稀有度阈值、队伍/难度/怪物倍率、200级物品引用范围、首杀/命名怪和Boss金币配置。`NativeItemDropCatalog.MonsterPool` 按相同PVF generation的物品grade、creation rate、drop type、rarity、special标记和 monster item-reference window 建累计权重池，selection保留原生含0和total的 `lower_bound` 抽值边界。Tutorial potion 8474 没有PVF creation rate，因此普通随机怪物池不会产出它。

新增隔离自测核对所有实际PVF表维度、world-drop行数/权重、损坏维度拒绝，以及普通掉落概率、world权重、物品creation rate被修改后的新 generation 加载和旧 generation隔离。Release与完整离线 `--selftest` 通过，运行库完整快照未变；无部署、客户端操作或运行服务端。证据：`_tmp/monster-item-pools-20261109-validation.json`。

该实现目前完成掉落数据读取、普通/特殊rate pool构建、`.mob`指定/catch/avatar表、independent输入及独立world-drop选择/掉率阈值owner；尚未实现 `CMonsterDrop::_generateRandomItem` 的四类chance→rarity→item制作整链、luck-point消费/recipient、原生随机流/market上下文、CMD39 NOTI38 map_item生成与生命周期、CMD43库存原子拾取和NOTI39/ACK顺序，也未接当前ServerHost生产击杀handler。没有用这些解析结果伪造任何掉落；完整普通掉落链仍未上线。

新增 `NativeMonsterDropThresholds` 对PVF normal表的金币与drop type1..4概率阈值实现纯计算，显式接收role/difficulty/member count/bourgeois/standard rate及装备market/first-kill scale。回归用actual PVF行验证gold986、普通stackable threshold60、type2 threshold61、bourgeois=60时gold956，以及金币严格 `<` 与普通物品 `<=` draw边界。它不抽CMTRand、不调用LuckPoint、不创建物品，缺context不会被内部默认值替代。完整离线报告 `_tmp/monster-threshold-math-20261109-validation.json` 通过、运行库快照不变。

随后按 `EquipmentScriptSpecialMonsterDrop` 补充解析特殊装备的 `[difficulty for extra drop]` 和 `[dungeon type for extra drop]` 位集；`[all]` 依原生展开难度 easy..hero 与地下城 normal/ancient/dimension。`[special monster drop]` 物品现可通过 `SpecialMonsterPool` 按PVF权重、难度、地下城类型筛选，与普通 monster pool 分离。真实 `shd_insaneengineer_jin.equ` (item14149) 回归核对hero-only + all-dungeon标志。新增物品全目录回归再次通过，Release 0警告/错误、完整离线selftest成功，运行库快照未改变；证据 `_tmp/monster-independent-join-20261109-validation.json`。上述仍只是表和rate pool owner，尚未接原生特殊随机生成运行上下文。

新增 `NativeMonsterDropScriptCatalog`，按 `monster/monster.lst` 动态建索引并按需解析 `.mob` 的 `[item]`/common champion/super champion/boss weighted pairs、覆盖式 `[specific gen rate item]` 总权重和pairs、`[catch item]` item/count/probability，以及 `[drop avatar item]` 的部位/等级倍率、基础rate、次数和累计物品候选。所有 `.mob` 的整数读取遵从 native ScanInt，含float向零截断；由实际加密PVF变体验证 avatar block 与float pair weight。真实Goblin(1)三条pair、PVF catch脚本和教程62246/62525/64005空的specific/catch/avatar表有断言；PVF变体修改Goblin权重后新代更新、旧代保留。随后将native `CMonster::set_monster` 的base independent attachment按 `(dungeon_index=0,start_level=monster_script_index)`合并入该脚本owner；共享列表flag2用 `.lst` 首列file index解析，不用列表ordinal。最新完整离线自测、Release和运行数据快照检查通过：`_tmp/monster-avatar-parser-20261109-r4-validation.json`。当前reader尚未挂接随机生成/recipient owner，也未开放CMD39/CMD43。

纯协议owner继续前进：新增 `MonsterDropPackets.BasicStackableRow` 按 `AppendMonsterDrop` + `PacketBuf::put_packet` 写出受限的普通堆叠NOTI38掉落行；只允许没有随机词条/交易限制/增幅/成长/身份状态、并由上游明确标记 amplifier 已解析且结果为0的物品；装备与未知状态直接拒绝。真实PVF药水8474核对29字节行和字段偏移。另新增 `MonsterItemPickupPackets.Read` 读取CMD43全部9字段并执行原生encoded-check判定；完整selftest覆盖合法/非法check与截断报文，不做生产拾取。最新 Release/全离线回归通过且运行库无变化：`_tmp/cmd43-reader-20261109-validation.json`。

新增 `NativeIndependentDropCatalog`，按 `etc/independentdrop.lst` 首列稀疏key读取142个权重列表，并按85A `ImportIndependentDrop` 解析 `etc/independent_drop.etc` 的17列记录、flag0/1/2、`[list]`内联pair/文件key引用和dungeon rate-control三元组。flag2引用不能按文件ordinal或archive CRC/code代替明文key；普通`ScanInt`对实际float token向零截断，该85A scanner语义已明确保留，同时拒绝NaN/越界。回归覆盖列表key缺口109、key160及列表项、全量2619记录/2468基础记录、每条5个member rate/4个party attempt、rate-control表和教程三个monster script index无基础独立项。Release/完整selftest通过、运行库快照未变；证据 `_tmp/monster-independent-join-20261109-validation.json`。本owner是独立PVF输入reader，尚未与真实monster生成事件/掉落recipient或CMD43库存事务接通。

新增纯 `NativeWorldDropGenerator.Select` owner，按原生 `standard_drop_rate * total_weight / 100`、`chanceDraw > threshold` 门控及第二个 inclusive CMTRand weight draw执行累计选择；其独立调用约束world index0..199，没有创建item/map uid或向客户端发送包。真实PVF index3回归核对chance恰等阈值仍通过、超一即失败、item draw 0命中首个正权重item3030，而draw==total_weight按原生严格小于比较落空。Release/完整离线selftest通过，运行库前后未变，未部署/操作客户端；最终报告 `_tmp/world-drop-selector-20261109-validation.json`。

普通/特殊rate pool、mob具体掉落、independent drop和world-drop selection目前都只是动态数据及隔离计算owner。还缺 normal/hell/extra四类随机公式完整移植、怪物实际脚本全部drop类（含catch/avatar）、幸运点来源及扣减/recipient事务、独立随机流/强化生成器、market/PC房/event/party上下文、CMD39将成品登记为battlefield map_item并序列化NOTI38、CMD43原子领取移除/副作用与NOTI39后ACK。故未接生产击杀handler，也没有发真实掉落或拾取成功响应；EXP仍需 `monster_reward_ref`，普通CMD46结算依赖缺口不变。

NOTI38只读审计确认普通掉落行包含完整 `Inven_Item::put_packet` 扩展（chronicle、random option、upgrade/trade/growth等），当前 `WorldItem` 不足以通用编码；生产支持必须限制到字段完整的prototype或补全字段owner，不允许生成部分装备包。本轮所有掉落改动仍仅为PVF读表/纯选择owner，未接生产击杀或拾取。

补充：CMD43无效UID路径实际由 `CParty::get_item` 查询地图drop registry后发送NOTI40；dispatcher的 `INT_MAX` 表示不发CMD43 ACK，而非统一返回失败包。因此当前只加入reader/check predicate和NOTI38受限serializer，没有通用失败ACK handler。

2026-11-09 map cap follow-up：`NativeMapCatalog` 新增独立 `[max monster drop exception]`，`NativeMonsterDropRules` 读取serverparameter `[max monster drop per map]`（native缺省0），和原有清算统计 `[max monster count exception]` 明确分离。`NativeMonsterDropLimit.Apply` 只接收真实spawn UID顺序、native `counted_by_map_info`及已打乱顺序，按 `SelectDonsterItemDropLimit` 处理limit0、不超限、先排除非counted后保留配额及counted扩大扫描额度；不复用普通击杀cap，也不内部伪造random_shuffle。真实变体PVF同时更新server drop cap、map drop exception与count exception，证实drop exception只覆盖正确owner；教程61022-61029实际值全部0（不限掉落）。完整Release/selftest/data snapshot通过：`_tmp/map-monster-drop-cap-20261109-validation.json`。仍待将MapInfo出生顺序、event/named counted flags与每副本随机shuffle owner接入运行实例。

新增 `MonsterDropPackets.BasicStackableRow` 为NOTI38普通非装备堆叠物实现字段完整的窄编码：drop UID、item ID/attr/add_info/avatar_select、amplify fields、Chronicle value、空RandomOption计数、UpgradeSeparate/trade/growth/fatigue零子项、非avatar标志与怪物type。调用方必须提供 `AmplifierResolved=true` 且确认type/value为0；随机词条、交易限制、装备、身份/成长或其它附加状态一律拒绝。TCP基础协议自测对实际PVF药水8474核行长29及所有偏移，并验证不完整强化判断和装备均拒绝；Release及完整selftest通过，运行库快照无变：`_tmp/monster-noti38-stackable-20261109-validation.json`。该serializer尚未由掉落生成器或ServerHost生产CMD39调用，也没有map_item UID owner或CMD43 pickup链。
### 2026-11-09：掉落计算与协议增量更正

本节以前的掉落缺口摘要写于阈值计算、怪物随机流布局和NOTI38/CMD43 reader/受限serializer完成之前；以本节后续证据为当前状态。`NativeMonsterDropThresholds` 已复现普通金币/物品阈值、role/difficulty/party倍率、bourgeois修正、equipment market/首杀 scale，并保留gold严格 `<` 与物品 `<=` 随机比较。`NativeMonsterDropRandomSuite` 已按CMonsterDrop构造次序分开normal(3)/hell(2)/extra(3)个MT流及seed offset，要求上层提供真实起始seed/increment，不与clear reward流共享。上述只提供显式context的纯计算/流owner，未驱动生产随机奖励。

`MonsterDropPackets.BasicStackableRow` 已编码受限普通堆叠NOTI38行；必须由上游确认`create_item(type=1)` amplifier owner已处理且amplify为0，unsupported item状态拒绝。`MonsterItemPickupPackets.Read` 已读取CMD43固定14字节字段并核验encoded-check辅助值。完整离线验证 `_tmp/monster-stream-layout-20261109-validation.json` 和 `_tmp/monster-noti38-stackable-20261109-validation.json` 显示Release/selftest通过、运行库未变。生产CMD39/CMD43仍未接线。

`.mob`纯specific-item selector现按85A `_drop_item_index` 使用严格 `draw<cumulativeWeight` 及miss `-2`；脚本非空`[specific gen rate item]`时覆盖普通4个kind表，改用独立total-rate draw。加密PVF fixture验证float权重依native `ScanInt` 向零截断，以及specific-rate override。完整selftest evidence：`_tmp/monster-specific-selector-20261109-validation.json`。

`NativeMonsterDropScriptCatalog`另解析实际/变体 `[drop avatar item]` 区段并验证其4+5倍率和累计三元组；普通/教程真实怪物目前没有该区段。NOTI38测试期间修正了两次自测夹具断言：首先按新generation显式验证，后将float pair weight改为修改单token而非插入重复`[item]`区段；当前Release/完整离线selftest最终通过，报告 `_tmp/monster-avatar-parser-20261109-r4-validation.json`。这一验证证明reader与受限wire codec，不代表服务器生成实际掉落。

普通monster概率公式的PVF阈值纯函数和CMonsterDrop `normal3/hell2/extra3`独立MT stream seed布局已被完整集成回归；最新联合 Release/selftest/data-snapshot 证据 `_tmp/monster-stream-layout-20261109-validation.json`，测试含PVF实际阈值、bourgeois修正、金钱/物品不同端点、各stream首个已知MT向量及自动测试隔离库恢复。生产生成仍缺真实market、LuckyPoint、item-rate-table独立RNG、装备grade/upgrade、party/event/PC-room owner，不可把显式纯context模型当作已上线掉落。

新增 archive-scoped `NativeItemFarmingRules` 读取 `etc/serverparameter.etc` `[drop upgrade rarity]` 与 `[drop bonus of dungeon level increase]`。稀有度按原生`std::map::insert`保留首个duplicate key，item ID 0保留为有效“无升级”候选；纯函数计算grade/dungeon multiplier及装备grade五候选、稀有度物品加权选择，要求上层传入GenerateRandomUpgrade自己拥有的随机draw，不和normal drop stream混用。实际PVF与加密fixture验证level倍率、首项权重更新、新旧generation隔离及inclusive边界，最新完整证据 `_tmp/monster-item-farming-20261109-r3-validation.json`：Release/selftest通过，运行库未变。

自测首次发现真实 rare-upgrade 表的首项为 itemID0、weight3500；原 parser 原先将其错判为非法。已依原生 `GenerateRandomUpgrade` 允许item0返回值、但其语义为不附加升级予以修正，并覆盖inclusive draw=0/first-weight/first-weight+1。后续核对同一owner的空表fallback：倍率表为空时装备grade立即返回固定首项且不消耗upgrade RNG，rarity表缺失返回0；PVF变体倍率3.0将total从5000提高到7000并测试draw6000选择后续grade，不再按原始5000硬限制。完整验证 `_tmp/item-farming-native-fallback-20261109-validation.json` 通过，Release 0 warning/error、运行库未变。

此模块还没有取代完整 `CItemList::create_item(type1)`：装备原型make_item、独立强化增幅、受损耐久、global libc随机、identity与随机词条等字段owner仍未闭合，故当前升级计算只是一项PVF输入和纯选择owner，没有被生产CMD39装备掉落调用。静态 85A `CItemAmplifier::checkInvestableItem` 明确 stackable 立即返回false，`CStackableItem::make_item` 重置amplify；已据此增加 `NativeItemFactory.CreateMonsterStackable`，仅对普通可表示stackable原型按当前PVF默认创建入口生成并标记 amplifier resolved。真实药水8474进入受限NOTI38行codec、装备创建拒绝及未解析marker拒绝均有回归，最新完整验证 `_tmp/monster-stackable-create-20261109-validation.json` 通过、运行库快照未变。该owner只闭合普通堆叠物type1创建；尚未与掉落概率结果、随机流、map drop registry或CMD43 pickup事务连接。

当前仍未完成目标主线：NOTI38/stackable codec、CMD43 reader/check predicate、PVF catalogs/weighted selectors和概率阈值都是独立组件；ServerHost CMD39仍发0个drop，CMD43仍无生产dispatch和`map_item` registry/生命周期。实际拾取需真实server UID的持有、库存原子事务、source monster/recipient副作用、NOTI39与原生ACK顺序。普通掉落随机生成和基础经验/初始LuckPoint数据缺口也未闭合，不能以离线协议通过代替这些业务完成。

HellParty分支另增 `NativeMonsterDropThresholds.HellItem/PassesHellItemDraw`，严格使用hell表自身level row、difficulty列、standard rate及0..1000的`random > drop_value`拒绝条件；normal table weights不混作hell输入。`NativeItemDropCatalog.MonsterPool` 新增Hell表range overload。真实PVF level45权重回归 `[335,875,1000,1400,1000]`，最终完整离线验证 `_tmp/hell-drop-helper-20261109-r2-validation.json` 通过、运行库未变；LuckPoint rarity和HellParty独立specific owner依旧不在此helper内。

Native source audit发现 rate-pool 筛选差异：`CItemGenRateTable::generateTable(...,include_random_option_items)` 普通 `CMonsterDrop` 传`true`，而 clear-reward generator 在选择前禁用random-option handle。本地 monster pool已去掉对RandomOption的排除；clear pool保留排除。真实creation-rate装备经PVF fixture追加`[random option]`后验证进入 monster pool而不进入clear pool，报告 `_tmp/random-option-drop-pools-20261109-r5-validation.json` 通过。生产随机词条的实际选择handler尚未实现，所以pool membership仍不意味着能创建该装备。

追加 `NativeMonsterAuxiliaryDropPlan` 为catch/avatar提供显式随机抽值纯计划：catch按原生每条有效记录单次概率draw，命中输出item/count（不对count重复抽）；avatar计算truncate(base×difficulty-grade×party-part)，保留threshold equality pass，并对每个dropCount使用严格 cumulative>draw，total endpoint可以miss。加密PVF avatar变体、真实catch item61733及概率相等/累计端点均有测试。最终完整验证 `_tmp/catch-avatar-plans-20261109-validation.json` Release/selftest通过、运行库未变。此计划不创建type1装备或avatar socket，不链接global libc流或NOTI38身份recipient，仍不启用生产生成。

### 2026-11-09：教程掉落上下文与拾取 TCP 链更正

A21 `MonsterRewardTable.MobRewardByLevel` 的100个数值按 `level=index+1` 导入 Native85 自有 SQLite `monster_reward_ref`。仅当Native85数据库尚无该表时seed；后续改表不被覆盖。Loader按85A `CDataManager::set_mob_reward` 将显式行写入等级索引，内部稀疏缺口维持0，并仅把最高配置等级以上补到199；这不是原始85A SQL dump的替代，普通 CMD46 结算仍未开放。新角色 LuckPoint=0依据85A `CUserCharacInfo::initialize`，A21 `seria_luck_value` 只作为用户指定的数值参照，未跨语义映射。

教程普通掉落的角色等级之前误用了怪物等级；现依85A `CMonsterDrop::_generateRandomItem(character_level,...)` 将角色等级用于金币上限、drop type阈值上下文和 item-rate pool。LuckPoint也从所选角色传入 rarity owner。随机词条选择现使用独立13路重复seed CMTRand流，并在普通装备fallback前调用PVF动态 `ChooseItem`；无LuckPoint的旧sidecar、随机词条装备及普通装备目前只做明确省略日志，不因此拒绝CMD39死亡包。普通装备完整create_type=1、属性物化、增幅/耐久、NOTI38尾部和CMD43装备库存路径仍是可离线推进的实现缺口；本轮未声称装备掉落完成。

接通并测试真实加密网络：CMD39产出普通堆叠物通知，CMD43以服务端UID查询房间map-item registry，库存事务成功后才移除UID并发送NOTI39及ACK；重复UID不重复入包。完整固定seed自测还确认当PVF抽到装备时会产生日志并继续清怪；完整教程八房CMD45网络回环通过。`_tmp/drop-context-and-equipment-guard-r5-validation.json` 记录Release/selftest通过、运行库数据库快照不变、未部署及未启动客户端。旧段落中“ServerHost CMD39仍发0个drop / CMD43尚未接线”是本轮之前的状态，以本节为准。
