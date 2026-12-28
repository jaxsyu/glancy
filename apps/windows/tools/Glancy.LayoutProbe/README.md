# Glancy.LayoutProbe

仅测同窗缩窄再最大化期间同一个字的连续性。实验独立链接阅读器源码，不进解决方案。固定挂载区间，没有全局进度或回收。局部滚动条的位置不能解释为全文七成。

## Windows 一次操作

在本目录使用 .NET 10 x64，沿用已有的离线 NuGet 缓存。将附录生成的原样 `sample.md` 和仓库 `docs/design/samples/图件 样本/北窗席位.png` 的副本 `trail.png` 放在同一个本机临时目录。只读这两个文件，校验两份 SHA-256。Markdown 为 5,242,948 字节，`AE21E6734F399A1A77EA976F6867ECEBDBAC74DC85CF72BE937BF2F57420B393`。

```powershell
dotnet build -c Release --source "$HOME\.nuget\packages"
# 构建成功后，将参数换成样本目录。正常关窗后输出 JSONL。
$log = New-TemporaryFile
.\bin\Release\net10.0-windows\Glancy.LayoutProbe.exe 'C:\Temp\W31' > $log.FullName
$events = Get-Content $log.FullName | ForEach-Object { $_ | ConvertFrom-Json }
$events | Where-Object kind -eq 'resize' | Format-Table state, widthMs, column, readyMs, visibleMs, withinMs, lostFrameMs, driftFrameMs, unknownFrameMs
```

1. 从启动前连续录屏或截帧，记下环境、DPI 和帧间隔。标题出现 `A 全局块@偏移「字」 Y=… X=…` 并稳定后，保存原始行、邻文与视口。若未出现 A，正常关窗留日志，记录首个阻碍。
2. 真实拖窄窗口边框，直到 A 所在段明显换行，留取稳定画面。再用标题栏最大化，使正文重新放宽。两次都对照最初的 A。不要点击正文、滚轮或键盘导航，这些输入会终止定位。最后正常关窗。
3. 分别报告两次的列宽、换行证据、等待、最终有符号 Y 误差和首次异常时点。原字须可见，偏差不超过 A 的一个实测行距。连续画面不能明显跳至无关段落、闪白或停顿数秒。画面缺失或未触发真实换行时保留未判定。历史全文数据只供参照。

## 读日志

同一单调时钟，时间均为毫秒，距离为正文视口 DIP，索引从零开始。关窗后再写标准输出，退出码不判定视觉效果。

- `model` 的 `parseMs → parsedMs` 是后台完整 Markdig 解析。保留全文模型与绝对源范围。核对历史块 6928、UTF-16 偏移 116 的“出”及邻文，仅用来启动。若 `historical=false`，查看实际备用普通段。局部窗口为中心前后各至多 40 块，`[first, limit)`，全局块号 = `first + local`。核对 `total`、`mounted`、`kinds` 和 `tree.roots`，`buildMs → builtMs` 为局部建树和挂载。
- `seed` 是启动定位。随后只从可见正文约四分之一高处取一次 `A`。按 `global`、`charOffset`、`blockText` 和前后段辨字。`viewportY` 和 `lineHeight` 始终作为基准。比较 `baseline`、窄窗和最大化的 `last`。其中 `column` 为视口实宽减页边距，`lineStart/nextLine` 是 A 所在行和下一行相对段首的 WPF 符号位置，不能当作 UTF-16 偏移。`changedFromA/changedFromPrevious` 与初始行和上一可测宽度比较，`true` 表示断行有变化，`null` 表示缺证。最大化可能恢复原断行，应与窄窗再比。
- 每个生效宽度独立一条 `resize`，保留被下一宽度覆盖的记录。`widthMs` 是宽度处理开始，`oldColumn → column` 是设置的栏宽。`requestMs` 起算到 `readyMs` 为同字首次可测，到 `visibleMs` 为首次几何可见，到 `withinMs` 为首次渲染前可见且误差在一行内。每次操作分别列末次宽度和最慢单步等待，保留未完成记录。拖动总时长含手动操作，另以连续画面核对实际停顿。
- `offscreenMs` 包含校正前的中间布局。`rangeMissMs` 表示当时范围不足。`firstMoveMs/fineMoveMs` 仅代表发出位移，每个宽度最多一次定位和一次有界细调。`firstFrameMs` 起的渲染前抽查中，`lostFrameMs/driftFrameMs/unknownFrameMs` 分别是首次离屏、可见但超差、无法测量。若此时才有有效几何，先记录再校正，等后续观测验证。`last.error` 为最后观测的 Y 减原始 Y。空值不能按零误差处理。渲染前读数不能证明屏幕已显示，须同时核对外部画面。
