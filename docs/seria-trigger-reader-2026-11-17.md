# 2026-11-17 赛丽亚对话任务：出站承载与原始响应 reader

本轮不启动客户端，不操作正式角色。依据是当前85A EXE、原生服务端已有任务owner，以及22:48 CMD42本地普通发包路径成功回城的实证。以下客户端兼容修改尚未作为CMD33/34实机验收结果。

## NPC触发和任务领奖是两个动作

`B31AF0`事件20进入`B1E0E0`，只匹配任务记录type21及当前NPC对象指针；`B1D410`普通任务分支构造CMD33，body为echo33:u16、quest:u16、flags:u8=0。原始总长是13字节header加5字节body，共18字节。该函数没有预减本地trigger，也不自动构造CMD34。

独立任务领奖UI调用`B200A0`，构造CMD34，body为echo34:u16、quest:u16、selectedReward:i16、multiplier:i16，原始总长21字节。两者都经过同一个保护submit，再到普通`13DF0B0`插件包装owner。

本地兼容仅将上述准确33/34形状及既有42交还原普通Cipher/CRC/序号/socket路径。它不改quest ID、奖励选择、倍率或payload，不代替NPC点击，不自动领奖；未审核的opcode、flags、长度以及非本地owner仍调用原wrapper。TerSafe是否对某次33/34选择包装由运行时插件决定，不能用静态包装函数的存在当作该次行为的动态证明。

## 旧结论“CMD33最终handler为空”遗漏了另一个可修复缺口

该结论就当前最终表而言属实，但不能据此认为客户端没有可用的原始触发reader：

1. `93EBC0`先调用`57EA40`，其中CMD33绑定`566580`。
2. `93EBC0`稍后再次注册CMD33，绑定`FF9EF0/nullsub_6`。原始字节是单独RET，确实不处理ACK。
3. `93EC80`调用map[key]后执行`mov [eax],esi`，后注册覆盖前注册，不能解释成map insert保留首项。
4. `93ECF0 -> 69D940`实际按完整DWORD键查表；伪代码的char参数不能作为编号截断证据。

`566580`是当前EXE内现成的CMD33消费者：成功状态下读取quest:u16和trigger:i32，调用`B28940`更新本地同任务的trigger。trigger=0时，它设置记录完成位、刷新任务界面与完成提示。失败状态不会应用trigger。`B28940`并不清活动任务或发放奖励，后续CMD34仍归正常领奖流程。

因此只让出站CMD33到服务端，可能只得到服务器trigger=0而客户端仍显示未完成；无需更改已对齐的服务端ACK或伪造NOTI21，可以恢复当前EXE原有的reader。

## 有限恢复范围

兼容层在既有进程身份、hash、ia32/base和loopback校验后，仅对当前接收帧class1/id33、lookup完整键33生效。若返回的原descriptor不是nullsub_6，保持原值。若确为该空stub，则返回自有8字节descriptor：函数指针`566580`加原始opaque callback参数。共享注册表和原descriptor均不写入；不直接调用reader，不构造任务成功状态。原接收器继续消费真实服务器ACK。

离线执行的是生产脚本实际callback：`tools/tests/native_client_quest_carrier_test.cjs`验证准确33/34/42承载范围、非loopback/外部owner/错误echo/长度/flags拒绝、原包字节与序号不变、其余请求完整转发一次；`tools/test_native_client_compat.py`保留原嵌套帧/状态/暂停/门/标识验证，并新增CMD33 descriptor参数保留、全局表不变、非stub/null/其他class/完整键289及帧退出后的不干预。

IDA导出留在`_tmp/tutorial-completion-20261117/seria-trigger-reader-owner.c`，不提交客户端或IDB。客户端触发条件、真实CMD33/34送达和F2展示仍应在后续集中验收中确认；本轮先完成静态可确定的两处兼容修正。
