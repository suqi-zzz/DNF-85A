# 2026-11-19 装备穿脱与技能槽静态复核

## 装备不能卸下

当前 EXE 的 CMD19 reader 是 `0x570B70`，注册于 `0x57EA40`。成功载荷读取 source-space:u8 / source-slot:u16 / source-add-info:i32 / target-space:u8 / target-slot:u16，空间 `0→3` 执行客户端正常换装 owner。卸下也可使用这个方向：source 是空背包槽，source-item 为0，destination 是当前装备。不能把“卸下”只实现为 `3→0`。

85A 参考 `cuser_move_item_runtime.cpp` 的 `exchange_interspace` / `change_equip` 和 `cinventory_move_item_runtime.cpp` 的 `ChangeEquip` / `move_item` 交叉证实：两个物品对称交换，incoming item ID 为0是合法分支；仅有非空 incoming 时检查等级/职业/技能等穿戴条件。旧 `NativeInventoryStore.MoveInventory` 在 source 为空时提前返回21，正好拒绝实际客户端卸装形态。现保留两侧真实ID校验，允许空 source，仍按目标物品类别检查空槽是否属于合法分页、容量和快捷槽；两边空、锁定页、错误ID和非法穿戴均不修改事务。

原生 `CUser::send_equip` (`cuser_runtime_state_accessors.cpp:452`, Linux EA `0x865DD14`) 在城镇生成 NOTI2 mode0 make_basic_info，并由 world 广播；副本 state5 不生成普通装备快照。调用发生在 CMD19 ACK 之前。不应在ACK之后全发 NOTI13 和 NOTI2 mode1：原ACK已应用交换，再发全Detail会重建人物及技能输入，教程临时预览也可能被真实存档覆盖。

## 拖技能播放升级音效

CMD28 reader `0x571A40` 注册后没有发现被后续 registry 覆盖。原生 `change_skill_dispatcher.cpp` 的 `DisPatcher_ChangeSkill::send` (`0x81C00AC`) 只发 `1, tree:u8, source:u8, destination:u8`；客户端 ACK 使用原生交换。原模拟端每次成功后额外发 NOTI19，而 `0x59E260` 会清空、重建双树技能对象，刷新技能窗口、输入与对应效果。应移除移动后的全量SKILLINFO；学习技能的ACK及真正登录/退出教程恢复技能信息保留各自原生owner。

`NativeTownSlotWireSelfTest` 覆盖全部12职业，用真实加密ServerHost反复空槽卸下/穿回、旧请求重放拒绝、锁页拒绝、SQLite重开，确认GUID/grade/耐久保留；还验证重复技能移动的ACK、SP/SFP/等级不变，以及无多余库存/技能/Detail刷新。Host与Program集成由主代理统一完成，验证结果以其执行记录为准。本子任务未构建、未部署、未启动客户端、未修改运行库。

## 扩展技能栏入口

PVF `ui/ui.kor.str` 中 `optionwindow_71` 原文为“:: 使用擴展技能欄”。当前 EXE 设置窗口控件310由 `0x1157FA0` / `0x1157770` 处理，保存账号ETC option index14；`0x6FFF20` 即时应用，`0x6FF550` case14 调用 `0x6CDAC0` 显示/隐藏六个扩展控件。NOTI173 reader `0x5914C0` → `0x6FFFE0` 恢复38项设置，其中包含index14。`0x6CDAF0` 检查快捷槽198..203，用于避免隐藏已放技能的扩展栏。`0x11575E0` 是这一限制的提示与控件恢复入口；造CMD445或购买第二技能树不能修复此显示链。

现有服务端已支持CMD197保存和NOTI173恢复，历史11月19日志NOTI173后紧随CMD197，表明该通知至少在该次登录执行过。静态还没有证明用户点扩展栏时本地哪一层不执行，也未找到可据以修改业务的确证差异。因此扩展按钮无反应仍列未闭合，不能因为保存与回放自测通过就标已修复。后续应沿实际被点击控件、option14前后值与 `0x6CDAC0` 调用确认，而不是要求重跑副本。
