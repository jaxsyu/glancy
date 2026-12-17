# Glancy · macOS 原型合并前整理

2026-12-18 · `poc/macos-native` · 源码 `db0aef7` · [证据目录](data/macos-closeout/)

**建议维护者确认后合并为开发基线，保留两项风险。** 未发现普通构建测试入口、原件改写或新增交互回归。Markdown 静置物理占用连续上升，尚无足够证据确认可复现的资源累积。测试构建热打开本次超标，性能目标仍未稳定满足。

整理前 `4dea8c9` 相对补测源码 `1531dbc` 仅改文档和证据。相对 `main`（`bcbe76c`）共 88 个文件，涉及 macOS 工程、README、两轮报告和数据，`main` 是本分支祖先。保留两轮原始证据及两份未跟踪任务书，未合并或推送。

## 构建与回归

Apple M1，8 GiB，macOS 15.8.4，Swift 5.8.1，SDK 13.3，交流电。两个构建均使用 Swift `-O -whole-module-optimization` 和 C `-O3 -DNDEBUG`。[二进制标识、签名及符号比对](data/macos-closeout/builds.txt)。

- **普通 Release** · `Glancy.app`（`5df8e441`）。编译时排除 Probe、SIGUSR1、截图和回收试验开关。进程确实收到三项测试变量，无探针输出。[普通界面](data/macos-closeout/release-ui.md)用 ⌘O 分别打开 .md、.markdown、.pdf，跨表格拖选、复制到纯文本、末列及代码查找通过。
- **专用优化构建** · `GlancyBench.app`（`a0c823c6`）。只有 `--bench` 定义 `GLANCY_BENCH`，独立 bundle ID，不注册文件类型。[窗口检查](data/macos-closeout/functional.jsonl) 19/19，包括只读目录前后对比。[核心](data/macos-closeout/core.txt) 19/19，[PDF 保护](data/macos-closeout/pdf.txt) 5/5，未改 PDF 策略。
- **局部刷新** · [改稿检查](data/macos-closeout/saves.jsonl) 8/8。首开仍需正文绘制、可滚动和窗口字形对比度。局部更新单独发出 `updated`，不再要求局部改字触发 `ReadingText.draw`。原地写 C 时 `drawCalled=false`，核对标识的可见矩形和[窗口图](data/macos-closeout/C.png)均为 VISIBLE C。178.680 ms 是截取完成的时间上界。查找框持续聚焦，实际调用 AppKit 下翻、上翻，顶段由 3-6 到 4-2 再回 3-6。
- **启动基线** · 测试构建各 30 次升序第 29 项，Markdown 冷 345.579 ms、PDF 冷 396.508 ms 通过。Markdown 热 **169.394 ms，未达 150 ms 目标**。保留[全部样本](data/macos-closeout/startup.jsonl)和[180 条匹配标记](data/macos-closeout/startup.log)。这些时间不用于宣称普通 Release 的启动速度。

## 长文关闭后 3 秒

测试构建沿用默认回收策略，保留一个普通窗口。5 MiB Markdown 与 500 页 PDF 各完成 100/100 轮打开、查找、跳转和关闭。表中仅使用[独立静置点](data/macos-closeout/checkpoints.jsonl)，每次从关闭确认开始计时，均在 3.005–3.008 秒取样，10 次跟踪的已关闭对象均为 0。[逐轮 350 ms 记录](data/macos-closeout/memory.jsonl)另存。

| 轮次 | Markdown 物理 / RSS（MiB） | 状态往返（ms） | PDF 物理 / RSS（MiB） | 状态往返（ms） |
| --- | ---: | ---: | ---: | ---: |
| 20 | 38.03 / 114.27 | 7.84 | 61.39 / 123.61 | 7.64 |
| 40 | 39.11 / 176.59 | 6.72 | 66.80 / 85.62 | 7.30 |
| 60 | 48.88 / 176.27 | 7.69 | 69.85 / 56.39 | 8.05 |
| 80 | 50.77 / 55.78 | 8.62 | 71.72 / 95.17 | 7.39 |
| 100 | 51.64 / 154.28 | 8.22 | 69.39 / 116.95 | 5.75 |

Markdown 物理占用增加约 13.6 MiB，PDF 末段回落。[vmmap](data/macos-closeout/allocator.txt) 中 Markdown 默认堆已分配量依次为 11.0、11.8、12.8、11.9、13.0 MiB，碎片量从 12.1 增至 21.3 MiB。[末轮堆](data/macos-closeout/live.txt)两组各有一个 ReaderWindow 和 ReadingText，与常驻窗口一致。[主线程栈](data/macos-closeout/stacks.txt)均在等待事件。只测一组，未开启历史分配栈记录，无法确认增长来源及长期上限。未据 RSS 波动调整回收策略。

## 正式开发清单

后续状态、复现方法与建议验收条件见[技术债清单](TECH_DEBT.md)。

| 现象 | 复现步骤与用户影响 |
| --- | --- |
| 刷新后 0/1 | ⌘F 找到 Field notes，外部保存仍含该词的副本。高亮清除，用户需按 ⌘G 重新选中命中项。 |
| PDF 整份拒绝 | 打开下方生成的 `form.pdf` 或 `action.pdf`。即使只是 FirstPage 打开动作，正文也不可读。后续兼容工作须保留主动内容保护。 |
| 热打开余量不足 | 由启动脚本保留一个 Markdown 窗口，反复开关第二个 100 KiB 文件。补测最小余量 1.327 ms，本轮 7/30 超线，用户可能感到偶发延迟。第 19 次投递 90.617 ms、应用调度 0.979 ms、准备 11.888 ms、显示 65.909 ms。 |
| 先查找再缩窄窗口 | 先查表格末列，再从 860 pt 缩至约 580 pt，已有命中移出视口。⌘G 可恢复。旧版源码对照也复现。 |

## 复测

普通窗口及二进制检查见[操作记录](data/macos-closeout/release-ui.md)。保留原有样本，测试使用临时副本。以下命令从仓库根目录执行。

```sh
cd apps/macos
Scripts/build.sh
Scripts/build.sh --bench
.build/release/Checks
test -f fixtures/long.pdf || Scripts/fixtures.sh
R=$(mktemp -d "$PWD/out/closeout-XXXXXXXX")
/usr/bin/python3 -B Scripts/followup_fixtures.py "$R/ui"
swiftc -O -whole-module-optimization -module-cache-path .build/modules \
  Sources/Glancy/PDFReader.swift Tests/PDFChecks/main.swift -o .build/PDFChecks
.build/PDFChecks "$R/ui"
unset GLANCY_BENCH_NO_RELIEF
/usr/bin/python3 -B Scripts/followup.py saves --out "$R/saves"
/usr/bin/python3 -B Scripts/bench.py functional --out "$R/functional"
/usr/bin/python3 -B Scripts/bench.py startup --out "$R/startup"
/usr/bin/python3 -B Scripts/bench.py stability --rounds 100 --checkpoints --out "$R/memory"
```
