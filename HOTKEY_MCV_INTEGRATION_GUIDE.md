# C&C3 热键生成基地车：实现原理与 ModLoader 集成指南

> 写给后面接手 ModLoader 集成的人（HY4.1）。读完这份文档 + 看 `spawn_hotkey_mcv.py`，应该能独立把这个功能并进加载器。
> 相关文件都在 `G:\workbuddy\CnC3ModLoader`。
> 最后验证时间：2026-12-29 凌晨，对运行中的 `cnc3game.dat` 多次实测通过，换了存档、换了 MOD、重启进程都有效。

---

## 0. 一句话总结

不碰 OCL、不加支援技能、不改 BIG 文件。热键触发后在游戏主线程里直接调引擎自己的建对象入口：

```
ThingFactory::findTemplateByHash(哈希)       -> ThingTemplate*
Player::getDefaultTeam(本地玩家)             -> Team*
ThingFactory::newThing(模板, 队伍, 零指针, 0) -> Object*
Object::setPosition(obj, &坐标)
Object::setOrientation(obj, 弧度)
Object::onCreated(obj)
```

热键靠一个 6 字节的 inline hook 塞进游戏每帧都会跑的主线程路径（`0x7BB1DC`），跳到一个注入的 `0x4000` 字节页里，用 `GetAsyncKeyState` 轮询 F9/F10/F11。

**`spawn_hotkey_mcv.py` 已经是完成品**：注入、卸载、坐标、三阵营都实测过。加载器要做的不是重写，而是**在启动游戏后把它带 `--pid` 拉起来、把它的日志接到加载器日志里、游戏退出时收尾**。方案 A 在 §6，照着抄即可。

---

## 1. 交付物与最短用法

| 文件 | 作用 |
|---|---|
| `spawn_hotkey_mcv.py` | 主脚本：装钩子、后台轮询日志。**就是它** |
| `unhook_mcv.py` | 清残留：把 `0x7BB1DC` 还原成原始 6 字节并释放注入页（脚本被强杀后用） |
| `hook_probe.py` | 底层工具库：`rd` / `wr` / `find_api`（解析目标进程 32 位 PE 导出表拿 `GetAsyncKeyState` 地址）/ `suspend_all` |
| `HOTKEY_MCV_INTEGRATION_GUIDE.md` | 本文档 |
| `FOUND_ThingFactory_newThing.md` | 逆向过程与原始证据笔记（**其中 §3/§8 的 `players[0]` 和 Scrin 哈希是旧的、错的，以本文档为准**） |
| `spawn_hotkey.py` ~ `spawn_hotkey5.py` | 早期猜参调 OCL 的失败尝试，**会崩，不要运行也不要参考** |

运行（手动/调试）：

```bat
python spawn_hotkey_mcv.py                      :: 按镜像名找 cnc3game.dat
python spawn_hotkey_mcv.py --pid 27860          :: 指定进程（加载器用这个）
```

- 看到 `INSTALLED page=0x5c80000 hook=0x7bb1dc ...` 即安装成功。
- 回到游戏：**F9 = GDI 基地车，F10 = NOD 基地车，F11 = Scrin 基地车**（游戏里模板名是 `AlienMCV`），在**当前镜头中心的地面点**生成，归属**本地玩家**。
- 窗口里每 2 秒打印 `hook_calls=N spawns=M`，生成时打印 `SPAWNED count=1 obj=0x....`。
- 停止：在脚本目录建空文件 `spawn_hotkey.stop`，或 Ctrl+C（会走 `finally` 还原原字节）。**直接关窗口 = 强杀**，不会还原，但热键在本次游戏里继续有效（已实测，见 §4.4）。

运行时依赖：**只需要 Python 3 标准库**（`ctypes/os/struct/subprocess/sys/time`），不需要 capstone/pefile 等第三方包。

---

## 2. 最终地址表（`cnc3game.dat` 1.9，基址固定 `0x400000`，无 ASLR）

### 2.1 函数

