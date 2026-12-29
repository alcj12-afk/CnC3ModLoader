# C&C3 纯热键生成基地车 —— 交接说明与待验证规格

> 工作目录：`G:\workbuddy\CnC3ModLoader`（所有脚本与产物都在这里，不要改到别处）
> 目标：在 C&C3 1.9（含 KWReloaded 1.91 / Tacitus 0.58 两个 MOD）中，**按一个热键即在鼠标指定位置生成任意阵营基地车**，不新增/占用支援技能槽、跨 MOD 通用、不崩溃。
> 用户明确要求：**不要再走「新增支援技能加车」或「热键点击现有空投按钮」的替代路线**；要的是真正独立的对象创建热键。

---

## 1. 环境、版本与已确认事实

| 项目 | 值 |
|---|---|
| 游戏安装目录 | `J:\RedAlert\Command & Conquer 3` |
| 主程序（实际加载） | `J:\RedAlert\Command & Conquer 3\RetailExe\1.9\cnc3game.dat` |
| 1.9 SHA256 | `F20AB1ED7B3ED29134CAE1588348AA36E3C0C9D79665D21E4DE83B457FF20AF5` |
| PE 布局 | imagebase `0x400000`，`.text` RVA `0x1000` / raw `0x1000`，故 **文件偏移 = VA − 0x400000** |
| 分辨率 | `2560 x 1440`（`Options.ini` 已恢复） |
| 加载器成品 | `G:\workbuddy\CnC3ModLoader\publish\CnC3ModLoader.exe`，日志 `%AppData%\CnC3ModLoader\loader.log` |
| SDK 工作区 | `G:\workbuddy\CnC3ModSDK`（`BinaryAssetBuilder.exe`、`MakeBig.exe`） |
| 基线 skudef | `KWReloaded_1.91.skudef` = `CHS.big` + 原版两个 BIG；`SPELLPATCH.big` **不引用** |

### 已完成（不要重做、不要回退）
- 加载器：`-modconfig` 直启、junction 开关、默认无边框并记忆设置、后台运行、不置顶、鼠标边缘卷屏。
- 4GB LAA：`cnc3game.dat` `0x0103 -> 0x0123`。
- 汉化：`CHS.big` + `translate\zh.json`，统一译名（MARV 保留英文，Redeemer = 救世圣灵）。
- **最终生效的 4 字节 OCL 补丁**：`J:\RedAlert\Command & Conquer 3\Core\1.7\patch7.big` 内 `data\static_common_7.bin` 文件偏移 `508272`，`CD 0D 97 DA`（`GDIDropPod`）改为 `F2 36 43 08`（`NODMCV`）。备份：`G:\workbuddy\CnC3ModLoader\ocl_patch\backup_patch7_4bytes.bin`。已实测空投砸出 NOD 基地车；`Core\1.0\StaticStream.big` 与 `KWReloaded_1.91_Streams.big` 上的旧补丁已还原。
  - 这 4 字节在 Core 层，两个 MOD 共用，所以**「生成什么车」本身不需要按 MOD 配置**。
  - 三阵营基地车对象哈希：`GDIMCV 96 52 93 52`、`NODMCV F2 36 43 08`、`ScrinMCV 23 C7 4A 3F`。

---

## 2. 核心待解问题（最需要 GPT 测出来的内容）

### 必测项 1（最高优先级）：抓「空投落地」瞬间的真实对象创建实参
用**只读钩子**抓空投舱落地砸出基地车那一刻的完整调用参数，.dump 每个指针参数指向的前 128 字节：

1. `0x6464C4 ObjectCreationList::Execute`（`stdcall ret 0x10`，函数体 `0x6464C6`）
   - 入口 `ecx` = `ObjectCreationList` 实例指针
   - 4 个栈参数 `arg0..arg3`
2. 其内部 `0x6464F9–0x64650D` 对每个 nugget 调用 `[vft + 0xC]`：
   - `ecx` = nugget 指针（其中命中 `0x63BA8B GenericObjectCreationNugget::Execute`，`ret 0x18` = **6 个栈参数**）
   - 6 个参数的原始值；对每个可读指针 dump 128 字节
3. 明确标注：
   - 哪个字段是 `Coord3D`（x/y/z 三个 float）落点坐标
   - 哪个字段是 40 字节生成模板结构
   - 哪个字段是触发 Object / 输出 vector 上下文
   - 哪些是必须在同一次调用中保持原样的合法指针

> 为什么需要它：之前直接用 `0x6464C6` / `0x63BA8B` 凭猜测传参，多次导致 `0xC0000005` 崩溃；有了本局游戏真实抓下来的完整合法参数后，热键只需复用这套参数、**只替换落点坐标**，不再猜任何字段。

