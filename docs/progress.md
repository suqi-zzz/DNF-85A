# 85A 主线进度

## 当前续做入口

2026-11-19 起的持续静态修复以 [本地续做记录](static-repair-2026-11-19.md) 为准。该记录包含当前工作范围、已核对的参考、修改文件、回归结果和剩余缺口。历史部署记录保留在下方。

## 最新状态：2026-11-07

23:00 后按用户要求改为系统静态复核，详见 [完整流程审查与实施](systematic-repair-2026-11-07.md)。已纠正IDA包注册opcode的char截断并刷新调用方缓存，导出745命令定义、282响应reader、392通知reader及原生owner/实现缺口对照。源码新增只开放真实希罗克及大区归属、组3登录免认证位、奖励回调/库存顺序与增量修正、终点清房NOTI31、CMD117、flag31/CMD42原生回城、耐久扣减和会话统计。继续补齐通用物品目录、真实任务20槽与CMD31/32/33/34基础物品领奖事务、前置解锁、QP/EXP/等级/SP/SFP同事务、满包回滚，以及城镇CMD35位置持久化。十二职业初始装备、真实女剑前两个任务、八房通关/跳过/返回等独立数据库和加密回环验证通过，构建0warning/0error。新修改尚未部署，服务端保持停止，运行角色库摘要未变，未要求用户重跑测试。暂停仍未修复；已进一步确认旧bit4观察属于动画，正在追真正活动角色/AI/输入 owner，不能误报暂停成功。下文PID15480和20:54运行版为本轮之前状态。

20:54 教程物品修复已部署，详见 [药品、初始装备与暂停链](tutorial-inventory-and-pause-2026-11-07.md)。第三房真实 CMD143(flag38,reward1) 此前只存标志；现按原生 PVF 发 8474 药品一瓶，并以物品/旗标/收据同事务防重。初始武器直接装备槽11，旧数据一次性移动真实武器；新增 CMD19 穿脱及 CMD18 教程药品消耗，补齐最小 USERINFO/roster 的 compact 装备。构建、独立数据库库存回归、真实加密 TCP 回环和兼容层回调回归通过。先副本演练再备份部署，角色4 TEST 补药至快捷槽3并迁移武器，其他角色及所有教程进度审计未变。备份 `_tmp/pre-tutorial-inventory-20261107-205444`，服务端 PID15480。用户确认所有对白都不暂停；静态及隔离仿真进一步确认后续对白由客户端 UI185 本地 Pause，不依赖 CMD191。已加只读原生暂停/对象/timer观察，该问题尚未修复，药品及换装也仍待实机验收。

19:02 按用户“暂不实测、继续 IDA 修复其他内容”的安排完成新一批静态修正，详见 [读包、升级与续接修复](static-tutorial-requests-2026-11-07.md)：统一真实业务 reader 的有界非零加密尾部处理，修正 CMD481 地图从 61024 到客户端实际 61023，按 PVF 最低等级允许二级教程续接，补齐返回选角 CMD7 的状态清理，验证三种怪物与十六种对象脚本的原生 PVF/CRC 依赖。新增八房状态机遍历及真实加密 TCP 回环，已在隔离数据库验证建角/选角、异常请求后继续会话、首房清怪、CMD45 换房、第二房升级及重放、返回选角和二级重入。Release 构建 0 warning/0 error，完整自测及兼容层回归通过；备份 `_tmp/pre-tutorial-gate-validation-20261107-190228`，运行数据摘要不变，当前后台 PID 25128。未启动客户端，不再要求用户现在测试；真实客户端验收仍未完成。下文 61024 升级房间等旧结论已由本轮当前客户端汇编纠正。

18:01 当前服务器无已建立连接，客户端还未重新登录或建角；在保留现有游戏窗口 PID 31496 的前提下，已备份至 `_tmp/pre-tutorial-gate-validation-20261107-180103`，串行完成初始区域 NOTI24、可见位和登录预加载 roster 修正的构建、完整 PVF 自测及部署，均通过（0 warning/0 error）。部署前后全部账号/角色/物品/世界状态摘要相同，本轮没有再恢复或清除任何教程标志。当前服务端 PID 6220，兼容层 PID 35988 已重新接入原客户端并通过签名检查；新运行 DLL 与构建输出 SHA-256 一致。仍待用户手动新建女剑验证教程与换房，以及确认城镇模型实际显示；下文“尚未构建部署/PID 23336”等是此前轮次状态。

17:47 后继续静态补齐初始区域：原生 `Area::insert_user` 的 `[gate]` 分支以 NOTI24 把自身世界 UID 和真实坐标加入场景，当前模拟端此前缺失此通知；原生 `select_charac_set_visible_values` 还会显式设置可见 bit 0，当前最小 USERINFO 的零值也不正确。源码已加入严格匹配 PVF 初始入口的 NOTI24，并统一 USERINFO/区域名单/进副本可见位为 1；新增字段、顺序与拒绝错误区域的断言，兼容层通知 24 回调回归通过。登录时预加载认证账号的真实角色列表也已在源码修正，解决重连直接选角时空 roster 导致的错误 21。这些新增 C# 修改尚未构建部署，当前服务端仍为 17:40 版本。IDA 同时确认旧角色最高教程标志 36 会按原版跳过首登教程；当前客户端 PID 31496 等待用户新建女剑验证，旧角色进度保留。

17:40 已在用户完全退出游戏后，备份当前运行文件和数据库到 `_tmp/pre-tutorial-gate-validation-20261107-174003`，恢复角色 1 本轮误写的两个教程标志字段，并核对全部数据摘要与 16:46 测试前基线一致。CMD4 全局教程标志修正版 Release 构建 0 warning/0 error，完整原生 PVF 自测及兼容层回调回归通过，已部署并核对运行 DLL 与构建 DLL 哈希一致。当前服务端 PID 23336、客户端 PID 36044、兼容层 PID 22268，均已启动；角色列表 reader 实际读到 3 个角色。等待用户手动验证教程入口、模型和首房到 61023 的换房，尚未宣称通过。下文的“尚未构建部署/PID 8536”等保留为这次修复前的时间线。

16:54 的集中验收发现入口回归：CMD4 将持久化的全局教程 flag 36 错写成相对编号 4，客户端 `sub_137AD50` 因此自动发 CMD143(77)，跳过教程并进入尚未验收的圣魂船城镇入口。已核对原生 getter：它统一查询全局 ID 0..127，其中 0..31 来自普通位图，32..127 来自 Escalade 位图。源码已修正，并加入真实续接列表 `[1,2,3,30,31,36]` 等回归断言；尚未构建部署，当前游戏 PID 8536 仍由用户操作。对照 16:46 备份，已在隔离数据库副本验证只撤销这轮 CMD143(77) 的标志副作用，其他进度改变时拒绝恢复。待游戏完全退出后再执行备份、恢复标志、构建自测及部署。下文“普通位图不混入 CMD4 列表”的旧结论已被本段原生 getter 证据纠正。

16:47 集中验收版已部署并启动，详细证据见 [客户端状态与右门换房](tutorial-gate-contract-2026-11-07.md)。本轮纠正了旧探针的方向标注：真实右方向为栈参数 `args[0]=1`，EBX=4 是临时值；`+1868` 属于特殊分支，不能据其为零断言普通右门被锁。已补上本地兼容层遗漏的 NOTI3/487 分发，新增原始 NOTI3 reader 的 UID/对象/状态前后日志及 CMD45 构包观察。离线回调回归、Release 构建（0 warning/0 error）和完整 PVF selftest 通过；备份 `_tmp/pre-tutorial-gate-validation-20261107-164659`，部署前后账号原字段与全部角色数据摘要一致。当前服务端 PID 33588、客户端 PID 8536，由用户手动完成实机验收；换房效果尚未确认。下文保留的“未部署/PID 34164”均为此前轮次状态。

本轮静态补正了 CMD4 的两个持久化字段：对照 `Inter_LoadEtc::SendResult`，`getRegTime()` 现在来自独立 85A 本地账号的持久化 `created_utc`，不再在每次选角时写当前时间；旧 native85-local-v1 数据库启动时会从最早角色创建时间回填该列。CMD4 的可变尾部也按原生语义只发布 Escalade 教程标志索引（0..127），普通 32 位 tutorial_flag 不混入该列表。CMD45 parser 已按原生 `read()` 恢复 `trap_bits:u16` 的线上消费；`trap_bits_read` 是 `get_short()` 成功标志，不是额外线字段。新增非零哨兵 fixture 验证 `trap_bits`、clear counts、map play times、map clear count 和尾部 dword 偏移。Release 构建与完整 `--selftest runtime85/Data/Pvf/Script.pvf` 通过；没有部署到仍运行的服务端 PID 34164。

今晚针对“对白期间世界是否应暂停”的静态复核：`Tutorial_atslayer.dgn` 只定义 8 格迷宫、房间映射和路径门对象；女剑首轮 `tutorial_atswordman_01..07` 来自客户端读取的 `etc/tutorialinfo.etc`。85A 服务端的 CMD191/NOTI170 协议路径依据请求 `pauseState/storyType` 转发 type 1/2；旧日志中曾出现 type 1 的 `pause=0` 与 `pause=1` 两个往返，但不能证明它们对应用户最新截图，也不能证明客户端实际暂停了怪物 AI/角色输入。当前不能把对话窗口当作 CMD45 未构造的已证实根因。门状态由客户端消费 NOTI38 清怪，换房触发则先由客户端 door helper 做本地玩家/场景状态检查再构造 CMD45；服务端只有收到合法 CMD45 才进入 `CParty::move_map` 并发下一房 START_MAP。已从 `Tutorial_atslayer.dgn` 严格抽取最低等级、基础等级、经验倍率、无疲劳标志和冠军数组，并把首次教程等级校验改为读 PVF。Release 构建与完整 `--selftest runtime85/Data/Pvf/Script.pvf` 均通过；未部署，服务端 PID 34164 仍运行。

新增旧 native85-local-v1 账号表迁移 fixture，验证有角色账号按最早角色时间回填、无角色账号有正的初始化时间；完整 selftest 中该断言通过。完整原生 PVF 核验也重新通过：403,920 个条目 CRC 全部正确。证据时间线复核修正了门字段采样结论：`+0x30` 的 840 次全零读数发生在 00:04–00:07，早于 00:30 部署的 CMD15 NOTI3 顺序修正版，因此不能作为修正版运行时字段仍为零的证据。当前仍运行的 PID 34164 在其后 03:07 启动；本轮未停止/重启它，也未部署 Release DLL。下一次集中实机验收需要在修正版流程中同时确认 CMD4 UID、CMD15 NOTI3 UID/state 与门对象 `+0x30`。

今晚静态推进修正了选角完成链：对照 rednf/85A 的 `Inter_LoadEtc::SendResult` 和 IDA `sub_55E2F0`，确认 CMD4 成功不能只发 `[1]`。它必须在角色/背包/ETC 加载完成后发送 170 字节成功体（世界 UID、疲劳、任务槽、村庄和教程尾），紧接 class=1/cmd=658 的 AvatarCoin 同步，再进入 USERINFO/NOTI3 世界入口。模拟端已按该时序实现，Program 自测新增字段偏移和同步体断言；Release 构建与完整静态 selftest 通过。旧部署服务端 PID 34164 未重启，尚未进行实机验证。

这也给此前门对象 `+0x30` 恒为零提供了新的可验证解释：`sub_5AC950` 只会把 NOTI3 的 state 写入通过完整 CMD4 世界 UID 建立的对象；旧短 CMD4 可能让 `sub_55E2F0` 的 reader 越界并使 UID/对象映射未初始化。当前只修正协议体和时序，未强制写门字段；待最后集中实机验收确认 `+0x30` 是否随完整 CMD4/NOTI3 变为 1。

本轮按静态优先路线复核了 rednf/85A 的 `CUser::SendCmdOkPacket`、`Inter_LoadEtc::SendResult`、`CParty::game_start`、`GameWorld::goto_dungeon` 和 `CBattle_Field::MakePacket`：CMD4 的完整成功体由 Inter_LoadEtc 在异步加载完成后发送，长度 170；随后是 AvatarCoin 同步。CMD15 先发 NOTI3（`count + uid:u16 + state=1`），再发基本角色信息、UDP_HOST、NOTI27；CMD16 的 NOTI28 由包头携带 dungeon/difficulty，正文从 maze/boss 字段开始，随后是 NOTI487 和 NOTI29；CMD45 换房只发 START_MAP。模拟端已用自测锁定这些顺序和 `USER_AREA` 的 area=255 哨兵，新增断言覆盖 `GameWorld::goto_dungeon` 的 10 字节字段布局。当前未重启服务端或客户端，实机仍留给后续验收。

今晚静态复查补正 CMD4 时序：通用 `CUser::SendCmdOkPacket` 的单字节体只适用于普通成功命令；当前客户端 `sub_55e2f0` 对选角完成包会继续读取 Inter_LoadEtc 的 170 字节字段，并清除选角 pending、初始化世界 UID。模拟端现按客户端消费契约在 USERINFO/NOTI3 前发送完整 CMD4 体及 AvatarCoin 同步，并保留 UID 日志。自测覆盖完整字段、后续 UID/PVF 链；Release 构建与完整 `--selftest runtime85/Data/Pvf/Script.pvf` 已通过，尚未部署到仍运行的服务端 PID 34164。

独立 Native85Server 已由实机日志确认角色进入新角色女剑教程。CMD39/45 非零 cipher tail 解析已修正；教程 CMD481 按 PVF 经验/SP/成长表事务升至 2 级并发 NOTI37/USERINFO；CMD143 教程旗标现在持久化普通位图和独立 Escalade 位图。18:20 实机释放技能时发现 CMD38 parser 因要求 10 字节加密尾部全零而主动断开游戏，已按原生 85A reader 改为忽略有界尾部。18:44 部署版复测中技能包连续通过，两只首房怪物被接受击杀，用户确认攻击提示消失、房门打开；但服务端直到 18:58 会话正常退出都未收到 CMD45，因此过门触发尚未验收。详情见 [教程击杀与换房](tutorial-death-2026-11-06.md)。

23:10 后续复测仍未进下一房；服务端日志确认客户端会话未发送 CMD45，客户端随后断开。只读分支追踪发现 `sub_9C4680` 中共享对象 `+0x30` 的零值检查可直接跳过 CMD45 构包，但尚未捕获该字段的实机值；目前只记录候选门槛，未改动服务端或运行数据。后续定位见 [教程击杀与换房](tutorial-death-2026-11-06.md)。

23:18 已确认教程 DGN 声明了原生右侧普通路径门 364，首房也含 `[pathgate pos]`，门资源来自 PVF；NOTI28/29 的原生发送格式本来就不携带门对象 ID。代码还存在 CMD45 之前的候选列表非空、包含本地 actor UID 两道客户端检查。已准备限时只读 Frida 脚本记录这些值，待下一次人工启动的客户端实测；本轮没有改动服务端。

本轮静态推进：本地 IDA 数据库确认 `sub_5AC950` 的 NOTI3 reader 读取 `count + UID + state`，并把状态写入门 helper 检查的对象字段；`sub_9C4680` 在该字段为 0 时跳过 CMD45。对照原生 `CParty::move_map` 后修正模拟端：初次 CMD16 仍为 `NOTI28 → NOTI487 → NOTI29`，CMD45 换房成功只发送 `START_MAP`，不重复发送初次进图的 `NOTI487`。新增原生 quest `[dialog]` PVF reader，已扫描 3,429 个 quest、读取 159 条对话记录；原生任务 4637 的 `raw_00=1, raw_08=130` 不匹配教程地下城 10003，不能伪造为教程暂停任务。Release 构建和完整自测通过；尚未部署或启动客户端。

