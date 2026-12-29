# C&C3 MOD Loader（命令与征服3 MOD 加载器）

一个面向《命令与征服3：泰伯利亚之战》1.9 / 《凯恩之怒》的轻量 MOD 加载器：从游戏目录直接启动 MOD，不占用 C 盘空间，支持后台无边框游玩、分辨率切换、中英界面，以及单人模式下的基地车热键。

## 功能一览

- **MOD 直启，不占 C 盘**：扫描游戏目录 `mods` 下的 `.skudef`，用 `-modconfig` 直接启动；可选的目录映射（junction）只在需要时把 C 盘单个 `Mods` 路径指向游戏目录，关闭工具不会自动撤销。
- **中英切换**：界面右上角可切换「中文 / English」，设置自动记忆。
- **启动原版**：一键不带 MOD 启动原版 C&C3（`CNC3.exe`）或凯恩之怒（`cnc3ep1.exe`，仅在本机已安装时可用）。
- **分辨率选项**：启动时把所选分辨率写入对应用户数据目录的 `Profiles\*\Options.ini`（默认「保持当前」，不影响正在运行的游戏）。
- **无边框窗口全屏**：铺满屏幕、可后台运行、不置顶、可自由切换其他程序，附带鼠标贴近边缘自动卷屏。
- **基地车热键**（勾选后自动注入）：`F9` = GDI 基地车、`F10` = NOD 基地车、`F11` = Scrin 基地车（`AlienMCV`）。不占用任何支援技能槽、不修改 BIG 文件、跨 MOD 通用，生成在**当前屏幕正中央（镜头中心地面点）**，归属本地玩家。

## 使用说明

1. 首次运行请在「游戏目录」选择实际安装目录（默认 `J:\RedAlert\Command & Conquer 3`），并在「用户数据目录名」选择对应版本：`Command and Conquer 3 Tiberium Wars` 对应 `CNC3.exe`，`Command & Conquer 3 Kane's Wrath` 对应 `cnc3ep1.exe`。
2. 选中列表中的 MOD，双击或点「启动所选 MOD」即可；也可点「启动原版 C&C3 / 启动凯恩之怒」进入无 MOD 游戏。
3. 进入游戏后按 `F9 / F10 / F11` 即可在当前屏幕正中央生成对应阵营基地车（可选中、移动、展开成建造场，功能与正常单位一致）。
4. 设置与日志保存在 `%AppData%\CnC3ModLoader\`：`settings.ini`（选项）与 `loader.log`（运行日志）。出现 `[MCV] hook site bytes mismatch` 时，说明当前游戏进程已注入过热键，重启游戏即可；脚本会随游戏进程退出自动释放。

> **重要声明：基地车热键属于修改/注入范畴，仅限单人遭遇战和战役模式使用，请勿用于多人联机或影响他人游戏。** 该功能仅适用于原版 C&C3 1.9 内核（`cnc3game.dat`）；启动凯恩之怒时会自动跳过注入。

## 实现方式

- **界面与启动**：.NET 8 WinForms（`DpiUnaware` + `AutoScaleMode.None`），通过 Win32 `SetWindowLongW` / `SetWindowPos` 保留客户区尺寸实现无边框铺满；边缘卷屏使用 `keybd_event` 并正确携带 `MapVirtualKey` 扫描码与 `KEYEVENTF_EXTENDEDKEY`。
- **基地车热键（零 Python 依赖）**：`McvHotkeyInjector.cs` 在游戏主进程 `cnc3game.dat` 1.9 的主线程每帧路径 `0x7BB1DC` 写入 6 字节 inline hook，跳入注入页轮询 `GetAsyncKeyState`（从目标进程 32 位 PE 导出表解析地址）。按键上升沿时按引擎原有调用链创建对象：
  ```
  ThingFactory::findTemplateByHash(hash)       0x006746B9
  Player::getDefaultTeam(localPlayer)          0x00497969   // localPlayer = [[0xBE4EE8]+0x1C]
  ThingFactory::newThing(tmpl, team, &zero20, 0) 0x006746D3
  Object::setPosition(obj, &coord)             0x00672B7E   // coord = [TheTacticalView]+0xF0/F4/F8
  Object::setOrientation(obj, 0f)              0x00672C28
  Object::onCreated(obj)                       0x005DED5C
  ```
  全程 `pushfd/pushad/cld` 保护现场，严格匹配各函数 `ret N`，安装/卸载时挂起全部线程并精确恢复原始 6 字节。模板哈希：`GDIMCV 0x52935296`、`NODMCV 0x084336F2`、`AlienMCV 0x30E33C29`。详细逆向过程见 `HOTKEY_MCV_INTEGRATION_GUIDE.md` 与 `FOUND_ThingFactory_newThing.md`。

## 编译

```bat
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

需要 .NET 8 及以上 SDK；目标机器需安装 .NET 8 Desktop Runtime（或改用 `--self-contained true` 发布独立版）。

## 相关文档

- `HOTKEY_MCV_INTEGRATION_GUIDE.md` —— 基地车热键实现原理与集成指南
- `FOUND_ThingFactory_newThing.md` —— 对象创建函数逆向证据
- `MOD_LOCALIZATION_GUIDE.md` —— C&C3 / 凯恩之怒 MOD 汉化流程
- `HANDOFF_GPT6.3ASTRA.md` —— 早期逆向交接记录

## 制作者

- **制作者**：HY4.1flash
- **基地车功能测试与提供者**：蓝色大肥鱼 deepseek4.1 flash
