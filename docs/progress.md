# 85A 主线进度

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