偏移更正：此前把门 helper 的 `+0x30` 检查和 `+0x532` 检查误当作同一对象字段。CMD45 的前置状态检查实际通过 `sub_B56470` 取得对象，再读 `sub_14D9700(obj)+0x20`，即该对象 `+0x30`；此前 840 次动态采样确认为 0。`sub_9C4680` 后段另经 `sub_5AFC40`/`sub_6A00F0` 访问候选对象的 `+0x532`，属于另一检查。直接写 `+0x532` 的单字节写目前只看到对象析构清零；若干写 `+0x530` 的函数可能覆盖相邻字节，但对象类型与运行时关联尚未确认，不能据此补写或强制开门。

本轮暂停链静态复查：IDA 找到客户端 CMD191 的暂停/恢复发送路径及 NOTI170 reader；85A 原生服务端对 `storyType=1/2` 无条件转发，对 `storyType=0` 按活动 quest 的 `[dialog]` 与地下城/地图匹配。当前模拟端已有 `type=1/2` 转发，但没有角色活动 quest 槽，`type=0` 仍延后。历史会话日志曾记录 `type=1` 的 pause=0 与 pause=1，并在约两秒后恢复；这不能证明最新截图时的状态。详见 [教程击杀与换房](tutorial-death-2026-11-06.md)。

本轮继续打通 PVF 教程数据链：新增 `NativeTutorialInfo`，严格读取原生 `etc/tutorialinfo.etc` 的 `[at swordman]` 段，验证女剑首轮七条 `[say]` 记录（`tutorial_atswordman_01`～`07`）及其字符串类型；`ServerHost` 启动时也会拒绝缺失或截断的教程对白表。Release 构建 0 警告/0 错误，完整 `--selftest runtime85/Data/Pvf/Script.pvf` 通过。该表由客户端直接消费，当前未把对白伪造成服务端 quest 状态或额外协议包。

NOTI3 字段宽度也已由 IDA 包装器补证：`sub_5AC950` 的计数和状态使用 `sub_144D710`（u8），UID 使用 `sub_144D740`（u16），与原生 `CParty::game_start` 和模拟端 `count + uid + state` 完全一致；当前门卡点不是把 UID 写成 u32 的宽度错误。

下文按历史日期保留，不应把早期“选角未实现”描述当作当前状态。当前运行入口仍是 `runtime85/`，不启动 A21 归档实验。

## 当前主线纠偏：A21 仅作参考

- 用户明确禁止直接拿 A21 作主骨架。旧 `Server/`、`Tool/` 和旧 PVF 分析工程已移入 `reference/A21-experiment-2026-11-05/`，旧客户端启动入口停用，旧运行副本只保留回溯。
- 主工程改为独立 `src/Native85Server/`；无 A21/PvfLib 项目引用，不迁用旧数据库或旧 PVF。加密源码 `native/crypto85/` 来源于所给 85A 实现，独立保留核验。
- 新数据副本为 `runtime85/Data/Pvf/Script.pvf`，与原生客户端 PVF SHA-256 相同：`b4ee7ef6d9bb091acde8115a09e5bc54fbc1d3a77e13515065f40b4ddf85bc38`。
- 已独立实现 GUID 头 PVF 目录、数据解密、字符串表、编译脚本 token 和频道定义读取。实际读取 403,920 个文件、服务器组三组共 98 个频道，数据来自原生 262,960,752 字节 PVF。
- 原生 opcode 从提供的 85A PacketEnum.h 直接生成；不使用 A21 数字映射。
- 独立频道服务、十四算法加密、账号登录、角色列表与建角事务已实现。当前支持手动联调；**选角和进入世界尚未实现**。以下旧实验历史不能当作新主线完成证据。

## 独立主线联调：2026-11-05 23:04

- 新入口为 `tools/run-native.ps1`、`start-server.cmd`、`start-client.cmd`；运行目录 `runtime85/`，不启动归档 A21 工程。
- 修正初始握手加密：原版常数 `71646901 = 0x04453EB5`，应 XOR B5 后 ROR 6；独立重写时误用了 ROR 3，导致客户端解析 CHANNELINFO 时越界。客户端 `DNFServer_FirstFault.log` 的 22:59:27 记录对应此失败轮次。
- 已增加固定向量 `00 01 55 FF -> D6 D2 83 29` 回归检查。Release 构建 0 warning / 0 error，独立自测 33 项通过；不以此代替实机验收。
- 23:04 修正版已部署启动，日志确认原生频道 38 登录、非零 UID 1、角色列表请求、佣兵与广告请求均完成；原生客户端仍在运行。按钮和建角结果待用户手动操作确认。
- 独立角色数据保存在 `runtime85/Data/native85.db`；创建事务写入账号归属、CP950 名称、PVF 初始属性与三件起始装备。未预置角色，未迁用旧数据库。
- SELECT_CHARACTER 仍明确返回未支持，不伪造成功。下一步依据提供的 85A `player/session` 原实现迁移选角与世界初始化。
- 当前 PID/创建时间以 `_tmp/native-session.json` 为准；旧 `_tmp/session.json` 不是当前主线运行记录。
- 用户实测：选择频道、结束游戏均正常；创建角色仍无反应，未收到 CMD5。

## 全频道：2026-11-05 23:11

- 按用户要求移除普通环境筛选，三个原生服务器组共 98 个频道全部监听并下发：cain 31、diregie 31、siroco 36。组名映射依据提供的 `environment.cpp`；保留环境类型 0、3、8、11、13，不将特殊频道改为普通。
- 包含死亡峡谷、交易/拍卖及 siroco 的 52～56 PvP 频道。端口采用 `组号*10000+频道号`，组号与频道环境均随会话发送。
- 已逐一进行 TCP 连接检查，三组分别 31/31、31/31、36/36 连通，无失败。此检查只确认入口可用，特殊玩法及进入世界仍未实现。
- 独立 Release 构建 0 warning / 0 error，35 项自测通过。部署脚本已修复重复部署目录嵌套问题及旧 READY 日志误判。

## 以下为已归档实验历史

目标：纯 Windows 本地服务端；实机完成频道选择、创建角色、选择角色、进入游戏。主线由 Codex 维护，DSH 的零散交付必须经 `reviews/incoming/` 审核并入。

## 2026-11-05 已确认

- 主文件从 DSH 工作区迁入，逐文件 SHA-256 复验通过，清单见 `migration-2026-11-05.json`。
- 主源码树为原 DSH `work-server2`；原始 A21 和 140828 源码作为只读参考迁入 `reference/`。
- 原生客户端 PVF 为 GUID-header 格式，与 A21 的 PvfLib 格式不同。新增 `tools/native_pvf.py` 只读解出其真实频道表。
- 原生客户端 `DNF.exe` 的磁盘 SHA-256：`378c3d66ee380e8e662e8c75f4cc87bb3a9e1457010b672cd517d95b1bb64077`。
- 通过 Frida 只读跟踪确认：旧文本频道脚本导入结果缺失，所有频道的本地查表返回空。
- 客户端 `0x464351/0x46436B` 验证频道名称反引号，`0x4647A7` 在十个浮点字段后还读取描述字符串；缺失字段会设置无效标志，并于 `0x46487F` 跳过登记。
- 已从原生 PVF 导出正确资源键/频道编号，补全当前文本 importer 所要求的空描述字段。生成器为 `tools/export_native_channel.py`，生效配置保存于 `config/channel_info.etc` 和 `runtime/channel_info.etc`。
- **computer-use 实机通过频道列表显示、普通频道选择和进入空角色选择界面。** 已改用原生加密链和本地账号绑定，登录不再退回共享默认账号。

## 正在推进

- 将 C2S 包头从 A21 的 14 字节改为 140828 的 13 字节，S2C 仍为 15 字节。协议 END 值依据原生 PacketEnum.h 调整为 745/715。
- 原 A21 运行链没有实现原版十四算法、PI 和 CRC；曾错误地把 85A PIV(315) 当成 A21 邮件请求。现已移植原版加密和完整性校验，实际登录、设置、GET_USERINFO 等客户端请求已通过解密和 CRC。不能据此认为全部 A21 高编号命令适用于 85A。
- `Tool/Native85Cipher` 已构建独立 x64 Windows DLL，十四算法基础往返检查均通过；这不等于客户端兼容验收通过，需继续用实机请求核对。
- 新增 `Native85Cipher.cs`：原生完整密钥通知、包体加密、MD5 派生尾、特殊 CRC、按连接滚动 PI；实机已验证双向工作。
- 当前客户端初始通知即使 SK 地址数为 0 仍读取两项 UDP 端口；已补齐，协议表数量提示在实机消失。
- 新增本地票据解析，限制 loopback 并绑定票据里的账号。当前测试账号 `codex85` 为 account_id=2；原 account_id=1 的历史数据保留。
- USERINFO2 头改为原生两项 u8 槽位、u8 管理等级、u32 管理点数、u16 角色数；条目去掉 A21 rename/clone-title 等版本尾，采用原生外观记录和 roster 尾。
- 最新 `loginack1` 构建还改写了原生成功登录 ACK：账号 DSTR、状态、频道类型、账号 ID、固定 16 字节 relay 存储和原生尾。此轮尚未由 Codex 验证创建入口结果。
- 最新 Release 构建为 0 warning / 0 error。`--selftest-native85-startup` 共 26 项通过，failures=0；包含包头、CRC 已知向量、密钥长度、初始通知字段、本地票据拒绝路径、十四算法基础往返和坏块拒绝。
- 从 DSH 迁来的 apphost 带原目录执行标签，直接创建新输出目录时曾被拒绝。本轮改用系统已安装的 `dotnet.exe DfoServer.dll` 启动，未改 ACL、未提权。

## 当前运行记录

- 本轮启动 PID、日志目录见 `_tmp/session.json` 与 `_tmp/` 中记录；只操作该文件登记的进程，不按名称批量终止。
- `_tmp/.running` 由当前主线任务持有。
- UI 使用 `computer-use` 技能的 node_repl + `@oai/sky`，当前目标 DNF Taiwan。每次动作均依据新截图，操作后刷新。
- 原有 DSH 探针包含过期路径，不能直接运行。

## 人工测试交接

- 用户已返回，接管后续实机测试；Codex 停止桌面/客户端输入，不再自行重启测试进程。
- 运行标签和实际 PID、创建时间以 `_tmp/session.json` 与进程检查为准；`loginack1` 为旧一轮，已由 `native-lobby-fix` 服务端修复版替代。
- 启动入口 `tools/run-local.ps1`，最新构建已部署到 `runtime/`。测试期间不要运行 `-Restart`；它会终止本轮登记的客户端与服务端。
- 人工下一步：选择普通频道 → 创建角色 → 返回角色列表确认保存 → 选择角色 → 进入游戏。
- **创建角色、选择已创建角色、进入游戏尚未验收通过。** 上次 Codex 观察到创建按钮没有打开职业界面，随后修正了成功登录 ACK；等待本轮人工结果，不得宣称已完成。

## 角色页按钮无响应修复轮次

- 用户报告角色页的创建、选择频道和退出按钮无反应，随后确认手动强制结束了客户端。只读日志证明点击退出时实际发送 CMD3，服务端也发出了 ACK；不能把按钮悬停/页面显示当作交互验收通过。
- 确认登录成功 ACK 的 relay IP 被错误补为 16 字节。当前客户端的 DSTR reader（`0x13C9810`）按声明长度调用 `0x144D7A0` 推进；本机 IP 长 9 字节，额外 7 字节导致后续端口、安全认证与就绪状态字段错位。已删除该填充，并按当前客户端消费顺序补回归测试。
- 确认旧数字分发表的两条错路由：原生 439（佣兵信息）进入 A21 装备强化解除，原生 486（广告列表）进入 A21 抓娃娃入口。已增加明确的原生大厅入口：佣兵仍查询现有 MercenaryService 的真实快照；无广告配置按参考 85A 实现回复完整零条列表，不执行抓娃娃业务。
- 修复版 Release 构建为 0 warning / 0 error；原生启动/协议自测 39 项通过，failures=0。源码和部署产物仍需核对哈希。
- 已确认客户端退出后备份旧运行 DLL，更新并启动服务端；没有自动启动客户端或操作桌面。
- 手动启动入口：项目根 `start-client.cmd`。按钮、建角、选角与进入游戏仍须本轮人工复验；本次不宣称实机问题已解决。

2026-11-07 00:04-00:07 当前用户操作中的客户端 PID 33820、服务端 PID 35020 保持运行。只读 Frida 采样于 `_tmp/gate-field-now.jsonl`、`_tmp/gate-field-now2.jsonl`：`sub_9C4680` 连续调用 720 次，方向均为右、候选列表长度始终为 1；候选对象与 `sub_B56470` 返回对象相同，指针始终为 `0x24660848`。已直接读取该对象 `+0x30`，840 次 getter 观测全部为 0；门 helper 均返回 1，但两轮采样合计没有 CMD45 构包调用。IDA 反编译的 `0x9C4850` 检查 `[sub_14D9700(obj)+0x20]`，即对象 `+0x30`，为零时跳到清理出口 `0x9C4822`，绕过 CMD45 构包。故当前已实证门不进入下一房的直接阻断点在客户端 gate 对象状态字段，而非服务端 CMD45 parser/地图邻接校验。尚未识别该字段的类型与应由哪个教程事件设置；也未改服务端代码、运行文件或角色数据。后续沿 `sub_B56470` 对象 `+0x30` 的创建/写入路径及首房清怪、教程事件处理追查，不能擅自把该字段强制设为非零。

2026-11-07 IDA 进一步确认 `sub_5AC950` 注册为 NOTI3 reader，读取 `count + U16 UID + state` 并写入 `sub_14D9700(obj)+0x20`，正是门 helper 检查的状态字段。继续对照原生 `CParty::game_start` 后确认：CMD15 的 `goto_dungeon` 成功后立即广播 NOTI3，再发送基本角色信息、UDP_HOST 和 NOTI27 副本选择；CMD16 才发送 NOTI28/29。模拟端已将 NOTI3 放回 `WorldPackets.EnterTutorialDungeon`，`StartTutorialDungeon` 只生成 NOTI28/29。Release 构建 0 warning/0 error，完整 `--selftest runtime85/Data/Pvf/Script.pvf` 通过，自测覆盖两阶段顺序。当前未部署，不能据此宣称实机验收通过。
2026-11-07 00:30 已部署该修正版到 `runtime85`。旧服务端 PID 35020 无 Established 客户端连接，客户端和兼容进程均已退出；运行目录 DLL 已备份到 `_tmp/pre-noti3-order-20261107-0021/`。Release 与运行 DLL SHA-256 均为 `76B7AF4C1592F91E4E7D19E05CDE2B20C092D950F2A86D9F8DB5EE4BF226084E`。新服务端 PID 35588 已监听频道端口并记录 `READY native85-only groups=3 channels=98 jobs=12`。未启动或操作游戏窗口，等待人工实机验收。

2026-11-07 静态推进轮