| 用途 | VA | 调用约定 / 参数 |
|---|---|---|
| 按哈希查模板 | `0x006746B9` | `ecx = [TheThingFactory]`；栈参 1 个 `push hash`；`ret 4`；返回 `eax = ThingTemplate*`（0=没找到） |
| 取默认队伍 | `0x00497969` | `ecx = Player*`；无栈参；`ret`；返回 `eax = Team*`（内部：`[player+0xD4]->[+0x18]`，否则 `[player+0xE8]`） |
| **创建对象** | `0x006746D3` | `ecx = [TheThingFactory]`；栈参依次 `push tmpl / push team / push info20* / push forcedId=0`；`ret 0x10`；返回 `eax = Object*`（0=失败） |
| 摆坐标 | `0x00672B7E` | `ecx = Object*`；`push Coord3D*`；`ret 4` |
| 摆朝向 | `0x00672C28` | `ecx = Object*`；`push float(弧度)`；`ret 4` |
| 收尾/激活模块 | `0x005DED5C` | `ecx = Object*`；无栈参；`ret` |
| （可选）所有权通知 | `0x005DF023` | `ecx = Object*`；`push ownerThing`；`ret 4`。热键不用，OCL 路径才带 |

`info20`：**20 字节、必须给合法可读指针，全 0 即可**（不能传 NULL）。`forcedId = 0` 表示自动分配对象 ID。

### 2.2 全局变量

| 名称 | VA | 说明 |
|---|---|---|
| `TheThingFactory` | `0x00BEE3F0` | 二级指针：`[0x00BEE3F0]` 才是 `ThingFactory*`（实际是 `W3DThingFactory`） |
| `ThePlayerList` | `0x00BE4EE8` | `[0x00BE4EE8]` → PlayerList 实例 |
| `TheGameLogic` | `0x00BE534C` | 非 0 表示在局内；**生成前检查它，不在局内就不动手** |
| `TheTacticalView` | `0x00BE1A28` | `[0x00BE1A28]` → `W3DView*` 实例；`+0xF0/+0xF4/+0xF8` 是三个 float，镜头中心（look-at）的地面点坐标，热键生成落点就是用它 |

### 2.3 关键字段与布局

- `PlayerList + 0x1C`：**本地玩家** `Player*`（要的就是这个）
- `PlayerList + 0x24`：`players[0]`（**不是**本地玩家，见 §3.2）
- `Object + 0x38`：`Coord3D`（3 个 float = x, y, z）
- `Object + 0x44`：朝向（float 弧度）
- `Object + 0x33C`：所属 `Team*`
- `Object + 0x29C`：模块表指针（`onCreated` 就是去激活这些模块，所以不调它会出现“长得一样但不能动/不能展开”的僵尸车）
- 对象总大小 `0x460` 字节（由 `newThing` 内部 `0x4ADCFE` 分配，不需要你操心）

### 2.4 模板哈希（**已验证**）

| 阵营 | 模板名 | 哈希（小端写入） | 说明 |
|---|---|---|---|
| GDI | `GDIMCV` | `0x52935296` | 两个 MOD 都一致 |
| NOD | `NODMCV` | `0x084336F2` | 两个 MOD 都一致 |
| Scrin | **`AlienMCV`** | **`0x30E33C29`** | 是在游戏里实际枚举出来的名字；**不存在 `ScrinMCV` 这个模板**。早期猜的 `0x3F4AC723` 是错的，不要用 |

**新增 MOD 专属 MCV（`BlackHandMCV`、`SteelTalonsMCV` 之类）时不要瞎猜哈希**，直接枚举运行中的表：

```
tf     = [0x00BEE3F0]
beg    = [tf+0x20]  end = [tf+0x24]      // buckets 数组首尾，槽数 = (end-beg)/4
for 每个 bucket 的链: node = bucket
    node 结构: [node+0]=next, [node+4]=hash, [node+8]=ThingTemplate*
    ThingTemplate 名字字符串指针 = [tmpl+0x40]  -> char* (如 "GDIMCV")
```

哈希表是“按名字算出来的哈希 → 模板”，所以同名模板在任何 MOD 里哈希相同；换名字就换哈希，用上面的枚举现场拿。

---

## 3. 为什么这么做（以及别走哪些弯路）

### 3.1 创建对象只认 `0x006746D3`

