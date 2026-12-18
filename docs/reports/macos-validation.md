# macOS 原生技术验证总结

首轮、补测和收尾验证支持沿用 Swift、AppKit、Swift Markdown、TextKit 2 和 PDFKit。结论适用于固定样本，完整验收范围见 [PRD](../prd/v1.0.md)。收尾源码 `db0aef7`，补测源码 `1531dbc`。[历史报告和原始证据](https://github.com/jaxsyu/glancy/tree/49fae688456d50c101e868e8716db3affa1956e4/docs)按提交固定，离线可用 `git show 49fae68:docs/data/macos-closeout/startup.jsonl` 查阅。

## 验证结论

- 普通 Release 在 Finder 和 ⌘O 打开三种扩展名，不改变默认程序。同路径复用窗口。收尾普通版（SHA-256 前八位 `5df8e441`）排除了探针、信号命令、截图和回收试验开关。专用 GlancyBench（`a0c823c6`）不注册文件类型。核心 19/19，窗口 19/19，只读目录的文件名、哈希、大小与修改时间未变。
- 连续正文沿用只读 NSTextView。表格和代码在块内滚动，跨表格复制保留列序与制表符。相对路径位图可见，远程图片不自动加载。重复章节用完整标题路径和邻段定位，完全相同的上下文仍可能无法消歧。两项查找问题见[后续复测](macos-search-continuity.md)。
- 临时写空或无效 UTF-8 保留旧内容，原子替换后重绑监听。局部改字可能不触发整段绘制，故单独核对可见标识、焦点、锚点与实际翻页。收尾改稿 8/8，原地写 C 至截图完成上界 178.680 ms，不能当作首屏耗时。
- PDFKit 可连续阅读、缩放、跳页、查找并复制文本层。扫描与文本混排可显示，图像无 OCR。保护检查 5/5，只验证了无动作静态高亮。表单或打开动作仍导致整份拒绝，未做恶意文件审计。

## 性能基线

Apple M1、8 GiB、macOS 15.8.4、交流电，Swift 5.8.1、SDK 13.3，Swift `-O -whole-module-optimization`、C `-O3 -DNDEBUG`。两份同内容异路径的 100 KiB Markdown 含宽表格、代码和本地 PNG。50 页 PDF 为 10,460,476 字节，重生成时元数据可能不同。

| 优化构建 P95（ms） | Markdown 冷 ≤ 500 | Markdown 热 ≤ 150 | PDF 冷 ≤ 800 |
| --- | ---: | ---: | ---: |
| 首轮最终 | 337.126 | 143.830 | 326.978 |
| 补测回归 | 347.968 | 148.192 | 344.010 |
| 收尾 GlancyBench | 345.579 | **169.394** | 396.508 |

每组 30 次，按单调时钟从调用 open 前至可滚动且合成窗口正文对比度达标，取升序第 29 项，保留慢值。冷启动更换进程、保留系统缓存。热打开常驻一窗，反复开关第二窗。采样含系统投递和截图开销，未测物理显示器或无探针 Release。首轮单窗稳定 2 秒后测 5 秒，Markdown、PDF 空闲 CPU 分别为单核 0.094%、0.093%。

补测独立热开三组 P95 为 141.312、146.286、148.673 ms。收尾却有 7/30 次超线，第 19 次投递和显示分别占 90.617、65.909 ms。[90 次分段耗时](../../apps/macos/Tests/Baselines/startup.csv)以 ns 记录，显示含视图应用和采样。以各次总耗时求分位数，不能相加分段分位数。原始 180 条系统标记已匹配。

长文保留一窗，5 MiB Markdown 与 500 页 PDF 各打开、查找、跳转、关闭 100/100 次。默认回收下每 20 轮关闭后静置 3 秒，[10 个静置点](../../apps/macos/Tests/Baselines/checkpoints.csv)均无跟踪对象残留。物理占用（MiB）如下。

| 文件 / 轮次 | 20 | 40 | 60 | 80 | 100 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Markdown | 38.03 | 39.11 | 48.88 | 50.77 | 51.64 |
| PDF | 61.39 | 66.80 | 69.85 | 71.72 | 69.39 |

补测关闭显式回收后 Markdown 末轮静置占用从 39.77 增至 62.21 MiB，保留默认回收。收尾 Markdown 堆碎片从 12.1 增至 21.3 MiB，末轮存活视图与常驻窗口相符。没有历史分配栈，单组无法判断泄漏或长期上限。350 ms 样本、RSS 与静置物理占用分开分析。后续见[技术债](../TECH_DEBT.md)。

## 复测

先按 [README](../../README.md) 构建、准备样本并运行基础检查。在 `apps/macos` 的可见桌面依次执行以下命令。对照历史时保持电源模式和样本一致，核对 raw.jsonl 首行的样本与构建哈希。

```sh
unset GLANCY_BENCH_NO_RELIEF
/usr/bin/python3 -B Scripts/bench.py startup
/usr/bin/python3 -B Scripts/followup.py hot
/usr/bin/python3 -B Scripts/bench.py idle
/usr/bin/python3 -B Scripts/bench.py stability --rounds 100 --checkpoints
/usr/bin/python3 -B Scripts/followup_summary.py out/tests/hot/raw.jsonl out/tests/stability/raw.jsonl
```
