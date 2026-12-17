# macOS 补测记录与操作

实测代码 `1531dbc`，结果及判断见[补充验证报告](../../macos-poc-followup.md)。原始 JSONL 中时间戳单位为 ns，内存为字节，`ms` 字段为毫秒。每个目录第一次运行时创建，重测请使用新目录。除手测文件外，驱动均复制样本到独立临时目录，退出时只清理该目录。

## 复算和核对系统日志

从仓库根目录进入 `apps/macos`。下方命令使用本机系统 Python。首轮的三组各 30 次和补测时的完整回归各用一次原统计脚本。`trace.py` 按 PID 和单调时钟逐个核对应用已更新视图、窗口取样两个标记。

```sh
cd apps/macos
D=../../docs/data/macos-followup
B=../../docs/data/macos
/usr/bin/python3 Scripts/summary.py "$B/release.jsonl"
/usr/bin/python3 Scripts/trace.py "$B/release.jsonl" "$B/startup.log" | wc -l
/usr/bin/python3 Scripts/summary.py "$D/regression.jsonl"
/usr/bin/python3 Scripts/trace.py "$D/regression.jsonl" "$D/regression.log" | wc -l
/usr/bin/python3 Scripts/trace.py "$D/hot.jsonl" "$D/hot.log" | wc -l
/usr/bin/python3 Scripts/followup_summary.py "$B/release.jsonl" "$D/regression.jsonl" "$D/hot.jsonl" \
    "$D/before-stability.jsonl" "$D/stability.jsonl" "$D/control.jsonl"
```

## 从源码复测

以下步骤对应补测源码 `1531dbc`。当前基线运行窗口测试前需另执行 `Scripts/build.sh --bench`，局部刷新已采用独立的 `updated` 事件，详见[收尾报告](../../macos-poc-closeout.md)。

在 `apps/macos` 运行。保留已生成的 `fixtures` 可复用原字节。缺少样本时运行 `Scripts/fixtures.sh`，重新生成的 PDF 可能因元数据不同而有不同散列。原版百轮用首轮可执行文件执行相同的 `bench.py stability --rounds 100` 命令。原版复现改稿及 PDF 时使用补测的 Python 驱动，不运行依赖 `received` 标记的三组热打开。

```sh
Scripts/build.sh
.build/release/Checks
codesign --verify --strict out/Glancy.app
shasum -a 256 out/Glancy.app/Contents/MacOS/Glancy
test -f fixtures/long.pdf || Scripts/fixtures.sh
RUN=$(mktemp -d "$PWD/out/recheck-XXXXXXXX")
/usr/bin/python3 -B Scripts/followup_fixtures.py "$RUN/ui"
swiftc -O -whole-module-optimization -module-cache-path .build/modules \
    Sources/Glancy/PDFReader.swift Tests/PDFChecks/main.swift -o .build/PDFChecks
.build/PDFChecks "$RUN/ui"
```

先退出其他 Glancy 窗口，避免热打开投递到无探针进程。确认交流供电，保持测试前的低电量模式。先跑专门的三组，再单独跑完整回归，最后执行两次各 200 轮的长文测试。关闭回收只作用于带探针的测试进程。日志摘录仅保留与逐次记录匹配的行。

```sh
pmset -g batt
pmset -g custom
unset GLANCY_BENCH_NO_RELIEF
/usr/bin/python3 -B Scripts/followup.py hot --out "$RUN/hot"
/usr/bin/python3 -B Scripts/bench.py all --out "$RUN/regression"
/usr/bin/log show --last 8m --style compact --predicate 'subsystem == "org.glancy.reader"' > "$RUN/system.log"
/usr/bin/python3 Scripts/trace.py "$RUN/hot/raw.jsonl" "$RUN/system.log" > "$RUN/hot.log"
/usr/bin/python3 Scripts/trace.py "$RUN/regression/raw.jsonl" "$RUN/system.log" > "$RUN/regression.log"
/usr/bin/python3 -B Scripts/bench.py stability --rounds 100 --out "$RUN/stability"
GLANCY_BENCH_NO_RELIEF=1 /usr/bin/python3 -B Scripts/bench.py stability --rounds 100 --out "$RUN/control"
/usr/bin/python3 -B Scripts/followup.py saves --out "$RUN/saves"
/usr/bin/python3 -B Scripts/followup.py pdf --out "$RUN/pdf"
/usr/bin/python3 Scripts/followup_summary.py "$RUN/hot/raw.jsonl" "$RUN/stability/raw.jsonl" "$RUN/control/raw.jsonl"
```

## 必须结合画面核对的步骤