- 它是引擎通用建对象入口，整个 exe 有 **58 个调用点**（脚本建对象、空投、出生点刷兵……）；`Object` 的构造函数 `0x657D1E` 全 exe 只有一个调用点，就在 `newThing` 内部的 `0x4ADCFE`。
- 你们之前实测“空投砸出 NOD 基地车”那条 OCL 路径，最后调的就是它（`GenericObjectCreationNugget::Execute @ 0x63BA8B` 内部 `0x63BC90`、`0x63BF29` 两处 `call 0x6746D3`），实参就是 `(tmpl, team, &全0的20字节, 0)`。
- 所以不需要抓 OCL 的 6 个参数，也不需要任何上下文指针。

### 3.2 三个必踩的坑（已经踩过，帮你标出来）

1. **`0x6759F2`（ThingFactory 虚表槽 11）不是创建函数**。它内部遍历的是模板链表（`[tf+0x18]`），是个查询函数，不建对象。
2. **`0x63BA8B` 不是 4 参虚函数**。它是 6 参、`ret 0x18` 的内部 helper，按 4 参调必崩。热键链路跟它无关。
3. **归属不能用 `players[0]`（`[[ThePlayerList]+0x24]`）**。当前存档里 `players[0]` 是 `PlyrCivilian`（平民），造出来的车颜色是白色、没有命令按钮、不能移动不能展开，但游戏不崩、还能选中——非常迷惑。**必须用 `[[0xBE4EE8]+0x1C]`（`m_localPlayer`）** 再调 `getDefaultTeam`。改对这一处就好了。

### 3.3 完整调用顺序（shellcode 实际做的事）

```
（每帧被钩子调用）
pushfd ; pushad ; cld
if GetAsyncKeyState(F9/F10/F11) 按下沿:
    if [TheGameLogic] == 0: 结束
    ecx = [TheThingFactory]; push hash; call 0x6746B9        ; eax = tmpl, 失败结束
    ebx = eax
    ecx = [ThePlayerList]; ecx = [ecx+0x1C]                   ; 本地玩家！不是 +0x24
    test ecx,ecx; jz 结束
    call 0x497969                                             ; eax = team
    push 0                                                    ; forcedId
    push page+O_INFO                                          ; &全0的20字节
    push eax                                                  ; team
    push ebx                                                  ; tmpl
    ecx = [TheThingFactory]
    call 0x6746D3                                             ; eax = obj, 失败结束
    edi = eax
    从 [TheTacticalView]+0xF0/F4/F8 复制 3 个 float 到 O_COORD
    push page+O_COORD ; ecx = edi ; call 0x672B7E            ; setPosition
    push dword [page+O_ANGLE] ; ecx = edi ; call 0x672C28     ; setOrientation(0)
    ecx = edi ; call 0x5DED5C                                 ; onCreated
    计数 +1，记录 obj
popad ; popfd
回放被覆盖的 6 个原始字节
jmp 回 HookRet
```

容易错的细节：
- **顺序**：先 `setPosition` → `setOrientation` → `onCreated`。`onCreated` 必须在摆好位置之后，且必须调，否则单位是“有模型没模块”的假车。
- `0x497969` 没有栈参数（不要 `push` 东西）；`0x6746B9` 是 `ret 4`；`0x6746D3` 是 `ret 0x10`；`setPosition/setOrientation` 是 `ret 4`。栈平衡错一点就会 `0xC0000005`。
- 全程 `pushfd/pushad`、`cld`，否则游戏主线程的寄存器和方向标志被污染会花屏或崩。
- 升级沿触发（按下瞬间只生成一次）：每个键一个“上次是否按下”的 byte 标志。`GetAsyncKeyState` 返回值看 `ax & 0x8000`（最高位）。

### 3.4 钩子点 `0x7BB1DC`

