# Glancy · macOS 技术债

以下五项来自[收尾报告](macos-poc-closeout.md)，保留原始复现步骤和建议判据。MD-01、MD-02 已在首轮改造分支通过[查找连续性复测](macos-search-continuity.md)。其余三项继续跟踪。外部保存仅操作临时副本。

## MD-01 · 外部刷新后查找计数变成 0/1

- **已复现。** 用普通 Release 打开 `sample.md` 的副本，⌘F 搜索 `Field notes`。保持查找框焦点，在文件开头插入标题并保存，保留原命中词。计数由 1/1 变为 0/1，高亮消失，按 ⌘G 可恢复。[补测记录](macos-poc-followup.md)
- **验收建议。** 原命中仍存在时，计数、高亮与当前命中一致。原命中被删除时更新计数，保留阅读锚点和焦点，前后跳转正常。

## MD-02 · 缩窄窗口后表格命中移出视口

- **已复现。** 在约 860 pt 宽的普通窗口中搜索 `表格末列值`，再缩至约 580 pt。计数仍为 1/1，但末列不可见，按 ⌘G 可恢复。`1531dbc` 对照版有相同行为。[界面记录](data/macos-closeout/release-ui.md)
- **验收建议。** 分别检查先查找再缩窄、先缩窄再查找。表格末列和长代码尾部的命中在调整宽度及滚出再滚回后仍可见，正文不出现横向滚动。

## PDF-01 · 表单和打开动作导致整份 PDF 被拒绝

- **已确认的兼容性限制。** 用 `Scripts/followup_fixtures.py` 生成并打开 `form.pdf`、`action.pdf`。即使表单只有一个文本框，或打开动作仅为 `FirstPage`，正文也无法阅读。[保护检查](data/macos-closeout/pdf.txt) · [样本生成脚本](../apps/macos/Scripts/followup_fixtures.py)
- **验收建议。** 先明确可被动展示的范围，分别检查正文、表单值和静态高亮。保留主动内容保护，不执行脚本或动作。无法安全展示的文件继续拒绝并说明原因。

## PERF-01 · Markdown 热打开未稳定达到目标

- **已测超标。** M1、8 GiB、交流供电，专用优化构建保留一个 Markdown 窗口，用 `bench.py startup` 反复打开和关闭第二份 100 KiB 文档。收尾组 30 次有 7 次超过 150 ms，升序第 29 项为 169.394 ms。用户可能感到偶发延迟。普通 Release 未单独计时。[逐次数据](data/macos-closeout/startup.jsonl) · [系统标记](data/macos-closeout/startup.log)
- **验收建议。** 使用相同条件和 `followup.py hot` 独立测 3 组，每组 30 次。分别检查 P95 ≤ 150 ms，保留超时次数及逐次投递、调度、准备、显示耗时。

## MEM-01 · 长文关闭后物理占用的长期趋势未明

- **待定位。** 默认回收策略下保留一个窗口，使用 `bench.py stability --rounds 100 --checkpoints`。每 20 轮关闭后静置 3 秒。5 MiB Markdown 从第 20 轮的 38.03 MiB 连续升至第 100 轮的 51.64 MiB。500 页 PDF 末段从 71.72 回落至 69.39 MiB。两组共 10 个静置点均无被跟踪的已关闭对象残留。长时间阅读的占用上限仍未知，单组数据不足以认定泄漏。[静置点](data/macos-closeout/checkpoints.jsonl) · [分配器](data/macos-closeout/allocator.txt) · [存活对象](data/macos-closeout/live.txt) · [线程栈](data/macos-closeout/stacks.txt)
- **验收建议。** 同条件复测能否稳定回落或进入平台期。若持续增长，结合存活分配和历史分配栈定位。关闭后 350 ms 与 3 秒的样本分开分析，避免仅据 RSS 调整回收策略。
