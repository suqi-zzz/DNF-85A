# 2026-11-17 初始赛丽亚任务的发送通道

当前角色5为男鬼剑、等级2，已接初始任务1016，trigger=1、完成位=0。其PVF条件为`[meet npc]` NPC2，领取及完成NPC同为赛丽亚。女鬼剑使用4634，其余职业使用当前PVF派生的1016；不能将任务编号写死为女鬼剑或靠近NPC就完成。

原生赛丽亚点击资源同时包含1016/4634，当前城镇地图中NPC2也真实存在。现有存储owner已遵守：接取后trigger1；NPC事件CMD33 flags0将其减到0；独立CMD34才事务发放真实奖励、清活动槽并设置完成位。重复领取拒绝，重新选角不复活已完成任务。

真实点击后的旧服务日志只有CMD743，没有CMD33/34。此前教程退出也出现相同现象：CMD42已构造，服务端无42；修正本地普通carrier后，同一sequence480于22:48:37被服务端接收，用户确认回城成功。这证明普通carrier修正的实际发送路径，不等于已经验收了NPC点击任务。

当前EXE的`B1E0E0`要求事件记录type21及NPC对象指针匹配，进入`B1D410`的普通meet-NPC分支，构包为outer33和body `echo33:u16, quest:u16, flags:u8=0`。`B200A0`构造领奖outer34和body `echo34:u16, quest:u16, selectedReward:i16, multiplier:i16`。它们交给同一原保护提交及普通出站wrapper `13DF0B0`。该wrapper按外部插件决定是否包装成743；原生服务端会用checker解开完整内层请求再分派，本地当前尚未实现此外部checker。详见 [CMD42通道依据](transport42-2026-11-17.md)。

本轮将本地兼容限定为已核验的三个请求格式：CMD42长度13；CMD33长度18、echo33、flags0；CMD34长度21、echo34。只有通过既有进程PID/启动时间/EXE SHA/回环命令行守卫，并且wrapper owner与当前网络管理器一致、class1、输出指针为空时，才采用原生“无需插件包装”结果。原包、序号、普通加密、CRC、socket和服务端业务校验全部沿用；不直接发送、重放、补包或设置任务完成位。其它opcode、触发语法和不完整请求仍调用原wrapper。任务ID从原生请求和PVF处理，不在carrier判断里绑定某职业。

## 本地任务状态的响应处理

进一步核对当前EXE发现：`57EA40`先为CMD33注册完整consumer `566580`，随后`93EBC0`将同一完整整数键覆盖为`nullsub_6 @ FF9EF0`。`93EC80`确实是map赋值覆盖，`69D940`比较的是DWORD键，不能用截断char伪码推断。此前“ACK33为空处理所以只修发送即可”的判断不完整。

`B1D410`只构包，没有提前修改本地trigger；原consumer `566580`在成功时读取quest:u16与trigger:i32，经`B28940`更新本地任务，trigger0时设置完成标志并刷新任务窗口。当前本地兼容仅在已验证的class1/CMD33接收帧中、实际完整键33且descriptor仍指向该RET空函数时，返回复制的8字节descriptor（原consumer与原callback参数）。没有改全局注册表、直接调用reader或自行写任务进度；失败响应仍走原consumer的错误分支，已有非空reader保持原样。新增consumer返回观测供后续实机区分“已收到”与“已应用”。

验证分为两层：`tools/tests/native_client_quest_carrier_test.cjs`执行生产兼容脚本中的实际NativeCallback，覆盖1016/4634触发与领奖字段、CMD42一致性、包字节/序号/输出不变、其他opcode及异常/外来owner原样转交、非回环及架构拒绝；`NativeOpeningQuestWireSelfTest`通过真实加密TCP和独立数据库，按PVF为全部12职业完成合法教程升2级、接取、NPC触发、领奖、重复请求拒绝、数据库重开和重选持久化。未修改正式角色任务。

既有`tools/test_native_client_compat.py`同时更新，保留原通知准入、嵌套帧、状态观测和暂停/门测试，并新增CMD33恢复的接收帧范围、完整键289拒绝、非stub保持、参数复制、descriptor复用和全局表不写回归。

最终构建、整套回归、备份和仅服务端部署结果追加在 `docs/progress.md`。按用户要求，客户端保持关闭；实际点击NPC后的F2任务显示及领奖仍待后续实机确认，不能把隔离TCP模拟的请求视为真实客户端已发出。


## 最终验证与部署

Release构建0警告0错误；完整selftest退出0（248行PASS）。更新后的兼容回调测试与精确carrier测试分别通过，未启动客户端。正式角色库验证前后及部署后逻辑SHA256均为`a748e8c1fd04e4ed8a137890f9c72ada1502607e00c7d754c294eb8c01d971f4`，角色5的1016保持真实已接/trigger1/完成位0。

23:06完成备份后仅启动服务端PID23660，7001/30011监听正常。运行/Release DLL SHA256均为`9DF3A8F94A5B71F9979D32EEA898468C611D24EB0802B5C2C2538363E1EEF340`。备份保存在同一证据树`_tmp/tutorial-completion-20261117/before-seria-deploy/`，包含旧DLL、启动会话/日志、兼容脚本前后版本和SQLite一致性快照。

实际NPC点击能否经普通carrier触发CMD33、由原reader更新F2并允许正常领奖，仍待之后客户端验收。当前已完成可静态核实的发送与响应缺口，不通过修改存档替代测试。
