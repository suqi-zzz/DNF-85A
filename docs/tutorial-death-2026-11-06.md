# 2026-11-06 教程击杀与换房

2026-11-07 16:47 补正：方向、用户状态对象及最新集中验收版见 [客户端状态与右门换房](tutorial-gate-contract-2026-11-07.md)。旧探针的 EBX=4 不是方向；真实 `args[0]=1` 才是右门。`+0x30` 属于本地用户记录，`+1868` 属于特殊门分支，不能把二者当作普通右门实体的开关。已备份部署 NOTI3/487 分发与消费观察修复，等待人工实机结果。

## 验收边界

用户已确认新角色能够进入女剑教程、移动并攻击。旧版的问题是怪物被击杀后头顶攻击提示残留，首房门未开放。历史日志中 CMD39 被当作未支持消息，缺少服务端死亡通知。本文记录的修正版尚未完成客户端击杀、开门和下一房加载验收。

本轮客户端由用户操作；不自动输入或点击，不打断正在进行的测试。正常换频道和当天创建角色的删除限制不在本轮扩展范围。

## 原生依据

参考目录均为 `reference/85A-native-source/DOF-TAIWAN-SERVER-main/df_game_r/src/`，未引入 A21 工程或数据。

- `old_game/dungeon/instance/packet_dispatcher_die_mob.cpp`：CMD39 前缀、命中记录、固定尾部；无效 UID 回 class 1 / CMD39 / `0,5,u16 UID`。
- `old_game/pvp/battlefield/battle_field_die_mob_runtime.cpp`：查当前活怪表，构造 NOTI38，删除怪物。普通无掉落通知为 `u16 UID,u8 drops=0,u8 branch=0,i8 keyCount,u8 noHitAnimation=0`。
- `old_game/pvp/battlefield/battle_field_grid_clear_runtime.cpp`：仍存在 team 100 且 packet_value_13 为 0 的怪物时不能判清房；教程赛丽亚是 PVF team 0。
- `old_game/world/region/world_dispatcher_runtime.cpp`：CMD45 wire 固定字段共 67 字节；party_seat 是服务端填充字段，不应从加密零填充读出。
- `old_game/pvp/battlefield/battle_field_front_runtime.cpp` 的 `checkLayeredMap`、`battle_field_packet_runtime.cpp`：NOTI29 第三个字节来自命名为 completed_ 的字段，实际选择分层地图，不能以清怪状态赋值。
- `old_game/social/party/cparty_die_mob_runtime.cpp`：NOTI31 表示整个副本完成，不应拿它强制打开普通房间的门。

IDA MCP 对当前客户端的复核：NOTI38 为 `sub_583060`，在 `0x583659` 读取 signed keyCount，末尾发送事件 3、调用怪物对象清理和教程处理；NOTI29 为 `sub_58A7C0`，在 `0x58AB71` 根据第三个字节选择分层地图表。反编译产物位于 `_tmp/ida-n38-death.c` 和 `_tmp/ida-n29-map.c`，仅作本地分析证据。

## 实现

- 从原生 PVF 读取教程八房的怪物、等级、Boss 分类及阵营；阵营数量不匹配、缺失或超出 byte 范围时拒绝加载，禁止 Clamp 伪造阵营。
- 每个游戏会话维护当前房间、活怪 UID、固定房间 seed 和加载边界。只接受已加载当前房间中存活敌人的死亡；拒绝友方 NPC、被动对象请求及重复死亡。
- 接收 CMD39 后发送原生 NOTI38。普通怪物使用 keyCount=-1；教程 Boss 的非零角色分类发送当前 keyCount=0。
- 清空敌人后接受相邻合法格的 CMD45，发送目标房 NOTI29，并等待该房 CMD37 加载确认。返回已访问房间复用原 seed 与剩余对象，不复活已杀怪物。
- NOTI29 的分层地图标记固定为原生普通地图值 0，与清怪判定分开。
- `tools/native_client_compat.py` 增加 NOTI38 reader 进入/返回日志，用于确认死亡通知是否真正经过客户端处理函数。world gate 的原始返回值继续记录；不能仅因通知在 allowlist 就断言旧包一定被 gate 拦截。
- 地图 61024 的教程 CMD481 已迁移：空 payload、仅接受状态有效的女剑角色，按原生 `character/exptable.tbl` 和 `etc/sptable.etc` 计算到 2 级所需经验与 SP，并按 `[growtype 1]` 成长行更新属性。角色等级和世界状态在同一 SQLite 事务持久化；重复升级通过会话状态只 ACK，不二次发放。
- CMD481 成功后按原版顺序发送完整 NOTI37 经验/SP 状态、NOTI2 详细 USERINFO，再发 CMD481 成功 ACK。NOTI37 长度与 IDA `sub_5990C0` reader 对齐，49 字节。
- 首轮实际验收证实提示/门仍未修复。服务端收到了 class 1 / CMD39 / 72-byte body，但 parser 因要求剩余 8-byte 加密填充必须全零而拒绝。85A `PacketBuf::get_*` 只读定义字段；块加密填充并无全零保证。本轮保留尾长上限校验但不检查尾部内容，CMD39 与 CMD45 都按原生 reader 语义处理。

