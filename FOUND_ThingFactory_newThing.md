# 追加结论（2026-12-28）：创建函数已定位 —— `ThingFactory::newThing` @ `0x006746D3`

> 目标文件：`J:\RedAlert\Command & Conquer 3\RetailExe\1.9\cnc3game.dat`（SHA256 `F20AB1ED...FF20AF5`，VA = 基址 `0x400000`，文件偏移 = VA − 0x400000）
> 结论全部来自静态反汇编（capstone）+ 对运行中进程的**只读**内存核对，未改过游戏内存、未调用过游戏函数。
> 这份文档直接回答 HANDOFF 第 2 节「必测项 2 / 验收标准 B」。
>
> **⚠ 过时/纠错提示（2026-12-29）**：本文档下面的 §3、§5、§7、§8 里写的
> 「team 取 `players[0] = [[0xBE4EE8]+0x24]`」是**错的** —— 那个在当前存档里是平民 `PlyrCivilian`，造出来是白色假车（不能动/不能展开）。
> **正确做法是本地玩家 `[[0xBE4EE8]+0x1C]`**。另外 Scrin 基地车模板名是 `AlienMCV`、哈希 `0x30E33C29`
>（`0x3F4AC723` 是错的，从未命中）。
> 最终实现、集成方法和所有结论以 **`HOTKEY_MCV_INTEGRATION_GUIDE.md`** 为准。

---

## 1. 一句话结论

**真正在运行时创建单位对象的函数是 `0x006746D3`，不是 `0x6759F2`、也不是 `0x63BA8B`、更不需要调用 `0x6464C4`。**

```
Thing* __thiscall ThingFactory::newThing(
    const ThingTemplate *tmpl,    // 栈 arg0
    Team *team,                   // 栈 arg1
    const void *creationInfo20,   // 栈 arg2，20 字节结构指针（多数调用点传全 0）
    int forcedObjectId)           // 栈 arg3，0 = 自动分配 ID
```
- `ecx` = `[0x00BEE3F0]`（`TheThingFactory`，运行时是 `W3DThingFactory` 实例，虚表 `0xAB0BC4`，基类虚表 `0xA9FC60`）
- 栈清理：`ret 0x10`（callee clean 4 个参数）
- 返回：`eax` = 新建的 `Object*`（失败为 0）
- 函数体 `0x6746D3–0x6747EB`，共约 100 条指令

它做的事：`0x4ADCFE`（分配 0x460 字节 + 调 `Object` 构造函数 `0x657D1E`）→ 对 `obj+0x29C` 模块表做两轮虚调用 → `0x645333(obj)`。`Object` 构造函数的唯一调用点就在 `0x4ADD21`，即**所有对象创建最终都走这里**。

> 这是引擎自己的通用建对象入口，整个 exe 里 **58 个调用点**都在用它（脚本建对象、OCL 空投、出生点刷兵、死亡分裂、空降、地图脚本……），包括**空投基地车这条路径本身**（见 §4）。

---

## 2. 配套函数地址表（1.9，VA）

| 名称（按语义命名） | VA | 约定 / 说明 |
|---|---|---|
| `ThingFactory::findTemplateByHash(unsigned hash)` | `0x006746B9` | `ecx`=TheThingFactory，1 个栈参数，`ret 4`；返回 `ThingTemplate*`，找不到返回 0 |
| `ThingFactory::newThing(tmpl, team, info20, forcedId)` | `0x006746D3` | 见上，`ret 0x10` |
| （内部）分配 + 构造 thunk | `0x4ADCFE` | `push 0x460; call 0x5ED1BA` 后调 `Object` 构造 |
| （内部）5 参转调 thunk | `0x4B06E7` | 仅由 `newThing` 调用，透传给 `0x4ADCFE` |
| `Object::Object(tmpl, info20, team, id, unused=1)` | `0x657D1E` | `ret 0x14`，5 个栈参数；唯一调用点 `0x4ADD21` |
| `PlayerList::getPlayer(index)` | `0x004955C5` | `ecx`=ThePlayerList，1 个栈参数，`ret 4`；index ≤ 0x13 |
| `Player::getDefaultTeam()` | `0x00497969` | `ecx`=Player*，无栈参数，`ret`；返回 `Team*`（`[player+0xD4]->[+0x18]`，否则 `[player+0xE8]`） |
| `Object::setPosition(const Coord3D*)` | `0x00672B7E` | `ecx`=Object，1 个栈参数，`ret 4`；把 x/y/z 写进 `obj+0x38` 与变换矩阵（`+0x14/+0x24/+0x34`） |
| `Object::setOrientation(float angleRad)` | `0x00672C28` | `ecx`=Object，1 个栈参数（float），`ret 4`；写 `obj+0x44`，重建变换 |
| `Object::onCreated`（模块激活/收尾） | `0x005DED5C` | `ecx`=Object，无栈参数；遍历 `obj+0x29C` 模块做激活回调 |
| （可选）所有权/脚本通知 `f(obj, ownerThing)` | `0x005DF023` | `ecx`=Object，1 个栈参数；OCL 路径会带触发对象调用 |
| `operator new` | `0x00402997` | 不是必须用，但对象构造内部会走 |