- 按主线要求先暂停实机联调，重新核对 `CParty::game_start`、`GameWorld::goto_dungeon`、`DisPatcher_MoveMap`、`Dispatcher_DungeonEventStoryPause` 与客户端既有 IDA 记录。原生 CMD15 顺序仍是：逐成员 `goto_dungeon`/写入 state=1 的 NOTI3，随后基本信息、UDP_HOST、NOTI27；CMD16 才产生 NOTI28/29。模拟端对应顺序已由自测锁定。
- 修正 `WorldUidAllocator` 的回收语义：释放的 16 位世界 UID 进入有序 free-list，下一游戏会话可安全复用；活动 UID 与账号 ID 继续分离。此前该回收断言失败，已修复。
- Release 构建 0 warning / 0 error；`--selftest runtime85/Data/Pvf/Script.pvf` 全部通过，包含 UID 会话复用、PVF 八房怪物/门几何、NOTI3→CMD16 时序、CMD39/45 固定字段及非零加密尾部回归。
- 原生 CMD191 的源码确认：故事类型 1/2 无条件转发，类型 0 只有活动任务 `[dialog]` 的地下城/地图匹配才转发。当前实机日志收到的是类型 1 的暂停/恢复，服务端已发出 NOTI170；因此“对话期间仍可操作”不能仅凭类型 0 缺失解释。PVF 任务对话结构已定位为 `[dialog]` 七个数值字段加文本，尚未把全量任务系统伪造接入教程。
- IDA MCP 已按只读 profile 尝试对 `D:\网单\DNF\85A\DNF\Run\DNF.exe` 做 headless 分析；该 55 MB 客户端在约 13 分钟后仍停留在 `idb_open` 自动分析阶段，没有产生新的 RPC 结果，已停止本轮仅由此任务启动的 MCP/worker 进程。已有 `_tmp/ida-*` 证据继续作为当前客户端依据，未修改 IDB、客户端或运行数据。
- PVF 对话链核对结果：女剑教程 DGN `Tutorial/Tutorial_atslayer.dgn` 在 `dungeon.lst` 中的资源序号是 99、业务地下城 ID 是 10003；与女剑职业线相邻的 quest 4637 `[dialog]` 原始字段为 `raw_00=1, raw_08=130`，并不匹配地下城 10003。全量 quest `[dialog]` 扫描中唯一出现 `raw_08=10003` 的是 4228（Gent 东门、等级 56、类型 0），不是新角色教程。由此不能把教程对话暂停链伪造成“女剑 quest 4637”；当前教程 CMD191 类型 1 应继续按客户端内置事件处理，类型 0 仍需真实活动任务状态后再转发。

2026-11-07 03:03 静态链路补全并部署

- 原生 `CParty::dungeon_start` 与 `CParty::move_map` 的时序核对确认：`NOTI487`（u16 threshold + u8 state）只位于初次 `START_MAP` 前；换房成功路径只发送 `START_MAP`，并执行服务端加载计时器、完成加载状态重置和成员状态更新。模拟端已按此修正，保留 CMD37 后的 `NOTI30` 完成加载确认。
- 新增 `NativeQuestDialogCatalog`，按原生 pair-string token 读取 quest `[dialog]` 七个数值字段及文本，并由自测核对 159 条记录与 4637/4228 的实际字段。Release 构建 0 warning / 0 error，`--selftest runtime85/Data/Pvf/Script.pvf` 全部通过；本轮没有部署或启动客户端。
2026-11-08 继续完成CMD46原生报告保护字段/0..4成员数校验，并移除CMD45每房重复扣疲劳；Release与完整离线加密回环通过。IDB核对了客户端CMD45字段宽度及原生换房只发START_MAP的owner；当前正式服务PID 29884未重启，实机门触发是否发包尚未验证。详见 [完整流程审查与实施](systematic-repair-2026-11-07.md)。
2026-11-08 为真实加密CMD45增加清房前拒绝回归：活怪存在时响应原生错误20且不发布下一房，清房后同一网络路径能换房。Release与全量离线自测通过；未部署，正式PID 29884保持运行。此项不替代实机确认客户端是否发出门触发请求。
2026-11-08 复核85A本机安装树和源码包没有原生SQL/数据库导出，运行库只有native85.db；评级公式与原生calRankPoint/getRankIndex一致，未改正确逻辑。基础怪物经验和luck_point初始值仍缺原始数据库证据，普通生产结算保持未接入。
2026-11-08 接入原生账号热键 CMD198/NOTI452：合法键表格式校验、账号/type分表持久化、角色切换时按原生类型同步。加密 TCP 隔离回归验证重开持久化与通知先于选角成功应答；Release及完整自测通过。未部署，客户端实机消费仍待后续集中验收。
最终修正测试将NOTI452加密body拆分为固定通知字段和有界块尾；完整Release及隔离自测0警告、0错误、退出码0，测试目录自动清理。本地正式运行DLL未替换，PID 29884持续运行。
完成 CMD197 固定38项 ETC 设置账号持久化、登录 NOTI173 默认payload、成长外观 bit1 与 NOTI446/356 区域投递；加密回环覆盖保存/重载/选角USERINFO，区域fixture覆盖移动后接收集合。Release与全量selftest通过，运行DLL/数据库未部署改动。副本Party可见状态路由和客户端实机消费仍待后续工作。
继续接入原生 CMD365 quick-chat 两段payload与 type1 final flush，600字节账号内容经隔离SQLite持久化并由 NOTI173 恢复。真实加密 TCP 回环覆盖首段暂存、末段提交、数据库重载、no-op flush dirty 清理与 NOTI173 两槽偏移；Release/全量自测退出码0。运行 DLL 和数据库均未部署修改；最后核查时服务端未运行。

2026-11-09 A21经验数值导入及掉落/拾取链继续完善：按用户明确要求，从 A21 `MonsterRewardTable` 取等级1..100的基准值，作为 Native85 自有 `monster_reward_ref` 表仅在该表缺失时的一次性seed；85A `set_mob_reward` 的内部缺级保持0、最高已配置等级以上补尾至199。Native85新角色 LuckPoint 按85A角色初始化器设0并持久化；旧sidecar缺失值不从A21账号 Seria booster 字段映射，而是在装备尝试日志跳过，避免击杀包/教程房间卡死。

教程 CMD39 生成器现将真实角色等级、金币与 LuckPoint 传入上下文；普通装备使用独立13路随机词条selector，随机词条或普通装备被选中时明确记录未物化原因并继续接受怪物死亡。装备 `Inven_Item` 完整尾部、增幅、耐久、词条属性、NOTI38编码和装备拾取仍未完成，当前不发布不完整装备。

补齐真实加密 TCP CMD39→NOTI38→CMD43→NOTI39/ACK、SQLite库存持久化和UID重放拒绝测试。最新 `_tmp/drop-context-and-equipment-guard-r5-validation.json`：Release 0警告/错误，完整离线selftest通过，运行角色库快照不变；未部署、未启动客户端。覆盖八房教程清怪换房回环，但不替代用户客户端实机验收。

2026-11-10 赛丽亚起始任务静态复核：已接任务列表以 F2/CMD4 活动槽为准；赛丽亚“委托”展示的是 NPC 候选任务，不能用它判断已接任务状态。原生 PVF 证实 4634 `n_quest/atswordman/sq_ats.qst` 为 `[meet npc]`、`[int data]=2`、NPC/完成 NPC 均为2；`npc/npc.lst` 的2是 `Seria.npc`，她的 `[click mark]` 也含4634。角色7存档位于 SaintHorn area3；女性地图变体 `(f)gate_sainthorn.map` 的 `[NPC]` 段包含 Seria ID2。85A `Quest::get_init_trigger` 对该类型初始值为1，CMD33 flags=0后归零，服务器已有更新/领奖事务；IDA 客户端存在按NPC事件构造CMD33的路径。只读角色7存档仍为 `4634:1`，观察到的会话没有CMD33/CMD34，因此未发现可静态归因的服务端触发缺陷，剩余需观察客户端正常点击NPC时是否进入该事件并发包。Release、`--selftest-quest`、`--selftest-town-wire` 均通过；未部署、未操作窗口、未改角色数据；实机窗口仍由用户控制。

2026-11-10 首任务缺口与 CMD33 证据复核（静态轮，未部署）

- 重新核对实机环境：运行中的服务端为 PID 32200（10:35:28 启动），客户端 PID 19468 与兼容层 PID 23456 均已退出；交接文档记录的 36172/25092/28812 已失效。测试角色是 8 号（女鬼剑），不是文档所写的 7 号。
- **运行二进制与源码不一致**：`runtime85/Native85Server.dll` 为 07:56 版本，工作树 Release 产物为 09:42，SHA-256 不同且 `NativeQuestCatalog.cs`、两个 SelfTest 比运行 DLL 新。10:35 那轮实机日志不能代表当前源码行为。
- 复核 `TUTORIAL_FLAG` 两次日志（flag=77 granted=0、flag=31 rejected）为**原生一致行为**，不是缺陷：`CUserCharacInfo::setCurCharacTutorialFlag`（`cuser_character_info_runtime.cpp:5009`）对已置位的 flag 返回 0 不写库；`Dispatcher_ChangeTutorialFlag::dispatch_sig`（`packet_dispatcher_world_session.cpp:100`）先查 `get_state() <= 1`。模拟端用 `activeCharacter == null` 等价判断，语义一致。
- 逐个核对角色数据确认「教程位满 + 任务栏空」并非数据层死档：角色 8 的 `ClearedQuests[4634] == 0`，4634 仍在 `AcceptableList` 候选内；角色 6 持有 1016 时教程位为 `0xC0000006`（部分完成），凡被写到 `0xFFFFFFFF` 的角色首任务均为空。同期服务端日志未见 CMD33，但这只能说明该次服务端没有观察到请求，不能单独断定客户端 NPC 事件、socket 发送、路由或服务端接收中的哪一段失效。
- 新增 `NativeInitialQuestCatalog`：按 PVF 字段派生各职业首个任务（`[common unique]`、等级 1..99、`[meet npc]`、无前置、`[quest type]=3`、排除 `[job change quest]`/`[creature kind]`/`[creature level]` 成长觉醒链、排除 Event/Mobile/PVP/Title/urgent/Expertjob/Epicjob 资源树）。12 职业唯一命中：11 个职业→**1016**，女鬼剑→**4634**。不唯一或缺项直接抛错，不做猜测回退。`NativeJobIds` 增补 `Count`/`AllTag`/`TagFor`。
- 发放逻辑 `LocalStore.GrantInitialQuestIfMissing` 为幂等兜底（已有任务/已完成/仍在教程内一律返回 null），暴露为显式命令 `--grant-initial-quest <PVF> <账号> <角色>`。**曾尝试在选角流程自动补发，已撤回**：加密回环自测 `native initial quest accepts through actual encrypted dispatch` 立即失败，且该做法会抢在原生 CMD31 之前占用槽位、破坏原版接取流程。新增断言锁定「教程位满但任务栏空的角色，4634 必须仍在 NPC 候选列表」，防止以后把「未接上」误判为「被吃掉」而做破坏性补齐。
- 复核交接文档的 CMD33 证据：`sub_B1D410` 的 `n2==0` 分支将 CMD33 echo、quest ID 和 flags 写入共享命令构包缓冲区，然后调用 `sub_2CA02B7()`。该虚拟化 stub 含垃圾字节与 `call/pop/lea/jmp` 接力，不能可靠反编译；其返回值 1 不能证明数据已进入 socket，也不能证明目标是游戏服连接。CMD33 到达客户端构包层已获静态证据，socket send/peer 与服务端接收仍未证实。
- `tools/ida_query.py` 改为支持 `--args-file`/`--output`/`--port`/`--timeout` 的白名单版本（仍仅限只读分析与 IDB 会话工具）。
- Release 构建 0 警告 0 错误；`--selftest-quest` 两条 PASS；完整 `--selftest` 通过（217 条 PASS，退出码 0）。**未部署、未启动客户端、未改角色数据**；运行 DLL 仍为 07:56 版本。

2026-11-10 全职业教程目录化与部署

- 部署了首任务派生版（运行 DLL SHA `edea47d6…`，PID 38536），随后部署教程目录化版（SHA `36807127…`，PID 16916）。两次部署前均确认无 DNF.exe、7001 无 Established 连接，并分别备份到 `_tmp/pre-initial-quest-deploy-20261110-111540`、`_tmp/pre-tutorial-catalog-deploy-20261110-112410`。运行 DLL 与构建产物 SHA 一致。
- **教程对话表已全职业化**：`NativeTutorialInfo` 去掉 `job != 11` 硬拒绝与单一 `[at swordman]` 常量，改为按职业 ID 索引 12 个段落，并新增 `SectionNameFor`。核实了一个真实数据差异：`etc/tutorialinfo.etc` 用 **`[atgunner]`/`[atfighter]`/`[atmage]`（无空格）**，而 `n_quest` 的 `[target character]` 用 **`[at gunner]`/`[at fighter]`/`[at mage]`（有空格）**；两张表拼写不同，不能共用同一字面量，自测已分别锁定。各段 `[say]` 条数实测为 7/7/7/7/8/10/9/7/7/2/2/7（顺序为剑魂/格斗/枪手/魔法师/圣职者/女神枪/盗贼/女格斗/女法师/魔剑士/缔造者/女鬼剑）。
- **教程地下城已按职业选择**：`NativeTutorial` 去掉 `DungeonId = 10003` 常量与 `job != 11` 拒绝，改为 `DungeonIdFor(job)`。依据是客户端 `sub_1377730` 汇编（`_tmp/ida-first-tutorial-admission-20261107.asm`）：`mov ecx,2710h` 为默认值，`cmp eax,9→2711h`、`cmp eax,0Ah→2712h`、`cmp eax,0Bh→2713h`，即职业 9→10001、10→10002、11→10003，其余 9 个职业共用 10000。四个教程地下城均为 `[minimum required level]=1` 且 `[no fatigue]`。该映射记在代码注释里并注明来源为客户端常量，不是服务端自选。
- `NativePvfResources` 增加 `Maps` 访问器；`ServerHost` 的 `Tutorial()` 兜底原为 `settings.Tutorial`（固定女鬼剑场景），改为 `TutorialForActiveCharacter()` 按当前角色职业解析并按职业缓存场景，避免非女鬼剑职业拿到女鬼剑房间图。
- 新增 `NativeTutorialCatalogSelfTest` 并接入完整自测：覆盖 12 段对话条数与字符串类型、两张表拼写差异、职业→地下城映射、以及 12 个职业各自能加载出教程场景且保持 1 级免疲劳。
- Release 构建 0 警告 0 错误；完整 `--selftest` 通过（**218 条 PASS，退出码 0**，较上轮 +1）。已在运行 DLL 二进制中核对到 `atgunner`/`DungeonIdFor`/`SectionNameFor`/`NativeTutorialCatalogSelfTest` 等新符号。
- 仍未做：未启动客户端、未操作游戏窗口、未改角色数据。**全职业教程的实机走通（12 职业各自进入教程、正常完成/跳过/中途退出的首任务结果）均未验收**；CMD33 提交断点仍需实机挂探针定位。

2026-11-10 实机验证与交还 Codex