- 原始字节 `8B 47 60 8B 48 10`（`mov eax,[edi+0x60]; mov ecx,[eax+0x10]`），位于每帧都会执行的主线程代码里，挂上去约每帧调用一次，实测长时间稳定。
- 挂钩：往 `0x7BB1DC` 写 5 字节 `E9 rel32`（跳到注入页）；shellcode 末尾**原样回放这 6 个字节**（所以第 6 个字节 `10` 留在原处不动也无所谓的），再 `jmp 0x7BB1E2`。
- 卸载：把 `8B 47 60 8B 48 10` 写回去。
- 写的时候必须 `suspend_all(pid, True)` → `WriteProcessMemory` → `suspend_all(pid, False)`（枚举全进程线程逐个 `SuspendThread/ResumeThread`），否则可能撞上正在取指的线程。
- **绝对不要用 `DebugActiveProcess` 或硬件断点**，之前实测会 `0xC0000096` 崩溃/卡死。

---

## 4. 脚本内部结构（要抄逻辑就看这节）

### 4.1 注入四步

1. `OpenProcess(PROCESS_ALL_ACCESS)` 打开 `cnc3game.dat`。
2. 取 `GetAsyncKeyState` 在**目标进程 32 位地址空间**里的地址：不能直接用本地 `user32` 的地址。`hook_probe.find_api` 的做法是 `EnumProcessModulesEx(..., LIST_MODULES_32BIT)` 找目标进程里的 `user32.dll` 基址，读它的 PE 导出表按名字查，返回 `base + funcRVA`。64 位 Python/loader 完全可以读写 32 位进程内存。
3. `VirtualAllocEx(pid, NULL, 0x4000, MEM_COMMIT|MEM_RESERVE, PAGE_EXECUTE_READWRITE)` 拿到一页；把 shellcode 写进去，数据区在 `page+0x1000`。
4. 确认 `0x7BB1DC` 当前等于 `8B 47 60 8B 48 10`（不等就报错退出，防止叠加挂钩），然后挂起线程、写 `E9`、恢复线程。

### 4.2 注入页数据布局

| 偏移 | 大小 | 含义 |
|---|---|---|
| `page+0x0000` | <0x800 | shellcode（由 `spawn_hotkey_mcv.py` 里的 `build()` 生成，标签回填跳转） |
| `page+0x1000` | 12 | 三个键的“已按下”标志（F9/F10/F11 各 4 字节） |
| `page+0x1010` | 4 | 生成计数（`spawns`） |
| `page+0x1014` | 4 | 最近生成的对象指针 |
| `page+0x1018` | 4 | 钩子被调用次数（诊断用） |
| `page+0x1020` | 12 | `Coord3D`（3 个 float） |
| `page+0x1030` | 4 | 朝向 float（0） |
| `page+0x1040` | 20 | 全 0 的 `info20` |
| `page+0x1060` | 1 | 是否每次生成时从 view 现读坐标（默认 1） |

### 4.3 日志和停止

- 主线程每 0.2 秒读一次 `O_COUNT`，变了就打印 `SPAWNED count=N obj=0x...`；每 2 秒打印 `hook_calls=... spawns=...`。
- 检测到 `spawn_hotkey.stop` 文件（或 Ctrl+C）→ `finally`：挂起线程、写回原始 6 字节、恢复线程、打印 `REMOVED total_spawns N`、关句柄退出。
- 新增：游戏进程退出后（`ReadProcessMemory` 读不到注入页）脚本会打印 `GAME EXITED` 并退出，不会留幽灵 Python。

### 4.4 关窗口的行为（实测）

- 直接关掉 Python 控制台窗口 = 杀进程，**不会执行 `finally`**，所以 6 字节 `E9` 和注入页留在游戏里，**热键在本次游戏进程内继续有效**（实测 pid 27860 关窗口后 `hook_calls=3760 / spawns=7`，仍能继续按）。
- 游戏一关，这些残留全部随进程消失；下次开游戏要重新跑一次脚本。
- **不要在同一个游戏进程里第二次运行 `spawn_hotkey_mcv.py`**：它开头会 assert 站点字节，报 `hook site bytes mismatch` 退出。要重装就先 `python unhook_mcv.py` 或重启游戏。
- 清残留：`python unhook_mcv.py --check` 只读报告；`python unhook_mcv.py` 还原 6 字节并 `VirtualFreeEx` 释放注入页（会先校验注入页里确实有我们的 shellcode 特征才动手）。

---

## 5. 移植到 C# 需要知道的事（若不走方案 A）