## 验证与部署

2026-11-06 16:49 Release 构建为 0 警告、0 错误；完整 `--selftest runtime85/Data/Pvf/Script.pvf` 通过。新增验证覆盖未加载房间拒绝击杀/移动、友方保护、重复击杀、清怪后换房、返回旧房不复活怪物、空战斗房通行、Boss 通知尾部及 CMD39/45 布局。兼容脚本 Python 语法检查通过。

构建和部署均在 `_tmp/.running` 锁内串行完成。先核验旧服务端 PID/创建时间、确认任务客户端不存在且无已建立服务端连接，再备份并部署。备份目录为 `_tmp/pre-tutorial-death-layered-20261106-164932/`；构建与运行 DLL SHA-256 同为 `5E1BD2D1AD3B8DAF750441445ECE7F2A7219028B25439FB369157AED20DA7B76`。

2026-11-06 17:14 Release 构建为 0 警告、0 错误；完整自测新加 CMD481 原生经验/SP/成长、事务重载及重复升级拒绝验证，全部通过。运行目录已备份至 `_tmp/pre-tutorial-cmd481-20261106-171438/`，构建和运行 DLL SHA-256 同为 `59525795944264B04FE59DEED47F88524D7028BB28D824DB9558416C0A9FBBBE`。

2026-11-06 17:23 parser 修正版 Release 构建为 0 警告、0 错误；CMD39 和 CMD45 自测填入非零 cipher-tail 后均通过。

2026-11-06 17:29 用户确认上一轮游戏已关闭；PID、启动时间、任务 DNF.exe 和服务端连接再次核验后，备份部署到 `_tmp/pre-tutorial-cmd39-padding-20261106-172946/` 并启动新客户端。构建与运行 DLL SHA-256 同为 `76B85BBFC117AB50F81EE2D47686B40E87E6355ABCF98374CF4D5CC445FAA642`。本轮仍等待实机结果。

当前服务端和客户端由本任务启动，PID/创建时间以 `_tmp/native-session.json` 为准。实机已经进入教程并发出 CMD39；旧实例因严格零填充校验而拒绝。CMD39/45 修正版于 17:29 部署。

18:20 实机进入教程并加载首房；服务端日志确认 CMD37、故事事件和教程旗标均已到达。18:20:37 客户端发送 CMD38（技能使用），解密 body 长 16 字节；服务端此前只读 6 个定义字段，随后因其余 10 字节非零而报 `协议尾部不是零填充` 并主动关闭游戏会话。原生 `old_data/Login/packet_dispatch/use_skill_dispatcher.cpp` 的 `DisPatcher_UseSkill::read` 只读取 byte、byte、short、short，不验证 cipher tail。已将 CMD38 改为有界忽略尾部，并加入“6 字节字段 + 10 字节非零尾部”回归自测。18:24 日志显示之后收到客户端 CMD3 并正常结束该会话；服务端进程仍在运行，因此该次网络中断由 CMD38 parser 主动触发，非服务端停止。