- 删档重建后完成两轮实机：第一轮确认掉落失败会阻断击杀（`TUTORIAL_DROP rejected` 导致怪物复活、`enemiesRemaining` 卡住、门永久锁死）；修复为掉落失败仅降级为“这只怪不掉东西”后，第二轮清怪与换房全部走通。
- 实机确认教程地下城按职业选择生效（job0 → `TUTORIAL_SELECT ready dungeon=10000`、首房 61000、第二房 61001），此前 `selectedTutorial = settings.Tutorial` 把所有职业塞进女鬼剑 10003 的缺陷已修复。
- **新暴露缺陷一：第二房不升级。** 角色 job0 在 61001 反复发空 body CMD481，服务端全部拒绝。根因是 `NativeTutorial.LevelUpMapId = 61023` 与 `TutorialProgress.TutorialLevelUp` 的 `mapId != 61023`、`template.Job != 11` 两层都写死女鬼剑。客户端 `sub_1377A60` 实际比较 61001/61009/61016/61023 四图，对应 10000/10001/10002/10003，即 job 0–8→61001、9→61009、10→61016、11→61023。
- **新暴露缺陷二：教程完成后黑屏。** `flag31` 回城（符合原生 giveup_game）后客户端发 CMD15，服务端又打开新手教程选择 `dungeon=10000`；客户端随后 `CMD16 body=B20D…`（dungeon=3506）被回 `[0,21]`，拒绝分支不恢复城镇可见状态，客户端拿不到可加载场景即黑屏。原生 `IsGlobalTutorialDungeon` 只认 3506，但模拟端没有 GlobalTutorial 会话状态/进退场/场景装载实现，证据不足以证明 3506 资源可被现有 loader 解析。
- 纠正上一份交接文档的一条错误证据：`sub_B1D410` 的返回值来自代码虚拟化混淆 stub，与包是否进入 socket 无关。该函数写入 CMD33 到共享构包缓冲区，但发送 socket 与目标 peer 尚未证明；服务端日志计数为0仅说明当时未观察到帧，不能据此定位失效层。需要在同一客户端会话对照 `send + getpeername` 与服务端接收。
- 另外定位但未修的三个独立缺陷：装备无法卸下（库存不同步，`MOVE_ITEM error=21`）、技能拖动一次后失效（仅一次 `SKILL_MOVE` 成功，之后客户端不再发包）、对话任务无法完成（CMD33 未达服务端）。
- 本轮已配置并验证 IDA MCP（`idalib` HTTP 13337 + IDB 会话 `native85`），供后续静态核对使用。
- Release 构建 0 警告 0 错误；完整 `--selftest` 218 PASS、退出码 0。运行 DLL `a4a7beb3…` 与构建产物一致。**未实施第二房升级与黑屏两项修复，交还 Codex 决定路线。** 详见 [交接文档](handoff/交接文档-2026-11-10-ZCode交还Codex.md)。

2026-11-10 教程第二房升级与完成后黑屏修复：CMD481 房间按客户端选择的职业教程地下城派生，job0–8→61001、job9→61009、job10→61016、job11→61023；移除存储层仅允许 job11 的硬限制，并保持角色职业、当前教程地图、等级1/2及幂等事务校验。教程 flag31 完成后 CMD15 不再重开普通教程选择；客户端后续 CMD16(3506) 等不支持地下城时返回原生拒绝并通过既有 `ReturnToTown` 恢复 USER_AREA、USER_STATE0、疲劳/加速状态及角色信息，不伪造 GlobalTutorial 场景。Release 0 warning/error；全量 `--selftest` 与 `--selftest-wire` 均通过，覆盖 job0 在 61001 升级、错职业地图拒绝、flag31 后 CMD15/CMD16(3506) 回城和 TCP 会话续用。部署备份 `_tmp/pre-allclass-levelup-black-screen-20261110-155920`；运行 DLL SHA256 `942A243D9ED11E057C60D35E530BED5BBB9E91A4E88873FE1BC8A1A941E98871`，与构建产物一致；服务端 PID 2960 已 READY。存档未清空，角色 `test` job0 level1 保留。该部署尚未完成客户端实机验收，待确认第二房升至2级、flag31回城后黑屏消失；GlobalTutorial 3506 内容仍未实现。

2026-11-10 新参考 `opednf-win-0.4.0` 与 85A VM 审计（只读）

- `opednf-win-0.4.0` README 标明为 1031 OpenDNF 重建包，支持 0627/0725/1031 客户端；包含 `df_game_r.exe`、`df_game_rs.dll`、插件、配置和 MySQL schema，无随包服务端源码/PDB。README 更新日志提到新手指南及多项任务/PVF修复，但没有 CMD33 专项协议证据。OpenDNF二进制 SHA256 `D38CBDF67939041AC0E1D43D15DBE8006384ADB27EC42C5C99AE990C59D91EA6`；IDA全量自动分析在该34MB PE上超过300秒无结果，未取得可靠伪代码，不把粗略字符串扫描作为实现证据。
- OpenDNF `mysql/init_sql.tgz` 的 `taiwan_cain.sql` 中 `new_charac_quest` 保存 `clear_quest` blob、`quest_notify`、20组 `play_N/play_N_trigger` 和 `urgentQuestIndex`；`charac_stat` 独立保存 `tutorial_flag`。这与 85A 原生 `DB_LoadQuest` / `DB_UpdateQuest` 对 `new_charac_quest` 的查询写回结构一致，可作为原生任务持久化形态的独立交叉核对；但该包仍是1031版本，不能直接当85A协议基线。
- 工作区的 A21 服务源码提供了可读实现：GameProtocolHandler 路由 CMD33 到 QuestManager；QuestManager 校验当前 session 的 inventory lease/owner，按 question/daily/server-driven echo 等情形分流，再交 QuestService 并回 ACK。其 parser 在 QuestManager 先剥两字节 echo，再读 `u16 quest + u8 trigger + optional u8 increment`。85A `DisPatcher_QuestAction::dispatch_sig` 则先要求 body 首个 u16 等于 packet command，再读 questId 与 trigger flags，只有 flags16/32/64 才读可选值；因此只采纳 owner 校验、事务与处理链分层等设计，不能复制 A21 parser。A21普通 `[meet npc]` 将客户端触发标为 Mutate，支持任务 4634 所走的 flags=0 递减语义。
- 新来的 VM 是 CentOS 7 x64 的 monolithicSparse VMDK，虚拟容量20GiB、MBR单个Linux分区起始LBA2048、XFS文件系统；本轮用隔离的只读解析库遍历成功，没有启动VM、挂载盘或写入源镜像，提取了游戏服 ELF 并定位到 MySQL `.frm`/日志。实际角色任务表 `.ibd` 缺失，因此不能读 VM 内某一角色任务数据。
- 结论对当前 CMD33 断点没有直接修复：静态证据止于客户端构包缓冲区，真实 socket peer/发送和服务端接收仍不明。应以同一 85A 客户端会话对照 `send + getpeername` 与服务端是否收到相同 CMD33 帧。
- 按用户补充，VM 是由 85A 源码改造出来且适配 85A 的成品，提升为高优先参考。本轮安装到 `_tmp/dissect-readonly` 的只读 Python 解析库成功读取原始 sparse VMDK/XFS，不启动/挂载 VM，提取 `/home/neople/game/df_game_r` 到 `D:\_codex_ida_tmp\vm85-df_game_r.elf`（ELF32 i386，9,686,936 bytes，SHA256 `d3ff496dcc2eabf23443d722895988beaf0f60c773b172fb4f5bd08a9f6117c8`），并读取其 Script.pvf、启动脚本路径以及 `new_charac_quest.frm`、`charac_stat.frm` 和 2026-08-25 初始化日志。数据库目录只有 `new_charac_quest.frm`，无 `.ibd`/实际角色任务行；服务初始化日志含 `Loading Quests Success`，后续 `log_query_ref` duplicate-key 1062 噪声不能当作任务执行错误。IDA 对提取的 ELF 与 OpenDNF PE 做全量段/函数/字符串枚举都超过可接受时长并取消，未产生可用反编译；后续只对已知地址/目标 symbol 做窄查询。源 VMDK、OpenDNF 包与运行端均未更改。

2026-11-10 新参考审计：`opednf-win-0.4.0` README 标明为 1031 重建，支持 0627/0725/1031；随包只有 `df_game_r.exe`、`df_game_rs.dll`、插件、配置和 MySQL 初始 schema，没有服务端源码或 PDB，更新日志提到新手指南和多项任务修复。其 `taiwan_cain.sql` 将任务状态保存在 `new_charac_quest`：`clear_quest` blob、20 个 `play_N`/`play_N_trigger` 槽与 `urgentQuestIndex`；`charac_stat.tutorial_flag` 独立保存教程标志。这与 85A 原生 `SIG_LOAD_QUEST`、`UserQuest` 的持久结构相互印证，但 1031 二进制不作为 85A 协议基线。`reference/ServerS4A21-original` 有可读 C# 任务服务，可借鉴当前 session/inventory owner 校验、结构化事务与重复触发策略；但其 CMD33 先剥除两字节命令回显，再读 `u16 quest + u8 trigger + optional u8 increment`，85A 原生 `dispatch_sig` 则先验证并消费 body 中的 `u16 command echo`，再读任务号与 flags，故不得复制其 parser。用户提供的 85A CentOS VM 确为 monolithicSparse、20 GiB、单分区 XFS；本轮临时安装 `_tmp/dissect-readonly` 只读解析库后，提取 `/home/neople/game/df_game_r` 到 `D:\_codex_ida_tmp\vm85-df_game_r.elf`（ELF32 i386，9,686,936 bytes，SHA256 `d3ff496dcc2eabf23443d722895988beaf0f60c773b172fb4f5bd08a9f6117c8`），并只读检查任务 schema、初始化日志与 PVF。VM 中仅有 `new_charac_quest.frm`，没有对应 `.ibd` 或实际角色任务行。VM ELF 与 OpenDNF PE 的 IDA 全量自动分析均阻塞，未得可靠反编译；后续只做已知地址/符号的窄查询。原 VM、OpenDNF 安装包和当前运行端均未修改。

本轮临时分析文件：`_tmp/dissect-readonly/`、`_tmp/opendnf-readable-schema/`、`_tmp/{inspect_vm_paths.py,inspect_vm_files.py,extract_vm85_game.py,extract_vm_selected_files.py}`，以及 `D:\_codex_ida_tmp\{opednf-game.exe*,vm85-df_game_r.elf*}`。清理这些临时目录/副本的命令被自动审查拦截，故仍保留以待安全清理；源 VM 和 OpenDNF 包完整保留。

2026-11-10 85A VM 基线纠正与 CMD33 定点审计

- 用户澄清：85A VM 是由 85A 源码改造、可运行与当前相同客户端 EXE 的成品；另一客户端仅有部分官方内容改动。它是目前唯一已知可正常运行的服务端，应作为 85A 行为基线，不应只称为一般参考。85A 源码用于解释实现，PVF 仍为数据权威；OpenDNF/A21 仅补充对照。
- 对提取的 VM `df_game_r` ELF 做 IDA 定点分析，确认 `DisPatcher_QuestAction` RTTI/vtable 存在；dispatcher owner 为 `sub_85B5170`。CMD33 路径读取 quest ID:u16 和 trigger flags:u8，仅 flags 16/32/64 时读取附加 u8，再调用共享 quest action handler `sub_85D60E0`；字段顺序与 85A 源码 `DisPatcher_QuestAction::dispatch_sig` 一致。后续已完成 handler、ACK 和触发状态变更的 VM/source 对照，未发现这段 CMD33 服务端链路的静态差异。
- 当前 `runtime85/Data/native85.db` 只有一个 job 0、1 级角色且活动任务为空；当前没有客户端连接。故“点击 Seria 后 CMD33 未到服务端”不是当前会话已验证结论，旧客户端构包 stub 的返回不能证明 socket 发送。模拟端已通过 Release 构建及完整离线 `--selftest`（包含合成加密 TCP CMD31→CMD33→CMD34 与持久化）；这不替代客户端实测。
- VM IDA 定点反编译进一步确认：`sub_85B5170` 的 dispatcher 对 CMD33 读取 `quest:u16 + flags:u8`，flags 为 16/32/64 才读附加值，然后调用 `sub_85D60E0`；`sub_85B74F0` 查找 20 个活动槽，flags=0 且任务条件成立时递减 trigger，归零后重复请求保持 0。`sub_85D60E0` 对找不到任务/条件失败回 `[0,22]`，成功回 `[1,quest:u16,trigger:i32]`。该成品二进制与原生源码一致。
- 当前客户端 IDA 定点核对：事件路由 `sub_B31AF0` 按 NPC 事件类型分发；NPC 分支 `sub_B1E0E0` 匹配活动任务记录及目标 NPC 后调用 `sub_B1D410`。该构包函数写外层 CMD33、body 命令回显 33、quest:u16、flags=0，随后调用共享提交 stub。虚拟化 stub 的返回值仍不证明 socket 发送；但静态事件匹配、字段、VM dispatcher、任务状态更新及 ACK 字段之间未发现协议差异。
- 85A 源码中的 `UserQuest::set_trigger`、`check_quest_type_condition`、`CUser::quest_action` 与 VM 反编译相互核对：`[meet npc]` 为 trigger type 4，普通任务可直接通过类型条件检查；初值来自 `Quest::get_init_trigger()` 的默认 1；CMD33 flags=0 将它减为 0，成功响应含状态/任务号/32 位 trigger。85A 当前模拟端实现和 VM 的状态/ACK顺序一致，没有找到可凭静态证据修正的 CMD33 服务端逻辑。
- 扩充 `NativeQuestSelfTest`：加入非零加密尾的 CMD33 实际 body 解析、CMD33 VM 顺序成功 ACK、flags=0 重放幂等及未知任务 `[0,22]` 回归。Release 构建 0 warning/error，完整 `--selftest` 通过；运行库、角色数据和服务进程未修改。
- 因运行库没有持有 4634 的女鬼剑角色，且无活动客户端，Seria 这条客户端交互断点仍需实机同会话证据：确认 NPC 事件是否触发、CMD33/34 是否到达游戏服，以及 F2 活动任务 trigger/完成位变化。该限制只针对点击事件与真实 socket 路径；其他服务端静态缺口仍继续推进。

2026-11-10 Native85 type1 普通装备掉落/拾取增量