### 运行时全局（本局实测仍有效）
| 全局 | VA | 说明 |
|---|---|---|
| `TheThingFactory` | `0x00BEE3F0` | 指向 `W3DThingFactory` 实例；`+0x18` = 模板链表头；`+0x1C` 起是 模板哈希表（`+0x20` buckets 首 / `+0x24` buckets 尾） |
| `ThePlayerList` | `0x00BE4EE8` | 指向 PlayerList；`+0x20` = 玩家数，`+0x24` = `Player*[]`（本次实测 6 人，`players[0]=0x07726970`） |
| `TheGameLogic` | `0x00BE534C` | 非空即表示在局内 |

---

## 3. 推荐热键调用序列（伪汇编 / 伪 C）

```c
// 前提：在游戏主线程里执行（例如挂在每帧都会跑的 0x4885FA 钩子内，检查 GetAsyncKeyState）
// 全程要 pushfd/pushad 保护现场，cld 后再操作内存

// 1) 取模板（三阵营哈希，小端 dword）
//    GDIMCV = 0x52935296   NODMCV = 0x084336F2   ScrinMCV = 0x3F4AC723
__asm {
    mov  ecx, [0x00BEE3F0]
    push 0x084336F2              // 想造哪个车就换哪个哈希
    call 0x006746B9              // -> eax = ThingTemplate*（0 = 没找到）
    test eax, eax ; jz  done
    mov  ebx, eax                // 保存 tmpl
}

// 2) 取队伍（本地玩家 = players[0]，单人模式恒为人类玩家）
__asm {
    mov  ecx, [0x00BE4EE8]       // ThePlayerList 指针（注意：是二级指针，先解引用）
    mov  ecx, [ecx + 0x24]       // players[0] = Player*
    call 0x00497969              // -> eax = Team*
    push eax                     // arg1 team
    push 0                       // arg3 forcedId = 0（自动分配）
    lea  edx, [info20]           // 20 字节全 0 的缓冲区（必须给合法指针，不能传 NULL）
    push edx                     // arg2 creationInfo20
    push ebx                     // arg0 tmpl
    mov  ecx, [0x00BEE3F0]
    call 0x006746D3              // -> eax = Object*（0 = 失败）
    test eax, eax ; jz  done
    mov  esi, eax                // 保存 obj
}

// 3) 摆到目标坐标 + 朝向 + 收尾（顺序照抄真实刷兵点 0x4BA7B4 / 0x51EAA2）
__asm {
    lea  edx, [coord3d]          // {float x, y, z} 12 字节
    push edx
    mov  ecx, esi
    call 0x00672B7E              // setPosition(obj, &coord)
    push 0x00000000              // float 0.0f（朝北/0 弧度；也可用 [tmpl+0x320] 默认角）
    mov  ecx, esi
    call 0x00672C28              // setOrientation(obj, angle)
    mov  ecx, esi
    call 0x005DED5C              // 模块激活/onCreated
}
```

