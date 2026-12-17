# Glancy · macOS 原生验证结果

2026-12-18 · `poc/macos-native` · 实测源码 `16d0eb9` · [验收方案](Glancy_macOS_PoC.md)

**Markdown 建议有条件进入下一阶段。** Swift Markdown、只读 NSTextView 与 TextKit 2 能承载连续正文，跨附件复制、查找及外部改稿定位均可用。最终构建热打开 P95 达标，余量只有 6.2 ms，30 次中有一次耗时 192.4 ms。保留原生路线，下一阶段先控制热打开波动和长文内存，再扩展排版。

**PDF 建议进入下一阶段。** PDFKit 满足固定样本的首屏速度、跳页、查找和复制要求。当前仅适用于被动阅读，遇到表单或打开动作会拒绝整个文件，普通批注也不会显示。需要先扩大真实文档的兼容性测试，再决定发布范围。

## 实机与交付

- Apple M1，8 GiB，macOS 15.8.4（24H326），arm64。各组使用交流电，交流电配置下低电量模式为 0。测试沿用本机电源设置。
- Apple Swift 5.8.1、macOS 13.3 SDK、Git 2.39.2、系统 Python 3.9.6。仅安装 Command Line Tools。此机的 SwiftPM 查找 Xcode 平台路径失败，使用 [构建脚本](../apps/macos/Scripts/build.sh) 直接执行 clang 和 swiftc，Swift 开启 `-O -whole-module-optimization`，C 开启 `-O3 -DNDEBUG`。固定 swift-markdown 和 swift-cmark 0.3.0，校验各自的 Git 提交。
- 本机构建产物位于 `apps/macos/out/Glancy.app`。arm64，本地 ad hoc 签名，通过 codesign 校验。部署目标为 macOS 13，实际只测 15.8.4。可执行文件 SHA-256 为 `8597a90128c3bce4c81afecf6c224a8618445ec5d91607d6f70903c8afa423f2`。
- 应用、依赖缓存和生成样本保留在本机，Git 保存源码、构建与复测脚本、窗口截图和逐轮记录。没有远程推送。首次获取依赖需要联网，应用阅读时离线运行。

## 首屏与刷新

| 项目 | 轮数 | 目标 | 中位数 | P95 | 最慢 | 目标余量 | 峰值 RSS |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Markdown 冷启动 | 30 | ≤ 500 ms | 320.1 ms | 337.1 ms | 339.1 ms | 162.9 ms | 87.0 MiB |
| Markdown 热打开 | 30 | ≤ 150 ms | 133.5 ms | 143.8 ms | 192.4 ms | 6.2 ms | 145.4 MiB |
| PDF 冷启动 | 30 | ≤ 800 ms | 309.8 ms | 327.0 ms | 337.4 ms | 473.0 ms | 94.8 MiB |

100 KiB Markdown 连续改稿实测一次，最后一次原子替换后 **194.2 ms** 观察到更新画面，比 1 秒目标快 805.8 ms。再等 250 ms 检查版本号、锚点和查找框焦点，均符合预期。该值是单次功能场景耗时。

### 计时方法与可复核性

1. [生成器](../apps/macos/Scripts/Fixtures.swift) 创建两份各 102,400 字节的同内容异路径中英文 Markdown，含宽表格、长代码行和本地 PNG。50 页 PDF 为 10,460,476 字节，含真实可搜索文字和固定种子的栅格数据。长文为 5,242,880 字节 Markdown 和 500 页、4,027,347 字节 PDF。样本散列见原始数据首行。Core Graphics 重生成 PDF 时元数据可能变化。
2. [外部驱动](../apps/macos/Scripts/bench.py) 在发起 `/usr/bin/open -g -a` 前读取 Mach 单调时钟，含启动 open、Launch Services 分发和应用处理。冷启动每轮等待旧进程退出，以新 PID 打开，保留系统缓存。热打开保留一个窗口，第二个窗口每轮关闭，30 轮同一 PID。没有更改默认处理程序。
3. [探针](../apps/macos/Sources/Glancy/Probe.swift) 只在测试环境变量启用时工作。确认窗口已显示、文档可滚动，Markdown 已完成正文绘制或 PDF 当前页有效。从 WindowServer 读取本应用测试窗口合成图，在正文区域检测字形边缘，满足条件后记录 `observed`。每行相邻灰度差大于 65 的位置至少有 22 个才计入。这个判据针对固定样本，不能独立判断任意页面的可读性。查看了[正文](data/macos/markdown.png)和[PDF 首页](data/macos/pdf.png)并用[系统日志](data/macos/startup.log)核对了全部 90 对应用及窗口采样标记。系统日志与探针共用时钟，包含窗口取样开销。没有逐帧测量物理显示器。
4. 三组分别把 `(observed - sent) / 1e6` 升序排序，取第 29 项。保留超时和异常，未剔除慢样本。热打开最慢为第 23 次，从发出请求到应用开始安排读取占 131.3 ms，该阶段中位数为 70.2 ms，读取与准备内容中位数为 10.4 ms。建议下次在 AppDelegate 接收事件时增设时间标记，区分系统分发和应用初始化开销。

