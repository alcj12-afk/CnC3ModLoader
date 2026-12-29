# C&C3 / 凯恩之怒 MOD 汉化指南

> 适用：SAGE 引擎的 C&C3 1.9 / Kane's Wrath MOD（已实测 KWReloaded 1.91、Tacitus 0.58）。
> 工作目录：`G:\workbuddy\CnC3ModLoader`，全部脚本与备份都在这里。
> 前置依赖：`pyBIG`（`pyBIG.disk_archive.InDiskArchive`、`pyBIG.refpack`），Python 3。

---

## 1. 核心原理（先理解这三条，再动文件）

SAGE 加载一个 MOD 时按 `.skudef` 里的 `add-big` 顺序叠加 BIG 包。汉化要同时解决三个问题：

1. **中文文本来源**：同名 `cnc3.csf` 采用 **「先加载优先」**。把一份含官方简中（约 9175 条）的 `CHS.big` 放在 `add-big` 靠前位置即可提供中文；我们手上的底本是 `J:\RedAlert\Command & Conquer 3\mods\TiberiumEssence1.6\CHS.big`。
2. **MOD 自带英文会盖掉 CSF**：MOD 的 `data\mod.str` 按标签读取，同名标签若在 `mod.str` 里有英文，就优先显示英文；而且 `mod.str` 是**单字节读取，不能直接写 UTF-8 中文**。解决办法是把「已有中文译文」对应的整段 `LABEL:NAME ... End` 从 `mod.str` 删掉，让引擎回退到 `CHS.big` 的 CSF 中文。
3. **字体**：MOD 的 `language.ini` 常强制 Eurostile 等英文字体，中文会显示成方块或空白。必须移除/禁用该字体覆盖（我们的最终方案没有引用 `language.ini`，只靠 `CHS.big` + 删英文段）。

**结论：一个 MOD 的汉化 = `CHS.big`（含官方中文 + 新增译文） + 删掉 `mod.str` 中已翻译段落 + `.skudef` 加 `add-big CHS.big`。** 不改 `static.*`、不改 `mod.manifest`、不加 `modgui.*`。

---

## 2. 关键文件格式

### 2.1 BIG 包
- `BIGF` 头 41 字节：`'BIGF' + size(4) + fileCount(3BE) + headerSize(3BE=40) + dataSize(3BE) + 文件名表`。
- 用 `InDiskArchive(path)` 读写；`read_file('data\\mod.str')` 取原始字节，`edit_file(name, data)` 后 `save(out_path)` 生成新包。
- 注意：部分 BIG 内部条目是 **refpack 压缩**的，取出来若开头不是明文，用 `pyBIG.refpack.decompress(data)` 解压（如 `data\scripts\scripts.ini`）。

### 2.2 CSF v3（`cnc3.csf`）
- 头：`b' FSC'` + `<IIII`(version=3, nLabel, nString, extra) + 4 字节保留 = 24 字节。
- 每条：`b' LBL'` + `<I`(1) + `<I`(nameLen) + name(latin1) + lang(4字节如 `b' RTS'`) + `<I`(utf16字符数) + 编码文本。
- **解码**：v3 必须先把每个字节 `^ 0xFF` 再按 `utf-16le` 解码；v0/v1 直接 `utf-16le`。
  ```python
  txt = bytes(c ^ 0xFF for c in raw).decode('utf-16le', 'replace')  # v3
  ```
- **编码**：`bytes(c ^ 0xFF for c in text.encode('utf-16le'))`。
- 标签名统一转小写做匹配，写回时可用大写；语言标签保持原值（新增条目用 `b' RTS'`）。

### 2.3 `data\mod.str`
段落格式：
```
LABEL:NAME
  "Some English text with \n and \" escapes"
End
```
- 正则：`^([A-Za-z0-9_]+:[A-Za-z0-9_]+)[ \t]*\r?\n$` 开始，`^[ \t]*End[ \t]*\r?\n?$` 结束。
- 去首尾引号、还原 `\n` 与 `\"`；删除段落时必须连 `End` 一起删，不能留下未闭合段落。
- 标签大小写不敏感，比较时统一 `.lower()`。