- **改稿**。查看 `saves` 目录中的窗口图。版本 2、3、4、5 应依次显示 VISIBLE A、B、C、final，顶部保持“锚点段落 3-6”。若 550 ms 内未收到首次绘制信号，驱动独立截取本窗口并记录 `manual-frame` 的文件名和完成时间。`state only` 只验版本、焦点、锚点、时限和错误状态。须看图确认字母。`second.markdown` 第二版第一段下方必须是 WEST following after。
- **跨表格**。用下方命令打开空白纯文本和普通阅读窗口。从“复制起点”的“复”前拖到 Gamma 最后一个 a 后，⌘C，切回 TextEdit，⌘V、⌘S。用 `cmp "$RUN/ui/paste.txt" "$D/paste.txt"` 比对。再将阅读器缩窄到约 580 pt，滚出表格和代码，再滚回顶部，分别 ⌘F 搜索“表格末列值”和“代码末尾词”。核对命中词完整可见及块内横移。
- **Finder**。对 `finder.markdown` 使用“打开方式 → Glancy”，检查正文焦点和首次滚动。保持系统默认项。对五个主 PDF 样本逐一重复。能打开的样本查找 Budget，拖选 72846，复制到纯文本。另查混排扫描区的 314。核对高亮应在发起查找前完成。

```sh
open -a TextEdit "$RUN/ui/paste.txt"
open -a "$PWD/out/Glancy.app" "$RUN/ui/foreground.md"
open -R "$RUN/ui/finder.markdown"
```

普通模式改稿另用一份 `fixtures/sample.md` 副本。打开后将窗口缩到约 580 × 350 pt，⌘F 搜索 Field notes。每次以原始内容生成新版，文首加入 `# Added A` 和空行，把“段落 Alpha”替换成“VISIBLE A · 段落 Alpha”。A、B 通过同目录临时文件替换，看到前一版后再保存下一版，C 直接写原路径。再用 early 和 final 两个标签间隔约 40 ms 连续替换。`normal-writes.txt` 的时钟值来自各次写入进程，仅最后两行在同一进程内可相减。

逐字节复核 TextEdit 文件时，在 `apps/macos` 对固定样本执行以下检查。

```sh
/usr/bin/python3 - <<'PYTHON'
from pathlib import Path
d = Path("../../docs/data/macos-followup")
lines = Path("fixtures/sample.md").read_text().splitlines()
rows = ["\t".join(c.strip() for c in lines[i].split("|")[1:-1]) for i in [6, 8, 9]]
expected = "\n".join([lines[4], *rows, lines[11]]).encode()
assert (d/"paste.txt").read_bytes() == expected
assert (d/"paste-after.txt").read_bytes() == expected + b"\n72846"*3
PYTHON
```

## 证据索引

| 记录 | 用途 |
| --- | --- |
| `baseline.txt`、`regression.txt`、`regression.jsonl`、`regression.log` | 首轮复算及相同工作负载的完整回归，包含另一个独立的 30 次热打开 |
| `hot.jsonl`、`hot.log`、`summary.txt` | 专门的 3 × 30 次及系统标记，逐轮用同一时钟拆分。摘要也包含长文结果 |
| `before-stability.jsonl`、`stability.jsonl`、`control.jsonl` | 原版、更新版默认策略、更新版关闭显式回收的各 100 + 100 轮 |
| `before-save.jsonl`、`before-save-2.jsonl`、`before-save-3.jsonl` | 首次 C 超时中断，后两次继续验证，均选错章节。首个文件有 failure 行，末行的 failedChecks 仅统计已经执行的断言 |
| `after-save.jsonl`、`after-pdf.jsonl` | 中间构建 `aa5d7823`。父章节已修正，视口仍偏移。批注类型字符串带斜线的差异导致静态高亮仍未显示，查找复制断言未覆盖颜色 |
| `check-2.jsonl`、`after-save-2.jsonl`、`after-pdf-2.jsonl` | 最终二进制的独立初测。旧版探针对 C 超时，保留 589 ms 窗口图。此后仅调整测试端的记录和检查 |
| `saves.jsonl`、`pdf.jsonl`、`before-pdf.jsonl`、`core.txt`、`pdf-checks.txt` | 最终改稿和 PDF 驱动结果、原版 PDF、核心及主动内容边界检查 |
| `fu-types-before.txt`、`fu-types-after.txt`、`paste.txt`、`paste-after.txt` | NSWorkspace 查询同一组样本的类型、默认程序及候选列表。原版粘贴为前五行，更新版还附加了混排、高亮、普通 PDF 的三次粘贴 |