### 必测项 2：确认可直接调用的创建入口与取参方式
- `ThingFactory` 虚表 `0xA9FC60` 槽 11 = `0x6759F2`（`ret 4`）→ 内部 `0x67540C(ecx = 栈上局部结构, arg0 = [ebp+8])`。请判定 `[ebp+8]` 究竟是模板指针 / Coord3D / Player，并给出游戏中一例**真实调用处的实参值**；或找到更简单的 `CreateThing(ThingTemplate*, Coord3D*, Player*)` 调用点并给出完整实参。
- 运行时取当前玩家指针的稳定方式：`ThePlayerList = 0x00BE4EE8`；`GameClient` 指针在 `0x00BE19C4` 指向处（上一局实例 `0x0829CEB8`）；`TheThingFactory = 0x00BEE3F0`。
- 按哈希/名字在运行时取得 `ThingTemplate*` 的方法（三阵营 MCV 哈希见上表）。

### 备选（若 1、2 都难做）
定位**本地单人模式**的命令入队函数：
- 已排除 `0x4885FA`：它是 `GameClient` 虚表槽 15，每帧调用，参数是矩阵/相机数据（实测 1356 次调用，ecx 恒为 `0x0829bef8`，与该槽一致），**不是命令队列**。
- 已排除 `NetGameCommandMsg` 的 0x98/0x9C 分配器：单人点空投不走它（实测抓到的 1356 次 0x98 分配全部来自无关链表/数组分配 `0x5EF894`、`0x60621E`）。
- 需要给出真实命令入队函数地址、调用约定、命令结构字段，以便热键重放。

---

## 3. 关键静态地址速查（1.9，VA）

### 全局槽
| 名称 | VA |
|---|---|
| `TheGameLogic` | `0x00BE534C` |
| `TheThingFactory` | `0x00BEE3F0` |
| `TheObjectCreationListStore` | `0x00BED210` |
| `ThePlayerList` | `0x00BE4EE8` |
| `TheLuaScriptEngine` | `0x00BE71F4` |
| `TheGameClient` 指针 | `0x00BE19C4` |

### RTTI / 虚表
| 类 | 虚表 VA |
|---|---|
| `GameLogic` | `0xA42E7C` |
| `ThingFactory` | `0xA9FC60` |
| `GameClient` | `0xA3A7F4` / `0xA3A7DC`（派生 W3D） |
| `OCLSpecialPower` | `0xA90A64` |
| `ObjectCreationNugget` | `0xA77B20` |
| `ObjectCreationList` | `0xA99300` |
| `Object` | `0xA9BF2C` |
| `NetGameCommandMsg` | `0xAA387C` |
| `GameClientMessageDispatcher` | `0xA3923C` |
| `CommandList` / `GameMessageList` | `0xA67FB4` / `0xA65994` |

### 创建链与相关函数
| 函数 | VA | 备注 |
|---|---|---|
| `ObjectCreationList::Execute` | `0x6464C4`（体 `0x6464C6`） | `stdcall ret 0x10`；nugget 分发在 `0x6464F9–0x64650D` |
| `GenericObjectCreationNugget::Execute` | `0x63BA8B` | `ret 0x18`（6 参数） |
| `ThingFactory::CreateThing` 包装 | `0x6759F2` | `ret 4`，调用 `0x67540C` |
| `ThingFactory::CreateThing` 内部 | `0x67540C` | 内部调用 `0x673EDA`、`0x67378D` |
| `operator new(size)` | `0x402997` | `6A 01 FF 74 24 08 FF 15 94 8B BD 00`，`ret` 到 `0x4029A3` |

### 运行时内存参考（会话相关，地址会变）
- 含 NODMCV nugget 的 OCL 实例：`0x0FC3EEB0`；空投舱 OCL `0x0FC3EC5C`；雷达扫描 OCL `0x0FC36954`（`mcv_switcher.py` / `MCV_Switcher.bat` 可切三阵营，但仅改内存、非最终目标）。

### 已排除的其余方向
- `CC_RA_Trianer`（GitHub）：C&C3 无全科技，仅资金/电力/无敌/快速生产等，本机哈希不在白名单。
- `commandmapdebug.ini` 里的 `DEMO_GIVE_ALL_SCIENCES`、`DEMO_ADD_CASH`、`DEMO_TELEPORT_SELECTED_UNITS` 等调试热键在正式版 `cnc3game.dat` 中**未编译进 exe**（字符串搜索零命中），不可用。
- `scripts.ini` 中有 `CREATE_OBJECT`、`PLAYER_FIRE_SPECIAL_POWER_AT_WAYPOINT` 等脚本动作，属于关卡脚本系统，不能直接给玩家热键用。