---

## 3. 标准流程（以新增一个 MOD 为例）

### Step 0：备份
把目标 MOD 的 `*_Misc.big` 和 `*.skudef` 复制到 `G:\workbuddy\CnC3ModLoader\backup\` 并留 `.cnbak` 后缀。`cn_build.py` 依赖这些备份作为干净源，每次都从备份重建，避免重复叠加。

### Step 1：导出待翻文本
编辑 `cn_export.py` 的 `TARGETS`，把键名改成新 MOD 的短名、值改成它的 `*_Misc.big` 文件名，然后运行：

```bat
python cn_export.py
```

产出 `translate\` 下：
- `texts.json`：按英文文本 MD5 前 12 位去重的待翻条目（含 `en`、`category`、`labels`、`mods`）
- `labels_<mod>.json`：该 MOD 的 `label.lower() -> text_id` 映射
- `zh.json`：译文表 `text_id -> 中文`（首次自动建空表）

### Step 2：翻译与术语校准
按需要组合运行（顺序建议 2 → 3 → 4 → 5）：

1. `python cn_translate.py`：Google gtx 机翻，断点续传，已内置代理 `http://192.168.100.1:7893` 和基础术语替换；也可直接人工编辑 `zh.json`。
2. `python cn_official.py`：用 `translate\kw_official.json`（官方《凯恩之怒》简中 CSF 提取）按分类优先级 `NAME > UPGRADENAME > TYPE > UPGRADETYPE > APT/GUI > IDB > DESC` 校准译名。
3. `python cn_polish.py`：统一术语并输出校对报告。
4. `python cn_fix_types.py`：修 `TYPE` 类里 `Strong vs.` 的误译为「克制…」。

**统一译名约定（不要改动）**：
- `MARV` 保留英文（不译「玛尔夫/马夫」）
- `Redeemer` = 救世圣灵（早期曾写「救世主」，以最终 `zh.json` 为准）
- `Avatar` = 圣灵战斗机甲；`Mammoth` = 猛犸
- `Ion Cannon` = 离子加农炮；`Light Obelisk` = 光明石碑
- `Support Powers` = 支援技能；`Harvest Tiberium` = 采集泰伯利亚
- `Strong vs.` = 克制…；`Armor` = 护甲；`Sight` = 视野

### Step 3：构建汉化包并落地
编辑 `cn_build.py` 的 `TARGETS`（`folder` / `big` / `skudef` / `others`）与 `CHS_SRC`，先校验再落地：

```bat
python cn_build.py csf     :: 只统计 CSF 更新/新增条数，不写文件
python cn_build.py all     :: 落地
```

`all` 会做三件事：
1. 以 `CHS_SRC` 的官方中文为底，叠加 `zh.json` 里该 MOD 的译文，生成该 MOD 目录内的 `CHS.big`（`cnc3.csf` v3）。
2. 从 `.cnbak` 备份复制出工作副本，删除 `mod.str` 中所有「中文 CSF 已有标签」或「本 MOD 已翻译标签」的英文段落，写回 `*_Misc.big`。
3. 在 `*.skudef` 第二行插入 `add-big CHS.big`（保留原首行与其余行）。

### Step 4：进游戏验证
- 主菜单、单位/建筑名、 tooltip、简介、支援技能栏是否全中文。
- 若「一半中文一半英文」：检查 `cn_build.py` 输出的「移除段落」数，以及 `labels_<mod>.json` 中被 `zh.json` 命中的比例；没命中的英文段会保留。
- 若中文显示成空白/方块：检查是否错误引入了 `language.ini` 字体覆盖。

---

## 4. 我们踩过的坑（新 MOD 汉化时别重犯）

