# 相邻分段的原生拖选实验

在 Windows PowerShell（STA）中进入 `apps/windows/tools/Glancy.SelectionProbe`。只构建此工程，使用 .NET 10 Windows Desktop SDK。

```powershell
dotnet build -c Release
Add-Type -AssemblyName PresentationCore
```

每个方向新开一次。从下列命令开始，第二次把 `forward` 换成 `reverse`。哨兵由外部终端写入，实验窗不访问剪贴板 API。只用合成正文和临时日志。

```powershell
$mode = 'forward'
$log = [IO.Path]::GetTempFileName()
[System.Windows.Clipboard]::SetText("untouched-$mode")
$p = Start-Process .\bin\Release\net10.0-windows\Glancy.SelectionProbe.exe -ArgumentList $mode -NoNewWindow -RedirectStandardOutput $log -PassThru
```

| 模式 | 单次按下 | 按住越界 | 单次松手 |
| --- | --- | --- | --- |
| forward，初始 A 底部 | A19 的 ◆ 与山之间 | 向下，追加 B | B08 的舟与 ◆ 之间 |
| reverse，初始 B 顶部 | B08 的舟与 ◆ 之间 | 向上，前插 A | A19 的 ◆ 与山之间 |

预先备好下方读回命令，避免复制命令覆盖剪贴板。等起始行就位。保持左键按下，缓慢移过正文边缘，稍微越出后继续小幅移动。看清起点随滚动离屏后再延伸几行，移回目标行松手。不要滚轮、补点或重选。观察加入时是否突然换屏，特别留意前插。仍在正文按一次 Ctrl+C。切回同一终端先取快照，之后手动关闭实验窗，让日志写完。

```powershell
$clip = [System.Windows.Clipboard]::GetText([System.Windows.TextDataFormat]::UnicodeText)
$p.WaitForExit()
.\Compare.ps1 -Log $log -Actual $clip
```

**独立预期**　按 UTF-8 逐行读取 A.txt、B.txt，行之间放一个 LF。两次均取 A19 行内 UTF-16 偏移 8 到 B08 偏移 19，左闭右开，从“山风”到“归舟”，不含 ◆ 和末尾换行。共 16 行、297 个 UTF-16 单元，含 4 个 Tab、两处四空格缩进、分解形式重音和 emoji。比较器分别对照松手时原生 Selection.Text 和外部剪贴板。列出原始行尾序列，仅统一 CRLF、CR 为 LF 后逐码元比较。

**读日志**　首列为单调毫秒。仅一次 down 和 up，n=1。edge 表示排队，before 到 appended-B 或 prepended-A 应保持 left=Pressed、cap=reader，parts 从 1 变 2，随后 extent 增长。skipped 表示执行时条件已失效，rejected 表示挂载抛错。直到松手都没增长时先查挂载时机。same 表示是否仍为最初的原生 Selection。按住时 lost、选区清空或固定端点漂移，分别记录。松手时正常释放捕获可早于 up。

offset 为滚动偏移和最大值。h、鼠标 y、原起点 origin 的上下界均为视口 DIP，? 表示不可测，- 表示未采样。对照 before、extent 和后续 scroll 判断跳屏。正向起点下界 ≤ 0 或反向起点上界 ≥ h 后，仍须看到按住时 range 继续延伸。range 按阅读顺序记录，松手应为 `A19@8..B08@19`。两项 lfEqual 均真仍需核对捕获、连续高亮、滚动和时序。仅行尾不同单列，哨兵未替换或选区正确而复制不同也分别记录。