CMD38 修正版 Release 构建为 0 警告、0 错误；完整 `--selftest` 通过，包括新增非零尾部 fixture。新构建尚未部署；部署前应确认旧 DNF.exe 已退出，备份运行目录 DLL 后再重启服务端。部署后需要实机再用技能验证会话保持，并继续验证击杀提示、开门与下一房加载。当前不把静态自测当作实机修复通过。

## 下一步与未完成项

部署 CMD38 尾部修正版后，先确认释放技能不会再断线；再测试首房击杀：应出现两条 `TUTORIAL_KILL accepted`、兼容层 `tutorial-death-reader-entered/returned`、`TUTORIAL_MOVE accepted` 与下一房 `TUTORIAL_LOADING complete`。继续通过空战斗第二房到地图 61024，应看到 `TUTORIAL_LEVEL_UP committed` 且角色升到 2 级。

18:44 实机复测：CMD38 技能请求连续到达并被记录，未再断线；两次 CMD39 均被接受并发出 NOTI38，用户确认攻击提示消失且房门打开。但从 18:44 到 18:58，服务端始终未收到 CMD45（`TUTORIAL_MOVE`），也没有发送下一房 NOTI29；会话最后由客户端发送 CMD3 正常退出。当前证据说明技能与死亡通知链已修复，剩余卡点发生在客户端触发过门移动请求之前，不能把服务端 CMD45 解析或新房加载误报为已验收。下一轮应在房门完全打开后让角色实际走到最右侧门的触发范围，并观察是否出现 CMD45；若仍无 CMD45，再继续针对客户端 pathgate 触发条件分析。

死亡处理当前只完成活怪和通知链。随机掉落、击杀经验、教程 CMD481 升级、Boss 副本完成及返城尚未实现，不能把零掉落解释成 PVF 没有奖励。原生经验来源包含数据库 `monster_reward_ref`，不得编造奖励值以推进流程。

23:10 后续换房诊断：用户截图仍显示首房门已开启、角色在右门附近，但未切入下一房。服务端 PID 35020 保持运行；客户端 PID 39472 已于 23:10:23 断开，服务端记录连接由远端关闭，整个会话没有 CMD45、`TUTORIAL_MOVE` 或下一房 NOTI29。客户端换房 helper `sub_9C4680` 在同一会话中反复以右方向运行；动态只读轨迹看到 `sub_B0A970=0`、`sub_B09460=0`、`sub_1441650=1`，全程没有 CMD45 构包。

静态复核发现 `sub_9C4680` 的 `0x9C484B` 调用 `sub_14D9700`，其实现是返回 `this + 0x10`；随后 `0x9C4850` 检查 `[eax + 0x20]`，即 `sub_B56470` 返回对象的 `+0x30` 字段。若该字段为零，`0x9C4853` 跳往公共清理出口 `0x9C4822`，不会发送 CMD45。动态轨迹曾观察到 `sub_B56470` 返回非空对象，但没有读取 `+0x30`，所以该门槛目前是优先验证假设，不是已证实根因。当前没有因此修改或重新部署服务端。

后续应在用户安排下一次客户端联调时，只读记录 `sub_B56470` 返回对象 `+0x30` 和 `0x9C4850` 调用后的执行路径；如果字段非零，再继续检查游戏模式、队伍角色槽和地图边界条件。IDA MCP 本机端口当时未启动；上述指令由当前客户端代码段字节及本地 PE 反汇编交叉核对。

2026-11-07 00:04-00:07 对仍在运行且由用户控制的客户端 PID 33820 做只读 Frida 采样。`sub_9C4680` 命中 720 次，方向均为右，候选数量均为 1；候选地址和 `sub_B56470` 返回对象都为 `0x24660848`。新增采样直接读取该对象 `+0x30` 共 840 次，值全部为 0；门 helper 返回值均为 1，但构包点 `sub_13C78B0(45)` 为 0 次。静态函数在 `0x9C4850` 检查 `[sub_14D9700(obj)+0x20]`，也就是对象 `+0x30`；零值分支在 `0x9C4853` 跳到公共清理出口并绕开 CMD45。因此空候选、actor 未入列表、服务端 CMD45 解析均不是当前会话的直接原因，门对象该状态字段未置位是已动态确认的拦截条件。此证据仍不能说明字段的语义或正确写入责任方，后续应查对象创建/状态写入与教程事件处理，不能直接 patch 该字段。

