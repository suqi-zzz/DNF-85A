# 2026-11-17 教程结束黑屏：首登教程与后续教学

## 两轮实机结果

第一轮 job0 角色完成首登教程后，CMD117 的32字节解密体被严格尾长检查拒收。flag31回城后，客户端请求CMD15、CMD16(dungeon3506)、CMD132；服务端拒绝已完成教程角色的CMD15，在CMD16失败时提前回城，完全未处理CMD132。

第二轮修正了选择/回城握手与CMD117尾长限制，但用户仍黑屏。20:20:17的真实请求首u16=1、boss UID=40790；模拟端错误地把1与怪物模板19比较，仍回NOTI115失败。20:20:46 CMD132已完整执行，故不能继续把黑屏归因于缺CMD132。两轮日志及客户端观测保存在 `_tmp/tutorial-completion-20261117/`。

进一步IDA发现：GlobalTutorial runtime在非副本状态只发一次CMD15/选图，并等待真实NOTI29推进phase；CMD16失败不会自动取消这个runtime。仅补发回城包无法完成已开始的教学状态。上一版仅实现拒绝后回城，未实现正常3506，是不完整的处理。

## 协议与业务修正

- CMD15：原生 `packet_dispatcher_world_business_043.cpp` 无教程完成门禁，成功进入state5/EPLP0选择阶段。现在首次教程按职业绑定场景，完成首登后可进入通用选择阶段。
- CMD16：原生选择失败只回错误；现在保留选择上下文，等待CMD132。配置存在的GlobalTutorial则加载该职业PVF指定的地下城和全部房间，走真实的28/29、37、39、45、117/115、31与42退出流程。
- CMD132：原生 `world_dispatcher_runtime.cpp:685` 仅state5/party/EPLP0返回，不发ACK。模拟端只在选择阶段接受，战斗中、城镇中和重放静默忽略。
- CMD117：原生reader `0x81CD642`只消费u16/u16/u32；process `0x81CD7A2`按实际boss UID从map_order移除，不比较首u16和模板。0xffff仅审计。现在保留真实死亡UID归属、消费一次和多Boss depleted，允许清房前确认，不将未知后缀解释为业务字段。未知writer/后缀仍未完全核清。
- GlobalTutorial CMD72：依原生 `packet_dispatcher_eplp_command.cpp` 的特殊分支，无普通翻牌结算门禁，合法返回请求立即ReturnToVillage；不生成虚假结算奖励。客户端正常教学结束使用CMD42。
- 首次教程场景缓存增加archive hash，避免同一会话在PVF更新后复用旧代场景。

## PVF与客户端owner

目录动态读取 `etc/globaltutorialinfo/characterlist.lst`、每文件职业段和`[dungeonindex]`，没有写死3506作为配置。当前原生PVF列job0–8，对应真实3×1地下城3506及25205/25206/25207；job9/10/11没有该教学配置，不能给它们补造。未来PVF列表/职业/地下城变化使用新archive代际。

`map_runtime.cpp:1509`固定八次ScanInt，`rdar_script.cpp:917`和`dnf_lex.cpp:1260`说明非数值token消费后返回0。25206只有四整数，后四token恰好是sound段；旧loader要求八整数错误。现在按该owner精确消费，不写死地图补丁。

客户端静态证据导出 `_tmp/tutorial-completion-20261117/global-client-owner.c`：

- `933BF0/15F7CE0/15F66E0`：加载目录和按职业读取配置，无配置不启动。
- `933AD0/9350A0/934F70`：创建并启动runtime。`934C00`只发一次入场请求；`NOTI29 -> 935820`按三房推进phase，客户端从PVF读取对白并本地暂停。
- `9356B0/935120`：职业预览选择后仅本地临时level85、转职、avatar/equipment/skill/items。服务端绝不能把临时等级、装备、技能写存档。
- `NOTI31 -> 933910`与`NOTI115 -> B0A980`共同提供第三房完成条件，终对白后十秒由客户端发CMD42；不走普通CMD46结算。
- `139B140 -> 933B80 -> 934500`：退出配置地下城时恢复旧装备、原技能、删除临时物品、还原HP/MP并释放runtime。真实等级等随后由服务端原角色NOTI2恢复。
- `NOTI115`的`940F50`只是提示，不应误命名为回城函数。`includesLocalPlayer=false`比较的是战斗actor，不能据此断言城镇actor丢失。