## 功能验收

[核心检查](data/macos/core.txt) 16 项和[窗口及文件检查](data/macos/release.jsonl) 19 项均通过。窗口测试通过 Launch Services 打开实际应用，选择、查找和跳页调用窗口逻辑。另在普通模式用键盘复测查找。

| 项目 | 证据与限制 |
| --- | --- |
| 开窗 | `.md`、`.markdown`、`.pdf` 均直达正文。重复打开同一路径窗口编号不变，打开 PDF 后有两个独立窗口。使用 Viewer 和 Alternate 声明。未操作 Finder 的“全部更改”。 |
| 排版 | 中英文标题、段落、列表、引用及相对路径 PNG 可见，远程图只保留占位符。表格加载前后 `textLayoutManager != nil` 均为真。正文和可视区均宽 860 pt。 |
| 搜索和复制 | [表格末列](data/macos/table.png)和[代码末尾](data/macos/code.png)分别横移 289 和 656.5 pt，只有对应块滚动。连续换词后只有新词命中。跨段、跨表格和整块代码都通过独立剪贴板回读，表格为制表符分隔，代码保留缩进。⌘F、⌘G、⇧⌘G 实测计数从 1/2 到 2/2 再返回 1/2。 |
| 外部更新 | 第三节短暂写空仍显示旧版并提示。前插两节，间隔约 40 ms 连续原子替换两次，只显示一个新版本。[原段落仍在顶部](data/macos/refresh.png)，查找框保持焦点。删除段落后回到第三节标题，删除章节后阅读比例从 22.41% 恢复到 22.52%。无效 UTF-8 保留旧版并提示，恢复有效内容后继续加载。检查点未见白屏，未逐帧排除瞬时闪烁。 |
| PDF | 连续纵向阅读、放大及跳到第 42 页通过。查找[维护成本](data/macos/page42.png)后复制出 `72846`。关闭 PDF 后 Markdown 仍在原段。 |
| 只读及离线边界 | 在 0555 目录中打开 0444 的 Markdown 和 PDF，核对全部文件名、SHA-256、字节数及纳秒修改时间，前后一致。改稿只用临时副本。Markdown 不解释 HTML 或执行脚本，图片限制为本地相对路径位图。带 OpenAction 的测试 PDF 被拒绝。未做恶意文件安全审计。 |

## 长文与资源使用

每组保留同一普通 Markdown 窗口，另开长文，查找末尾唯一词并跳转，再关闭新窗口。Markdown 核对选区与视口相交并到达文末，PDF 核对选择和第 500 页。关闭 350 ms 后采样，末轮再等 3 秒。保留窗口用于区分应用退出与文档资源释放。

| 样本 | 完成 | 最慢打开 | 最慢查找及跳转 | 峰值 RSS | 峰值物理占用 | 末轮关闭后物理占用 | 再等 3 秒 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 5 MiB Markdown | 20/20 | 333.0 ms | 97.0 ms | 292.7 MiB | 88.4 MiB | 58.5 MiB | 35.2 MiB |
| 500 页 PDF | 20/20 | 181.2 ms | 147.8 ms | 179.9 MiB | 122.5 MiB | 63.6 MiB | 54.0 MiB |