- 按已知真实生产缺口补上教程 CMD39 的普通装备子集。生产生成从同一 archive-scoped `NativeItemCatalog` 取装备 prototype、rarity、grade、attach、random-option、upgrade-range；仅 materialize rarity0/1、普通装备分类、`[free]`、无随机词条项。rare/unique及以上仍拒绝，避免缺失的 `CItemAmplifier`/`CLuckPoint::UseLuckPoint` owner；宠物/时装、random-option、seal路线不做假包。
- 依据 85A `CItemList::create_item(type=1)` / `CMonsterDrop::_generateRandomItem` 完成受限创建：prototype 初始化、独立随机grade/AddInfo、normal-upgrade（普通装备类型且无 PVF `[impossible contents] upgrade` 时启用；`[limit upgradable level]` 不误当作通用强化开关）、独立装备生成随机/GUID、PVF `[damaged equipment ratio]` 耐久损耗。负向损耗按 C++ 转整数向零截断，接受 `get_rand_int(100)` 的闭区间端点，已加damage ratio/随机数边界回归。
- 按 `PacketBuf::put_packet(Inven_Item)` 补装备 NOTI38 29字节基础行和房间重进 NOTI29项记录，正确区分 `item_attr` 中 upgrade低5位、`add_info` PVF grade、`avatar_select`耐久、空 amp/Chronicle/RandomOption/UpgradeSeparate/成长尾。CMD43对普通装备先事务插入实际库存并保存完整 WorldItem GUID/grade/upgrade/durability，再移除该 room UID，最后发布 NOTI39/ACK；原有堆叠、货币分支保持各自 owner。
- 纠正本节最初的 VM vtable 映射：85A VM 中 `_ZTVN8WongWork12CMonsterDropE` 位于 `0x8698BD8`，type2 `generateRandomItem` 槽是 `sub_8110AE0`（`+16`），不是 `sub_8110570`；后者只是 `sub_8110AE0` 调用的额外掉落分支。相邻槽为 setDropRatio=`sub_8112120`、loadScript=`sub_8112AC0`、generateSpecificItem=`sub_8110CD0`。普通掉落路径由 `sub_8110AE0` 调用 `sub_810FA50`，再经共享 `sub_831FA00` 创建物品，后续 grade/upgrade/LuckPoint owner 分别可追至 `sub_810C390`、`sub_810C230`、`sub_810F970`。因此 VM 已给出普通装备路径的可核行为；rarity>=2 的增幅、LuckPoint 变化和扩展记录仍须沿这些 owner 继续确认，不能仅凭共享 create type=1 当作已支持。
- Release 构建 0 warning/error，`git diff --check` 通过；完整 `--selftest runtime85/Data/Pvf/Script.pvf` 通过。覆盖真实 PVF教程装备候选、type1普通装备创建、NOTI38装备row、NOTI29房间重进记录、隔离SQLite装备拾取/GUID重放和库存持久化；临时自测目录已按测试器清理。未部署、未改 `runtime85/Data/native85.db`、未重启/操作人工测试服务 PID 2960。
- 额外加入专用 `--selftest-equipment-wire`：在真实 85A 加密 TCP ServerHost 上，按 job0/PVF generic dungeon 10000 的 `NativeDungeonSceneLoader` 选出的原生迷宫 scene，直接选择同一真实 PVF map 61006 作隔离测试入口（不改生产 CMD15/CMD16 场景选择）。固定 type1 RNG seed 实际产生 stackable 与普通装备后，客户端 wire 解析 NOTI38装备行、发送CMD43、服务端入库并回NOTI39和ACK；重放同UID得到原生 error21，装备完整 GUID/grade/upgrade/endurance仍一致。完整 `--selftest` 此项最终打印 `item=14400 UID=30552` 并退出0；原有stackable TCP回归也独立通过。
- 交叉对照精确修正 NOTI29 map-item前缀：`MapInfo::PutItem` 写 `packet_value_01 / uid / item_id / add_info / avatar_select / amplify type / amplify value`，并不写装备 `item_attr` upgrade位。升级位只由 CMD39 的 `Inven_Item` NOTI38 owner传输；NOTI29 fixture已锁定其 amplification byte不会误承载 `item_attr`。
- 进一步核对 85A `QuestList::check_ahead_quest/check_anti_quest/check_clear`、`checkAcceptableQuest` 与 VM/当前客户端：QuestList候选使用完成位和角色条件参数，接受后活动任务仍出现在NPC候选是原生允许的行为，不能从此处过滤4634。CMD34 的奖励callback第三个dword虽在 `PutInsertedItemData` 调用处称 `unique_id`，其来源是 `PushInsertedItem(..., GetItemAddInfo(item))`，装备 AddInfo种子是正确的；没有改动已对齐的 CMD34 字段。
- 剩余掉落缺口：装备随机词条、rarity2..5增幅概率与实际amplify值、非stackable LuckPoint扣减事务、seal/过期装备、pet/avatar物品创建和对应wire附加记录；普通地下城 party recipient/map drop所有权亦未闭合。继续仅沿PVF+85A source/VM证据实现，不能以这次装备子集自测宣称全掉落完成。

2026-11-11 85A VM 同 EXE 基线复核与装备生产边界

- 用户再次明确 VM 所用客户端 EXE 与当前客户端相同，因此 VM 是本项目当前唯一已知正常服务端的主要行为基线；85A 源码解释 owner，PVF 决定实时数据。按此重新整理静态结论，不把 VM 降为普通参考。
- 赛丽亚任务服务端链经 VM/source/client IDA 交叉复核为两步：4634 PVF 是 `[meet npc]`/NPC2，初始 trigger=1；客户端 `sub_B31AF0` 的事件类型20分支调用 `sub_B1E0E0`，后者筛任务记录 type21并与当前 NPC 对象指针匹配，满足时进入 `sub_B1D410` 的 n2=0 分支构造 class1/CMD33 body(echo33, quest:u16, flags:u8=0)并提交共享缓冲区。VM `sub_85B5170/sub_85D60E0` 令 trigger 1→0 并回 class1 `[1,quest:u16,trigger:i32]`。该事件分支已静态闭合到客户端 packet builder，但 trampoline 混淆仍不证明真实点击在这次会话到达游戏服。class1 response registry 明确把 CMD33 绑到 `nullsub_6`，该 per-command handler 不消费 ACK body；不据此推断其他通用/UI路径也绝无更新。NPC触发分支不会调用 CMD34；单独 quest UI claim helper `sub_B200A0` 才构造 CMD34(quest/selected reward/multiplier)。CMD34成功才由 `quest_reward` 发奖励并 `finish_quest` 清槽/写完成位；需实机确认点击后的F2显示及是否另行提交奖励。此前服务端没有见到 CMD33 只能说明当次连接未观察到帧，不能定位 socket、路由或接收中的失效层。
- 对齐任务通知流程：CMD31 的依赖物品在 success ACK 内，不另发 NOTI13/NOTI21；CMD32 只在其 ACK 前发实际依赖物品删除 NOTI14；CMD33 回 ACK，不刷新 NOTI21；成功 CMD34 由原生 `quest_reward` 发送奖励 ACK，随后 `UserQuest::get_quest_info` 发 NOTI21。QP 仅 quest_point>0 时单独发 NOTI348，EXP 仅奖励经验非0时发 NOTI2，奖励 ACK 已含完整新增/消费物品，不能再补发整包 NOTI13。模拟端 ServerHost 及 `NativeProtocolSelfTest` 现覆盖这些发送顺序和无冗余快照，已用真实加密 town-wire 完整 Seria 4634 接取→CMD33→CMD34验证。
- 对当前生产装备支持做了源码/VM 交叉复核并修正数值边界：`make_item` 即使之后被 grade 覆盖也先消耗一次 libc RNG；装备 grade 权重按 double 提升精度后截断；重复 `[impossible contents]` 按 PVF 累积；重复 `[damaged equipment ratio]` 最后一段生效且 `ScanInt` 接受浮点后向零截断；耐久按完整表达式的 C++ 截断语义计算。真实 PVF 热更新回归覆盖 ratio=25.9/50.9、物品12400耐久27→16、grade 0.7f 的699权重。
- 装备拾取 TCP 回归补齐装备页满时快捷槽3..8兜底、全满错误4、SQL事务失败后同 UID 重试、UID/GUID/grade/upgrade/durability保持、快捷槽穿戴换回；并新增 CMD19 `source_add_info<0` 原生静默拒绝回归，验证同一连接后续合法请求仍可用且库存快照不变。
- 生产 CMD15/CMD16 静态审计发现普通副本仍完全未开放：当前 handler 限制教程标志/教程副本，普通副本需要原生 party/game-start、world-map membership、等级/难度/入场物品/疲劳、迷宫选择与通知，并且 CMD39/45/回城/结算要绑定非教程 run owner。不能只放开副本 ID；这条是后续主要静态实现工作。
- VM `CUser::quest_action(CMD34)` 与源码还确认同一连接每1000ms窗口允许两次领奖提交，第三次及之后回 `[0,1]`；窗口以 elapsed `>1000ms` 才重置。模拟端已新增 `NativeQuestRewardThrottle`，只对存在且非grade7任务启用；单元边界和真实加密TCP均验证第三次拒绝、完成状态/奖励不变及窗口重置。
- CMD15/CMD16 client IDA/source 交叉复核：客户端仅在 tutorial flag<31 时发无业务body的 CMD15；85A普通 CMD15 同样无body，状态3/11后由 party `game_start` 建立成员状态并发 NOTI3/基本信息/host/NOTI27。CMD16读 dungeon:u16 + difficulty/mode/requestFlag:u8×3；普通模式还校验 party owner、WDM入口成员资格、地下城kind/等级/难度/入场条件/maze/fatigue，成功发 NOTI28→NOTI487→START_MAP/NOTI29。客户端部分 packet writer 为虚拟化代码，未将无法解开的字段顺序扩写成协议事实。当前模拟端仍将生产 CMD15/CMD16 路由到教程，不支持普通地下城。
- 普通结算还有一个单独生产断点：ServerHost 仅缓存 SET_PLAY_RESULT；它没有调用 `NativeDungeonResult.FromCompletedRun` / `LocalStore.PrepareDungeonClear`，翻牌命令因没有已准备 round 而不能完成。为后续接通非教程run，已把结果/清算准备依赖的最小状态抽为 `INativeDungeonRun`，现有 TutorialRun 实现该边界；本次改动只解耦owner参数，未打开任何普通副本或结算入口。
- CMD46 的完整源代码链进一步确认：85A先校验 party manager/state、服务端 `IsClearDungeon`、单成员结果槽聚合与全员 barrier，再由 `CParty::SetPlayResult` 发 NOTI34 并调用 `clear_reward`/启动计时，后续 NOTI35/CMD69-71 才推进翻牌。当前模拟端既未做生产结果聚合/clear-state，也未发 NOTI34/35。奖励准备缺少真实业务输入：存活/地图移动死亡折扣、装备 avatar 和 creature EXP、时效经验物品、PC-room/回归新手/活动、服务端与频道倍率、premium、character-management/growth、burning fatigue、champion-break，以及 LuckPoint/专属翻牌奖励条件。Standalone 当前没有存储/运行其中多类 owner；不能把这些统一当0或直接信任客户端报告。现有 transaction/card owners 只有拿到完整服务器权威上下文后才能接生产。
- VM/source 另证 job9 初始 CMD16(10001) 和 job10 初始 CMD16(10002) 使用 `mode=4`；85A VM 仅对 level1、tutorialFlags=0、当前匹配职业/专属副本且 CMD15 选择窗口打开的首次教程请求归一化到 mode0。当前 ServerHost 原先拒绝所有非0 mode，导致魔剑士/缔造者无法开始各自首次教程。现已实现精确条件归一化；无效 job/map、level2、非零教程进度、窗口关闭、difficulty/flag不符仍被拒绝。真实加密TCP测试分别以 job9/job10 建角、走 CMD15、发送 mode4 CMD16，并观察到 NOTI28/487/START_MAP。
- `tools/verify-native-offline.ps1 -Label vm85-review8-20261111`：Release构建0警告/错误，完整 `--selftest` 通过，新增 first-run mode4 两职业加密TCP路径与通用 `INativeDungeonRun` 清算边界均通过；runtime85全部表快照未变，未部署/操作客户端，运行服务PID2960保留。报告为 `_tmp/vm85-review8-20261111-validation.json`。
- `tools/verify-native-offline.ps1 -Label vm85-review12-20261111`：本次任务通知顺序修正后 Release构建0警告/错误，完整 `--selftest` 通过（town wire 包含真实 Seria 4634链和 CMD31/33/34 notification order）；运行库全表快照未变，未部署或操作客户端，服务 PID2960保留。报告 `_tmp/vm85-review12-20261111-validation.json`。Seria 的 socket peer/send 边界仍静态不可判，需要同一客户端会话的 `send + getpeername` 与服务端日志对应。

2026-11-11 CMD34 通知顺序与结算路径继续审计

- 用 VM 的 `sub_85B5170` dispatcher、`sub_85D60E0` action handler 和对应 85A `CUser::quest_action`/`quest_reward`/`UserQuest::finish_quest` 对照客户端 packet builder。IDA 确认 CMD33 与独立 quest UI CMD34 都写入共享 packet buffer，最终调用同一虚拟化 submit trampoline `sub_2CA02B7`；CMD33 的字段序列与 VM dispatcher一致。CMD33 对4634只减 trigger，不清活动槽；CMD34成功先通过 `quest_reward` 发送 ACK，再清 active/设 cleared 并发送 NOTI21候选列表。trampoline 内仍是混淆接力，当前静态分析不能把它闭合到 `ws2_32!send` 或证明 socket peer，因此不能声称 Seria 实机任务已解决，也没有依据修改已对齐的服务端 CMD33 逻辑。
- 修正并锁定 quest wire 通知副作用：CMD31依赖物品已经写在响应 ACK 中；CMD31/32/33 不刷新 NOTI21；CMD32实际删除项由 NOTI14承担；CMD34只有奖励exp>0才发 NOTI37、QP>0才发NOTI348，发送奖励 ACK后发送 NOTI21，奖励/消耗记录在 ACK 中，不附加全量 NOTI13。85A `incQuestPiece` 在本版本的 `sendCharacQuestPiece` 是明确 no-op，故没有猜测通知。加密 town wire 回归现检查 Seria4634的 EXP在ACK前、解锁4635的NOTI21在ACK后、没有NOTI348(0 QP)或NOTI13冗余快照，并检查CMD31依赖及CMD32删除顺序。
- 完整 `_tmp/vm85-review12-20261111-validation.json`：Release构建0警告/错误；完整 `--selftest` 退出0；运行 native85数据库全表快照未变。此前 CMD34 测试曾因旧夹具还等待并不存在的 NOTI13 超时；移除该 wait 后全套通过。单独 `quest-notification-wire` focused build/`--selftest-town-wire` 也通过。未部署、未启动/操作客户端、服务 PID2960和角色数据保持不变。
- 继续读 DGN1 PVF/loader 确认 Elvengard area2 与 LOREN WDM成员关系真实，但当前 `NativeDungeonSceneLoader` 尚不完整：`[special passive object item]`含有效 dungeon1 item assignment；DGN1房间图有 `[special passive object]` item/trap action，原生 `CMap::set_map → insert_item → CBattle_Field::add_item_curr_map` 会生成随机物品、指定物品及地下城特定掉落并发布到 START_MAP；当前run没有此对象动作和掉落owner。因此不能现在打开DGN1生产入口，也不能只接 CMD46 reward hook。继续先解完整特殊对象/通关 run 证据，再做由服务器权威输入构建的CMD46→NOTI34/35准备事务；缺少的premium/event/PC-room/growth等owner须有精确 standalone“不适用”证据后才可纳入本地单人边界。

2026-11-11 85A VM 行为基线与特殊对象掉落