如果以后想把 Python 换成 C# 原生实现，照着下面抄，**不要手写机器码**（建议先把 `spawn_hotkey_mcv.py` 的 `build()` 输出 dump 成字节数组来对照）：

- P/Invoke：`OpenProcess`、`ReadProcessMemory`、`WriteProcessMemory`、`VirtualAllocEx`、`VirtualFreeEx`、`VirtualQueryEx`（可选）、`CreateToolhelp32Snapshot` + `Thread32First/Next`、`OpenThread`、`SuspendThread`、`ResumeThread`、`EnumProcessModulesEx`（`LIST_MODULES_32BIT = 0x01`）、`GetModuleBaseNameW`。
- 64 位进程读写 32 位目标进程内存完全没问题，但**模块基址和函数地址都是 32 位值**（`uint`）。
- shellcode 里的绝对地址（`page+...` 全局变量、数据区、E9 目标）以及 `GetAsyncKeyState` 的调用偏移都是安装时确定的，所以**每个进程实例都要重新生成/重写**，不能复用上次的页。
- `Thread32First` 的注意：用 `TH32CS_SNAPTHREAD (0x4)`，过滤 `th32OwnerProcessID == pid`。
- C# `GetAsyncKeyState` 的返回值是 `short`，判断 `(ret & 0x8000) != 0`；它是 `__stdcall`，shellcode 里 `call` 后不需要 `add esp,4`。
- 保底做法：先只在 C# 里实现“启动游戏后调用 Python 脚本”（方案 A），等跑稳了再考虑原生。

---

## 6. 集成进 ModLoader（推荐方案 A：加载器拉起脚本）

现状（`MainForm.cs` → `LaunchSelectedMod()`）：`Process.Start(psi)` 启动游戏后直接丢弃了 Process 对象。改动很小：

### 6.1 启动游戏时保留句柄并拉起脚本

```csharp
// 字段
private Process? _mcvHookProc;

// LaunchSelectedMod() 里把 Process.Start(psi); 改成：
var game = Process.Start(psi);
AppendLog($"启动 MOD：{mod.DisplayName}  ({mod.SkuDefName})");
if (game != null)
    _ = StartMcvHotkeyAsync(game);   // 不阻塞 UI
if (_windowedCheck.Checked)
    WindowBorderless.ApplyAsync(AppendLog);
```

```csharp
private async Task StartMcvHotkeyAsync(Process game)
{
    string dir = AppContext.BaseDirectory;               // 或固定 G:\workbuddy\CnC3ModLoader
    string script = Path.Combine(dir, "spawn_hotkey_mcv.py");
    if (!File.Exists(script))
    {
        AppendLog("MCV 热键脚本缺失：" + script);
        return;
    }

    // 等进程就绪；脚本内部有 0x7BB1DC 字节校验，太早会读不到
    for (int i = 0; i < 60 && !game.HasExited; i++)
    {
        try { var _ = game.Handle; break; } catch { }
        await Task.Delay(250);
    }
    if (game.HasExited) return;

    var psi = new ProcessStartInfo("python")
    {
        WorkingDirectory = dir,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    psi.ArgumentList.Add(script);
    psi.ArgumentList.Add("--pid");
    psi.ArgumentList.Add(game.Id.ToString());

    var proc = Process.Start(psi);
    if (proc == null) { AppendLog("无法启动 python"); return; }
    _mcvHookProc = proc;
    proc.OutputDataReceived += (_, e) => { if (e.Data != null) AppendLog("[MCV] " + e.Data); };
    proc.ErrorDataReceived  += (_, e) => { if (e.Data != null) AppendLog("[MCV:err] " + e.Data); };
    proc.BeginOutputReadLine();
    proc.BeginErrorReadLine();
    AppendLog("MCV 热键脚本已拉起（F9=GDI / F10=NOD / F11=Scrin）");
}
```

