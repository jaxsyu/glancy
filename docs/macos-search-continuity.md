# Glancy · macOS 查找连续性复测

2026-12-18 · 本地 `main` 基线 `3952edf` · `fix/macos-search-continuity` 工作区 · 仅阶段 A、B

## 代码审查后复测 · 2026-12-18

以功能分支 `ff83022` 为对照。检查并应用 `Glancy_search_regression_tests.patch`，在原实现上运行新增用例，再修改实现。补丁的 3 条核心断言、表格和代码各 2 条窗口断言全部保留。另加 4 条核心断言，覆盖同时新增标题、保留原第二处、原地改写和不同章节的同文段落。

### 复现与修复

| 场景 | 修改前 | 修改后 |
| --- | --- | --- |
| 查找“维护成本”，删除“维护成本：100 元”，保留“设备维护成本：100 元” | 原第一、第二处都映射到新第一处 | 原第一处无对应，原第二处变为第一处 |
| 删除“设备维护成本”，保留“设备维护成本预算” | 原第一处误选预算段 | 仅显示“共 1 处” |
| 表格末列命中后横滚到最左，纵向滚出再返回 | 0.04 → 583.54 pt | 0.04 → 0 pt，主动查找后 583.46 pt |
| 长代码行末命中后做相同操作 | 0.38 → 946.38 pt | 0.38 → 0 pt，主动查找后 946.12 pt |

核心检查在第一条新增后缀断言处终止。另用同一版 ReaderCore 分别检查两组文本的两个旧命中，确认前缀也会误选。窗口专项原为 27/29，仅两种附件手动横滚后重新挂载失败。表中偏移取自内层文字视图的可见区域左缘，仍要求偏移差小于 1 pt。修复后两种附件都经历了卸载和重挂，计数保持 1/1，外层横向偏移为 0。

- `Document.swift` 以前只反查和原段相同的旧段，可能把另一段原有的命中当作局部改写。现在复用块类型和标题路径规则，优先保留能完整匹配候选段的旧命中。重复原段仍按邻段消歧。原文无标题而新版增加标题时，正向匹配和反查都允许这种变化。
- `MarkdownReader.swift` 在移除视图前通知 `BlockAttachment.swift`。附件只根据内层横向边界判断是否已滚离，离开命中时保存横向偏移，重挂后恢复该偏移。命中仍在视口时继续按新布局定位。主动切换命中清除偏移，附件不保留卸载的视图。

### 自动化结果

同一台 M1 Mac、交流供电及原优化参数。最终普通 Release 和 GlancyBench 可执行文件的 SHA-256 前八位为 `9ecc0c6f`、`2a40721c`。构建与签名验证通过。按文末命令执行两种构建、`Checks`、`PDFChecks`、`continuity`、`functional`、`saves` 和 `stability`。打开与首屏逻辑未改，本次未重新测启动分位数。

核心 39/39，专项窗口 29/29，原有窗口 19/19，连续改稿 8/8，PDF 保护 5/5。5 次改稿从保存到截图完成的上界最大为 196.657 ms，其中原地写 C 为 195.792 ms。

补齐新增标题的判断前，GlancyBench `e5dbf202` 对 5 MiB Markdown 和 500 页 PDF 各完成 100/100 轮。保留一个普通 Markdown 窗口，使用默认回收策略。每 20 轮静置约 3 秒，10 个采样点均无被跟踪的已关闭对象。第 20 轮到第 100 轮的物理占用分别为 35.64 → 39.36 MiB 和 65.30 → 67.41 MiB。最终构建用 `--rounds 20 --checkpoints` 各重跑 20/20 轮，两个静置点均无残留，物理占用分别为 35.44 和 67.16 MiB。两组在关闭约 350 ms 时仍能观察到 ReadingText 或 PassiveView，长期占用上限仍待跟踪。

### 普通 Release 实机操作

1. 在临时 Markdown 文件中将表中两组文字分别写成两个段落。⌘F 输入“维护成本”，首项为 1/2，删除首段并保存。两组都显示“共 1 处”，正文无错误高亮，按 ⌘G 后才高亮剩余项并显示 1/1。原本选中设备段时，删去前段后 2/2 变为 1/1，设备段高亮和查找框焦点保留。
2. 用无标题的第一组文字重复两次，保存时同时删去第一段并在文首添加“# 预算”。原选第一处时只显示总数，原选第二处时保留高亮。
3. 取 `sample.md` 第一节之前的内容和本地图片，末尾追加 65 个短段。表格在 860 pt 查找再缩至 580 pt，代码在窄窗查找。为直接拖动内层滑块，在第 3、4 项的 `open` 命令末尾加 `--args -AppleShowScrollBars Always`，只在对应进程内生效。分别拖到表格经纬度列和代码数字串中段，末尾命中已完全移出视口。正文下滚两屏再滚回，原列和数字串位置保持，滑块停在中段。按 ⌘G 后末尾高亮完整可见。另一次在代码块仍在屏外时按 ⌘G，也能直接返回行尾。
4. 将表格和代码的末尾词均替换为“查找测试词”。每次把命中块拖到中段，滚出再返回仍在中段。⌘G 先从表格 1/2 切到代码 2/2，再循环回表格 1/2，均显示完整高亮。