---

## 4. 现有脚本清单（`G:\workbuddy\CnC3ModLoader`）

| 脚本 | 状态 / 用途 |
|---|---|
| `hook_probe.py` | 基础库：`rd` / `wr` / `find_api`（从目标进程 32 位 PE 导出表取 `GetAsyncKeyState`）/ `enum_threads` / `suspend_all` |
| `capture_cmd.py` | **已修复且稳定**：只读环形缓冲钩 `0x4885FA`（512 槽 × 128 字节），抓 1356 次零崩溃；用 `capture_cmd.stop` 触发收钩导出 |
| `capture_alloc.py` | **已修复且稳定**：钩 `0x402997` 过滤 32 位立即数 `0x98/0x9C`，记录调用栈；用 `capture_alloc.stop` 收钩 |
| `spawn_hotkey.py` ~ `spawn_hotkey5.py` | 早期热键直接调 OCL 的尝试，**参数靠猜，会崩溃，不要直接运行** |
| `diag_hotkey.py` / `chain_sweep.py` / `record_ocl.py` / `record_ocl2.py` | 中途探测脚本，参考用 |
| `stack_capture.py` / `stack_capture2.py` | 硬件断点调试器附加，**会崩，不要用** |
| `mcv_switcher.py` / `MCV_Switcher.bat` | 运行时改空投 OCL 的 4 字节哈希切换三阵营（仅内存） |
| `cn_export.py` / `cn_translate.py` / `cn_build.py` / `cn_official.py` | 汉化构建工具 |

---

## 5. 踩过的坑（附崩溃转储证据）

崩溃转储目录：`C:\Users\alcj1\AppData\Local\CrashDumps\cnc3game.dat.*.dmp`

| # | 现象 / 异常 | 根因 | 结论 / 修复 |
|---|---|---|---|
| 1 | `0xC0000096` 特权指令，`EIP=0x5F8004D`（`12356.dmp`）；卡住、抢焦点 | `DebugActiveProcess` + 硬件断点（`stack_capture*.py`） | **禁止附加调试器/硬件断点** |
| 2 | `0xC0000005` 写违例，`EIP=0x335F49F`，写 `0x5632B9F7`（`27948.dmp`、`32180.dmp`） | 热键钩子里凭空拼 6 参数调用 `ObjectCreationList::Execute` / `0x63BA8B` | **禁止猜参调用游戏函数**；先只读抓真实参数 |
| 3 | `0xC0000005` 写违例，`EIP=0x37D0059`，写 `0x37D8000`（`14088.dmp`） | `capture_alloc.py` 按 128 字节/槽写，却只 `VirtualAllocEx(0x8000)`（少申请一半），索引 ≥128 越界 | 改为 `0xA000` 并按 `256*128=0x8000` 清零 |
| 4 | `0xC000000D` 无效参数，`EIP=0x74474584`（多个 dump） | 挂起/恢复所有线程与 inline hook 时机、或调试器残留 | 安装/卸载钩子必须 `suspend_all(True)` → 写精确原字节 → `suspend_all(False)` |
| 5 | 捕获脚本过滤条件写反，20 秒抓 34 万条普通分配 | `83 F8 98` 是 **符号扩展 imm8**（比较 `0xFFFFFF98`），且 `je`/`jne` 都跳到采集段 | 比较 `0x98/0x9C` 必须用 `81 F8 98 00 00 00` / `81 F8 9C 00 00 00`；跳转偏移在 `done` 确定后再回填 |
| 6 | `GetAsyncKeyState` 调用崩溃 / 钩子卸载崩溃 | 它是 `__stdcall`，不能 `add esp,4`；64 位 Python 取错 32 位 user32 RVA；卸载时误写 8 字节 NOP | 解析目标进程 32 位 PE 导出表；精确恢复 6 字节；按键检查 `ax & 0x8000` |
| 7 | 边缘卷屏旋转 / 按键失效 | `keybd_event` 缺少 `MapVirtualKey` 与 `KEYEVENTF_EXTENDEDKEY` | 必须带扫描码与扩展键标志（代码在 `WindowBorderless.cs`） |
| 8 | 误以为 `0x4885FA` 是命令队列 | 它是 `GameClient` 虚表槽 15，每帧矩阵/相机方法 | 已排除，见第 2 节 |
| 9 | 补丁改错层 | 先改 KWReloaded 副本、再改 `Core\1.0\StaticStream.big` 都无效 | 最后生效层是 `Core\1.7\patch7.big`（已改并实测） |
| 10 | `SPELLPATCH.big` 覆盖 `static.*` 报 `Out of memory`；`modgui.*` 导致支援栏空；最小 MOD 覆盖 `mod.manifest` 丢单位/闪退 | 资产清单/覆盖层级冲突 | 不要走覆盖 `static.*` / `mod.manifest` 的 MOD 路线 |