23:18 PVF/协议交叉核对：教程 DGN 的 `[pathgate object]` 为 361–370，原生 `passiveobject/passiveobject.lst` 确认右侧普通门是 364 `MapObject/PathGate/Act1/LorienRightNormal.obj`；首房 `[pathgate pos]` 已提供 908,908 等门坐标，右门资源含门动画与触发参数。地图美术和路径门定义来自客户端 PVF，因此现有证据不支持“缺门资源”假设。原生服务端 `CBattle_Field::MakePacket(NOTI28)` 只发送迷宫索引、Boss/任务格、可骑乘物、层数、随机 buff、champion 和 mission tail，不会发送 pathgate object IDs；这些 ID 由客户端 DGN 自己读取。`MakePacket(NOTI29)` 也只发坐标、seed、地图和怪物/物品表。

静态机器码进一步表明，`0x9C4B0B` 计算控制器候选列表长度，为零会在 `0x9C4B0D` 直接跳过 CMD45；有候选对象时还必须在循环中找到与本地玩家 actor UID 相同的对象（`0x9C4B13–0x9C4B48`），否则同样退出。已准备 `_tmp/trace_gate_decision.py` 供下一次手动游戏会话只读采样：记录 helper 参数、候选向量长度、循环结果、共享对象状态与 CMD45 构包点。当前没有客户端进程，服务端 PID 35020 仍在运行；未改动服务端代码或运行产物。实机采样仍是判断 helper 返回的 `a5/a6` 是否为空以及本地 actor 是否入列的必要证据。

2026-11-07 IDA 进一步确认 `sub_5AC950` 注册为 NOTI3 reader，读取 `count + U16 UID + state` 并写入 `sub_14D9700(obj)+0x20`，正是门 helper 检查的状态字段。继续对照原生 `CParty::game_start` 后确认：CMD15 的 `goto_dungeon` 成功后立即广播 NOTI3，再发送基本角色信息、UDP_HOST 和 NOTI27 副本选择；CMD16 才发送 NOTI28/29。模拟端已将 NOTI3 放回 `EnterTutorialDungeon`，`StartTutorialDungeon` 只生成 NOTI28/29。Release 构建与完整自测通过，尚未部署或实机验收。

2026-11-07 晚间静态复核补正：通用 `CUser::SendCmdOkPacket` 虽然是单字节成功体，但选角完成由 `Inter_LoadEtc::SendResult` 发送完整 170 字节 `class=1,id=4` 体（时间、世界 UID、疲劳、任务和教程尾），随后发送 AvatarCoin 同步。客户端 `sub_55e2f0` 会消费完整字段并清除 pending；`DisPatcher_SelectCharac::send` 只覆盖错误结果，不能把“send 函数没有成功分支”误读为“客户端不需要成功包”。模拟端已按加载完成时序补回 170 字节体和 AvatarCoin，再发送 USERINFO、NOTI23/NOTI3，并继续记录 USERINFO mode/count/首 UID 及 USER_STATE UID/state，用于确认 `sub_B56180` 的对象查找键贯穿选角、NOTI3 和门触发。当前只完成源码、PVF 和本地自测，未重启 PID 34164，也未宣称实机修复。

## 2026-11-07 静态复查：门状态与教程暂停