要点：
1. **`info20` 用全 0 即可**。它是一个 20 字节结构（5 个 dword），抄进 `obj+0x7C`。个别调用点只把第 5 个 dword `|= 4` 当标志位；空投 OCL 路径、脚本建对象都是全 0。
2. **`team`**：按上法取 `players[0]` 的默认队伍最稳。懒人做法是传 0——`Object` 构造函数在 `team==0` 时会自己用 `getDefaultTeam(players[0])`（`0x658315–0x65831D`）。但显式传更清晰。
3. **目标坐标**：`Coord3D` 就是 3 个 float（x、y、z；z 为地面高度，可先用 0 或从地形接口取）。也可不调 `setPosition` 先造出来再设。
4. **`forcedId=0`**，构造里会自动向 `TheGameLogic` 领新对象 ID。
5. **`0x497969` 没有栈参数、不清栈**；`0x6746B9` 是 `ret 4`；`0x6746D3` 是 `ret 0x10`；三个后置函数都是 `ret 4`（最后 `0x5DED5C` 为 `ret`）。
6. 三个哈希值：`0x52935296`(GDIMCV)、`0x084336F2`(NODMCV) 已在本局内存里**实际命中**模板（见 §5）；`0x3F4AC723`(ScrinMCV) 本次会话的模板哈希表里**没查到**（可能本局没加载 Scrin 模板，或哈希需另行核对——用 `0x6746B9` 之前先判空）。
7. 单机下对象造出来之后会随下一次逻辑帧进入正常对象表；如需立刻生效，建议在**逻辑帧回调**里调用，最不济也在每帧钩子里做（同线程、单线程引擎，风险可控但需实测）。

---

## 4. 证据：真实代码长什么样

### 4.1 空投 OCL 路径（就是 HANDOFF 里已实测砸出 NOD 基地车的那条路）
`GenericObjectCreationNugget::Execute`（`0x63BA8B` 起始）内 `0x63BC70–0x63BCA8`：

```
0063BC70  mov  ecx, [0x00BEE3F0]        ; TheThingFactory
0063BC76  xor  eax, eax
0063BC78  lea  edi, [ebp-0xC8]          ; 20 字节缓冲
0063BC7E  stosd ... ×5                  ; 清零 creationInfo20
0063BC82  push 0                        ; forcedId = 0
0063BC85  lea  eax, [ebp-0xC8]
0063BC8B  push eax                      ; info20
0063BC8C  push [ebp+0x40]               ; team
0063BC8F  push esi                      ; ThingTemplate*（nugget 数据里解析出来的）
0063BC90  call 0x006746D3               ; >>> newThing <<<
0063BC95  mov  [ebp+0x50], eax          ; 新对象
...
0063BCA5  push [ebp+0x78]               ; 触发对象（可空）
0063BCA8  mov  ecx, [ebp+0x50]
0063BCAB  call 0x005DF023               ; 所有权/脚本通知（可选）
```
另外同一函数内 `0x63BF29` 还有第二处 `call 0x6746D3`（同样 4 个参数：`tmpl,[ebp+0x40](team),&zero20,0`）。

### 4.2 典型「造出来 → 摆位置 → 摆朝向 → 收尾」序列（`0x4BA792–0x4BA813`）
```
lea edi,[ebp-0x14]; stosd ×5; or dword [ebp-4],4   ; info20 + 置位 0x4
push 0; lea eax,[ebp-0x14]; push eax; ... call 0x497969(取 team)
push eax; push ebx(tmpl); mov ecx,[0x00BEE3F0]; call 0x006746D3
mov esi,eax
...
push [tmpl+0x320] 的默认角度; mov ecx,esi; call 0x00672C28   ; setOrientation
push [ebp+8](Coord3D*); mov ecx,esi; call 0x00672B7E        ; setPosition
...
mov ecx,esi; call 0x005DED5C                                ; 收尾
```
同款序列还出现在 `0x51EAA2`、`0x4DABF3`、`0x5E2EA3`、`0x575489`、`0x60A576`、`0x65FA61`、`0x663DCC` 等 20+ 个调用点。

### 4.3 `newThing` 本体结构（`0x6746D3` 起）
- 开头：若 `arg0` 有「随机变体」列表（`[tmpl+0x234]..[tmpl+0x238]` 非空）则随机选一个变体模板覆盖 arg0；本局实测 GDIMCV/NODMCV 的 `+0x234/+0x238` 均为 0，不会替换。
- 中途：`call 0x4B06E7(tmpl, arg2, arg1, arg3)` → 分配 0x460 字节 + `Object` 构造（参数序 `tmpl, info20, team, forcedId, 1`）。
- 结尾：`ret 0x10`，`eax` = 新对象（失败 0）。