- 用户明确确认 `85A模拟服务端(直接解压运行)` 内 VM 是目前唯一已知能正常运行 `DNF85A` 客户端的服务端；VM 客户端与当前客户端 EXE 相同，虽客户端资源内容有改动，但 VM 是协议/服务器运行行为的首要实证基线。原 VM 文件为 `D:\网单\DNF\85A\85A模拟服务端(直接解压运行)\CentOS 7 64 位.vmdk`；本机 IDA 当前打开的提取服务端 ELF 为 `D:\_codex_ida_tmp\vm85-df_game_r.elf`。85A 源码解释业务 owner，当前 PVF 决定可热更新数据；不得将 VM 降级为普通旁证，也不得把改版客户端数据当作当前 PVF。
- 补齐 PVF 特殊对象掉落的数据与运行链：`NativeDungeonCatalog` 分别解析 `[dungeon object drop]` 和 `[special passive object item]`；`NativeDungeonSceneLoader` 读取每张地图的 `[special passive object]` `[item]` action、保留 DGN assignment index/两个 signed-byte 尝试数/特殊对象 action index，并验证引用对象资源。对象规则实时来自 `etc/itemdropinfo_object.etc`；party bonus 缺省为原生 `1.0f`，不硬编码具体物品或地图。
- 按 VM vtable/source owner 对齐随机流及顺序：对象随机 owner 与普通怪物 owner 分离；对象随机按 stream0金币/概率、stream1稀有度，独立 item-rate/random-option/upgrader；对象指定物品按 object stream2 的 `0..10000` inclusive draw 和严格 `< cumulativeWeight`；随后每个 map item 仍调用共享 CDungeonDrop stream1，从 DGN `[dungeon object drop]` 表按严格 `< cumulativeWeight` 选物品。`dungeon_index=-1` 使用 DGN `[basis level]`/`CDungeon::standard_level`，不是当前角色即时等级。已生成的房间物品缓存于 room registry，重返房间复用；START_MAP 写入原生 `packet_value_01` action index。
- 新增完整 `--selftest-object-drops` 并纳入 `--selftest`：使用真实 DGN1/PVF 验证对象概率表默认值、assignment 与动作解析、strict 权重端点、normal/object/dungeon 随机 owner 隔离、固定种子重放、实际指定物品生成顺序、`TutorialRun` 首次房间注册及 START_MAP `packet_value_01` 字段。原生 signed-byte cast（例如 PVF 次数255变为-1并执行零次循环）也由真实地图解析与 selftest 覆盖。指定物品按源码 `create_item(type=1, add_info=1)` 处理；普通可表示堆叠物料及低稀有普通装备受支持，其余宠物/时装/随机词条或增幅依赖显式拒绝。
- `tools/verify-native-offline.ps1 -Label vm85-object-drop-r9-20261111`：Release 0 warning/error，完整 selftest 通过；对象专项覆盖真实 DGN1 item action 确有随机掉落次数、随机 owner 隔离、确定命中 PVF assignment、room registry→START_MAP 完整链；runtime85 数据库全表快照未变。未部署、未启动/操作客户端，既有服务 PID2960 未动。报告 `_tmp/vm85-object-drop-r9-20261111-validation.json`。
- 边界仍明确：普通 CMD15/CMD16 地下城入口和 CMD46 结算未开放；当前接入的是已有 `TutorialRun` 地面物品 owner 可复用的对象生成链。宠物/时装、随机词条及其他尚无完整创建/wire owner 的对象掉落会明确拒绝，不能据此宣称任意 DGN1 房间已生产可用。
- 继续用当前客户端 IDA 追入站任务包：`Native85_ReceivePacket` 在 class 1 分支进入 `sub_93C2B0`；该响应表由 `sub_93EBC0` 注册，CMD33 对应 callback 明确是 `nullsub_6`。所以客户端不消费 CMD33 成功 ACK 的 trigger 字段。class 0 通知表由 `sub_93ECD0` 注册，NOTI21 对应 `sub_590610` 并重建 PVF 任务列表；85A `UserQuest::get_quest_info` 的 NOTI21 wire 确为 level:u8/count:u16/quest:u16[]。CMD33 原生成功路径不调用该通知，只有后续 CMD34 reward success 会调用 get_quest_info。结合 NPC caller 不构造 CMD34，可排除“服务端 CMD33 ACK 字段错所以客户端未领奖”；若当前客户端点击后没有本地出现完成/领奖状态，静态证据不支持额外伪造 NOTI21或自动 CMD34，剩余断点是虚拟化提交之后的实际客户端行为/传输。
- 继续对照 85A `QuestList::select_quest` 发现模拟器先前的 NOTI21 candidate selector 有真实静态偏差：它把所有 PVF 任务按 ID 列出，并通过非原生 `quest_type==3` / grade 过滤代替 selector。现记录 `[npc index]` 并按 QuestList 的 NPC 首见顺序及 selector grade 顺序 `[0,5,4,3,1,2,6]` 构建 candidates；grade3/4 对应原生 `allowable_questlist_as_npc(..., repeatable_quest=true)`，会忽略 clear 位；普通 selector 按 clear/prerequisite/anti/expose/job/level 条件过滤。`QuestList::insert_NPC` 明确只跳过 npc_id 0，负值保留，因此取消错误的非负校验并在 candidate scan 跳过0。训练 quest grade1 还要每日随机 `TrainingQuestScript` eligible list，外部 eligibility owner 仍未接入，故明确不发布未证明可选的训练任务。
- 修正旧 IDA 记录中的 dispatcher-class 混淆：`sub_5816D0` 注册于 `sub_58F8B0` 的 class0 通知表 ID33，内容是 active-object vtable callbacks，与 CMD33 ACK 无关；`sub_93EBC0` 才是 class1 response 表，ID33 明确绑定 `nullsub_6`，故客户端没有专属 CMD33 handler 读取 quest/trigger/error。CMD34 由独立 quest UI callbacks 构造；不应让 NPC 点击自动领奖。
- `tools/verify-native-offline.ps1 -Label vm85-quest-selectors-r2-20261111`：Release构建0警告/错误，完整 selftest通过（真实Seria NOTI21候选/加密CMD31→33→34回归、对象掉落与网络回归均通过），runtime85数据库全表快照未变；未部署/启动客户端，PID2960未操作。报告 `_tmp/vm85-quest-selectors-r2-20261111-validation.json`。
- 独立 TrainingQuest 源码审计撤回了未证实的日期随机实现：85A checked-in `TrainingQuestScript::getApplyLevel` 使用 `apply_levels->insert`，而 caller 建 70 个 multiset 后按 level-index 分别读取，源码语义内部矛盾；VM ELF 中 source 标注的 `0x8AAF8B6/0x8AAFB44/0x8AAFCBC` 不被 IDA 识别为代码，不能用 VM 二进制闭合该矛盾。临时实现也在 dayIndex314 产出空名单，已删除。当前继续保守 gating grade1 training quests；要开放须先从另一份可核 VM/匹配构建证实真实 training owner。
- `tools/verify-native-offline.ps1 -Label vm85-quest-selectors-r3-20261111`：撤回上述临时训练算法后，Release构建0警告/错误，完整 selftest退出0，运行数据库全表快照不变；未部署、未操作客户端、PID2960未动。报告 `_tmp/vm85-quest-selectors-r3-20261111-validation.json`。

2026-11-11 VM 对话暂停、教程奖励与切房静态复核

- IDA 在 VM ELF 中通过 dispatcher 诊断字符串定位 CMD191 handler `sub_8428E50`：要求 session state 5，读取 pause/story 两个字节；story type 1/2 直接发送 NOTI170，type 0 仅在活动任务 `[dialog]` 匹配当前地下城/地图时转发。当前模拟端 CMD191 分支和 PVF `NativeQuestDialogCatalog` 匹配规则与此一致；补充加密 TCP type2 pause/resume 回归，`vm85-dialogue-pause-r1-20261111` Release 与完整 selftest通过、数据库快照未变、未部署。当前客户端 IDA sender `sub_1233D10`（0x1233D10）由 `sub_1242E60` 调用，读取对话对象 `+0x74` 生成 storyType 0/2 的 pause；`sub_12427E0` 发相应 resume；另有 `sub_8705F0/sub_871230` 发送 type1 pause/resume。NOTI170 handler `sub_581A10` 对 type0/2 会调用本地世界暂停/恢复函数。静态未能证明用户实际对白进入 sender、type0 匹配了活动 quest `[dialog]`，也未能将虚拟化 submit 闭合到游戏服 socket；这些是“对白仍可移动攻击”的剩余断点。
- 重新核清客户端 class dispatcher：`Native85_ReceivePacket` class1响应分派经 `sub_93C2B0` 查 `sub_93EBC0` 表，ID33→`nullsub_6`；class0通知分派经 `sub_93B090` 查 `sub_93ECD0` 表，而 `sub_93ECD0` 调 `sub_58F8B0`，NOTI33→`sub_5816D0`。此前将 class0 的 NOTI33 handler 误记成 CMD33 ACK handler，现已更正；CMD33 per-command ACK handler不消费 body，但不能据此概括整个客户端没有任何间接UI状态变化。
- 客户端 NPC事件支路已窄化：`sub_B31AF0` 的事件类型20分支调用 `sub_B1E0E0`；该函数只处理记录类型21，并要求记录携带的NPC对象与当前NPC对象指针相等，然后调用 `sub_B1D410(questId,0,n2)`。该构包函数在 n2=0 且记录表未命中时序列化 class1/CMD33 body echo33/quest:u16/flags=0，并交给 `sub_2CA02B7`；CMD34 构包 `sub_B200A0` 则由独立任务UI callbacks调用。至此任务NPC事件→构包、VM处理、持久化/领奖事务字段均可静态闭合；实际点击是否落入事件支路/公共trampoline是否送到游戏服/客户端F2展示仍没有同会话证据。
- `dotnet run --project src/Native85Server/Native85Server.csproj -c Release -- --selftest-quest runtime85/Data/Pvf/Script.pvf` 本轮重跑退出码0：4634 candidate、CMD31接取与CMD4重载、CMD33触发1→0持久化与重放、CMD34奖励/完成位/4635解锁及库存满回滚均通过。未修改角色存档、未部署/启动客户端，PID2960保持运行。
- `dotnet run --project src/Native85Server/Native85Server.csproj -c Release -- --selftest-town-wire runtime85/Data/Pvf/Script.pvf` 本轮通过：真实加密 TCP town workflow 的 Seria CMD31→CMD33→CMD34、通知顺序及其他 town wire 回归全部通过，隔离临时数据库自动清理；未部署客户端、未改 runtime85 正式角色库或 PID2960。
- CMD34 dispatcher 边界按85A源码补齐：原生只有 `trigger_value > 0` 才进入 `CUser::quest_action`；Native85Server 对 multiplier<=0 静默忽略，不发错误 ACK、不占一次秒领奖限流。`--selftest-town-wire` 在同一会话以 CMD439 栅栏验证无 CMD34 response/trigger未变，再验证有效4634领奖成功。grade4 repeatable 正 multiplier 现仅对现有 `[item]` 支持范围实现：stackable奖励、职业筛选 selectable reward、`[seeking]`材料和金币按 multiplier 缩放；EXP=0，QP/piece不缩放，clear flag保留 repeatable 语义；数值溢出/背包不足先拒绝事务。真实 PVF grade4 #1592 测了三倍消耗/金币/奖励，#627 测了筛选后的可选 index 和三件物品 ACK/库存一致。非 `[item]` 与邮件/特殊 `HasComplexReward` owner仍拒绝并待后续实现。
- grade4 完整主机验证：Release 0 warning/error，`--selftest-quest`（包含#1592/#627）和 `--selftest-town-wire` 通过；本轮最终完整 `--selftest runtime85/Data/Pvf/Script.pvf` 通过，覆盖quest、结算事务、教程换房、CMD39/43及PVF热更新TCP；隔离测试库均自动清理。未部署/启动客户端、未改正式runtime85存档，PID2960保持运行。
- 按用户要求扩展“所有修复均考虑全职业”的离线覆盖：`NativeQuestSelfTest` 遍历 job0..11，从当前PVF动态派生每个职业的opening quest；每职业隔离建角后验证NPC候选可见、CMD31接取及PVF初始trigger、CMD33完成 meet-NPC trigger、CMD34奖励事务和完成位/活动槽持久化。无需依赖固定job11角色；所有12职业通过。
- 按 VM/source 对齐 quest action early-return：85A dispatcher 对目录中不存在的 quest 和 grade7 title quest 静默忽略 CMD31/32/33/34，不构造业务响应；Native85Server 现按PVF目录在存储/限流之前同样静默忽略。真实加密 `--selftest-town-wire` 对这两类请求及四个CMD分别发送后用CMD439栅栏验证无ACK、连接仍可用；`--selftest-wire` 和town-wire通过。grade8 urgent quest仍需独立urgent-index owner，不纳入普通 active quest路径。
- 最终完整 Release `--selftest runtime85/Data/Pvf/Script.pvf` 在全职业/grade4/静默动作改动后通过，隔离恢复子进程及测试数据库均已退出并清理；未部署、未操作游戏端、正式角色库未改，PID2960保留。
- 对照 `CUser::RewardTutorial`（85A 源码 IDA_EA `0x86475D8`）确认教程奖励只通过 class1/CMD143 ACK 告知实际新增物品槽/ID/数量；原 Native85Server 在 flag38 后额外发 NOTI13，可能让客户端把 ACK 新增物品再次叠加。已移除该冗余快照，测试断言一次 flag38 仅有一瓶8474药剂，重复请求不重复入库且不发 NOTI13。`tutorial-reward-native-ack-r1-20261111` Release 0警告/错误、完整selftest通过、数据库快照不变，未部署；初始武器应在背包是85A原生行为，但当前直接装备属于既有用户偏好，不在本轮撤销。
- 教程门仍未实机闭环：源码/当前 CMD45 handler 都要求清怪与合法相邻PVF入口；当前实现成功后发 START_MAP/NOTI29，离线加密TCP已有61022→61023→61024覆盖且未清怪时回 error20。现有历史服务日志没有 `TUTORIAL_MOVE`，所以尚不知门口触发时客户端是否发出 CMD45 或服务端是否拒绝；不能据此再改 parser 或伪造转场。
- 两项离线验证均未部署/启动客户端，服务 PID2960 和运行存档未改；初始武器行为保持既有设置。
- IDA 客户端审查临时 junction `D:\_codex_ida_tmp\ida85-client` 指向工作区已有 `artifacts/ida-native85`，不是副本。移除此 junction 的请求被自动策略拦截；后续整理时只需移除该链接，不要操作目标 IDB。

2026-11-11 CMD34 grade-4 repeatable multiplier parity

- 依 VM ELF `sub_85B5170/sub_85D60E0` 与85A `CUser::quest_reward` / `Quest::ConvertRewardSelectIndex` 实现可核的 grade4 multiplier owner：非正 multiplier 由 dispatcher 静默丢弃；正数只允许 grade4 使用非1倍率；grade4 EXP为0，物品行（包括选中的职业过滤奖励）/`[seeking]`需求/金币按倍率缩放，金币再按PVF携带上限截断；QP、quest_piece不缩放；repeatable completion bit不置位，成功仍清除当前活动槽。数量用long预检int32溢出，先在shadow状态确认需求和完整库存，再以同一DB事务提交材料、奖励、金币与任务槽，失败不留部分状态。
- 当前 PVF 实样本离线回归：grade4任务1592（`[seeking]`材料3210×20、奖励金币/材料）multiplier=3 验证60份材料扣除、物品与金币增量、ACK新增/删除行及QP/piece/经验/clear flag未缩放；grade4任务627 multiplier=3 / 客户端筛选 index0 验证PVF可选物品10001203放大到3并与ACK/库存一致。另对共享 `SelectableRewardsFor` 使用一条不匹配职业 reward 行在前、匹配职业行在后的fixture，验证index按过滤后列表解释；当前实样本627行本身都是女剑可选项，不能把该fixture表述成PVF中发现了不匹配前置行。缺少全部必要材料时返回17且世界状态字节快照不变。
- `dotnet build ... -c Release`：0警告/错误；`--selftest-quest` 与 `--selftest-town-wire` 均通过。随后完整 `--selftest runtime85/Data/Pvf/Script.pvf` 通过，含两个grade4 PVF样本、Seria 4634真实加密CMD31→CMD33→CMD34、shared库存/结算/教程/TCP回归；自测临时数据库清理。未部署或操作客户端、角色库未改、服务PID2960保留。
- 支持边界仍显式存在：grade4 的非 `[item]` 奖励、`HasComplexReward` 邮件/特殊奖励 owner 尚未实现；不宣称所有grade4重复任务都支持。CMD33实际 socket delivery/F2客户端显示和普通 dungeon owner仍是后续目标。

2026-11-11 全职业回归矩阵补齐