要点：
- **传 `--pid`** 用加载器自己启动的进程 ID，避免多开/名字匹配问题（脚本已支持 `--pid N`）。
- 脚本输出里出现 `INSTALLED page=...` 才说明装好了；`AssertionError: hook site bytes mismatch` 表示站点不是原始字节（上次残留钩子/别的补丁）——这时应该提示用户重开游戏，或先跑 `unhook_mcv.py`。
- 部署时把 `spawn_hotkey_mcv.py` 和 `hook_probe.py` **两个文件**放到加载器 exe 同目录（或你指定的目录），脚本是纯标准库，不需要额外 pip 包。机器上要有 `python` 在 PATH；没有的话可以内嵌 embeddable Python 或让用户在设置里填 python.exe 路径。
- `spawn_hotkey_mcv.py` 会检查同目录的 `spawn_hotkey.stop` 并删除它——如果你的加载器想主动卸载用的就是这个名字（见 6.2）。
- 日志接入：上面把 stdout/stderr 都转发给 `AppendLog` 了，加载器日志里能看到 `[MCV] SPAWNED ...`。

### 6.2 退出与清理

- 游戏退出：脚本会在 ~0.2 秒内自己发现并退出（`GAME EXITED`），钩子随游戏进程消失，不用管。
- 想主动卸载（游戏还在跑）：在脚本所在目录创建空文件 `spawn_hotkey.stop`，等脚本输出 `REMOVED` 并退出，再删掉该文件。
- 加载器自己退出/用户关加载器窗口时**不要直接杀 python**（那会变成“关窗口强杀”，钩子留在游戏里）；要么让脚本继续留着（热键照常有效，游戏退出脚本自动退），要么写 `spawn_hotkey.stop` 干净卸载。
- 重开游戏 = 重新执行一次 `LaunchSelectedMod` → 自动重新拉起脚本。

### 6.3 常见失败与处理

| 现象 | 原因 | 处理 |
|---|---|---|
| `hook site bytes mismatch` | 该游戏进程里已经挂着钩子（上次残留或另一个加载器实例） | 先 `python unhook_mcv.py`，或让用户重启游戏 |
| `GetAsyncKeyState not found` / `OpenProcess failed` | 权限不足（游戏以管理员运行而加载器没有）或被安全软件拦 | 加载器以管理员运行；与游戏同权限 |
| 按了键没反应 | 还没进局内（`[TheGameLogic]==0`）、模板没这个 MOD、或游戏窗口没焦点？ | `GetAsyncKeyState` 不需要焦点；先看日志 `hook_calls` 有没有在涨，再看 `spawns` |
| 生成的是白车/不能动 | 用了 `players[0]` 而不是本地玩家 | 见 §3.2，脚本已经是 `+0x1C` |
| Scrin 车找不到模板 | 用了旧哈希/旧名字 `ScrinMCV` | 名字是 `AlienMCV`，哈希 `0x30E33C29`；或运行时枚举 |
| 生成位置不在鼠标下 | 目前落点是**镜头中心**（`[TheTacticalView]+0xF0`），不是鼠标光标 | 见 §7；先接受现状，或等鼠标拾取做完 |

---

## 7. 还没做完的：鼠标 → 世界坐标（下一个待解点）

现在落点 = `W3DView` 的 look-at 地面点 `[0xBE1A28]+0xF0/+0xF4/+0xF8`（屏幕中心准星处），**不是鼠标指哪造哪**。已经排查过的线索（省得重新撞）：

- `W3DView` 虚表 `0xAAFBFC`（151 槽）**没有** Generals 那种 2 参 `screenToTerrain(ICoord2D*, Coord3D*)`，别去扫了。
- `W3DView +0x108 / +0x10C` 是两个 `CameraClass*`（`CameraClass` 虚表 `0xAC14FC`，对应 WW3D2 相机；`CameraClass::Un_Project` 是屏幕坐标反投影到相机空间的一个办法）。
- `TheTerrainLogic = 0x00BEFBD8`（`W3DTerrainLogic`，虚表 `0xAADC8C`）；**虚表槽 20 = `0x749988` 是 `getGroundHeight(x, y)`**（2 个 float 栈参，x87 `st0` 返回 float，调用方需要 `fstp` 取回）；槽 6 = `0x7497F8` 带 layer/flag 的变体。
- 鼠标对象：`TheMouse(疑) = 0x00BE4B00`，类 `W3DMouse`（虚表 `0xAADDB4`）。上次探测时这个地址的实例疑似已释放/复用，需要重新确认；如果它是活的，里面大概率有屏幕坐标，读出来就能接相机反投影。
- 另一条线：C&C3 的点选/移动命令在 `InGameUI@Tactical` 体系里（RTTI 里有 `CommandTranslator`、`Move@Command@Tactical@InGameUI` 等）；`0x7DA94B` 附近有构造 Move 命令的代码，可以顺着找“屏幕点击 → 世界坐标”的现成函数。
- 自算方案：拿相机 `Un_Project` 生成射线 → 用 `getGroundHeight` 迭代求射线与地形交点 → 得到 `Coord3D`。这是通用做法，但比直接找现成拾取函数麻烦。