- 更正偏移归属：CMD45 的早期门槛是 `sub_B56470` 返回对象的 `sub_14D9700(obj)+0x20`，也就是该对象 `+0x30`。NOTI3 reader `sub_5AC950` 把 UID 对应状态写入此字段；客户端在其为 0 时跳过 CMD45 构包。此前动态采样的 840 次读数均为 0。此前扫描的 `+0x532` 是 `sub_9C4680` 后段经 `sub_5AFC40`/`sub_6A00F0` 访问的另一候选对象字段；单字节直接写入只看到析构清零，`+0x530` 宽写候选尚未完成对象类型归属，不得把它强制设为非零。
- IDA 重新枚举了客户端 CMD191 发送路径：`sub_871230` 发送 pause=0/type=1，`sub_8705F0` 发送 pause=1/type=1；`sub_12427E0` 发送 pause=0/type=0 或 2，取决于对话对象 `+116` 标志；`sub_1233D10` 发送 pause=1/type=0 或 2。NOTI170 reader `sub_581A10` 读取 `u16 UID + u8 pauseState + u8 storyType`，并为 type 0、1、2 分别走客户端状态分支。服务端 `Dispatcher_DungeonEventStoryPause` 的原生处理规则与模拟端当前规则一致：type 1/2 无条件转发；type 0 只有活动 quest 的 `[dialog]` 匹配当前地下城/地图时才转发。
- 本地 PVF 已能读取 quest `[dialog]` 目录，但角色状态尚无活动 quest 槽。女剑相邻任务 4637 的 `raw_00=1, raw_08=130` 与教程地下城 10003 不匹配，不能拿它伪造 type 0 的教程资格。type 0 的完整数据链需等真正的活动 quest 来源确认后再实现。
- 女剑首轮对白的真实 PVF 来源已确认是 `etc/tutorialinfo.etc` 的 `[at swordman]` 段，而不是 quest `[dialog]`：七条记录依次为 `tutorial_atswordman_01`～`tutorial_atswordman_07`，触发字段为 `0,0,2,1042,1043,0,0`，字符串类型字段均为 4。已加入 `NativeTutorialInfo` 严格 reader 和启动/自测校验；客户端读取该表并自行驱动对白，服务端不把它冒充为活动 quest。
- 已保存服务端日志中出现过 type=1 的 pause=0 与 pause=1 两条请求，间隔约两秒；这是历史会话，尚不能与用户最新截图对应。静态证据说明 CMD191 请求、模拟端 type=1 转发与客户端 NOTI170 reader 均存在；仍需在最终集中验收时确认对话显示期间是否收到/消费对应 NOTI170，以及实际暂停持续时间。
- 用户指定的 rednf 源码可交叉核对 `CParty::game_start` 的 NOTI3 状态列表顺序；当前 rednf 树中未找到 `move_map` 或 `DungeonEventStoryPause` 的实现，相关完整行为仍以 85A 原生源码和当前客户端 IDA 为准。
- rednf 的 `CParty::dungeon_start.inc` 也复核了初次进图顺序：普通副本先构造并广播 0x1c（NOTI28），再构造并广播 0x1d（NOTI29）；`CParty.h` 只有 `move_map(MSG_MOVE_MAP&)` 声明，没有对应实现文件。换房仍以 85A 原生 `CParty::move_map`、客户端 CMD45 reader 和当前模拟端的 `START_MAP` 路径为依据。
- 本轮仅静态读取与文档更正；未构建、部署、启动或操作客户端。服务端 PID 34164 仍运行，不要重启或按进程名结束。
- 证据时间线更正：旧 `+0x30` 全零动态采样发生于 2026-11-07 00:04–00:07；CMD15 NOTI3 顺序修正版于 00:30 才部署。因此旧采样没有覆盖修正版的 `USER_AREA → NOTI3 → USERINFO → UDP_HOST → NOTI27` 会话，不应继续用于判断该修复是否有效。当前 PID 34164 于 03:07 启动；本轮未触碰它。最终集中验收需要重新记录 CMD4 世界 UID、CMD15 NOTI3 UID/state 和门对象 `+0x30`，再观察是否构造 CMD45。

- 2026-11-07 静态 PVF 补全：DGN 合约增加最低等级=1、基础等级=1、经验倍率=0.1、无疲劳标志、五个全零冠军参数的严格读取；服务端首次教程资格改用 PVF 最低等级。完整 Release 构建与 `--selftest runtime85/Data/Pvf/Script.pvf` 通过。结果仅留在开发构建目录，未部署给 PID 34164。
- 对“对白期间敌人与角色仍可操作”的判断仍未闭环：DGN 不包含该对白/暂停脚本，七条首轮对白由客户端 `etc/tutorialinfo.etc` 消费；CMD191/NOTI170 的静态字段与转发链存在，旧会话有 type=1 pause/resume，但没有与用户截图同步的请求和消费轨迹。对话暂停问题应在集中实机验收时同看 CMD191、NOTI170、怪物行为和门对象状态，不把它提前认定为换房唯一根因。