- 用户重申所有修复都必须考虑全职业。本轮复核未发现生产逻辑残留女鬼剑专属硬限制；教程、首任务、初始装备/技能已有 12 职业覆盖。发现城镇买卖/修理、技能学习和快捷栏移动回归此前只覆盖 job11 或少数职业，现扩展到 job0..11。
- CMD451 原自测失败是隔离角色没有完成 PVF 紧急任务的真实前置；当前 PVF grade8 候选都依赖原生 quest 前置。回归现在由 PVF 派生紧急任务前置、等级与当前可用 epic 阻挡，为每个职业分别验证 blocker 拒绝、urgent index 选择/持久化、NOTI21 发布、重复请求拒绝及 CMD31 仅接受所选任务；保留真实角色数据与生产处理不变。
- `NativeTownEconomySelfTest` 现在按 12 个原生职业分别验证店铺购买、未列商品拒绝、出售及装备修理；`NativeSkillBuySelfTest` 对每职业从其 PVF 初始技能中挑选可学习等级，验证实际 SP/SFP 扣减与重载；`NativeSkillSelfTest` 对每职业验证主动技能扩展快捷栏移动，并保留 job9 连招栏专属限制回归。85A `DisPatcher_BuyItem` 仅检查商品属于 `[sell item]`，因此没有额外添加非原生的服务器职业购买限制。
- Release 构建 0 warning/error；专项 `--selftest-quest`、`--selftest-town`、`--selftest-town-skills`、`--selftest-town-wire`、`--selftest-wire` 与最终完整 `--selftest runtime85/Data/Pvf/Script.pvf` 均退出0。测试临时目录已清理，runtime85 正式角色库未改；服务端 PID2960 保持运行，未部署或操作客户端，仍待人工实机验收。

2026-11-11 Seria 协议收尾与频道/任务准入边界

- 重审当前客户端 IDA：`sub_B31AF0` 类型20事件进入 `sub_B1E0E0`，仅接受任务记录 type21 且记录 NPC 对象指针等于当前 Seria 对象，随后 `sub_B1D410(questId, flags=0)` 写 outer/body CMD33、quest ID、flags 并调用 `sub_2CA02B7`。packet writer `sub_13C67C0` 指向共享 writer；`sub_13C78B0`写入 13-byte framing/control record，`sub_13C6CE0/CB0/D10`分别追加 2/1/4 字节。当前任务构包字段与 85A `QuestAction` parser / ServerHost CMD33 handler一致。
- 追查出站连接到 `sub_1483990` socket setup/connect，`sub_A7F940` flush `sub_1482FE0` outgoing ring，再到 `sub_1482EB0` 调用 `ws2_32!send(this+113)`。直接读 raw bytes 并经 `ida_ua.decode_insn` 后，确认 `sub_2CA02B7` 的 call/pop 链实际进入 `0x2C91DDA → 0x2C9D249 → 0x2C9064F → 0x2CBA1D7` 等重叠指令区域；writer `sub_2CB18BA` 会把返回地址调整并进入 `0x13B0582`，该路径随后又经 call/pop/jmp 进入 `0x2CB11C0`。这些地址虽被 IDA auto-analysis 标作 packed/data，CPU byte decode 可呈现指令，但流依赖栈、标志、间接寄存器跳转，部分线性路径也含落在模块外的不可达/重叠分支，不能把线性反汇编当实际路径。
- `dword_1F41D0C` 是 `sub_13C9140` 创建的共享通信对象；构造时调用 `sub_1483760` 初始化四个 716800-byte rings，再经 `sub_1482BB0` 初始化 Winsock，连接成员 `sub_13C77C0 → sub_1483990` 使用同一对象。`sub_13C78B0` 在对象内第3个 ring (`this+1434136`) 保留 writer staging buffer/cursor 并追加 13-byte frame/control record；`sub_1482FE0` 从另一 ring (`this+717304`) drain 到 socket send。现已静态确认 writer 与 socket 属于同一对象，也确认两个 ring 的边界；staging 数据如何经 packed VM 搬入 socket ring 仍没有可靠静态桥接，故不能宣称 Seria CMD33 已发到网络。
- 按 85A `DisPatcher_QuestAction::dispatch_sig` 增加精确频道准入：只对原生 channel type 14..16 拒绝 CMD31/32/33/34 并回 error1。现有 `IsPvp` 标记更宽，未用它替代原生 skill-tree 判断。另按 `CUser::quest_action` 对 quest_type 1/2 的 RevengeDungeon/Schedule 可用性门禁，Native85Server 在缺少对应外部状态 owner 时不发布也不接受这两类任务；当前 live PVF 的 3429 条 quest 均未写该标签，按原生默认全为 type3，Seria 4634/4635 不受影响。
- 85A `QuestConditionType` 核实 `[condition under clear]` 为 trigger type1、`[clear map]` 为 type3；`UserQuest::check_quest_type_condition` 对服务端当前 CMD33 白名单类型 0/1/2/4/6/15/25 均允许，与 NativeQuestStore 一致。type3/map、use-item、get-item、custom 等证据型 owner 仍不通过通用 CMD33 白名单伪造。
- 加密 TCP 回归用合成 env14 验证 CMD31..34 全部收到 error1；合成 env13（普通 PvP，但非 PvP skill-tree）完整执行 Seria CMD31→CMD33→CMD34成功，防止把 gate 扩大到全部 PvP。合成频道环境仅注入隔离测试的 `ServeGame` 参数；生产连接仍在每帧从活动 PVF 刷新 channel type。
- 本轮离线验证：Release build 0 warning/error；`--selftest-quest`、`--selftest-wire`（基线及 env13/env14 wire）、`--selftest-town-wire` 与最终完整 `--selftest runtime85/Data/Pvf/Script.pvf` 均退出0。隔离测试目录清理；正式角色库在离线验证期间未改。
- 离线门禁通过后检查到 PID2960 无已建立客户端连接、DNF 客户端未运行；备份旧运行 DLL 与 `server.log` 到 `_tmp/pre-runtime85-quest-gates-20261111-1206/`，只停止该 PID 并部署已验证 DLL（SHA256 `5A0DA63883CCF085877C84EBC1E1ADA49D4C17531EDC1CF2256AB794BE85918F`）。新服务 PID3688 于 12:08 READY，活动 PVF 36 channels/jobs=12，端口监听；`runtime85/Data/native85.db` 时间戳仍为 2026-11-10 13:51:59。未启动或操作客户端，等待用户手动实测 Seria NPC 点击。
- 后续全套 wire/完整 selftest 复核加入三项源码 parity：CMD31 对另一条独立满足 selector 的 grade8 urgent quest 仍按原生 `checkAcceptableQuest` 接受，不额外要求等于 urgentQuestIndex；已登录但未选角色（对应 85A state<=2）时 CMD31..34 在解析前静默忽略；`NativeExperience.Add` 发生实际升级时复现 `ResetUrgentQuestWaitingList`，活动 grade8 保留索引，否则按可接 epic blocker 与 PVF urgent maximum level 清理。
- `NativeProtocolSelfTest` 新增普通 Seria 奖励跨到 level2 的真实加密流程：升级后的 NOTI21 在 CMD34 ACK 前不包含尚未完成的4635；CMD34 ACK后第二次 NOTI21 包含4635。12职业 urgent 回归分别覆盖达到最高等级后清索引与活动 urgent 期间保留索引。`--selftest-quest`、`--selftest-wire`、`--selftest-town-wire` 及完整 `--selftest` 均通过，Release无warning/error。
- 继续追其他已接通的升级 owner：85A `Dispatcher_TutorialLevelUp::process` 通过 `rewardExp` 调用公共 `gain_exp_sp`，同样发送升级 NOTI21；模拟端 CMD481 之前只发送 EXP/USERINFO/NOTI411，现已补 PVF 候选通知。第二房加密回归验证 level:u8=2、NOTI21早于CMD481 ACK、其后表情通知存在。
- 再按 `userquest_accept_runtime.cpp` 的 `checkAcceptableQuest` 核实 CMD31 不比对 urgentQuestIndex；清除了模拟端额外的 grade8 ID 相等限制，并以当前 PVF 每职业另一条 grade8 可接候选验证 CMD31。登录未选角 silent 请求与升级后的双 NOTI21 顺序均由 wire 测试覆盖。
- 当前 live Script.pvf 的978条 grade0 epic 均无 schedule、expert-job level、PVP rank、显式 quest type 或非零 class-advance gate；因此 `Available()+IsEpicBlockerForUrgent` 对当前 hasEpicQuest 候选没有由 RequiresExternalEligibility 导致的漏项。逐职业升级复位回归按真实 PVF urgent max 检查索引清除/active-grade8保留。
- `--selftest-quest`、`--selftest-town-wire` 与含升级领奖双 NOTI21、登录未选角静默动作、alternate urgent CMD31 的 `--selftest-wire` 均退出0；最终完整 `--selftest runtime85/Data/Pvf/Script.pvf` 退出0，临时测试数据库和恢复子进程均清理。
- 加 CMD481 NOTI21 后 `--selftest-wire` 与随后完整 `--selftest` 再次退出0。因旧服务进程36760在本次恢复前已退出且无客户端连接，保留现场快照于 `_tmp/pre-runtime85-cmd481-noti21-20261111-1427/`，部署本轮已验证 DLL；新服务 PID6476 于14:28 READY/开始监听，运行 DLL SHA256 `E4EF3B99BDD8D28E73358FFCD71A4718866C9DE51F39B8F665D2287DFEDE832B`。正式数据库时间戳仍为2026-11-10 13:51:59，未运行客户端。
- 依 85A `SendMoneyFullReason` 补 CMD34 金币截断反馈：完成 ACK 后、完成态 NOTI21 前发送 class0/NOTI51 body(reason:u8=4, requested:i32, inserted:i32)，只在PVF请求金币超过实际上限入账时发出。加密wire以真实 quest201/Script.pvf样本把隔离角色金币预置到 level money limit，验证实际入账0、请求金额、reason4，以及CMD34 ACK→NOTI51→NOTI21顺序。
- 金币上限回归后 Release 0 warning/error；`--selftest-wire`、`--selftest-town-wire` 与完整 `--selftest runtime85/Data/Pvf/Script.pvf` 均退出0，隔离测试库/恢复子进程清理。检查 PID6476 无客户端连接后，备份旧 DLL 与日志至 `_tmp/pre-runtime85-moneyfull-quest-noti51-20261111-1517/`，部署验证 DLL SHA256 `F61CC5CE9443AFEF38C42835541E80CF23A1D9E6BFD54FD5A1FE8C220D58EF8A`；新服务 PID21768 于15:18 READY。正式 `native85.db` 时间戳仍为2026-11-10 13:51:59，未启动客户端。
- 当前再次检查 PID21768 仍在运行、无 established client connection，日志仍只有 READY/PVF_ACTIVE；运行 DLL 与 Release SHA256均为 `F61CC5CE9443AFEF38C42835541E80CF23A1D9E6BFD54FD5A1FE8C220D58EF8A`。正式角色库未改，IDB只读 lease已关闭。
- 继续对客户端 IDB 做只读低层 `ida_ua.decode_insn`，纠正“所有 trampoline 目标都不可解码”的表述：`sub_2CA02B7` 的 call/pop/lea/jmp 链具体落在 `0x2C91DDA → 0x2C9D249 → 0x2C9064F → 0x2CBA1D7 → 0x2CAC4BC`；writer byte append stub `sub_2CB18BA` 将返回地址调整到 `0x13B0582 → 0x2CB11C0`。这些目标即使 IDA auto-analysis 标作 data，原始字节可解码为机器指令；实际路径借 call/pop 进入条件跳转指令的 immediate byte，再依栈/寄存器态做间接跳转，不能按线性反汇编控制流解释。共享 writer `dword_1F41D0C` 与 socket 属于同一大对象：初始化内含四个716800-byte ring buffers，`sub_13C78B0` 写第3个 ring (`this+1434136`) 的 writer staging/control record，`sub_1482FE0` 从另一 ring (`this+717304`) drain 到 `ws2_32!send`。实际 CMD33 builder 经虚拟化 dispatch 后是否把 staging bytes 转入 socket send ring，静态调用/状态流仍未闭合；前一轮推测的某个普通 `jmp rel32` 目标来自重叠 data/code 解码，不能视为确认的执行路径。
- 进一步追 ring 边界：`sub_13C9140` 初始化 `dword_1F41D0C` 网络对象并把同对象交给 socket/Winsock connect；`sub_13C78B0` 更新 staging 游标，`sub_13C6A60/sub_13C6AD0` 是716800容量环形区的可读/写辅助，`sub_1482FE0` 是最终 socket send drain。低层路径可见 `sub_2CB18BA` adjusted return→`0x13B0582→0x2CB11C0`，另一 CMD33 submit dispatcher→`0x2CAC4BC` 后仍通过重叠字节转入计算分支/寄存器间接跳转；未发现从该 builder path 到环形区 `sub_13C6AD0` 或 send drain 的静态调用。writer/socket 共享对象已确认，CMD33 对应帧实际 enqueue 仍须同会话运行证据。
- 继续核对共享对象的所有权：全局 `dword_1F41D0C` 在 `sub_13C9140` 初始化；它调用 `sub_1483760(this)` 初始化底层缓冲区/critical sections，`sub_1482BB0` 执行 `WSAStartup`，`sub_13C77C0(this,host,port)` 再通过 `sub_1483990` 在同一对象上创建并连接 TCP socket。writer 和 socket ownership 因而已闭合到同一具体对象实例；尚缺的是 VM 状态机把 `this+1434136` staging bytes 转交给 `this+717304` send-ring 的具体分支/调用。
- 当前服务再次只读检查：PID6476仍运行，运行/Release DLL SHA256均为 `E4EF3B99BDD8D28E73358FFCD71A4718866C9DE51F39B8F665D2287DFEDE832B`，没有 established 客户端连接；日志仍仅 READY/PVF_ACTIVE；正式 `native85.db` 时间戳 2026-11-10 13:51:59。静态任务协议与新 CMD481通知缺陷均已有加密回归；剩余 CMD33 点击是否 enqueue 只能由同会话客户端点击+服务接收日志或后续 socket probe 判定。
- 当前可静态闭合的 Seria 服务端链为 PVF NOTI21候选→CMD31接取→CMD33 meet-NPC trigger→CMD34原生奖励事务/NOTI21刷新；实际客户端 NPC事件经 trampoline 是否到 shared writer/socket queue仍无静态桥接。下一步需要同会话实机点击一次 Seria，并观察当前服务是否收到 CMD33；若未收到，再围绕用户侧 client event/writer tracer定位，不应继续改服务端 quest ACK 或伪造 CMD34。

2026-11-17 教程结束黑屏：修正原生选择阶段与 CMD132 回城

- 实机新建 job0 角色完成教程后，CMD117 的32字节解密体被旧尾长检查拒绝；flag31回城后，客户端继续请求CMD15/CMD16(3506)，最后发CMD132。旧实现错误拒绝已完成教程角色的CMD15，并在CMD16失败时抢先回城，CMD132完全未实现。现场保留在 `_tmp/tutorial-completion-20261117/`；依据和剩余缺口见 [本轮分析](tutorial-completion-2026-11-17.md)。
- 按85A原生owner恢复通用CMD15选择阶段，CMD16失败只回错误并保留选择状态；新增CMD132，仅选择阶段/EPLP0回城，战斗中/城镇中/重放静默且不发ACK。首次教程依然按职业从PVF读取。CMD117只按原生read消费8字节前缀，不猜测未知后缀，保留截断与真实死亡BOSS ID/UID校验。
- Release构建0警告0错误；完整 `--selftest runtime85/Data/Pvf/Script.pvf` 退出0（239行PASS），包括全12职业真实加密TCP选图/返回、战斗中132拒绝、3506失败后132回城、城镇移动持久化及32字节非零后缀BOSS确认。隔离目录已自动清理；正式角色库验证前后逻辑SHA256相同：`f09b60bfbaf6a48ac095053a105b2dd8078152d2aea25b5655f9d3f7355758ce`。
- 确认客户端已退出且旧服务PID23424无连接后，在同一证据目录 `before-deploy/` 备份旧运行文件、会话/日志和SQLite一致性快照，只重启此服务并部署。新服务PID8896、客户端PID924、兼容层PID11436已就绪，36频道/12职业、7001/30011监听正常；运行与Release DLL SHA256均为 `915E7AAD67F7EE6B1AFD6567B4EE81F1C3F0F929C5F1E40E37D64813DF54489A`。本轮未清档，客户端留给用户操作；黑屏修正尚待实机验收。
- GlobalTutorial3506完整内容仍未开放：PVF只列job0–8；地图25206缺少当前loader要求的全部门坐标，且临时装备/技能/物品覆盖与恢复的客户端owner未核清。本次没有把后续教学伪造为已实现，修正的是失败后的真实回城流程。