- 两组无崩溃或整窗卡死。查找、跳转及关闭后的主线程状态请求最长分别为 8.0 和 8.2 ms。采样没有覆盖每一帧，不能据此判断滚动帧率。
- 两组后十轮的物理占用没有持续单向增长。Markdown 的 RSS 仍明显波动，从首轮 145.0 MiB 到第 19 轮 281.8 MiB，末轮回落至 250.4 MiB，空闲 3 秒仍为 248.2 MiB。PDF 的 RSS 从 114.7 增至 174.8 MiB，后十轮增长 2.5 MiB。两组空闲 3 秒后，探针记录的已关闭控制器、窗口、阅读视图和 PDF 文档均无存活对象。**本次通过 20 轮功能与响应性检查，内存结论限于本次样本，不能据此排除更长会话的增长。**
- RSS 峰值取 `getrusage` 的进程高水位，逐轮 RSS 取 `ps`。物理占用取 `TASK_VM_INFO.phys_footprint`，峰值取 `ledger_phys_footprint_peak`。RSS 包含共享及可回收页。开发阶段另跟踪 35 轮，[vmmap 摘录](data/macos/allocator.txt)显示第 20 轮默认堆驻留 225.7 MiB，已分配 11.6 MiB。仅看 RSS 无法认定泄漏。
- 单开普通样本，稳定 2 秒后测 5 秒进程 CPU 时间差，折算为单核占比。Markdown 为 0.094%，RSS 98.1 MiB。PDF 为 0.093%，RSS 74.0 MiB。采样含状态查询开销。

## 优化、失败与剩余风险

每行使用独立的 30 次测试，单位为 ms，最后一行对应交付二进制文件。各版本有多处调整，表中差异不能归因于单个改动。

| 构建与逐次记录 | Markdown 冷启动 P95 | 热打开 P95 | PDF 冷启动 P95 |
| --- | ---: | ---: | ---: |
| [首次完整运行](data/macos/initial.jsonl) | 356.313 | 159.928 | 345.652 |
| [并行读文件、内容就绪后显示窗口](data/macos/parallel.jsonl) | 351.593 | 145.431 | 336.495 |
| [大文档关闭后释放可回收页](data/macos/memory.jsonl) | 346.266 | 154.159 | 334.013 |
| [提前读取、关闭窗口动画](data/macos/before-attachment.jsonl) | 348.063 | 147.274 | 332.323 |
| [修复可见附件绑定，最终版](data/macos/release.jsonl) | **337.126** | **143.830** | **326.978** |

- **热打开**。首轮超过目标 9.928 ms，中间一次超过 4.159 ms。按下方 `startup` 复测，保留全部慢样本。优先拆分系统投递与窗口初始化时间，在相同机器上重复多组测试。当前余量不足以承诺任意负载下均达标。
- **监听**。首次在桌面样本目录同步打开父目录时阻塞，系统采样定位到主线程 `FileMonitor.watch → open`。已改为后台仅监听所选文件，遇替换按原路径重绑。排除属性事件曾漏报写空，现用文件长度、修改时间和权限过滤无关事件。测试工具也修复了临时目录别名导致的超时。[两次中断记录](data/macos/diagnostics.jsonl)保留在案。
- **附件**。系统自动显示曾出现通用文件图标，改用 TextKit 2 的附件矩形显式挂载 NSScrollView。普通模式中曾出现正文前后跳转后查找末列只更新计数的问题。已取消自动与手动并行挂载，只更新可见实例，并在自动和普通窗口按相同顺序复测。复杂表格、重复标题和大量附件的最坏情况未验证。
- **长文**。首轮 Markdown 关闭后 RSS 从 162.6 升至 315.5 MiB。可用 `stability` 重现工作负载。现显式拆除文本存储，并在超过一百万 UTF-16 单元的文档关闭后异步请求默认分配器回收空闲页。建议再跑 100 轮，跟踪末段物理占用及对象存活，评估回收成本。全量构造属性字符串、逐个定位附件仍有优化空间。
- **适用边界**。未验证其他 macOS 版本、Intel、完整 Xcode 下的 SwiftPM 构建、分发签名和公证。Finder 的“打开方式”菜单未逐项手点，实测覆盖其底层 Launch Services 打开路径。可在目标机器按下方步骤复测，再通过 Finder 选取样本检查菜单及默认应用。项目未添加编辑、OCR、跨会话历史、Mermaid 或公式渲染。

