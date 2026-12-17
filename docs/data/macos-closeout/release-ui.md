# 普通 Release 界面检查记录

2026-12-18 · `Glancy.app` · PID 43907 · [二进制比对](builds.txt)

- 通过 `open -n -a` 设置 `GLANCY_BENCH_DIR` 为独立、可写、前缀为 `glancy-bench-` 的临时目录，另设 `GLANCY_TRACE=1`、`GLANCY_BENCH_NO_RELIEF=1`。用 ps 核对该 PID 的可执行文件路径及这三个键值，三项均匹配。打开其 `data/foreground.md` 两秒后和完成交互退出后，目录根均无探针 JSON 或 PNG。未向普通应用发送可能使其退出的 SIGUSR1。
- 系统界面自动化观察到“阅读实验 · Field notes”和正文焦点。拖选“复制起点 Beta”至“复制终点 Gamma”，⌘C、TextEdit 纯文本 ⌘V 保存。[实际文本](paste.txt)与[上轮五行结果](../macos-followup/paste.txt)经 cmp 逐字节一致，共 333 字节。
- 在约 580 pt 窗口滚出、滚回，查找“代码末尾词”和“表格末列值”各为 1/1，目标分别在对应块内可见。另按相反顺序，先在 860 pt 查找末列再缩窄，计数保持 1/1 但末列移出视口，⌘G 可恢复。
- 在普通菜单中三次 ⌘O，面板内分别选中 `panel.md`、`finder.markdown` 和 `text.pdf`。每次都见到选中行、可用的 Open 按钮，确认后窗口标题与内容相符。两份 Markdown 的焦点均为正文，PDF 显示 Budget 72846，查找 Budget 为 1/1。六个样本文件（不含粘贴目标）前后 SHA-256 相同。
- 另用 `1531dbc` 的 Glancy 源码和未改动的 ReaderCore 生成临时对照应用（改用独立 bundle ID，SHA-256 `f9943120a2da0ce58283292339d040613ad6858eca366771da3cf7ebd1ed423d`）。同一内容先查找再缩窄也看不到末列，属于已有行为。对照只用于此次归因。

## 复测

在 `apps/macos` 完成两种构建和样本生成后执行。按上述顺序完成界面操作。检查探针输出时只查根目录，排除 data 中的样本图片。

```sh
T=$(mktemp -d /private/tmp/glancy-bench-XXXXXXXX)
/usr/bin/python3 -B Scripts/followup_fixtures.py "$T/data"
cp "$T/data/foreground.md" "$T/data/panel.md"
open -a TextEdit "$T/data/paste.txt"
open -n -a "$PWD/out/Glancy.app" --env "GLANCY_BENCH_DIR=$T" \
  --env GLANCY_TRACE=1 --env GLANCY_BENCH_NO_RELIEF=1 "$T/data/foreground.md"
ls -la "$T"
cmp "$T/data/paste.txt" ../../docs/data/macos-closeout/paste.txt
for f in out/Glancy*.app/Contents/MacOS/Glancy; do
  shasum -a 256 "$f"
  nm "$f" | grep -E 'Glancy5Probe|makeSignalSource| _signal$|_CGWindowListCreateImage'
  strings "$f" | grep -E 'GLANCY_BENCH|window sample'
done
```