---

## 6. 操作规则（必须遵守）

1. **不要自动关闭或重启游戏**（用户多次明确要求）。需要重启必须由用户手动操作。
2. 工作目录固定 `G:\workbuddy\CnC3ModLoader`；不要改 `%AppData%` 里的 `Options.ini` 分辨率（保持 `2560 1440`）。
3. 任何进程内操作只允许**只读环形缓冲 + 精确字节恢复**；不调用游戏内部函数，除非参数已由真实捕获验证过。
4. 钩子 shellcode 要 `pushfd; pushad` / `popad; popfd` 完整保护寄存器与标志，读写前 `cld`，所有缓冲区按实际写入步长足额申请。
5. 每轮试验前先用只读校验确认目标地址字节与原始文件一致，避免残留钩子叠加。
6. 用户配合节奏：先挂钩子并明确回报「已就绪」，用户再点空投（通常 10 秒内），然后立刻用 `.stop` 文件收钩导出；不要反复让用户无意义重开游戏。

---

## 7. 验收标准

拿到以下任一结果即可进入实现阶段：

- **A（最佳）**：空投落地时 `0x6464C4` 与 `0x63BA8B` 的完整实参快照 + 字段语义说明（落点坐标、合法上下文、触发对象），且能据此用同局真实指针安全复现一次生成。
- **B**：`ThingFactory::CreateThing` 的可用直接调用方式（含模板指针、玩家指针、Coord3D 的取得方法），并给出一例实际调用处的实参数值。
- **C**：本地单人命令入队函数的地址、调用约定与命令结构，可热键重放。

实现目标：一个热键 + 可选阵营切换（GDI / NOD / Scrin），在鼠标指向位置生成对应基地车；不新增支援技能、两个 MOD 共用、零崩溃。

---

## 8. 2026-12-28 追加：创建函数已定位（先看 `FOUND_ThingFactory_newThing.md`）

静态反汇编 + 只读内存核对已定位真正的运行时创建入口，**不需要再抓 OCL 实参、也不要再试 0x6759F2 / 0x63BA8B**：

- `ThingFactory::newThing @ 0x006746D3`（`ecx=[0x00BEE3F0]`，栈参 `tmpl, team, info20*, forcedId=0`，`ret 0x10`，返回 `Object*`）
- 模板：`TheThingFactory::findTemplateByHash @ 0x006746B9`（哈希 `GDIMCV=0x52935296`、`NODMCV=0x084336F2`、`ScrinMCV=0x3F4AC723`）
- 队伍：`players[0] = [[0x00BE4EE8]+0x24]` → `getDefaultTeam @ 0x00497969`
- 落点/朝向/收尾：`setPosition @ 0x00672B7E`、`setOrientation @ 0x00672C28`、`onCreated @ 0x005DED5C`
- 细节、伪代码、真实调用点证据与纠错见 `G:\workbuddy\CnC3ModLoader\FOUND_ThingFactory_newThing.md`。

---

## 9. 2026-12-29 最终状态：热键生成基地车已完成，集成请看新文档

- 成品：`spawn_hotkey_mcv.py`（安装后 **F9=GDI / F10=NOD / F11=Scrin**，在镜头中心地面点生成，归属**本地玩家**）。
  跨存档、跨 MOD（KWReloaded 1.91 / Tacitus）、重启进程均实测通过；GDI/NOD/Scrin 三辆都确认能选中、能移动、能展开、能建造。
- 卸载：`unhook_mcv.py`（`--check` 只读检查 / 默认还原 6 字节并释放注入页）。
- **给 ModLoader 的集成说明、完整地址表、C# 接入代码、踩坑与安全守则，全部写在
  `G:/workbuddy/CnC3ModLoader/HOTKEY_MCV_INTEGRATION_GUIDE.md`**，接手请从这份开始读。
- 重要纠错（覆盖本文档旧内容）：
  - 队伍必须用本地玩家 `[[0x00BE4EE8]+0x1C]`，**不是** `players[0]`（`+0x24`，当前存档是平民，造出来是白车不能动）。
  - Scrin 基地车模板名 `AlienMCV`，哈希 `0x30E33C29`；`0x3F4AC723` 是错的。
- 尚未完成：鼠标光标 → 世界坐标的拾取（当前是镜头中心落点），线索见新文档 §7。