---

## 5. 只读运行时核对（本次对运行中进程 pid 33680 / cnc3game.dat 的实测）

未写任何内存、未调任何游戏函数，纯 `ReadProcessMemory`：

| 检查项 | 结果 |
|---|---|
| 模块基址 | `0x00400000`（无重定位，静态地址可直接用） |
| `[0x00BEE3F0]` | `0x07A88028`；`[+0]` 虚表 `0x00AB0BC4` 的槽 1–13 与静态 `0xA9FC60` 完全一致（前 14 槽相同；槽 0 是派生析构、槽 14/15 为派生新增）→ 确为 `W3DThingFactory` 实例 |
| ThingFactory 模板哈希表 | `buckets` 首 `[tf+0x20]=0x0163BDD8` 尾 `[tf+0x24]=0x0163BF584` → 1543 槽；`0x810C50` 的算法 = 链式 hash（`[node]=next,[node+4]=key,[node+8]=value`） |
| 按哈希查 GDIMCV `0x52935296` | 命中，`ThingTemplate* = 0x0F7EFBE0`；该对象 `+4 == 0x52935296`、`+0x234/+0x238 == 0` |
| 按哈希查 NODMCV `0x084336F2` | 命中，`ThingTemplate* = 0x0F8DF448`；`+4 == 0x084336F2`、`+0x234/+0x238 == 0`、`+0x320 = 0x40AFEDDF`（≈315° 默认朝向） |
| 按哈希查 ScrinMCV `0x3F4AC723` | **未命中**（本局哈希表里没有这个 key，需复查哈希/该局是否加载 Scrin） |
| `[0x00BE4EE8]` | `0x083325A0`；`+0x20 = 6`；`players[0] = 0x07726970`（`+0xD4=0`，`+0xE8=0x09190130` → `0x497969` 会直接返回 `0x09190130` 作为 Team*） |
| 模板对象 | 所有模板虚表 `0xAA03C8`，`+0x04` = 名称哈希，`+0x10` = 链表 next（`[tf+0x18]` 是模板链表头，不是对象表） |

---

## 6. 纠正 HANDOFF 里几个会带偏的点

1. **`ThingFactory` 虚表槽 11 = `0x6759F2` 不是 CreateThing**。它是 `bool f(ThingTemplate*)`：内部 `0x67540C` 遍历的是 `[tf+0x18]` 上的**模板链表**（节点虚表都是 `0xAA03C8`、`+4` 是名称哈希——本局实测证明它不是对象表），既不建对象也不需要 team/坐标。之前拿它猜参数崩掉是必然的。**请从候选里删掉。**
2. **`0x63BA8B`（ret 0x18，6 参数）不是 `0x6464C4` 里被分发调用的那个虚函数**。`0x6464C4` 在 `0x6464F9–0x64650D` 对每个 nugget 只 push **4 个参数**再 `call [vft+0xC]`；而 `0x63BA8B` 的调用者只有 `0x6461DC` / `0x64626B`（在 `0x6461F6` 函数里，由 0x64618E 包装）——它是**带 6 参数的内部重载/辅助**，栈清理量对不上，按 0x6464C4 那样 4 参数调它一定炸。
3. **不必再去抓 `0x6464C4` / `0x63BA8B` 的实参**。`0x6464C4` 只是 OCL「按 nugget 列表逐个执行」的外壳，空投落地创建基地车时真正落到的就是 `0x6746D3`。只要复用 `newThing`，不需要猜任何 OCL 上下文指针。
4. `0x4885FA` 不是命令队列（这一点 HANDOFF 已排除，正确）；它仍然可以当**每帧主线程回调**用（挂热键轮询），但创建对象请走 `0x6746D3`。

---

## 7. 还没做的事 / 下一步