## 兼容层与验证

既有本地兼容层窄加CMD16/72，使真实失败/返回ACK能到原reader；不改解密/CRC、响应内容或服务端校验。新增外层gate、class1分派、CMD16 reader与GlobalTutorial/BOSS consumer观测。此前没有CMD16原gate返回值，因此不能声称已证明该ACK被吞。

回归覆盖全12职业的选择/取消/活跃副本拒132、首u16=1的32字节Boss请求、真实死亡UID/重放/多Boss depleted；GlobalTutorial覆盖PVF配置职业的全部三房、BOSS确认、通关、回城和真实角色数据保留；加密PVF变更覆盖列表/职业/地下城更新与旧代隔离。最终构建/测试/部署证据见 `docs/progress.md` 当日后续记录。

离线回归不代替客户端实机验收；两次旧版“回城流程修正”均不能作为黑屏已解决的证据。

## 后续复测：流心覆盖、开场显示与手动回城（21:20部署）

用户在第二段教学选剑魂、使用流心后，临时装备、时装、人物属性被还原。20:51:41及后续CMD48日志明确显示：耐久ACK后立即发送真实初始角色的完整USERINFO mode1。原生 `cuser_userinfo_dispatcher_runtime.cpp:181` 的UseEquip::send只回复ACK；当前EXE注册48到557CE0，成功回调自己更新当前actor的装备耐久。已删CMD48额外Detail，保留真实耐久事务和错误校验。对GlobalTutorial中的CMD28/19/18也不再额外全刷技能/库存/Detail，使用原生差量ACK；其他已验证城镇行为保留。CMD29补副本/选图阶段的原生silent state gate，避免临时预览变成真实SP/技能购买；ACK兼容分派窄补28/29。

新增 `NativeEquipmentUseWireSelfTest` 覆盖12职业首次教程及当前PVF九职业后续教学，重复扣耐久直至0与耗尽重放，核对ACK、真实SQLite耐久和无全量覆盖；`NativeGlobalOverlayMutationSelfTest` 验证后续教学技能移动、真装备穿脱、错临时ID拒绝、物品消耗和非城镇学习拒绝，保留真实物品归属。完整回归245行PASS/退出0，Release 0 warning/error。期间正式库逻辑摘要保持 `bd873122e0c58200f5e51de2fa3eb49abce4545b97fe9a52c034b191f9d76919`，未清档。

开场静态核对：job0–8由137EC40进入UI197漫画，job9/10由UI370播NewCharacter_Cinematic.avi，job11使用专属intro/outtro；漫画NPK九职业帧和三部AVI实际存在。137AD50会调用13767B0清本地教程数组/stage，不能归因于旧角色flag77缓存。此次新job0实包flag1/2/3正常，仍缺UI成功显示/被关闭的现场证据，**尚未修复或证明原生行为正常**。新增普通UI入口的显示/资源帧数/关闭caller纯观测，避免改业务标志或重播资源掩盖触发缺陷。

手动回城：7113A0为教学弹UI414；1172670确认按钮真分支构CMD42并提交。用户确认后仍留在副本，服务端未收到42。手动与自动退出用同writer13C78B0/保护提交2CA02B7，528580仅统计123，无专门42拒绝。当前仍缺保护提交到socket队列的可靠桥接，**未修复手动退出**，不得伪造/重放请求。

21:09的一次临时探针捕获确认和构包后客户端退出，Windows Application Error1000记录PID10624、0xc0000005、未知模块偏移0xc8807401。该探针截在保护CALL/入口，可能因重定位改变返回地址而干扰VM；已向用户说明并退役 `_tmp/tutorial-completion-20261117/return-observe.py`（入口强制抛错，禁止误复用）。这次崩溃不能当作原有游戏崩溃证据。新兼容层只在既有普通writer入口观察42、socket出口观察真实42头，未挂保护入口/调用点。另CMD40死亡后NOTI32与失败timer的owner尚未完整实现，它是独立缺口，不能在无证据时归因为手动退出根因。

确认游戏已退出、旧服务PID11516无连接后，备份到同一证据树 `before-overlay-deploy/`，部署已验证DLL；SHA256 `5E9E62B0D9F63E22627BF6D0523F90F2CBAAB5BCF532F386B8583B7B645DED1F`。新服务PID23176、客户端PID17216、兼容层PID23044就绪，7001/30011正常。新脚本通过Python编译和提取JS的node --check；开场/回城两项等待普通入口观测，不能宣称已解决。

