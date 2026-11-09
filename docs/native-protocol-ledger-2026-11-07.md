# 85A 静态协议闭环

19:02 增补见 [实际 reader、CMD481 与加密回环](static-tutorial-requests-2026-11-07.md)。当前客户端 CMD481 条件是 `0xEE5F=61023`，不能沿用此前 61024 的推断；实际命令处理已统一忽略有界加密尾部，完整加密回环和八房状态机回归通过，客户端实机结果仍待统一验收。

本轮以 `reference/85A-native-source/DOF-TAIWAN-SERVER-main/` 的 rednf/85A 源码和既有 IDA 数据库为依据，先固定客户端进入教程前后的协议契约，再安排实机验收。

## 选角与世界 UID

- 通用 `CUser::SendCmdOkPacket` 确实写入单字节 `1`，但 CMD4 成功路径由 `Inter_LoadEtc::SendResult` 覆盖：在角色、背包和 ETC 异步加载完成后发送 170 字节成功体（状态、时间、世界 UID、疲劳、会员、任务槽、村庄和教程尾），随后发送 AvatarCoin 同步命令。客户端 IDA `sub_55E2F0` 会连续读取该完整体；只发送 `[1]` 会让全局 reader 偏移到下一包。
- 模拟端现在在加载完成边界构造 170 字节 CMD4 体，并按原生顺序发送 class=1/cmd=658 的五字节 AvatarCoin 零值同步，再发送 USERINFO/NOTI3 世界入口通知。错误响应仍为 `[0,error]`。
- 客户端 USERINFO/NOTI3 使用独立的 16 位世界 UID。账号数字 UID 只用于登录身份，不能替代世界 UID。

## CMD15 / CMD16

`CParty::game_start` 的原生顺序是：

1. `NOTI3`: `count:u8`, `uid:u16`, `state:u8=1`；
2. `NOTI2` 基本角色信息；
3. UDP_HOST；
4. `NOTI27` 副本选择信息。

CMD16 先由 `CParty::dungeon_start` 写入 dungeon id 和 difficulty，再调用 `CBattle_Field::MakePacket(28)` 写 maze、boss、quest-stage、ridable、tower、随机 buff 和任务尾；随后发送疲劳加速状态 `NOTI487` 和 `CBattle_Field::MakePacket(29)`。

## USER_AREA / CMD45

`GameWorld::goto_dungeon` 给被移动角色发送 `NOTI23`，字段为 `uid:u16, village:u8, area:u8=255, posX:u16, posY:u16, direction:u8, visible:u8`，然后把角色状态置为 5。模拟端的 `TutorialEntryVanished` 与这一布局一致。

原生 `CParty::move_map` 成功后只发送新的 `START_MAP`，不会重复发送初次进图的 `NOTI487`。客户端门 helper `sub_9C4680` 在构造 CMD45 前检查 `sub_B56470(worldUid)` 对象的 `+0x30`；IDA 的 `sub_5AC950` 证明该字段由 NOTI3 的 state 写入。

## 本轮验证

`dotnet build src/Native85Server/Native85Server.csproj -c Release`：0 警告、0 错误。新增自测覆盖 CMD4 170 字节字段偏移和 AvatarCoin 同步体；完整 selftest 通过。

## 2026-11-07 静态补正

- CMD4 `Inter_LoadEtc::SendResult` 的第一个时间字段现在绑定独立账号表的 `created_utc`；旧 native85-local-v1 数据库启动时按最早角色创建时间回填，避免每次选角生成新的注册时间。
- CMD4 可变教程尾遍历全局标志 ID 0..127。原生 `getCurCharacEscaladeTutorialFlag(index)` 在 ID 0..31 读取普通 `tutorial_flag`，ID 32..127 才读取独立位图；线上发送全局 ID。先前按函数名把它当作仅含相对位图索引的列表，导致全局 flag 36 被写成 4；客户端 `sub_137AD50` 因最大进度 4 自动请求 CMD143(77)，实际造成了跳过教程。源码已按 getter 实现纠正，并加入 `[0,38]`、实际续接 `[1,2,3,30,31,36]` 与 ID 127 上限的回归断言。
- `MSG_MOVE_MAP` 的 `trap_bits` 位于消息体偏移 0x18，为线上 u16；原生 reader 把 `get_short()` 的成功标志写入结构偏移 0x1a，线上没有额外 `trap_bits_read` 字节。解析器已按 85A `world_messages.h`/`DisPatcher_MoveMap::read` 对齐，并以非零哨兵检查后续数组及末尾 dword 的偏移。

`dotnet run --project src/Native85Server/Native85Server.csproj -c Release -- --selftest runtime85/Data/Pvf/Script.pvf`：NATIVE85_FOUNDATION 通过；新增断言覆盖 NOTI23 area=255 与上述 CMD15 顺序。未部署、未重启正在人工控制的客户端或服务端。

## 2026-11-08 结算与翻牌增补

NOTI35 reader 0x58F0F0、CMD70 reader 0x55C480、CMD71 reader 0x557000已与原生owner核对，完整编码在DungeonRewardPackets；NOTI35不额外添加成功字节，普通/特殊奖励分组分别保留8槽。0x1377240是客户端模式检查，已核对汇编，不是消费packet字段。

NativeDungeonCardRound已覆盖普通四席接收屏障、费用/卡片归属、付费容量条件及4秒只补普通牌的超时计划；当前仍须实际数据库事务提交扣费与状态后才能发布ACK。它尚未接入ServerHost，因此CMD69/70/71/72不能标记为生产业务完成。证据和后续持久化边界详见systematic-repair-2026-11-07.md末段与_tmp/native-card-round-validation.json。

后续已新增NativeDungeonClearStore真实事务与显式卡状态DTO：准备时入经验，选择时原子扣费/记归属，阶段5时原子发成品/金币和receipt；真实SQLite故障、重开、并发及两成员整笔回滚通过。证据_tmp/native-clear-transactions-party-validation.json。生产dispatch仍关闭；任务通关奖励、通知发布、旧PVF跨进程恢复与普通入口/真实数据owner继续待接，不能据数据库回归提前发布成功包。

任务通关物品已随后接入准备事务，完整NOTI35使用实际成功任务receipt的原始增加量，准备重放不再发布该增量段。DungeonRewardNotifications按已提交的费用/逐对快照发布NOTI14，限额截断时先发NOTI51；领奖重放不重复发布。当前EXE reader分别为0x5A00F0、0x5946C0，普通主背包记录32字节，金币提示9字节。相应实际SQL/加密回环/PVF更新验证见_tmp/native-quest-reward-notifications-validation.json。尚未据此开放普通生产dispatch或宣称完成断线恢复。

持久恢复已进一步覆盖原生30/30/4秒阶段期限与按内容hash保存的旧PVF，记录格式native85-dungeon-clear-v4；--recover-dungeon-clears在备份后恢复实际到期记录，不自动买付费牌、不重跑经验/任务准备。真实独立进程验证见_tmp/native-durable-pvf-recovery-validation.json。此入口未接入生产启动/网络恢复，不能据数据库恢复标记CMD69/70/71/72生产闭环完成。

网络恢复随后已接入ServerHost：选角前处理到期记录，连接空闲时按期限处理，多成员到账投递到各自账号/已选角色队列；NativeGameInbox保留同一半包读任务，所有GameWire处理仍在单会话循环。恢复协调按当前实际槽值发NOTI14，不重播NOTI35增加量。真实加密TCP多人/半包/重连回归见_tmp/native-network-recovery-validation.json。普通新副本的真实准备/选牌/回城链仍未完成，不能据已有记录恢复开放相应成功dispatch。