第 1、3 项使用普通构建 `135cbf50`，补齐新增标题的判断后用 `9ecc0c6f` 验证第 2、4 项。两次普通构建均未检出测试入口。临时文件、截图、日志和补丁文件本身不入库。

---

## 首轮改造记录 · `3952edf` 至 `ff83022`

以下为代码审查前的实现和测试结果。

### 代码核对与修复

| 位置（相对 `apps/macos/`） | 基线行为与本次调整 |
| --- | --- |
| `Sources/Glancy/ReaderWindow.swift` | 窗口管理查找框、焦点和计数。以前提交 Markdown 后再次从输入框取词并禁止跳转。现由阅读器续查，窗口区分查询中、当前序号、仅总数、无匹配。 |
| `Sources/Glancy/MarkdownReader.swift` | 每窗口已有独立的查找队列和代次。以前换文档及重查各清空一次当前项，禁止跳转时没有重新选定命中。现在由此对象统一接收结果，换词、清空、提交新版和关闭均使旧代次失效。阅读锚点和当前命中分开恢复。 |
| `Sources/ReaderCore/Document.swift` | 沿用块、标题路径、邻段和 UTF-16 范围。相同段落按段内范围对应，段内改动时比对命中两侧各至多 12 个 UTF-16 单元。检查旧版重复段落，无法消歧则不选。阅读锚点的章节和比例回退只用于阅读位置。 |
| `Sources/Glancy/BlockAttachment.swift` | 之前只在查找和新挂载时定位，已挂载附件改宽后只改框架。现在挂载和缩窄时从 TextKit 2 重新取选区矩形，只移动本块横向视口。移除排队的重复定位，已横滚离开或另行选字时不追踪旧命中。 |
| `Tests/Checks/main.swift`、`Sources/Glancy/Probe.swift`、`Scripts/followup.py` | 增加核心和真实窗口用例。在 GlancyBench 内暂存后台结果，等换词、换版或重开后再交付，检查过期保护。 |

`FileMonitor` 仍合并写入并在替换后重绑。`ReaderWindow.revision` 校验读取请求，读取失败保留当前内容和查找。成功时在主线程采集当前阅读位置、切换内容、恢复锚点，再异步匹配。关闭先使读取失效，再停止监听、取消查找并清理视图。同路径重开得到新的窗口和阅读器。

### 自动化

Apple M1、8 GiB、macOS 15.8.4、交流供电、Swift 5.8.1、SDK 13.3。沿用 `-O -whole-module-optimization` 和 C `-O3 -DNDEBUG`。构建脚本签名验证通过。普通和专用构建的可执行文件 SHA-256 前八位分别为 `5ac7e028`、`35b6cea4`，基线为 `5df8e441`、`a0c823c6`。

基线核心检查和窗口检查均为 19/19。仅增加观测能力后，第一批专项检查 17 项中 8 项失败。下表横向偏移单位为 pt，依据实际选区矩形与可见区域核对。

| 操作 | 修复前 | 修复后 |
| --- | --- | --- |
| 唯一命中后在文首插入无关段落 | 0/1 | 1/1，顶段、选区、查找焦点保留 |
| 乙项为第二处，再在文首新增丙项 | 0/3 | 3/3，乙项段内位置不变 |
| 删除乙项，再向前查找，最后删除所有命中 | 0/2，从文首跳转，0/0 | 共 2 处，从视口继续选中甲项，无匹配 |
| 表格先查后缩窄，860 → 580 | 289 → 289，末列不可见 | 283.5 → 563.5，完整可见 |
| 长代码先查后缩窄，860 → 580 | 656.5 → 656.5，末尾不可见 | 646.1 → 926.1，完整可见 |

- 核心 32/32，含重复段落、原项被删、段内新增、表格、代码及表情字符。
- 专项窗口 25/25，含用户改选、滚离后保存、两个块分别先查后缩与先缩后查、非目标块不横移、滚出再挂载、手动横滚、迟到查询、清空、旧版本、关闭查找与读取中的窗口并重开、双窗口隔离。
- 原有窗口 19/19，PDF 保护 5/5。连续改稿 8/8，原地写 C 至窗口截图完成为 194.083 ms，五次改稿最大 210.126 ms，均在 1 秒内。
- GlancyBench 从 Launch Services 投递到可滚动且窗口截图字形对比度达标，每组 30 次取升序第 29 项。与[收尾组](macos-poc-closeout.md)机器、电源模式和样本一致。最终构建 Markdown 冷启动 336.624 ms、热打开 137.523 ms、PDF 冷启动 329.986 ms，本组均无超标。单组结果不足以关闭 PERF-01。

### 长文循环

专用构建 `7341b642` 完成 5 MiB Markdown 和 500 页 PDF 各 100/100 轮，保留一个 Markdown 窗口，使用默认回收策略。此后仅调整实时拖动时非目标附件的位置保持，未重跑长文循环。查找到末尾并定位的中位耗时分别为 91.282 和 142.011 ms。

