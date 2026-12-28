# 相邻分段的原生拖选实验

在 Windows PowerShell（STA）中进入 `apps/windows/tools/Glancy.SelectionProbe`。只构建此工程，使用 .NET 10 Windows Desktop SDK。

```powershell
dotnet build -c Release
Add-Type -AssemblyName PresentationCore
```

## 本轮只启动 reverse-stable

预先备好读回命令，避免复制命令覆盖结果。由外部终端写入并核实哨兵。启动独立连续截帧或短录屏，覆盖按下前、前插、停住和后续上滚，保留实际帧率和时间顺序。

```powershell
$mode = 'reverse-stable'
$log = [IO.Path]::GetTempFileName()
$sentinel = "untouched-$mode"
[System.Windows.Clipboard]::SetText($sentinel)
if ([System.Windows.Clipboard]::GetText() -cne $sentinel) { throw 'Check sentinel' }
$p = Start-Process .\bin\Release\net10.0-windows\Glancy.SelectionProbe.exe -ArgumentList $mode -NoNewWindow -RedirectStandardOutput $log -PassThru
```

1. 确认初始只有 B。在 B08「舟」后、◆ 前按下左键，向上拖至正文顶边内侧约 20–30 DIP，停住并保持按下。前插在靠近边缘时就会触发，须检查进入该区域起的所有画面。核对同一 B 行、固定端点和选区高亮，逐帧排查是否闪到 A 再回 B。记录实测位移。
2. 再向上越过顶边，小幅移动，由原生拖选带动自然上滚。确认 B08 顶部自然达到或超过视口高度后，仍按住向更早的 A 行延伸至少一次，再回 A19「山」前、◆ 后松手。不能用跳屏或向下找回目标代替上滚。
3. 全程一次按下、一次松手，不用滚轮、外部补滚或重选。焦点仍在正文时按一次 Ctrl+C。切回同一终端，在关窗前独立读回。取到 `$clip` 后手动关闭实验窗，让日志写完。

```powershell
$clip = [System.Windows.Clipboard]::GetText([System.Windows.TextDataFormat]::UnicodeText)
"sentinelReplaced=$($clip -cne $sentinel)"
$p.WaitForExit()
.\Compare.ps1 -Log $log -Actual $clip
```

## 分项判定

首列为单调毫秒。核对仅一次 down、一次 up，从按下至松手 n=1，期间无 wheel。edge 只是排队，before 至 prepended-A 应保持 left=Pressed、cap=reader、same=True，parts 从 1 变 2。按住时失捕、选区清空、固定端点漂移、skipped 或 rejected 分别记录。正常松手释放捕获可早于 up。

- **视口稳定性**　before 记录反向选区 End。首次 Rendering 的 new-layout 对同一行内位置按 `LogicalDirection.Backward` 测量，校正目标为当时实际偏移加 fixedY 的变化量。绝对差小于 0.001 DIP 时记 already-stable，保留实测残差，不发滚动。sent 只表示发出一次校正，observed 取随后布局的实际偏移和固定字位置。报告 moves、target、offsetError（实际减目标）、residual（实测 Y 减插入前 Y，单位 DIP）和外部画面偏差。松手、失捕、离开顶边内侧、另行滚动、端点改变或几何无效时，撤销待办并记 `cancel-原因`，不补滚。中间布局的位移不能证明闪屏，残差为零也不能证明没有闪屏。
- **离屏后延伸**　client 是布局所用的实际偏移和最大值，offset 是 ScrollViewer 公布的值，可能稍晚更新。h、指针 y 和起点 origin 上下界均为正文视口 DIP，? 表示不可测，- 表示未采样。看校正后 post-up 的偏移是否随按住越界而下降。保留 B08 顶部 ≥ h 及此后按住向更早行延伸的 range 记录与画面。
- **文字正确性**　确认哨兵已替换、日志中仅一条 selection64、松手范围为 `A19@8..B08@19`。Compare.ps1 分别核对松手时原生 Selection.Text 与外部剪贴板，Selection 和 Clipboard 均须 lfEqual=True。单列原始行尾差异。

三项各自给出结论。证据缺失（包括连续帧不足以判断闪屏）时保留未判定。

**独立预期**　按 UTF-8 逐行读取 A.txt 和 B.txt，行间放一个 LF。取 A19 行内 UTF-16 偏移 8 到 B08 偏移 19，左闭右开，从“山风”到“归舟”，不含 ◆ 和末尾换行。共 16 行、297 个 UTF-16 单元，含 4 个 Tab、两处四空格缩进、分解形式重音和 emoji。仅统一 CRLF、CR 为 LF，不去空白、不做 Unicode 归一化。

## 原有对照（本轮不运行）

保留原有启动参数和端点，两者均不校正滚动。

| 模式 | 单次按下 | 按住越界 | 单次松手 |
| --- | --- | --- | --- |
| forward，初始 A 底部 | A19 的 ◆ 与山之间 | 向下，追加 B | B08 的舟与 ◆ 之间 |
| reverse，初始 B 顶部 | B08 的舟与 ◆ 之间 | 向上，前插 A | A19 的 ◆ 与山之间 |
