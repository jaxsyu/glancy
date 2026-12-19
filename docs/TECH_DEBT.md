# Glancy · macOS 技术债

[技术验证总结](reports/macos-validation.md)中的 MD-01、MD-02 已通过[首轮改造复测](reports/macos-search-continuity.md)。MD-03、PDF-01、PERF-01、MEM-01 和阶段 C 发现的 MEM-02 继续跟踪。外部保存仅操作临时副本。

## MD-01 · 外部刷新后查找计数变成 0/1

- **已解决。** 原复现步骤如下。用普通 Release 打开 `sample.md` 的副本，⌘F 搜索 `Field notes`。保持查找框焦点，在文件开头插入标题并保存，保留原命中词。计数由 1/1 变为 0/1，高亮消失，按 ⌘G 可恢复。[复测结果](reports/macos-search-continuity.md)
- **回归要求。** 原命中仍存在时，计数、高亮与当前命中一致。原命中被删除时更新计数，保留阅读锚点和焦点，前后跳转正常。

## MD-02 · 缩窄窗口后表格命中移出视口

- **已解决。** 原复现步骤如下。在约 860 pt 宽的普通窗口中搜索 `表格末列值`，再缩至约 580 pt。计数仍为 1/1，但末列不可见，按 ⌘G 可恢复。`1531dbc` 对照版有相同行为。[界面记录](https://github.com/jaxsyu/glancy/blob/49fae688456d50c101e868e8716db3affa1956e4/docs/data/macos-closeout/release-ui.md)
- **回归要求。** 分别检查先查找再缩窄、先缩窄再查找。表格末列和长代码尾部的命中在调整宽度及滚出再滚回后仍可见，正文不出现横向滚动。

## MD-03 · Markdown 首次外部刷新时顶部标题上移约 17 pt

- **复现方式。** 按[普通 Release 实机验证](reports/macos-search-continuity.md#普通-release-实机验证)准备含宽表格的临时副本。在约 580 pt 宽的窗口中停留在文首，查找“表格末列值”，把表格横向拖回降雨量列。记录首个标题与正文视口上缘的距离。在文末追加一段无关文字并替换原文件。首次刷新后标题仍可见，但向上移动约 17 pt，表格横向位置保持不变。
- **可能原因。** 阅读锚点记录了顶部块和滚动比例，未记录块相对视口的纵向偏移。首屏文本容器的顶部内边距为 20 pt，刷新时 `MarkdownReader.position(_:)` 将块首字符对齐到距视口上缘 3 pt 的位置。两者相差 17 pt，与观察值一致，仍需测量刷新前后的实际坐标确认。
- **验收标准。** 窗口宽度、字号和标题前内容不变时，分别用原地写入和文件替换触发首次及后续刷新。布局稳定后，标题相对正文视口上缘的纵向偏移与首次保存前相差不超过 1 pt，连续保存无累积漂移。查找焦点、计数和用户选择的表格横向位置保持不变。

## PDF-01 · 表单和打开动作导致整份 PDF 被拒绝

- **已确认的兼容性限制。** 用 `Scripts/followup_fixtures.py` 生成并打开 `form.pdf`、`action.pdf`。即使表单只有一个文本框，或打开动作仅为 `FirstPage`，正文也无法阅读。[保护检查](https://github.com/jaxsyu/glancy/blob/49fae688456d50c101e868e8716db3affa1956e4/docs/data/macos-closeout/pdf.txt) · [样本生成脚本](../apps/macos/Scripts/followup_fixtures.py)
- **验收建议。** 先明确可被动展示的范围，分别检查正文、表单值和静态高亮。保留主动内容保护，不执行脚本或动作。无法安全展示的文件继续拒绝并说明原因。

## PERF-01 · Markdown 热打开未稳定达到目标

- **已测超标。** M1、8 GiB、交流供电，专用优化构建保留一个 Markdown 窗口，用 `bench.py startup` 反复打开和关闭第二份 100 KiB 文档。收尾组 30 次有 7 次超过 150 ms，升序第 29 项为 169.394 ms。用户可能感到偶发延迟。普通 Release 未单独计时。[逐次数据](../apps/macos/Tests/Baselines/startup.csv) · [系统标记](https://github.com/jaxsyu/glancy/blob/49fae688456d50c101e868e8716db3affa1956e4/docs/data/macos-closeout/startup.log)
- **阶段 C。** 主组 P95 为 140.778 ms，额外三组中第一组 150.294 ms，仍未稳定达标。[同机性能对比](reports/macos-search-continuity.md#同机性能对比)
- **D4.1 打开协调复测。** 同机 GlancyBench 以 `65f60cc` 为基线，每组 30 次。热打开主组 P95 从 149.573 ms 变为 145.353 ms。额外三组 P95 为 139.717、139.029、142.035 ms，仍有 1 次超过 150 ms，继续观察。
- **D5 链接导航复测。** 同机启动主组各 30 次，Markdown 热开 P95 从 D4.2 的 146.526 ms 变为 144.715 ms，仍有 1 次超过 150 ms。未复测额外三组，继续跟踪。
- **验收建议。** 使用相同条件和 `followup.py hot` 独立测 3 组，每组 30 次。分别检查 P95 ≤ 150 ms，保留超时次数及逐次投递、调度、准备、显示耗时。

## MEM-01 · 长文关闭后物理占用的长期趋势未明

- **待定位。** 默认回收策略下保留一个窗口，使用 `bench.py stability --rounds 100 --checkpoints`。每 20 轮关闭后静置 3 秒。5 MiB Markdown 从第 20 轮的 38.03 MiB 连续升至第 100 轮的 51.64 MiB。500 页 PDF 末段从 71.72 回落至 69.39 MiB。两组共 10 个静置点均无被跟踪的已关闭对象残留。长时间阅读的占用上限仍未知，单组数据不足以认定泄漏。[静置点](../apps/macos/Tests/Baselines/checkpoints.csv) · [分配器](https://github.com/jaxsyu/glancy/blob/49fae688456d50c101e868e8716db3affa1956e4/docs/data/macos-closeout/allocator.txt) · [存活对象](https://github.com/jaxsyu/glancy/blob/49fae688456d50c101e868e8716db3affa1956e4/docs/data/macos-closeout/live.txt) · [线程栈](https://github.com/jaxsyu/glancy/blob/49fae688456d50c101e868e8716db3affa1956e4/docs/data/macos-closeout/stacks.txt)
- **阶段 C。** 同机 100 轮 Markdown 末次静置物理占用从基线 50.16 增至 73.10 MiB，存活堆分别为 26.07、26.24 MiB。两个构建的静置点均无已关闭会话相关对象残留。保留原回收策略，继续区分图形、分配器和应用对象的影响。[同机性能对比](reports/macos-search-continuity.md#同机性能对比)
- **交叉复测。** [正反序对照](reports/macos-search-continuity.md#markdown-内存交叉对照)第 100 轮差值分别为 +5.39、−0.99 MiB，反序延长至 140 轮时为 +5.72 MiB，存活堆差 −0.06 MiB。原差距未稳定复现，24 个静置点均无旧对象。RSS 与分配器驻留波动明显，阶段 C 两次终点物理占用仍偏高。保留现有策略，长期平台待确认。若持续增长，继续区分图形、分配器碎片及存活分配，分别比较关闭后 350 ms 和 3 秒的数据。
- **D5 链接导航复测。** 两种长文各 20 轮，静置 3 秒后 Markdown 和 PDF 的物理占用分别为 63.86、66.10 MiB。D4.2 为 41.69、63.80 MiB。单独再测 Markdown 20 轮为 38.89 MiB。三次静置均无被跟踪的旧对象，短组波动不足以判断长期趋势。

## MEM-02 · 系统连续打开文档后已关闭窗口仍可被跟踪

- **已定位到系统开窗路径，保留跟踪。** `2fe3245` 和阶段 C 各连续关闭重开 60 次，应用内两组静置 3 秒均为零。系统组分别仍有 28、26 个窗口，静置至 90 秒数量不变。另两组继续打开第三份样本后均清零。两版都能追到 AppKit 打开文档事件持有的集合及后续自动释放池引用。阶段 C 旧窗口已解除内容视图和代理，无旧会话、正文、PDF 文档或监听器存活证据。现有证据不支持归因于会话重构，空闲释放上限仍未知。[四组对照与引用分析](reports/macos-search-continuity.md#系统开窗对照)
- **复测方式。** 按 README 准备环境，在 `apps/macos` 运行 `/usr/bin/python3 -B Scripts/followup.py session-events`，与 `session` 组交叉比较。两组共用 3 秒零残留断言，系统组失败时再观察 30 秒，不改判结果。继续关注同等开窗速率下是否持续累积，尤其是重新持有正文或会话资源的情况。
- **D4.1 打开协调复测。** `65f60cc` 和 D4.1 的应用内组静置 3 秒均无残留。系统组各测两次，3 秒均剩 2 个 `NSWindow`，再等 30 秒均剩 1 个，原断言仍失败，未跟踪到旧会话、阅读器或监听器。系统组 3 秒物理占用按测试顺序为基线 73.74、D4.1 125.86 和 114.30、基线复测 116.85 MiB。两版均有波动，尚不能判断长期趋势。
- **D4.2 文件监听复测。** 应用内组和两种长文各 20 轮后的 3 秒静置点均无被跟踪的旧对象。系统组 3 秒仍有 1 个 `NSWindow`，再等 30 秒仍有 1 个，零残留断言继续失败。未跟踪到旧会话、阅读器或监听器。
- **D5 链接导航复测。** 链接打开的两个窗口和应用内会话组均通过释放检查。系统组与 D4.2 一致，3 秒及再等 30 秒均剩 1 个 `NSWindow`，保留零残留断言和失败结果。未跟踪到旧会话、阅读器或监听器。