- **未做实时创建验证**（没在运行中的游戏里真正执行过上述调用，避免把用户当前这局弄崩）。静态链路 + 空投同路径 + 只读指针核对已足以直接实现。
- 实现热键时建议：
  1. 先只做「固定坐标（从当前选中/任意己方单位读 `+0x38` 的 Coord3D）+ 固定 NOD」的最小闭环，验证不崩、单位可见可选；
  2. 再接入鼠标世界坐标（`Coord3D` 来源：可用游戏自己的鼠标→地形拾取接口，或复用指令系统里保存的落点；这一块尚未定位，是下一个待解点）；
  3. 阵营切换 = 换 `0x6746B9` 的哈希（`0x52935296` / `0x084336F2` / `0x3F4AC723`，Scrin 哈希先实测确认）。
- 热键桩（主线程）请务必：`pushfd/pushad` 保护、`cld`、把 20 字节 `info20` 放在可写内存页、每次触发只造一个（用上升沿/一次性标志防连发）。

---

## 8. 热键实现与实测（2026-12-28 深夜）

脚本：`G:/workbuddy/CnC3ModLoader/spawn_hotkey_mcv.py`

- 钩 `0x7BB1DC`（`8B 47 60 8B 48 10`，每帧主线程，~30 次/秒），壳子里 `GetAsyncKeyState` 轮询：
  **F9=GDIMCV / F10=NODMCV / F11=ScrinMCV**（上升沿触发，一次按键一个）。
- 壳子按 `findTemplateByHash → getDefaultTeam(players[0]) → newThing → setPosition → setOrientation → onCreated` 调用。
- **实测通过**（对运行中的 pid 33680）：模拟按下 F9 后 `SPAWNED count=1 obj=0x6D348720`，读内存确认：
  - 对象类 `.?AVObject@@`，模板指针 `0x0F7EFBE0`（哈希 `0x52935296` = GDIMCV）
  - `+0x38` 坐标 = (3036.435, 1289.359, 150.0)，`+0x44` 朝向 = 0
  - 游戏未崩溃，钩子调用 1830 次/分钟级稳定；`spawn_hotkey.stop` 后原 6 字节已精确恢复
- 坐标来源（临时）：`hotkey_pos.txt`（`x y z`）优先；否则壳子里实时读 **W3DView 的 look-at 地面点 `[0xBE1A28]+0xF0/+0xF4/+0xF8`**（即屏幕中心的准星地面点）。
  ← **鼠标光标位置 → 世界坐标**这一环尚未接通（见 §9）。

## 9. 下一步需要的「鼠标 → 世界坐标」线索（尚未定位）

本次新确认的运行时对象/虚表（只读探针 + RTTI 类型描述符反查得到）：

| 名称 | 全局指针 | 类名(RTTI) | 虚表 |
|---|---|---|---|
| TheTacticalView | `0x00BE1A28` → view 实例 | `W3DView` | `0xAAFBFC`（151 槽） |
| TheTerrainLogic | `0x00BEFBD8` → 实例 | `W3DTerrainLogic` | `0xAADC8C`（29 槽） |
| TheDisplay | `0x00BE19A0` → 实例 | `W3DDisplay` | `0xAAE4D4` |
| TheMouse(疑) | `0x00BE4B00`（本局对象疑似已释放/复用，需再确认） | `W3DMouse` | `0xAADDB4` |

- 类型名反查方法：`.?AV<类名>@@` 字符串前 8 字节即 TypeDescriptor 起始，COL = 指向 TD 的引用 − 12，vtable = 指向 COL 的引用 + 4。
- `W3DTerrainLogic` 虚表槽 20（`0x749988`，2 个 float 栈参，返回 x87 st0）= **地面高度查询 `getGroundHeight(x, y)`**；槽 6（`0x7497F8`，3 参）= 带 layer/flag 的变体。
- `W3DView` 对象 `+0x108` / `+0x10C` 是两个 `CameraClass*`（`CameraClass` 虚表 `0xAC14FC`，对应 WW3D2 相机）。
- `W3DView` 虚表里**没有** Generals 那种 2 参 `screenToTerrain(ICoord2D*, Coord3D*)`（151 槽全扫过）；C&C3 的屏幕拾取大概率在 `InGameUI@Tactical` 的命令翻译代码里（RTTI 有 `CommandTranslator`、`Move@Command@Tactical@InGameUI` 等），或自行用 `CameraClass::Un_Project` + `getGroundHeight` 迭代求交。
