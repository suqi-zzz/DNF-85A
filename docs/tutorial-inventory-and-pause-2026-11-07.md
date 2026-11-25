# 教程药品、初始装备与暂停链（2026-11-07）

## 已部署的物品修复

20:00–20:02 实机会话中，账号 1 的角色 4（TEST）已走过八房；第三房 61024 于 20:01:02 收到 `CMD143(flag=38,reward=1)`。旧实现仅保存标志，因此漏发药品。用户另外确认初始武器在背包且无法穿戴，以及所有对白期间仍可移动攻击。

独立主线读取原生 `etc/serverparameter.etc` 的 `[escalade tutorial reward]`，按 85A `ScanInt` 接受十进制、十六进制及浮点整数，并累积重复奖励区段；同时读取 `stackable/stackable.lst` 链。当前 flag38 配置为 `8474 ×1`，资源 `stackable/tutorial/tutorial_8474.stk`，堆叠上限 1000。奖励按原生优先级进入快捷栏 3..8，再进入消耗页 65..120；使用真实数量写库存。旗标、物品与独立奖励收据在同一 SQLite 事务提交，满包失败时一起回滚。普通重放与显式漏奖恢复都不能重复发药，已消耗后仍由收据防止再次补发。

初始武器改为直接创建在装备槽 11。旧 native85 数据第一次加载时仅移动实际拥有的初始武器，保留数据库行 ID、数量和世界状态耐久；记录一次迁移版本，玩家以后主动卸下不会在重登时被强制装备。新增 CMD19 原生 24 字节 reader 和真实换装事务，支持当前职业初始装备的合法槽位、背包移动和已有同种药堆叠；未知装备适用条件仍拒绝，不把它作为完整装备系统。成功先发原生 ACK，再同步库存和 USERINFO，避免 ACK 对已经更新过的槽位再次互换。最小 USERINFO 与角色列表增加原生 compact22 字节装备记录，minimum 与 roster 尾部保持各自原生布局。

新增 CMD18 原生变长 reader 和 ACK，只允许实际拥有的教程药品按消耗类型 0 扣减；数量、槽位和物品 ID 校验失败时不修改库存。不开放装备丢弃。HP 恢复效果由客户端原生 PVF 消费；本轮验证了服务器扣物品链，尚未观察实机回血。

原生依据：`cuser_tutorial_reward_runtime.cpp` 的 `CUser::RewardTutorial`、`inventory_event_items.cpp`、`cinventory_front_runtime.cpp`、`inventory_equip_list.cpp`、`packet_dispatcher_move_item.cpp`、`packet_dispatcher_delete_item.cpp`。客户端 CMD19 reader 为 `0x570B70`，CMD18 reader 为 `0x575070`。本地兼容层允许 CMD18/19/143 进入原始回调，不制造成功标志。

## 验证与实际数据变更

Release 构建 0 警告/0 错误，完整原生 PVF 自测通过。新增独立数据库库存测试覆盖新建直接装备、两种旧数据迁移、卸装重登、重新穿戴、错误源 ID/目标槽拒绝、奖励字段、防重复、历史恢复、消耗后不能重领，以及满包事务回滚。真实加密 TCP 回环经过生产 ServeGame，覆盖 CMD19 卸装/穿戴、第三房 CMD143 发药与重放、CMD18 消耗及重载后的数量。兼容层真实回调离线回归也通过。

先在数据库副本完整演练恢复并逐表审计，再操作运行数据库。20:54 部署备份：`_tmp/pre-tutorial-inventory-20261107-205444`。角色 4 的已有武器移到装备槽 11，并补发药品 8474 一瓶到快捷槽 3；创建一条 flag38 发奖收据。其他角色、账号字段和全部教程进度均逐字段核对未变，武器未复制。本轮不是“所有运行数据未改变”，以上是有备份、已审计的明确业务修复。

运行 DLL SHA-256：`C1F21C1675976DFFD8DFBB034C6A02D3BE7EEA09EEEF6C425E32A026DAD1605B`，与构建输出一致。服务端 PID 15480，启动 UTC ticks 639296528858080882，日志达到 READY。部署时客户端已退出，无人工连接；未操作桌面。`_tmp/native-session.json` 的旧 client/compat PID 为历史记录，不能据此判断仍在运行。

药品显示、实际回血、武器模型及真实穿戴仍需客户端验收，离线通过不能代替这些观察。

## 暂停链：新证据与未解决项

用户确认所有对白期间均可移动攻击。该问题尚未修复，不把通知成功发出当作暂停生效。

开场场景对白通过 `0x871230/0x8705F0` 发送 CMD191；NOTI170 注册确认为 `0x58F8B0 → 0x581A10`。它读取 `UID:u16,state:u8,type:u8`，state0 调用暂停、非0恢复；type1 在 UID 集合清空后恢复。汇编使用完整 movzx u16 UID，不采用反编译错误的 char 截断。

后续 Escalade 教程对白另有本地路径：`0x137BA80` 检查 UI185；有对白或仍有待显示对白时调用 ScenePause(1)，结束后调用 ScenePause(0)。第三段对白同一 owner 发送 CMD143 flag38。它不发送 CMD191，所以后续房间没有 CMD191 并不能说明客户端漏发服务器暂停请求。

ScenePause `0x26531F3` 是受保护的 thiscall，参数只有 ECX=self 和栈上一个 int。经 IDA 导出字节到隔离 Unicorn 仿真，pause1/0 均完整回到哨兵返回地址，并按对应状态进入原生 `0xB121B0` 和全局计时器 owner `0x6CC8B0`。它从 scene+0x4c 读取对象集合，从 scene+0x88 读取活动对象集合；原生对象循环调用 `0x1330E30`，修改对象+0x384 的 bit4。全局计时器使用 manager+2752 的原生加密 timer，不应直接写未知内存。仿真用空对象集合，并在计时器依赖入口做了隔离 stub；它确认调用约定和调用链，不证明实机的对象集合或加密计时器正确。

在分析数据库纠正 ScenePause 的调用约定后，原先多处因错误八参数 cdecl 而失败的教程 owner 反编译已能读取。分析产物：`_tmp/pause-owner-*.c`、`_tmp/pause-vm-results.json`、`_tmp/probe_pause_vm.py`。

兼容层新加只读观察：NOTI170 reader 实际消费字段、每次原生 ScenePause 的 caller/scene/集合指针、原生循环对象数、暂停 bit 与请求不符数、全局 timer 调用，以及 reader 内实际进入 Pause 的次数。相同调用结果去重，观察回调不写客户端状态。离线回归验证回调不改内存。下一轮真实对白日志可区分 reader 未进入、集合为空、对象未冻结和后续恢复覆盖；在获得这条运行证据前，不强写冻结位或虚构服务器暂停时序。