建议实现顺序：先在只读探针里确认鼠标屏幕坐标字段 → 找/试一个屏幕到世界点的函数 → 用小步验证（把坐标打日志，和游戏里鼠标位置对照）→ 再替换 shellcode 里读 `view+0xF0` 的那 3 条 `mov`。改动点很小，只影响坐标来源，不影响创建链路。

其它可选增强：
- 在脚本里支持自定义热键 / 改 `VKS` 数组即可；加新 MCV 用 §2.4 的枚举现场拿哈希。
- 原来的 `patch7.big` 4 字节空投补丁（`GDIDropPod` → `NODMCV`）有了热键后已经不需要了，确认后可以还原成 `CD 0D 97 DA`，免得空投还能砸出奇怪的 NOD 基地车。
- `hotkey_pos.txt` 固定坐标：默认 `MCV_DYN_LOOKAT=1` 时每次生成都会被 view 现读坐标覆盖；只有设环境变量 `MCV_DYN_LOOKAT=0` 才使用安装时抓的坐标（文件优先）。如果加载器要做“固定点生成”开关，改 `O_DYN` 这个 byte（`page+0x1060`）即可，或改脚本里 `DYN_LOOKAT` 逻辑。

---

## 8. 安全守则（照做就不会崩）

1. 安装/卸载前后必须核对 `0x7BB1DC` 的原始字节 `8B 47 60 8B 48 10`；已挂钩时不要重复安装。
2. 改 6 字节必须 `suspend_all` 全线程 → 写 → 恢复。
3. 不要用调试器附加 / 硬件断点。
4. shellcode 必须 `pushfd/pushad/cld`，退出前 `popad/popfd`，并严格匹配每个被调函数的 `ret N`。
5. 写内存页按实际大小足额申请（旧脚本曾因少申请一半导致写越界崩溃）。
6. 别调用 `0x6759F2`、`0x63BA8B`、`0x6464C4` 这些 OCL/查询函数；建对象只走 `0x6746D3`，并按 §3.3 传参。
7. 关闭脚本窗口≠卸载；测试结束要卸就 Ctrl+C、`spawn_hotkey.stop` 或 `unhook_mcv.py`。

---

## 9. 快速验收清单

1. 启动游戏（任意 MOD，任意存档/新开局），`python spawn_hotkey_mcv.py --pid <pid>`，看到 `INSTALLED ...`。
2. 切回游戏按 **F9**：镜头中心出现一辆**本阵营颜色**的 GDI 基地车；日志 `SPAWNED count=1 obj=0x...`。
3. 只读核对：`obj+0x38` 坐标≈`[TheTacticalView]+0xF0`；`obj+4` 指向的模板 `+0x40` 名字是 `GDIMCV`；`obj+0x33C` 的 team 等于 `getDefaultTeam(本地玩家)`（和自家基地/矿车一致）。
4. 游戏内：能选中、有展开/部署按钮、能移动、能展开成建造场、能正常造建筑——全套命令都归你。
5. 按 **F10** 出 `NODMCV`，**F11** 出 `AlienMCV`（Scrin 会悬空飞行，约 z=210）；均可展开/使用。
6. 写 `spawn_hotkey.stop`（或 Ctrl+C/`unhook_mcv.py`）后，确认 `0x7BB1DC` 回到 `8B 47 60 8B 48 10`，游戏不崩。

全部通过即代表集成无误。