## 代码去留

| 建议 | 位置 | 原因与操作 |
| --- | --- | --- |
| 直接复用 | [Document.swift](../apps/macos/Sources/ReaderCore/Document.swift) 的块模型、UTF-16 位置映射、查找及纯文本复制，[FileMonitor.swift](../apps/macos/Sources/ReaderCore/FileMonitor.swift) 的原路径重绑 | 与界面分离，核心行为有自动检查。保留样本、只读测试和回归脚本。 |
| 直接复用 | [main.swift](../apps/macos/Sources/Glancy/main.swift) 的窗口去重，[PDFReader.swift](../apps/macos/Sources/Glancy/PDFReader.swift) 的翻页、缩放、异步查找和复制 | 已通过多窗口、50 页和 500 页样本。 |
| 重构 | [MarkdownReader.swift](../apps/macos/Sources/Glancy/MarkdownReader.swift)、[BlockAttachment.swift](../apps/macos/Sources/Glancy/BlockAttachment.swift)、[MarkdownStyle.swift](../apps/macos/Sources/Glancy/MarkdownStyle.swift) | 用视口范围索引缩小附件遍历，补齐换行、缩放和尺寸变化测试。对重复标题与同文段落采用标题层级及邻段上下文消歧。 |
| 重构 | [ReaderWindow.swift](../apps/macos/Sources/Glancy/ReaderWindow.swift) 与 PassivePDF | 分离加载协调和窗口控件。当前对 PDF 的拒绝范围偏宽，应先建兼容性用例，再评估保留静态批注的安全路径。 |
| 从发布包移除 | Probe、SIGUSR1 测试命令、窗口采样和测试状态字段 | 本版用环境变量开启，日常启动不安装探针。正式发布改用测试构建条件隔离。评估后移除固定延时的分配器回收策略。 |

## 构建、复测与数据校验

以下构建命令对应首轮源码 `16d0eb9`。当前基线将探针单独编译，运行窗口测试前需执行 `./Scripts/build.sh --bench`，详见[收尾报告](macos-poc-closeout.md)。

在仓库根目录执行。首次构建拉取依赖。先退出其他 Glancy 实例，防止 Launch Services 把热打开送到别的进程。复测会自动生成临时目录、反复打开和关闭本应用窗口，全程无需改变系统默认应用。

```sh
cd apps/macos
./Scripts/build.sh
.build/release/Checks
./Scripts/fixtures.sh
codesign --verify --deep --strict out/Glancy.app
open -a "$PWD/out/Glancy.app" "$PWD/fixtures/sample.md" "$PWD/fixtures/sample.pdf"
```

手动体验后按 ⌘Q 退出，再执行完整测试。可将 `all` 改为 `functional`、`startup`、`idle` 或 `stability` 单独运行。延长稳定性测试可加 `--rounds 100`，每次使用新输出目录。

```sh
run="out/retest-$(date +%Y%m%d-%H%M%S)"
/usr/bin/python3 Scripts/bench.py all --out "$run"
/usr/bin/python3 Scripts/summary.py "$run/raw.jsonl"
/usr/bin/log show --last 10m --style compact --predicate 'subsystem == "org.glancy.reader"' > "$run/system.log"
/usr/bin/python3 Scripts/trace.py "$run/raw.jsonl" "$run/system.log" > "$run/startup.log"
```

仅复算本次交付数据可执行以下命令。原始文件每行是一个 JSON 对象，时间字段为单调时钟纳秒，内存字段为字节。

```sh
data=../../docs/data/macos
/usr/bin/python3 Scripts/summary.py "$data/release.jsonl"
/usr/bin/python3 Scripts/trace.py "$data/release.jsonl" "$data/startup.log" | wc -l
```

最后一条应输出 180 行，对应 90 次打开，每次一对时间标记。