| 现象 | 根因 | 正确做法 |
|---|---|---|
| 中文入口做不出来 / 中文根本不生效 | 试图用 `language.ini` 或改 `modgui.*` 设字体 | 只加 `CHS.big` + `add-big CHS.big`，别碰 `language.ini` / `modgui.*` |
| 一半中文一半英文 | `mod.str` 里英文段落没删干净，盖住了 CSF | 用 `strip_labeled_blocks` 删除所有已翻译标签段落，标签比较统一 `.lower()` |
| 支援技能栏变空 | 覆盖 `modgui.*` 或 `mod.manifest` | 不要加 `modgui.*`；不要覆盖 `mod.manifest` |
| `Out of memory` / 丢单位 / 闪退 | `SPELLPATCH.big` 覆盖 `static.*`，或最小 MOD 覆盖 `mod.manifest` | 不改 `static.*` / `mod.manifest`；保持基线 skudef 为 `CHS.big` + 原版两个 BIG |
| CSF 中文全乱码 | CSF v3 忘了 `^ 0xFF` 异或 | v3 用 `bytes(c ^ 0xFF for c in raw).decode('utf-16le')` |
| mod.str 写中文后游戏读不出 | `mod.str` 单字节读取，不支持 UTF-8 | 中文一律放 CSF，mod.str 只做「删英文段」 |
| 弹窗出现 `MISSING: 'APT:AutoSaveOverwriteWarning'` 之类的原文标签 | `CHS.big` 底本（TE1.6 9175 条）比官方 1.9 简中少 88 条标签，且第一个 `cnc3.csf` 独占加载、不会与后续 CSF 合并 | `cn_build.py` 已从 `Lang-chinese_s\1.9\patch9.big\cnc3.csf` 补齐这 88 条；注意官方 1.9 CSF 标 `ver=0` 但实际仍用 `^0xFF` 异或，解码时要强制异或 |
| 重复运行构建后英文段越删越多 / 包损坏 | 直接在已改过的 BIG 上再删 | 每次从 `backup\*.cnbak` 干净副本重建 |
| 同名中文不生效 | `add-big` 顺序把含英文的 BIG 放在 `CHS.big` 前面 | `CHS.big` 放在靠前位置（我们的 skudef 放第 2 行，紧跟首行） |

---

## 5. 现有脚本速查

| 脚本 | 用途 |
|---|---|
| `cn_export.py` | 从 `mod.str` 导出去重英文段落 → `texts.json` / `labels_<mod>.json` / `zh.json` |
| `cn_translate.py` | 机翻（经本地代理）+ 断点续传 |
| `cn_official.py` | 用官方简中 CSF (`kw_official.json`) 校准译名 |
| `cn_polish.py` | 全局术语统一 + 校对报告 |
| `cn_fix_types.py` | 修 `Strong vs.` 的类别误译 |
| `cn_build.py` | 生成 `CHS.big`、删 `mod.str` 英文段、写 `add-big CHS.big` |
| `cn_patch.py` | 早期一键应用/还原补丁（`status` / `apply` / `restore`），新 MOD 建议仍以 `cn_build.py` 为准 |
| `translate\zh.json` | 当前全部译文主表（复用到新 MOD 可省大量工作） |
| `translate\kw_official.json` | 官方《凯恩之怒》简中 CSF 提取的权威译名 |

---

## 6. 新 MOD 适配清单

- [ ] 备份新 MOD 的 `*_Misc.big`、*.skudef 到 `backup\`（`.cnbak`）
- [ ] `cn_export.py` 的 `TARGETS` 加入/替换为新 MOD，运行导出
- [ ] 把 `translate\zh.json` 复用，机翻补齐新增英文，跑 `cn_official.py` / `cn_polish.py` / `cn_fix_types.py`
- [ ] `cn_build.py` 的 `TARGETS` 加入/替换为新 MOD，先 `csf` 后 `all`
- [ ] 检查新 MOD 的 `.skudef` 含 `add-big CHS.big`，且没有 `modgui.*` / `language.ini` 覆盖
- [ ] 进游戏实测中文显示、支援技能栏、单位/建筑按钮；确认无 `Out of memory` 或闪退