## BOSS后自动回城与技能指令锁定（22:21离线完成，待服务端部署）

新一轮char5的GlobalTutorial完整清掉17怪；21:46:57 BOSS UID40650成功收到NOTI31、CMD117/NOTI115 success/depleted。客户端普通writer记录自动调用934B84和手动确认117269A，二者connected=1，服务端却没有42。已定位普通出站wrapper13DF0B0：它会按外部插件要求将原业务封装为CMD743；原生Antibot_DP应解出完整C2S header再重派，本地旧实现错误地把743直接忽略。当前源码把此缺失边界改为显式日志；仍未实现外部checker解包，不能声称所有DPROTO业务都已接通。

详见 `docs/transport42-2026-11-17.md`。为本地会话增加仅CMD42的普通“不包装”兼容：严格task owner/loopback/class1/id42/length13/空输出指针，走原加密/CRC/序号/socket，不构造或重放请求。已在当前client17216加载helper25792，READY；原兼容进程23044和server23176保持，未重启游戏。周期742/744持续正常。尚未得到用户再次确认后的真实42收到/回城实证，不能提前报告已验收。保护提交内部CALL/entry不再挂探针。

“流心：升”为job0技能109 FlowMindThree.skl；PVF command为(SKILL)，command-customizing=0，不能将不可自定义直接等同“可以/不可以锁”。只读现场取其当前skill对象33939000，指令vector非空(count1)，原生B3A2F0 getter返回locked=1，而两技能树角色选项锁名单都为空。这一分歧有实证，之前猜vector为空已排除。锁MaskID真实header在skill+1640、encoded在1648；先前纯读用错偏移越界已纠正，不是线程/guard故障，也没有调用setter。

确定协议缺口：CMD445 SAVE_CHARACTER_OPTION从未实现，选角缺NOTI390。原生512字节CharacterOption默认全FF，后半含两树各64个short锁ID；445读取u32 size<=512与blob，无ACK；390是u32 512+完整blob。客户端6F81C0按两树ID0..254调用同缓存getter并同步B3B280锁状态（非仅learned），空名单解锁所有可锁对象。Global935120(3)复用同一对象，只改技能等级/快捷槽，不clone或覆写锁。现在新增独立character_options表（按有效角色归属校验），保存opaque选项，选角世界进入后发送390；兼容层窄允许原390 reader，不伪造445ACK。真实临时等级/装备/技能不写入选项或角色技能表。当前flag1起源尚无直接写入trace，不能说constructor默认锁1（原constructor默认0）。

全职业unit与真实加密TCP回归：12职业、双角色隔离、Global/首次教学内445保存、重放/异常长度/截断、无ACK/全量回刷、7/4重选390恢复与重开存储持久化；完整LoadedCharacter对比未变。Release0警告0错误，完整selftest247行PASS/退出0，临时库已清理；正式角色库验证前后逻辑SHA256均7079c0ea5cd3b816760726a6977098e0f336a838ce4dce84df0d01c2f07e092a。

新构建DLL SHA256=6F6166F64830404E7F4867AE3DE4A4D2E5AE8091DE5B48AB3571FD938051C901；运行DLL仍5E9E62B0D9F63E22627BF6D0523F90F2CBAAB5BCF532F386B8583B7B645DED1F。当前client17216仍连接，按AGENTS人工测试边界不重启服务，已请求用户结束后退出再备份部署。原角色/存档不清空。技能选项修正尚未部署至当前服务，也尚未完成本次锁UI/指令行为实机验收。

## 22:48 回城实机通过与22:51部署

用户确认成功返回城镇；同一次日志的normal carrier id42/sequence480，与服务端22:48:37接收42 seq480及giveup42回城吻合。此证据验证手动回城与真实服务器owner，不能外推自动timer已验收。用户已完全退出并要求不再启动客户端，现将通过247PASS的技能选项初始化/保存/恢复修正版部署到运行目录（DLL6F6166F64830404E7F4867AE3DE4A4D2E5AE8091DE5B48AB3571FD938051C901），服务PID23444，client/compat状态清零，存档保留。备份位置before-option42-deploy。后续优先修初始赛丽亚对话任务的出站carrier，客户端保持关闭。