2026-11-17 第二轮仍黑屏后的根因推进与GlobalTutorial正常链路

- 用户复测仍黑屏；20:20:46 CMD132已经执行完整回城，因此上一轮回城握手修复不足。真实CMD117前缀首u16=1/UID40790仍因错误模板比较被拒。对照原生process，首u16不是准入模板，实际只按map_order UID消费；现修为真实死亡UID归属/消费一次/多Boss depleted，0xffff只审计，并允许清房前确认。全12职业及非零32字节后缀/重放回归通过。
- IDA闭合后续教学客户端owner：Global runtime在入场请求后等待NOTI29，选图错误不会自动取消，故仅拒绝3506并发回城无法可靠退出。已按原生PVF配置接通GlobalTutorial的正常选择、三房加载/换房、17怪死亡、NOTI31/115通关、CMD42与特殊CMD72回城。临时85级/转职/装备/技能/物品由客户端PVF owner应用并恢复，不写入真实角色。详细函数与证据见 [当日分析](tutorial-completion-2026-11-17.md)。
- 新增GlobalTutorial目录reader，读取实际characterlist、职业段和dungeonindex，按archive代际缓存；当前PVF配置job0–8，job9/10/11缺项时不套用。代际fixture真实加密修改列表/职业/地下城，验证未来PVF变更及旧代隔离。修正门坐标owner为原生固定8次ScanInt消费（非数值/EOF0），解除25206仅四整数导致的错误拒绝。首次教程scene缓存同时增加archive hash，避免跨代误用。
- 兼容层窄加真实CMD16/72 ACK原reader放行；新增外层gate、class1分派、CMD16 reader、Global runtime进入/房间phase/临时preview/退出和NOTI115 consumer纯观测，所有新增hook入口均有实际EXE字节校验。此前未采到CMD16 gate原值，不能声称该ACK被吞是已证明的根因。
- Release构建0警告0错误；最终完整 `--selftest runtime85/Data/Pvf/Script.pvf` 退出0（243行PASS），新增全配置职业真实加密TCP三房/17怪/首字段1 BOSS确认/重放/清关/42回城、72提前回城、无配置职业拒绝与132回城；逐角色比较真实等级/转职及完整WorldState，仅归一化原生疲劳后完全一致，无临时装备技能或虚假普通结算落库。隔离库已清理。正式库前后逻辑SHA256均 `a7990d642716c8cfe258affd95a2affa686f14158f5e480a9bd6fa9b761013b8`。
- 确认客户端已退出、旧服务PID8896无连接后，备份运行文件、日志/会话和SQLite一致性快照到同一证据树 `before-global-deploy/`，只停止该服务并部署。运行/Release DLL SHA256均 `7911533A770AD1921D5F9DAE6878607CF212B35330875774794C610BF26DAA72`；新服务PID11516、客户端PID10624、兼容层PID9296已READY，36频道/12职业及7001/30011正常。未清档、未操作游戏窗口。该正常GlobalTutorial版本尚待本轮客户端实机验收，不能把两次旧版回城修正视为黑屏已解决。

2026-11-17 后续教学流心覆盖修正；开场显示/手动退出继续定位

- 用户复测流心后临时装备/时装/人物属性恢复初始。实包CMD48成功后额外全Detail确认为直接来源；按native删该刷新，保留真实耐久事务。Global期间技能/物品操作也只用原生差量ACK，非城镇CMD29学习silent拒绝，窄补28/29原ACK分派。完整245行PASS/退出0、Release0警告0错误，含12职业首次与九职业Global扣耐久至耗尽、真实库存/技能变更及无预览覆盖回归。正式库验证前后摘要相同，未清档。
- 开场漫画/视频资源和职业分支静态完整，但此次没有UI实际显示证据；手动回城在确认构42后缺提交→socket证据。两项尚未修复，增加普通入口观测继续定位。一次临时保护CALL探针可能干扰返回地址导致客户端崩溃，已向用户说明、撤除并将脚本入口禁用；不能将其当原有游戏崩溃。完整owner、资源、退役探针和证据见 [当日记录](tutorial-completion-2026-11-17.md)。
- 客户端已退出且无连接后备份到 `_tmp/tutorial-completion-20261117/before-overlay-deploy/` 并部署；运行/Release DLL SHA256均 `5E9E62B0D9F63E22627BF6D0523F90F2CBAAB5BCF532F386B8583B7B645DED1F`。服务PID23176、客户端PID17216、兼容层PID23044已就绪，7001/30011正常，留用户操作，测试中保持运行。

2026-11-17 第二段BOSS自动退出与“流心：升”锁定继续推进

- 实机Global17怪清完、NOTI31/115成功、客户端自动/手动42 writer皆命中但服务端无42。定位普通DPROTOwrapper13DF0B0，743可能承载完整业务，原模拟端误当无业务忽略；源码现显式记录checker缺失。仅CMD42的本地普通发包兼容已加载到当前client17216(helper25792)，保留原加密/CRC/序号，不重放/伪造，仍待一次真实确认看到42与回城，未重启现有测试。证据与未闭合边界见 [CMD42记录](transport42-2026-11-17.md)。
- “流心：升”job0 skill109当前原getter锁1、vector1，而两树选项锁表为空，排除vector空的猜测。已补缺失的445无ACK保存和390选角后初始化/恢复，512bytes全FF默认、两树各64short锁表，独立角色选项表不改临时技能等级。6F81C0会同步所有PVF技能缓存对象，Global授予复用对象；constructor并非默认锁1，不夸大未经实测的flag1来源。
- 新增12职业/双角色真实TCP选项保存/异常/重放/重选/持久化/预览隔离，完整247PASS退出0、Release0警告0错误。正式库逻辑SHA256前后均7079c0ea5cd3b816760726a6977098e0f336a838ce4dce84df0d01c2f07e092a。待部署构建DLL6F6166F64830404E7F4867AE3DE4A4D2E5AE8091DE5B48AB3571FD938051C901；运行仍5E9E62B0D9F63E22627BF6D0523F90F2CBAAB5BCF532F386B8583B7B645DED1F。当前client17216/server23176仍人工测试，按AGENTS不擅自重启，已请求用户退出后部署；不能报告技能锁定已实机修好。

2026-11-17 22:51 用户确认回城成功并授权部署；保持客户端关闭

- 用户确认当前窗口手动回城成功。真实trace闭合：return-compat-live.jsonl的CMD42 normal carrier sequence480，与旧服务22:48:37 RECV42 seq480及TUTORIAL_RETURN reason=giveup42一致；用户看到城镇。证明本地普通发包路径兼容有效，自动回城尚待新会话自然触发验收。
- 用户随后明确“已完全退出，可以部署”，并改为不打开客户端、先解决初始赛丽亚任务。确认原client17216/两helper均退出、服务23176无连接后，独立备份DLL/会话/日志/完整SQLite一致性快照到 `_tmp/tutorial-completion-20261117/before-option42-deploy/`，仅重启已验证PID服务并部署已247PASS构建。新服务PID23444于22:51:47 READY，7001/30011正常；运行与Release DLL SHA256均6F6166F64830404E7F4867AE3DE4A4D2E5AE8091DE5B48AB3571FD938051C901。session将client/compat/returnCompat PID与ticks清0避免遗留身份。未启动客户端、未清档。技能选项初始化/持久化已部署，但UI锁定尚待之后验收。
- 初始任务只读核查：当前角色5(job0 level2)真实active1016 trigger1，PVF目标NPC2 Seria，非女剑4634；点击后的22:48:43/45只有743，无33/34。现在沿已证实42carrier路线核对NPC事件→33与领奖34的普通发送，严禁改成NPC靠近/自动清trigger或伪领奖。

2026-11-17 23:06 初始赛丽亚任务发送与本地完成状态修正版，仅服务端运行

- 用户要求部署后不打开客户端，先修初始赛丽亚任务。只读核对角色5(job0 level2)已接1016 trigger1/完成位0；原生NPC2、PVF点击标记及城镇地图一致，服务端触发/领奖事务没有女剑专属限制。实际点击后只有743无33/34，不能伪改trigger或自动领奖。
- 将已实测42的本地普通carrier窄扩展为CMD33 flags0总长18/echo33，以及CMD34总长21/echo34；原字节/序号/加密/CRC/socket和服务器业务检查保留，其它请求调用原wrapper。另重新核清EXE注册：57EA40的完整33reader566580被93EBC0赋值覆盖为RET空函数FF9EF0。现在仅已验证class1/33接收帧的完整键33、且原descriptor确为空stub时，返回自有desc指向原566580并复制原参数；不改全局表、不直接写trigger。原consumer真实应用server trigger并更新完成UI，增加返回观测。详见 [初始任务链](seria-quest-carrier-2026-11-17.md) 与 [reader证据](seria-trigger-reader-2026-11-17.md)。
- 新增全部12职业在合法教程升2级后按PVF初始任务执行真实加密TCP31→33→34、未满足条件拒领、重放不重复发奖、重选/重开库完成不复活。Release0警告0错误、完整248PASS退出0；Python兼容回调测试（nested frame/完整键/stub条件/desc保活/参数复制/注册表不写）和Node实际carriercallback边界测试均通过。正式库验证前后及部署后逻辑SHA256均a748e8c1fd04e4ed8a137890f9c72ada1502607e00c7d754c294eb8c01d971f4，quick_check正常，未改任务存档。
- 备份 `_tmp/tutorial-completion-20261117/before-seria-deploy/` 后仅重启已验证服务23444，新服务PID23660于23:06:51 READY，7001/30011正常。运行与ReleaseDLL均9DF3A8F94A5B71F9979D32EEA898468C611D24EB0802B5C2C2538363E1EEF340，client/compat状态为0，未启动客户端。完整NPC点击/F2/领奖仍待下一次实机，不将离线请求等同真实客户端验收。

2026-11-19 用户授权清档并启动实测

- 确认旧任务服务/客户端均未运行后，SQLite一致性备份至 `_tmp/save-reset-20261119/before-reset/native85.db`，旧会话与日志同目录保留。单事务清空14张账号/角色/物品/教程/角色选项/副本奖励业务表，仅重置对应3张自增表序号；基础native_metadata、native_realm和100条monster_reward_ref完整比对保留。清档瞬间accounts/characters均0，foreign_key_check与quick_check通过；详见同目录上层reset-report.json。
- 使用现有最新运行版9DF3A8F94A5B71F9979D32EEA898468C611D24EB0802B5C2C2538363E1EEF340启动，无重新构建/部署。新服务PID26480、客户端PID26828、兼容层PID6652就绪，7001/30011及36频道/12职业正常。窗口留用户操作，测试期间保持服务运行；后续核验已观察到用户建立的新账号/角色，不能误判为清档未生效。

2026-11-19 五项教程/城镇复测审查与新参考

- 本轮真实初始赛丽亚任务已完成：19:43:45 CMD33/1016 trigger0，19:43:46 CMD34奖励事务成功/EXP156，原CMD33reader返回观测与正常carrier都命中；随后接受下一任务101。新女剑角色同会话也已进入下一任务4635。此证据不再只靠离线假设。
- 用户第1项掉落已按85A源码/PVF核对36张10000–10003/3506地图、CMD39 suppress、instance request_flag、地图random/specific次数及MakeDropItems调用链，当前资料允许普通掉落，未发现教程ID统一禁掉落。未硬改零掉落，详见 [掉落核对](tutorial-drop-parity-2026-11-19.md)。这不将其它年代/地区的教程印象当本85A证据。
- 第5项赛丽亚房间出不去已抓真实普通加密入口请求：dest1/0、785/158、direction5、gate1/1。native set_position保存完整char字节，模拟端WorldState/TownStore错误只允许0/1；现已移除人为布尔限制，区域存在/职业level与任务权限保留。新增PVF TownTravel目录动态读取town引用地图的可移动矩形、目标、virtual区域、quest条件和精确f/r变体，按archive代际刷新，真实落点属于PVF虚拟区域。原生server不按矩形钳制坐标，故本地读取用于路线/落点诊断而不新增未核的门禁或写死坐标。
- 第4项退出技能栏残留已静态闭合：EXE Global退出恢复等级，但快捷槽仍由教学已改写向量重建；仅Global真回城、原24/3/疲劳/Minimum序列后补一次真实存档NOTI19。原19consumer会清两树所有技能对象/快捷输入后重建，能清除临时流心而保留真实学习和自定义槽，不重置创建模板、不落库临时等级。详见 [退出恢复](global-tutorial-2026-11-19.md)。
- 第2/3项尚未改行为：当前Global剑魂PVF没有UpperSlash46，EXE preview会将旧快捷槽46等级清0；Flow107/108/109的原动作gate F14BB0实际存在，idle不允许，state62才开放。已排除遗漏active表注册、F102F0被保护吞掉、初始技能槽分配不符合原生三项猜测；F102F0原来只是未建IDA函数，不能把反编译失败说成保护代码。现在加入仅Global/job0/local actor的普通gate与指令匹配只读观测，不NativeFunction/不写等级、锁表或动作状态；相同状态最多1秒取详细快照，状态变化即时采样。详见 [Z与流心](global-tutorial-skill-actions-2026-11-19.md)。用户20:16自行退出前没有取得男剑Global实际gate数据，不能声称这两项已修好。
- Release0警告0错误；完整selftest250行PASS退出0，新增全12职业dir5出房/方向字节保存与重选/unknownarea拒绝、PVF加密代际变更、Global42/72退出恢复真实自定义技能槽且只补一次19。两套实际compat callback/carrier离线测试通过；技能观察另测Global范围、无游戏状态写入和退出后不再观察，Python编译/完整JS语法通过。
- 用户已退出、旧服务26480无连接后，备份DLL/会话/日志/兼容脚本和SQLite一致性快照到 `_tmp/tutorial-review-20261119/before-deploy/`，仅重启该服务。新服务PID5028于20:23:07 READY/36频道12职业/7001和30011正常；客户端未启动。运行/Release DLL SHA256均28A25F9A6C0CC744673A6B5699C639D23F56EC66076F4295C82B02F2215960D4。部署前后正式库逻辑SHA256均474f7d3355fd4c0e94084cce7f1858138eb1e9b618fb597fc51871d5f42f653a，2个用户角色保留，quick_check正常。第4/5项新行为尚待此版本实机。
- 用户新增 `D:\BaiduNetdiskDownload\dnf-winport\` 已只读审查并登记reference-sources：README为rednf台服1031重建源码的Windows派生，70原ELF路线和重编默认85不能当85A协议兼容证据。可交叉参考PVF/方向/城镇/双树skill owner，新增价值为真实Windows TSS/DPInterface解包adapter供后续743研究。未编译/运行或复制其DB/PVF，Native85仍为主线；当前该目录无runtime/build/.origin_1031。