| 关闭后静置 3 秒 | 20 轮 | 40 轮 | 60 轮 | 80 轮 | 100 轮 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Markdown 物理占用 / RSS（MiB） | 34.97 / 268.12 | 35.16 / 304.19 | 35.02 / 230.77 | 38.27 / 246.09 | 38.32 / 253.94 |
| PDF 物理占用 / RSS（MiB） | 56.46 / 179.02 | 62.16 / 169.08 | 64.61 / 163.06 | 65.05 / 168.09 | 64.03 / 167.73 |

逐轮关闭后约 350 ms 仍能看到一个 ReadingText 或 PassiveView。另在关闭后 3.005–3.008 秒采样，10 个静置点均无被跟踪的已关闭对象。两组末轮堆中各有一个 ReaderWindow、MarkdownReader 和 ReadingText，符合常驻窗口数量。默认堆已分配量分别从 11.1 增至 11.7 MiB、从 10.8 增至 10.9 MiB。RSS 高于收尾组且有波动，物理占用未超过收尾组对应静置点，长期上限仍待跟踪。

### 普通 Release

用系统界面操作普通应用，改稿仅写临时副本。基线实测唯一命中刷新变 0/1，先查表格末列再拖窄时 1/1 仍在但末列被裁掉。

1. ⌘F 输入“维护成本”，在文首插入“无关内容”并另起一段保存。仍为 1/1，“阅读测试”和“成本估算”留在视口，命中高亮，输入框保留焦点。
2. Esc 后换成双命中内容，⌘F 查找，⌘G 到乙项。文首另起一段插入“丙项维护成本”，2/2 变 3/3，仍高亮乙项。删去乙项显示“共 2 处”，没有改选，⇧⌘G、⌘G 分别显示 1/2、2/2。删除所有命中显示“无匹配”，查找框仍有焦点。
3. 分别在 860 pt 查“表格末列值”和“代码末尾词”，拖动右边缘至 580 pt，无须按 ⌘G 即可看到完整高亮。连续拖动曾使相邻代码块行首偏移，修正后行首和左边距均保留。手动下滚两屏后滚动条位置保持不变，滚回后代码尾部仍可见。
4. 普通应用的探针符号、环境键与截图入口检查均无命中，带三项测试环境变量启动和退出后，临时目录根层未生成探针 JSON 或 PNG。专用构建能检出探针。

## 复测命令

从 `apps/macos` 运行，沿用已有的 `fixtures`。以下用 `T` 代替本次临时目录。最后一次复跑将 `continuity`、`functional`、`saves`、`startup` 输出至 `$T/final/` 下同名目录。普通窗口使用 `sample.md` 的表格、代码及本地图片，前置“阅读测试”标题和测试段落，后附可滚动正文。

```sh
T=$(mktemp -d /private/tmp/glancy-bench-XXXXXXXX)
./Scripts/build.sh
.build/release/Checks
./Scripts/build.sh --bench
/usr/bin/python3 -B Scripts/followup_fixtures.py "$T/ui"
swiftc -O -whole-module-optimization -module-cache-path .build/modules \
  Sources/Glancy/PDFReader.swift Tests/PDFChecks/main.swift -o .build/PDFChecks
.build/PDFChecks "$T/ui"
unset GLANCY_BENCH_NO_RELIEF
/usr/bin/python3 -B Scripts/followup.py continuity --out "$T/continuity"
/usr/bin/python3 -B Scripts/bench.py functional --out "$T/functional"
/usr/bin/python3 -B Scripts/followup.py saves --out "$T/saves"
/usr/bin/python3 -B Scripts/bench.py startup --out "$T/startup"
/usr/bin/python3 -B Scripts/bench.py stability --rounds 100 --checkpoints --out "$T/memory"
for f in out/Glancy*.app/Contents/MacOS/Glancy; do
  shasum -a 256 "$f"
  nm "$f" | grep -E 'Glancy5Probe|makeSignalSource| _signal$|_CGWindowListCreateImage|interceptResult' | wc -l
  strings "$f" | grep -E 'GLANCY_BENCH|window sample|GLANCY_TRACE|interceptResult|otherOffsets|scrollLeft$' || true
done
```

普通模式复测时在同一终端执行以下命令。改稿时只编辑 `$T/data/unique.md`。

```sh
mkdir -p "$T/data"
cp fixtures/sample.png "$T/data/"
/usr/bin/python3 -B - "$T/data" <<'PY'
from pathlib import Path
import sys
p = Path(sys.argv[1])
body = Path("fixtures/sample.md").read_text().split("## 第1节")[0]
body += "".join(f"\n第{i}段 观测记录。\n" for i in range(48))
for name, text in [("unique", "成本估算 · 维护成本"), ("twice", "甲项维护成本，乙项维护成本")]:
    (p / f"{name}.md").write_text("# 阅读测试\n\n" + text + "\n\n" + body)
PY
open -n -a "$PWD/out/Glancy.app" --env "GLANCY_BENCH_DIR=$T" \
  --env GLANCY_TRACE=1 --env GLANCY_BENCH_NO_RELIEF=1 "$T/data/unique.md"
```
