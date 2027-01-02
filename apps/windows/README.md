# Glancy · Windows

Glancy 使用 C#、.NET 10 和 WPF 原生窗口，只读打开本地 Markdown 和 PDF。一文一窗，切换文档时保留原窗的选区和阅读位置。

## Windows 开发中 · Unreleased

- 其他预览程序撤走后，如果只留下空的 Glancy 文件类型，重装可以恢复“打开方式”和可选预览。已有登记仍保留。
- Reinstalling now restores Open with and optional preview when another handler leaves an empty Glancy file type behind. Existing registrations are preserved.

- 从预览中选择原图或原文档后，可直接继续用键盘操作资源管理器。取消选择也会回到原窗口。
- Keep using the keyboard in Explorer after choosing an original image or document in preview, or canceling the picker.

- 从最近列表选择已打开的文档时，首次点击就能切回原窗口，避免菜单关闭后焦点跳回当前文档。
- Selecting an open document in Recents now returns to its original window on the first click. Closing the menu no longer pulls focus back to the current document.

- 最近文档会等待读写完成，分别提示读取、保存、清空和任务栏错误。同一记录反复读不到时，可确认备份原件并重新开始。延迟返回的缺失检查不会移除刚重新打开的文件。
- Recents waits for pending changes and distinguishes read, save, clear and Jump List failures. If the same file repeatedly fails to load, you can back it up and start over. A late missing-file check leaves reopened entries intact.

- 阅读窗和预览优先加载屏内图片。关闭远图会取消请求并保留当前文档已显示的图。重新开启时不会再次预取已显示的首图。偏好不可读时暂停远图。部分 GitHub 图片主机支持透明代理的合成地址，仍逐跳检查地址和 TLS 证书。
- The reader and preview load visible images first. Switching off remote images cancels requests and keeps displayed images. Enabling them again skips prefetching a first image already shown. Unreadable preferences pause loading. Selected GitHub image hosts support synthetic DNS on transparent proxies with address and TLS checks at each hop.

- 在资源管理器按 Alt+P，可看相对图片、彩色代码和离线 Mermaid 图表。失效或复杂的图表保留源码并说明原因。预览最多读取开头 2 MiB、32,768 行，内容密集或编码异常时可提前截断。升级仅迁移仍归本安装的预览登记。
- Press Alt+P in Explorer to see relative images, syntax highlighting and offline Mermaid diagrams. Failed or complex diagrams keep their source and explain why. Preview shows up to 2 MiB and 32,768 lines, sometimes less for dense or malformed input. Upgrades migrate only this installation’s own preview registrations.

- PDF 缩放菜单可固定当前比例。目录分隔条支持方向键微调、Shift 加大步幅、Home / End 到边界、Enter 或双击复位。关于页可复制版本、构建和架构，打开发布页前会请求确认。
- Lock the current scale in the PDF zoom menu. On the outline divider, use arrows for fine adjustments, Shift for larger steps, Home / End for limits and Enter or double-click to reset. In About, copy the version, build and architecture, or confirm opening the releases page.

- 阅读设置用主题色标识当前字体、行距与 PDF 缩放选项。列宽输入框新增边线，超出范围时同时显示警示色下划线和有效范围。
- Reading settings now highlight the selected typeface, spacing and PDF zoom mode. A border identifies the width field. Invalid entries show an underline and the allowed range.

- 在 Aa 或设置里调整字号和列宽，按 Enter、Tab 或点击窗口内的其他控件都能保留有效输入。上下键每次调整 1，Esc 撤销未提交的输入。改默认字号会清除当前窗口的临时字号缩放，其他窗口保留各自的缩放。设置页只在有可恢复的排版或缩放时启用恢复按钮。
- In Aa and Settings, Enter, Tab or a click on another control in the same window commits valid font sizes and widths. Up and Down adjust by one. Escape cancels a pending edit. Changing the default font size clears temporary text zoom in this window only. Settings enables Reset layout when the layout or zoom has changed.

- PDF 缩放、滚动和恢复位置时，按屏幕物理像素对齐页面，减少文字边缘发虚。非整数显示缩放下，相邻图块共用同一套像素坐标。查找、选取和静态字段使用同一位置。
- PDF pages now align with screen pixels during zooming, scrolling and position recovery to keep text sharp. Adjacent tiles share a pixel grid at fractional display scales. Search highlights, selection and static fields follow the same page bounds.

- 打开标题栏的路径面板后，Ctrl+C 优先复制名称或目录中选中的原文。没有选区时复制完整路径。重新定位到同名文件后，旧路径面板自动关闭。
- In the file panel, Ctrl+C copies selected text in the file name or folder. With no selection, it copies the full path. Moving to a file with the same name in another folder closes the old panel.

- 阅读窗和资源管理器预览保留 Markdown 块间连续空行。单个空行沿用原段距，额外留白跟随正文行高，不改变查找或复制内容。
- The reader and Explorer preview preserve extra blank lines between Markdown blocks at the current line height. A single blank line keeps normal spacing. Search and copy stay unchanged.

- 查找条避开文首命中移至底部时，进度和反馈会上移，让窄窗仍能点到取消和重试。
- When search moves below a match at the top, status and feedback move above it to keep Cancel and Retry reachable in narrow windows.

- 慢开只显示一处进度和取消。取消从文件新建的加载窗会关闭该窗，原有空窗可继续选文件。取消更新会保留旧版并恢复查找或正文焦点。
- A slow open shows one status with Cancel. Cancelling closes a new loading window or returns to the existing empty window. Cancelling a refresh keeps the previous version and returns focus to search or the document.

- 引用只在竖线一侧缩进，右边缘与正文对齐。窄窗能多容纳一到两个字，减少单字和句号另起一行。
- Indent quotes on the rule side only. The shared right edge leaves more room for the final word and punctuation in a narrow window.

- 鼠标停在新文档上方时，首次滚轮即使早于移动消息也可滚动正文。窗口和阅读区同时命中才处理，保留精细滚动步长。
- Handle the first wheel over a newly opened document even before pointer motion. Require matching window and page hits and preserve partial deltas.

- 查找跳转或滚动后关闭已离开原位的图片和正文提示，避免慢图的旧提示遮住命中行。
- Dismiss stale image and text tips when finding or scrolling moves the page, so a waiting image cannot obscure a match.

- 从目录或文内链接跳转到标题后，收放侧栏、调窗和图片回填会保持标题的位置。手动滚动后按新的阅读位置继续。
- After a chapter or heading link jump, the heading stays in place when the sidebar changes, the window reflows or images load. Scrolling takes over immediately.

- Markdown 正文直接使用阅读滚动条，省去未显示的系统文档工具栏，继续使用原生文字选择。
- The Markdown view uses the reading scrollbar directly, retaining native selection without building a hidden document toolbar.

- 多选中有文件无法打开时，错误汇总单独排列，避免盖住标题或被查找框挡住。关闭汇总后可继续输入。
- File opening errors now have their own space above the document. The close button stays reachable during search and returns focus to the query.

- 保留鼠标移到最大化按钮上的高亮。按下后移出再松开时，查找输入框仍能继续输入。
- Highlight the maximize button on hover and preserve find focus when a title button press is cancelled by moving away.

### 阅读与文件

- 从资源管理器、命令行、拖放、最近文档或 Ctrl+O 打开本地文档。批量打开时，有效文档可以继续阅读，失败项单独汇总。再次打开同一路径会回到在读窗口。同名文档会标明区别，点标题可复制文件名或完整路径。工具栏可分别记住 Markdown 和 PDF 的外部应用，Windows 默认关联保持不变。
- 单行顶栏可随窗口收纳操作。按 Ctrl+B 浏览目录或书签，Ctrl+F 查找，F3 或 Shift+F3 前后定位。按 F11 专注阅读，Esc 逐层返回。正文两侧留白可以滚动。手动调整正常阅读窗的大小会影响下一扇窗口。修复最大化按钮的点击位置和查找框被顶栏提示遮挡的问题。
- Aa 支持字体、字号、行距和精确列宽，默认 17 DIP、标准行距、最大宽度 704 DIP。支持浅色、暖白、深色和跟随系统。按住可对比调整前的效果，切换窗口会自动结束预览。Ctrl+滚轮只缩放当前窗，Ctrl+0 恢复排版或 PDF 适宽。
- 长文按可见范围排版，支持从正文连续拖选到代码、表格和图片。复制保留缩进、分列制表符和图片替代文字。查找可定位到折叠内容、宽表末列和图表源码。快速输入优先处理新字符。手动滚离命中后，正文不会被自动拉回。
- Markdown 支持只读任务框、引用、语法高亮、受限 HTML、数学公式和 Mermaid 图表。长代码和宽表单独横滚，列宽允许时固定首列。离线图表可独立打开、缩放、平移和查看源码。无法安全展示时保留原文。
- PDF 支持书签、Ctrl+G 跳页、适宽、适页、手动缩放和文字层复制。扫描件无 OCR，文档权限可以限制查找和复制。支持静态表单外观和高亮显示，不运行文档动作，不提供表单填写或批注编辑。
- 保存、替换或重建文档时，Glancy 会尝试恢复正在阅读的段落或页码。F5 可手动重读。刷新失败保留旧版，移走文件后可重新定位。原命中消失后只显示剩余数量，直到再次定位。

### 设置与隐私

- 按 Ctrl+逗号打开设置，切换简体中文和 English，调整默认阅读样式。「按住看正文」可暂时查看正在阅读的 Markdown 文档。最近文档默认开启，最多十项，可单条移除。阅读位置默认关闭。两类记录由当前 Windows 账户保护，分别管理。清空最近文档时也请求清理 Glancy 在 Windows 中的最近与常用项目，保留固定项、全局历史和阅读位置。
- 最近文档读不到时，先在「设置 → 隐私」重试。如果同一份历史仍无法解密或已损坏，可选「备份并重新开始…」。取消会保留现状。确认后原件保存在 `%LOCALAPPDATA%\Glancy\recent.bin.<随机标识>.bak`，不会自动恢复其中的条目。新列表为空，需自行重新开启记录。阅读位置不变。
- 本地图片按需加载。远程图片默认开启，图片提供方可能获知 IP 和访问时间。在「设置 → 隐私」关闭后，阅读窗与预览均停止请求。当前文档已经显示的图会暂时保留在内存中。偏好损坏、缺少关键字段或无法读取时，恢复有效文件后可在设置中重试。
- 当前用户安装器提供开始菜单、打开方式和可选的资源管理器 Markdown 预览。预览只读，不写阅读记录。远程图片与阅读窗共用隐私开关，默认可能联网。PDF 预览沿用系统处理程序。

### Changes in English

- Open local Markdown and PDF files from Explorer, the command line, drag and drop, recent documents or Ctrl+O. A failed file in a batch leaves the others readable. An open path returns to its window. Select the title to copy the name or full path. Choose an external app per format without changing Windows defaults.
- The title bar adapts to narrow windows. Use Ctrl+B for the outline or bookmarks, Ctrl+F to search, F3 or Shift+F3 to move between matches, F11 to focus and Esc to return. Scroll from either page margin. New document windows share the last manually adjusted normal size. Fixed maximize hit testing and lingering hints over Find.
- Aa controls typeface, size, spacing and column width. Start at 17 DIP and up to 704 DIP. Choose Light, Warm, Dark or System and hold to compare settings. Ctrl+wheel zooms only this window. Ctrl+0 restores text size or fits a PDF to width.
- Long documents lay out nearby blocks. Drag across text, code, tables and images to copy indentation, tabs and alternative text. Find reaches folded content, wide cells and diagram source. New input supersedes queued searches and manual scrolling takes priority.
- Markdown supports read-only tasks, quotes, syntax highlighting, restricted HTML, math and offline Mermaid diagrams. Wide blocks scroll independently. Tables keep the first column visible when space allows. Open a diagram separately to pan, zoom or inspect its source. Unsupported content can fall back to source text.
- PDFs support bookmarks, Ctrl+G, page and width fitting, custom zoom and text-layer selection. Copy permissions apply. Form appearances and highlights are static. The reader offers no OCR, active document actions, form editing or annotations.
- Glancy tracks local saves and replacements. Press F5 to reload. Failed refreshes keep the prior version readable. Locate a moved file to resume tracking it. When the active match disappears, Find reports only the remaining count until you navigate again.
- Press Ctrl+comma for settings, switch between English and Simplified Chinese, and hold to preview the current Markdown document. Recent documents are on by default and limited to ten. Reading positions are opt-in. Manage the two lists separately under your Windows account. Clearing recents also asks Windows to clear recent and frequent items for Glancy, preserving pins, global history and positions.
- If recents cannot be read, retry in Settings → Privacy. If the same file still cannot be decrypted or is damaged, you can choose Back up and restart. Cancel to keep the current state. Confirm to preserve the original at `%LOCALAPPDATA%\Glancy\recent.bin.<unique ID>.bak`. The new list starts empty and off. Enable recording again when ready. Reading positions stay unchanged.
- Remote images are on by default and may reveal your IP address and access time to image providers. Turning them off in Settings → Privacy cancels loads across windows and previews. Images already displayed in the current document may remain in memory. For unreadable or incomplete preferences, restore a valid file and retry in Settings.
- The per-user installer includes Start and Open with integration. Optional Markdown previews in Explorer share the reader’s remote image setting (on by default). Disable it in Settings → Privacy. Preview never records history or changes PDF previews.

原生窗口仍在开发。品牌资源来自 Glancy 1.0 的 Windows 套件，项目代码的 MIT 许可不授予品牌使用权。

## 构建

使用 .NET SDK **10.0.405**（或同通道的 10.0.x Windows Desktop x64 SDK）。本目录不要求 Visual Studio。

```powershell
dotnet test tests/Glancy.Tests/Glancy.Tests.csproj -c Release
dotnet publish src/Glancy/Glancy.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:PublishSingleFile=false -p:PublishAot=false -o <仓库外的发布目录>
```

无参数启动进入打开入口。传入一个或多个 `.md`、`.markdown`、`.pdf` 路径可直接阅读。已打开时可按 F5 或 Ctrl+R 显式重读同一路径，也会自动检测原地保存、替换和重新创建。应用不写回原件。本地图片按内容检查格式和尺寸，支持相对路径、本机绝对路径和本机 file URL。只读取普通本地卷上的已下载文件，失败时保留替代文字。单图上限 20 MiB、4800 万像素、每边 32768、长宽比 100，解码长边至多 1800 像素。

### 当前用户私有安装器

使用 Windows x64、64 位 PowerShell、Git、tar、.NET SDK 10.0.405。用 [Inno Setup 7.1.1 x64 原始安装程序](https://github.com/jrsoftware/issrc/releases/tag/is-7_1_1) `innosetup-7.1.1-x64.exe`。构建脚本核对固定 SHA-256 及发布者签名后将编译器便携安装在独立输出目录。安装器使用 Inno Setup，版权归 Jordan Russell 与 Martijn Laan 所有，详见[许可](https://github.com/jrsoftware/issrc/blob/is-7_1_1/license.txt)。本流程不生成产品签名，不公开分发。

从已复核提交的 `git archive` 导出进入 `apps/windows`。指定仓库路径、完整提交、全新私有输出目录和上述安装程序绝对路径。可选 `-ArchiveCache` 指向既有的 `apps/windows/artifacts`，只复用有固定摘要的依赖压缩包。脚本从提交再次导出，核对脚本本身，锁定恢复、发布、核验后才编译安装器。用 `-PublishOnly` 替代 `-InnoSetup $officialFile` 可仅核对自包含目录。保留 EXE、`candidate.txt` 和 `files.sha256`。

```powershell
.\packaging\Build-Installer.ps1 -Repository $repo -Commit $sha -Output $newPrivate -ArchiveCache $cache -InnoSetup $officialFile
.\packaging\Test-Installation.ps1 -Manifest "$newPrivate\files.sha256" -Preview '.md','.markdown'
.\packaging\Test-Installation.ps1 -Manifest "$newPrivate\files.sha256" -AfterUninstall
```

在隔离账户交互安装到当前用户的 `%LOCALAPPDATA%\Programs\Glancy`。开始菜单可打开，默认阅读器由用户在系统中选择。首次安装可勾选 Markdown 预览，已占用类型保持原状。检查时按实际应启用的类型传入 `-Preview`，未启用则省略。关闭阅读器，切换离开资源管理器预览后再次运行安装器可更新或取消预览。通过系统的已安装应用卸载。卸载仅撤销仍由本安装持有的文件登记，不清除个人阅读数据。如需清除，请在卸载前使用隐私设置。检查脚本只读，不创建或清空任务栏列表。

回归卸载后重装时，使用隔离账户中原先为空的 Glancy 文件类型键。例如，其他处理器移除后只留下空的 `HKCU\Software\Classes\Glancy.Reader.md`。安装后和卸载后检查均追加 `-ExistingEmptyType '.md'`。安装时应恢复打开命令并按选项登记预览，卸载后仍应是空键。已有值、子键或机器级登记不属于这个例外。

### 核对发布内容

`dotnet run --project tools/Glancy.PackageCheck -c Release -- $publish src/Glancy.Preview/obj/project.assets.json` 检查从 `src/Glancy.Preview` 发布的完整自包含目录（含普通阅读器和五个预览文件）。工具只读 PE 元数据与文件，不执行被检查程序。它核对两个应用的架构、运行时及依赖，逐文件比对恢复出的 .NET 包，检查 PDFium 构建参数及声明、WebP、Markdig、离线渲染器和内嵌许可，并拒绝额外文件、符号链接和本项目的诊断管道引用。通过时输出相对路径的 SHA-256 清单。SDK 自带的框架文件完整保留；运行时安全更新需要重新构建、检查并分发。

### 资源管理器预览

`dotnet build src/Glancy.Preview -c Release` 生成 x64 预览宿主与原生处理程序。仅构建不会更改 Windows 登记。预览接受系统提供的 Markdown 流或文件，PDF 保持系统行为。处理程序运行于系统预览宿主，不加载 CLR，另起一个同权限、随预览关闭的 WPF 子进程，传递只读内存。它不写历史或位置，链接不可点击。系统传入文件时可读取同目录和子目录相对图片。只提供流时可主动选择同一份 Markdown，核对完整内容后才使用该目录。其他位置需选择同一原图，拒绝网络路径与重解析点。远图遵循阅读器的本地偏好与 HTTPS 限制，设置不可读时暂停。通过独立、校验指纹的离线渲染器进行语法高亮及 Mermaid 绘图。两个进程共用 384 MiB 上限，渲染器另限 128 MiB。

预览读取前 2 MiB 和一字节探测，最多 32768 行，另限制可见文字、块、表格和内联对象。超限保留开头的完整块并提示；首块过长时改为部分原文。需查看余下内容或原图时请直接在阅读器中打开。

在隔离 Windows 桌面运行下列显式测试。宿主只用自制临时文件，检查流和文件两种输入、同步撤销、快速切换、持锁释放、主题交接、尺寸和退出。测试宿主只在前台可见时运行，核对预览左上页边的真实深浅颜色。加 `--observe` 可延长逐屏观察时间。请核对深色文首、360 宽浅色及末节 `PREVIEW-END`。该测试不替代资源管理器的加载与卸载检查。

```powershell
dotnet build src/Glancy.Preview -c Release
dotnet msbuild src/Glancy/Glancy.csproj -t:BuildPreviewTestHost -p:Configuration=Release
$handler = (Resolve-Path 'src/Glancy.Preview/bin/Release/net10.0-windows/Glancy.PreviewHandler.dll').Path
& .\artifacts\render\Glancy.PreviewHost.exe $handler --observe
```

### 远程图片

HTTP 和协议相对地址只尝试 HTTPS。每次跳转都重查目标及全部解析地址，禁止本机、内网、凭据、Cookie、来源页、降级和持久缓存。所有窗口共用 20 MiB 首图预读保留空间。最多 3 个并发、4 次跳转、每次下载总计 20 秒，大小受单图预算限制。关闭时取消未完成任务并丢弃结果。开启时，若第一条合规引用在表格中，不会跳过它去提前加载下一张。

直连使用已检查的数字地址，保留主机名和系统证书校验。跟随 .NET 系统代理与绕过列表。HTTP(S) 代理需支持匿名数字地址 CONNECT。不提供代理认证，不改系统设置。NET-01 仍需跟踪，代理后的真正源站无法在本机独立证明。仅 GitHub 的 raw、user-images、private-user-images、avatars 四个固定 githubusercontent.com 主机在 HTTPS 443 可使用全为 198.18.0.0/15 的透明代理映射，仍校验主机证书与连接地址。拒绝直接写入该网段、混合解析或本机地址。某些网络下只能显示替代文字。

### 图像解码依赖

PNG、JPEG、GIF 走 Windows 图像解码。WebP 使用 [libwebp 1.6.0](https://chromium.googlesource.com/webm/libwebp/+/refs/tags/v1.6.0)，从 [PhotoSauce.NativeCodecs.Libwebp 1.6.0-preview1](https://www.nuget.org/packages/PhotoSauce.NativeCodecs.Libwebp/1.6.0-preview1) 取得 x64 原生 `webp.dll`。不引入托管图像框架或其他架构。包生产提交 `3f419c14390c3c2e7cd29a271450ed1ce2daafac`，NuGet 仓库签名已核对。离线构建可将原包放在 `artifacts/webp/1.6.0-preview1/webp.nupkg`。构建核对包、提取后的 DLL、编译和发布输出，固定摘要见 [Webp.targets](src/Glancy/Webp.targets)。升级时复查上游补丁、许可、接口布局、解码尺寸与首帧。离线声明在关于页的许可列表中。

### 离线渲染依赖

[Render.targets](src/Glancy/Render.targets) 用系统 tar、[Zig 0.17.1](https://ziglang.org/download/) 和 [QuickJS-NG 0.19.0](https://github.com/quickjs-ng/quickjs/tree/1be9d97be830a174ac53ff64fa3d819d264c62df) 从源码编译 x64 `Glancy.Render.exe`。编译器只在仓库的忽略目录内展开。离线构建可先把压缩包放到 `apps/windows/artifacts/render/`，名称为 `quickjs.tar.gz` 和 `zig-x86_64-windows-0.17.1.zip`。macOS arm64 交叉编译使用 `zig-aarch64-macos-0.17.1.tar.xz`。首次构建请用较短的工作区路径。

渲染器仅包含仓库内的 Prism 1.30.0、Tokenizer 和 Mermaid 13.0.0 固定程序，编译前校验脚本和依赖压缩包的 SHA-256。构建与发布核对随包程序和主程序内记录的指纹。许可收录在关于页。升级时同步检查压缩包、程序摘要、运行时声明、离线能力和样本，受影响的本地编译缓存需重新生成。

离线辅助进程延迟启动，启动前只读锁定程序并和主程序内置的摘要比较。每次只处理一个任务，最多等待 24 个，空闲约 2 秒退出。作业对象限制进程数和内存。匿名共享内存和两个事件只传本次请求或响应，取消与超时会关闭作业。渲染不把正文或路径放入参数或文件，不提供文件、网络、命令或模块加载接口。运行 `dotnet run --project tests/Glancy.Sample -c Release -- --syntax $fresh` 可在已有空目录中创建含 30 组代码的 `syntax.md`，只用于人工验收。

### PDFium 依赖

首次构建使用系统 tar 和固定的 [pdfium-binaries chromium/8244](https://github.com/bblanchon/pdfium-binaries/releases/tag/chromium%2F8244)。离线构建可先把同一原包放在 `apps/windows/artifacts/pdfium/8244/pdfium-win-x64.tgz`。不提交下载物。构建时先核对压缩包再提取，并校验 DLL。应用运行时不下载 PDF 组件。

- [PDFium 162.0.8244.0](https://pdfium.googlesource.com/pdfium/+/2be387ab2df44893ceeafda0a692c20c48bad941)，维护方构建提交 `b7acff4fd5461dc9d3d44a2b77fcda48da2ebb92`。包内 args.gn 指明 Windows x64 standalone、V8 与 XFA 均禁用。直接导入 KERNEL32、ADVAPI32、GDI32、USER32。
- 压缩包 SHA-256 为 `10b05c6add7e0cdc5d675321b794215356c3ec48bff410c673d62a83538b798b`。DLL 为 `f8cea576810eeec19bb58c26a9119759c50d9e418d6be39057e6b1437ef7f760`。
- Windows 维护者跟进上游安全修订。升级时同步核对 revinfo.json、args.gn、导入表、ABI、许可证和两个摘要。重新验证权限、被动阅读、混合页面、字段、复制和释放。安装树保留 Notices/PDFium 中的原始 MIT 声明、PDFium BSD 条款及所有第三方声明。

长文定位与选区验收可另编 `tools/Glancy.Diag`（定义 `GLANCY_DIAG`，首窗管道 `glancy-w31-<pid>`，后续按创建次序加 `-2`、`-3`，关窗后不复用编号）。该构建复用同一阅读路径，不进入正式发布目录。

### 普通版打开与首滚计时

`tools/Glancy.Bench` 是单独的前台验证工具。只在隔离测试账户、没有其他 Glancy 进程、固定系统和电源模式、当前屏完整可见且无遮挡的桌面运行。开始前将阅读位置关闭，使用相同窗口尺寸、缩放、字体、语言和最近设置。记录测试机、显示与系统版本。不要在日常账户运行，测试会投递文件、移动指针、发送滚轮及关窗键，并在隔离账户留下最近记录。失焦或窗口变化时停止该组并检查现场。

从隔离桌面前台的 PowerShell 投递。无人值守时可用 `$process = Start-Process -FilePath $tool -ArgumentList $quotedArgs -PassThru` 直接启动独立控制台，参数逐个引用。只等待这个进程（限时 `$process.WaitForExit($timeoutMs)`），按 `ExitCode` 和 `trial.txt` 判断。避免等待整个进程树或异步重定向的输出流结束，失败后阅读窗可能仍然开着。超时时记录是否见过目标前台、超时当刻主窗是否可见、标题是否匹配，不记录实际标题。不得模拟激活、放松前台检查或把超时算成样本。保存首错后核对进程、窗名和文件，再正常关闭本次窗口。

```powershell
dotnet build tools/Glancy.Bench -c Release
$tool = '.\tools\Glancy.Bench\bin\Release\net10.0-windows\Glancy.Bench.exe'
& $tool --isolated-desktop cold-md pilot $exe $exeSha256 $dllSha256 $newOutput
```

从核对过的候选清单传入普通版 `Glancy.exe` 路径、该文件及同目录 `Glancy.dll` 的 SHA-256 和不存在的本地结果目录。所有文件和目录均用本地固定磁盘的绝对路径。模式为 `cold-md`、`warm-md`、`cold-pdf`。每组先用独立路径校准一次，核对 `reference.png` 与 `reference-down.png` 的正文、位移方向和清晰度。热开把该窗留在已向下滚动的位置，逐次核对前台和内容与文首不同，再用另一个进程投递不同路径。计时窗关闭以句柄销毁并返回保留窗为准。冷开每次完整退出。默认 Markdown 样本含 416 段中英对照，共 102400 字节，SHA-256 为 `3C9ABFFDCA60B0D1B9DD0E59A1C2B4CCB91127AF155DBC8CCC6DD934AEA813C9`。末尾可追加已核对摘要的 A0 自制 100 KiB 基线文件路径。PDF 与下文 survey-50 相同。样本写在新目录，成功关闭、按字节复核后只移除工具创建的样本副本。

`pilot` 各测 3 次排查工具问题，不报 P95。正式用 `full`，每组另用新目录，30 次成功才按第 29 个值汇总。计时从系统创建进程前到新前台阅读窗标题正确且正文中央大块像素与校准参考逐像素一致。紧接着输入一格滚轮并反滚，报告输入到首次匹配位移后画面的时延，是首个位移的保守上界。可见窗口及标题时间仅供分解。另记抓屏最大间隔、约 45 ms 间隔采样的进程私有字节与工作集峰值、反滚后约 680 ms 的用量、句柄、阅读进程 CPU 增量、关窗时间，以及从首个新前台窗口可见起采样的 WM_NULL 最长应答。应答采样不能覆盖所有 UI 停顿。结合 `trial.txt`、进程退出码、原图及失败输出复核，不混合环境或自动剔除慢值。

### 长文跨块拖选与文末

隔离桌面、明亮主题、17/704、96 DPI、920×710、每格三行，按下方长文检查准备原样 `sample.md` 和 `trail.png`。工具会在该测试账户收起固定目录以恢复单栏计时条件，覆盖测试剪贴板。只接受按摘要核对的普通版或独立长文候选。

```powershell
& $tool --isolated-desktop select-md full $exe $exeSha256 $dllSha256 $newFolder $sample
```

`pilot` 只跑正向。完整模式在正文按住左键，经代码或表格后滚动五格，真实移动到原本看不到的另一端。核对按住时和释放后的原图，正反复制应与五块原样文字一致，仅统一换行为 LF。另查局部代码、全文、空选区、两次拖底和中间回看一屏。工具在动作结束后将清除、全选、复制和取消时的截图与文首标题比对，并检查「中文开始」的选区颜色。全文摘要按 10,854 块独立去除标记，替换图片为说明，表格列间用 Tab、行间用 LF，再按 LF 拼接。文末四张图均须目检唯一尾句，日志记录从发送松手至采样的实际时间。

`wheel-md full` 仅接受 Diag。末参数为 A0 的 `mix-100k.md` 路径，或 `--coastal` 使用与无样本路径的 `cold-md` 完全相同的内置海图。其余参数同 `cold-md`。在 920 × 710、96 DPI、滚轮三行环境，先核对文首与中心单次下滚，再独立观察左侧留白下滚及反滚。每步记录窗口消息、预览路由、滚动偏移与实际整窗。第一笔未动时即使其后有变化也报错。`pilot` 只测中心。不得与普通版本计时混用。

仅作故障定位时以 `trace-md` 替换 `select-md`，并传入 Diag 的路径与两个摘要。与正式测量互斥。工具通过本次独立 PID 对应的只读诊断接口，在原有截图之后查询焦点、鼠标捕获、端点和已挂载范围，不写入选择或滚动位置。诊断会改变采集时序，不能据此判定普通版体验通过。

### 普通版 R3.1 整窗对照

在隔离账户使用 96 DPI、中文、浅色、默认排版和 920×710 阅读窗，位置记忆关闭，目录收起。下列命令中 `$plan` 为仓库原版 `docs/design/samples/方案.md`。工具会在测试账户中切换主题和目录、覆盖测试剪贴板。成功时回到浅色、单栏。启动和键鼠输入均来自独立程序，普通包不含截屏代码。

```powershell
& $tool --isolated-desktop views-md full $exe $exeSha256 $dllSha256 $newFolder $plan
```

`pilot` 只取 01–09 的空窗、宽浅、窄深、Aa、更多、设置四页。完整模式还检查设置暂隐、路径、目录、选区、按住看原样、切到暖白后的首次 Ctrl+C 与翻页。22–37 继续检查跟随系统、暖白正文、360 收纳、查找「维护成本」时开关路径浮层、Aa 和设置，分别复制文件名、完整路径以及返回后的单字，最后检查末列查找在 920→460→360→920 的可见性。逐张对照实窗、命令和当时的设置状态。剪贴板验证要求产生新内容且字面完全相同。测量失焦时的取消另用独立场景。

### 文件、窗口和键盘实测

沿用 `views-md` 的命令形式，每组使用尚未创建的输出路径，串行执行。除首次启动组外，先确认隔离账户使用中文、浅色、默认排版、位置记忆和远图关闭。只用仓库自制样本及工具生成的副本。切勿在日常账户跑这些命令。校验实际普通版路径、EXE 和 DLL 摘要，位置或焦点不符时保留首个失败。每组分别记录退出码、样本前后摘要、原图及 `trial.txt`。有遗留窗口时停止后续桌面输入。

| 模式 | 末项样本 | 核对内容 |
| --- | --- | --- |
| `fresh-md` | 方案.md | 仅限全新可丢弃英文账户。首次跟随系统、最近开、位置关、远图开，再切到浅色、简体中文、远图关。`full` 重开核对 |
| `layout-pair-md full` | 方案.md | 同下方排版条件，第二进程投递另一副本。两窗分别放大、缩小，再在副窗增大默认字号，读回两窗的字号与每行字数。只有副窗清除临时缩放，原窗保持 110%，重置后两份副本均需原样 |
| `layout-md full` | 方案.md | 隔离账户，中文、默认排版、920 × 710。临时放大后编辑字号和列宽，检查 Tab、Enter、全角、上下键、无效值、Esc、鼠标移焦和重置。会修改测试偏好，成功后恢复默认排版 |
| `pointer-language-md full` | 方案.md | 英文 Windows 的专用测试账户，先设浅色、简体中文、远图关。回到跟随系统后用鼠标选择简体中文。保留前后原图，对照外观卡片，重开检查语言和隐私开关 |
| `picker-md` | 方案.md | 空窗 Ctrl+O 只对核实归属、标题、控件和焦点的文件名框输入组合字符路径。`full` 先验证取消。禁止截取系统文件夹和历史 |
| `drop-md full` | 方案.md | 工具自建拖放源窗到阅读正文。只允许移动时拒绝，允许复制时接收合法空文档，替换后自动显示新内容。只接受可丢弃的独立桌面，禁止接触系统目录或现有文档 |
| `multi-md full` | 方案.md | 从已有 2/2 命中打开系统多选。混选有效副本与错误编码，核对汇总、独立窗口查找复制和关窗后原命中 |
| `relocate-md full` | 方案.md | 移走副本，旧版仍可找、可复制。用系统对话框重新定位，重建旧路径和原子替换新路径后只跟随新文件 |
| `relocate-load-md full` | 方案.md | 同名换目录，在新建副本后追加 10 万段合成文本。用系统对话框重定位，必须在更新提示可见时打开并核对旧目录面板，然后验证面板自动消失、重新打开后复制新路径。过快而错过读取期也保留现场，不计通过 |
| `handler-md full` | 方案.md | 仅限两种处理程序均未指定的可丢弃账户。选 Notepad，取消换应用，移走副本后交接被拒、原命中保留，重开核对并清除 |
| `frame-md full` | 方案.md | 96 DPI 点击最大化与还原，左右留白各滚一格后返回，比对正文像素和窗口边界 |
| `size-md full` | 方案.md | 96 DPI 拖动边框，双向核对新 MD 和 PDF 窗口、松手立即退出后重开。最后拖回 920 × 710。中断后先核实实际尺寸再做依赖固定窗口的试验 |
| `compact-md full`、`compact-pdf full` | 分别为方案.md、资料/报告.pdf | 在各收纳宽度检查顶栏和更多入口，Markdown 使用长文件名，PDF 在第 42 页实际切换书签、缩窄后跳页再放宽 |
| `long-path-md full` | 方案.md | 工具在独立输出目录新建多级中文路径，含空格、括号、组合字符和混写后缀，总长超过 260。命令行打开，路径面板 Ctrl+C 核对完整原文，再做键盘组，关窗检查原件不变 |
| `keyboard-md`、`keyboard-pdf` | 分别为方案.md、资料/报告.pdf | Ctrl+B 浏览目录或书签、页码、中文查找、复制和关窗。`full` 补环绕查找、缩放、翻页、专注。Unicode 输入不计为输入法组词 |
| `quotes-md`、`colors-md` | 分别为引用与分隔线.md、HTML 颜色.md | 回顶、折叠命中、Esc 恢复与复制。引用组另对照 Aa 悬停与查找。`full` 补 16/630、580 和 360 深色与复位 |

查找外读使用真实快捷键和独立剪贴板读取。隔离桌面初始剪贴板序号为零时，先在查找框中全选复制独立标记，读回核对成功后再输入查找词。工具不会直接写入剪贴板。

### 窄窗查找和焦点

隔离账户用明亮、96 DPI、默认排版，起始窗口 920×710、目录和位置记忆关闭。`$plan` 为仓库中 `docs/design/samples/方案.md` 的绝对路径。工具按原始 3158 字节及 SHA-256 验证后在空结果目录新建同名副本。下列命令会改动隔离剪贴板。

```powershell
& $tool --isolated-desktop find-md full $exe $exeSha256 $dllSha256 $newFolder $plan
```

核对 580 窗口查找“维护成本”，键盘选“成”，打开临时目录时查找条隐藏，单击放大镜后原选区与命中仍在。前后各只发一次 Ctrl+C，要求外部剪贴板序号改变且仅为“成”。`full` 再开目录、F11，核对提示消退及两次 Esc 的画面，放宽后不应带回临时目录。错误时保留所有已生成原图，按实核对。

### 同一路径切换排版范围

宽表原窗核对用 `tables-md pilot`，其余参数同 `views-md`，末项为仓库中《表格综合测试.md》的绝对路径。入口同时验证同级「图件 样本/座位分布.png」并复制到隔离目录，坏图保持缺失。观察 BAY-321 的首列、末列和收窄后的两侧提示。`full` 另查图件、深浅色、分行和 16/630。在 96 DPI、920 × 710、中文浅色默认排版下启动，结束核对 18、19 已回 17/704。若中断在调整中，保留现场并在下组测试前核对设置。

仅在**可丢弃、从未读过真实文档**的隔离账户，使用 `privacy-md` 和末参 `--synthetic-history`。它会通过普通版删除合成记录并更新本应用的任务栏列表。前提同 `marks-md`，开启最近，关闭位置与远图。历史只能包含同一测试根目录下的 `G数字/组名`（有 trial.txt）的普通测试副本，至少含一份此前记录。先核实环境，禁止拿真实历史做预演。UI Automation 仅读取当前进程控件。pilot 核验移除一项和取消确认，full 另核对跨窗口重确认、开关、临时拒绝替换后重试及分别清除。文件只在测试中以只读方式临时占用，不读取私密内容或密钥。

`positions-md full` 配同一末参，仅在相同隔离环境、最近与位置均开启、无现存位置、远图关闭时单测后半段。只记录本次翻页，重现位置清除失败、重试、Esc 离开、再次记录和关闭位置，检查最近文档数不变。已知窗口交接只观察状态，意外前台立即停止。

在 96 DPI、默认排版和中文浅色下，用 `gaps-md full` 对比列表后 1 个与 7 个空行。无需外部样本。核对列表前两行不动、第三行下移约 183 像素、全选复制仍为三行。安装并启用预览后，`explorer-md full` 另用同一对样本核对预览留白和释放。

`marks-md full` 仅用于隔离普通版，参数与 `chapters-md` 相同，无需外部样本。对比两处同词的删除线和字色，鼠标跨两词选择后核对首次复制，再查找 2592 处单字。逐向滚动观察实际帧和消息响应，退出查找后比对文首正文。须在中文浅色、默认排版、96 DPI、920 × 710 下运行。

连续改稿采用普通版。`chapters-md full` 的参数与 `boundary-md` 相同，查第三节后退出查找，观察两节前插、同大小同时间替换、短暂写空、移除重建和逐级删除原段与原节。查看 Tide-03-17、邻文 Revision 1→2→3→3→2→2→3 及最后两张的回退提示。`matches-md full` 其余参数同 `views-md`，仅改写独立副本，核对第二处、第三处、仅总数、无匹配，以及末列改稿、缩窗、滚离后至少 1.6 秒的位置，连续采样正文并记录最大采样间隔。无当前命中时检查剪贴板不变。`pilot` 分别到同时间替换和无匹配为止。

同一隔离桌面分别用 `readonly-md full`、`readonly-pdf full` 和普通版，参数同下方 `boundary-md`。需本地 NTFS，在各自新输出目录创建随机子目录和自制文件。仅对该子目录临时拒绝当前身份写入，先实证不能建文件、原文件不能写，再用真实系统输入查找、外部读回、放大、F5、关闭。PDF 重读后先看未跳转的第三张原图并验证 Ctrl+C 不会复制旧项，再按 Enter 激活新命中、核对外读。检查全部原图中的位置、比例和反馈，哈希、文件与目录修改时间及目录项须不变。工具在 finally 撤回自身临时规则并检查权限已还原，验证可原子替换后移除样本。`pilot` 只做查找复制和关闭。不接受外部样本，不调整账户或其他目录权限。

在与整窗对照相同的隔离环境执行 `& $tool --isolated-desktop boundary-md full $exe $exeSha256 $dllSha256 $newFolder`。工具生成 191 块的 UTF-8 文档并查找 Coast-0096。在同一窗口原子替换为 192 块，再替换为无效编码及空文件，最后恢复 191 块。检查原段与焦点是否保留、下一行是否依次显示 Revision-1、2、2、2、3，失效时仍能复制原命中，末次查找新版并跳至两端。`pilot` 只测两次正常换版。

### 连续保存与前插

`views-md` 在正常场景结束后再从无效 UTF-8 的两字节 Markdown 冷开，核实明确报错、打开文件入口、空窗红山茶原图和副本原字节。

**架构表**。`architecture-md full` 的最后一项为仓库内 `docs/Glancy_架构设计.md` 的绝对路径。使用固定摘要核验此分支的 80,051 字节输入，仅打开自制副本。在浅色 920×710、默认 17/704 和 16/630 两档查看 §2.3，人工核对长路径与最后一行左右列同时可见，逐项外读剪贴板，保留复位图。`pilot` 只查默认排版。

**预览失焦**。与下述界面语言使用同一前置条件和《方案》样本。`hold-md pilot` 检查两种预览的空格、回车、Esc 与释放。`hold-md full` 加入按住鼠标同时用 Tab 移开焦点，在松开前核对纸色、焦点与整窗。

**界面语言**。仅在可丢弃的隔离账户使用普通版，先确认语言为简体中文、浅色、关闭远程图片、默认排版和 920×710。在 Bench 中用 `language-md full` 和《方案》原件的合成副本验证四页设置、Aa、360 和 920 宽菜单、退出重开与切回中文，`pilot` 不重启。失败时保留首错及已有画面，语言可能停留在英文。

**安装与升级**。只在可丢弃的隔离账户使用，先执行安装清单和默认应用检查。用两个安装版本分别计算已安装程序与 DLL 的哈希。保持上述中文、浅色、默认排版，最近列表仅含同一组已验证的合成记录，阅读位置初始关且空。将样本中原样的 `方案.md` 和 `资料/报告.pdf` 放到验证根目录下的 `handoff/`，输出目录使用同一根下面的 `H数字/新子目录`。以 `seed-md full` 加末项 `--synthetic-history` 从实际开始菜单快捷方式启动旧版、打开两份样本、开启位置、翻页、跳到第 42 页并手动放大。若第一份成功、第二份尚未投递，复核旧版、相同样本、唯一已存位置和空闲桌面后，仅用 `seed-pdf full` 加同一末项续做第二份。升级后先比对历史摘要，再以 `resume-md full` 和同一末项从最近列表打开。核对两次正文原图、行摘要、实际页码和比例，退出码本身不能证明恢复位置一致。两步之间不要运行其他阅读测试。

**任务栏与合成记录清理**。仅在上述升级恢复验完后用 `shell-md full`，末项须为 `--synthetic-upgrade`。必须确认这是只有上述两份位置和测试最近记录的专用账户。它用一次性文档核对任务栏，在应用中单移该项、清空本应用最近列表，并在核对两份合成进度仍在后关闭位置记忆。只读观察任务栏弹层，不点击列表项或固定项。经典任务栏未提供 UI 自动化按钮时，在打开前后查询同一 Explorer 任务列表的辅助功能项，只接受新增且唯一可见的 Glancy 单窗按钮。无法可靠识别系统按钮或菜单时保留现场并单列缺测，不可手工发送全局按键或关闭其他窗口。

**资源管理器**。在已核实安装且两种预览都已注册的隔离桌面，用 `explorer-md full`，末项是原样的《方案》副本绝对路径。只使用新建样本目录和该目录的前台资源管理器，必要时以 Alt+P 开关预览。检查 .md、滚动和 .markdown 两次实际承载的预览子窗口原图、加载模块和旧样本的独占读。另在预览内点选原图，核实选择器属于本次预览后按 Esc 取消，不点回主窗，验证资源管理器自动恢复前台且原预览仍在。比对前后的应用数据文件摘要。失焦立即停止输入，可能需要在该隔离环境手动恢复预览窗格。真实预览和独立测试宿主分开报告。

**隔离启动分段**。单独执行 `dotnet build tools/Glancy.LongRead -c Release -p:ObserveStartup=true`，使用 `bin/startup/Release/net10.0-windows/Glancy.Startup.exe` 与同名 DLL 的摘要，运行 Bench 的 `startup-md pilot`（最后一项用 `--coastal` 生成同上 100 KiB 样本，或传入旧 A0 样本绝对路径，两者单列）或 `startup-pdf pilot`（无样本参数）。只在上述隔离账户使用。仅该构建在进程结束时向重定向的标准输出写入固定阶段名和性能计数器读数。以外部工具启动进程为零点，累计至应用入口、投递、资源、窗口显示、模型就绪、树挂载、提交和后续渲染事件。事件不能证明像素可见。仍记录图像和滚动结果，与普通版计时分开。默认 LongRead、Diag 和正式产品均不链接该工具。

**长文深处的连续验证**。在隔离账户主屏使用 96 DPI、明亮、默认排版、920×710、阅读位置关闭。工具通过浅色目录按钮的实际底色确认状态。若目录已经固定，先用 Ctrl+B 关闭并在成功收尾时恢复。运行 `& $tool --isolated-desktop deep-md full $exe $exeSha256 $dllSha256 $newFolder $sample`。样本与下文 cycle-md 相同。本组与 select-md 另接受独立的 Glancy.LongRead.exe 与同目录 DLL 的配套指纹。记录程序名并分列结果。仅使用外部系统输入、真实调窗、完整窗口原图和剪贴板。pilot 在约七成处的 920→580→920 后停止，full 再滚动 200 格、缩窄放宽并立即反滚，随后在同一副本开头连续两次各插 16 段，第一次发 F5，第二次只靠监听。最后才允许查找两批新增文字，覆盖隔离剪贴板。随后按 Ctrl+B 和 End 浏览至最后一节，回车跳转。检查 10–14 的正文和当前章节高亮，关闭目录、回顶再下滚。

以 54–697 的可见滑块行程估计深度。离开 65%–75% 即停止。最终剪贴板只能证明末版包含两批文字。请用 Diag 另测全局距离、挂载范围和回收，并在两次插入前后分别核对 `loadSource`、`version` 与 `commitSource`，确保 F5 和自动更新各展示过对应版本。必须人工对比 01–03 同一原字、相邻文字及实测行距，核对 05–07 的反向位移、首次画面变化后至少 1.5 秒的逐帧变化记录及 07–09 的两次定位。日志中的内区像素相同或退出码 0 均不代替验收。出现错误时保留证据与仍在运行的测试窗口，按日志 PID 核实后关闭。

在同一隔离桌面执行 `& $tool --isolated-desktop save-md full $exe $exeSha256 $dllSha256 $newFolder`。每份自制文档均为 102400 字节。用小写查询定位并在外部剪贴板核对 `Field note 0300`，连续保存六版，最后一版文首共新增 16 段，原段不动，下一段改为 `Revision-06`。pilot 测原地覆盖，full 加测另一份副本的原子替换。会覆盖隔离账户的剪贴板。

分别记录末次保存起到正文最后一次像素变化的时长、采集间隔上限、窗口响应及前后图。至少观察两秒，末次变化后继续看 1.5 秒。保留继续输入前的整窗，复查正文像素与计时终帧一致，核对原命中能直接复制，再验证不重开查找即可继续输入和复制、末版命中可复制。异常时按日志的进程号核对现场，仅处理本次启动的测试窗口。检查前后原图确认位置和新版标识，超过 1 秒明确报出。正文局部像素采样和应答并不覆盖每一帧。

### 长文与 PDF 关窗循环

在同一隔离桌面，使用上述工具、程序路径和两项指纹。工具会在测试账户中输入按键并通过真实剪贴板核对原文，覆盖该账户的剪贴板。只运行这一组测试，不在同一会话操作其他应用。Markdown 的最后一个参数必须是下文已生成的原版 5 MiB `sample.md` 绝对路径，同目录放 `trail.png`。PDF 使用内置测试生成器生成的 500 页版本。

```powershell
& $tool --isolated-desktop cycle-md pilot $exe $exeSha256 $dllSha256 $newFolder $sample
& $tool --isolated-desktop cycle-pdf pilot $exe $exeSha256 $dllSha256 $anotherNewFolder
```

连续保存及关窗循环异常时，Bench 先记录失败。仅当前台窗口、进程、程序路径、样本标题与内容仍相符且未尝试关窗时，才会按正常方式关闭该窗口。保留窗使用独立样本再次检查。失去前台或身份不符时不再操作，保留首错。

先用 `pilot` 做两轮，检查首尾原图。正式用 `full` 各 20 轮。留一份独立小文档，每轮向同一进程投递全新路径。以小写查找文末 `W20-END-NEVER-REPEAT` 或 `Site-500`，要求 Ctrl+C 实际读回原大小写。退出查找后用 Ctrl+Home 回文首或 Ctrl+G 跳至第 137 页。第一轮建立稳定画面参照，后续逐轮匹配两处正文。关窗后检查保留窗、样本和句柄，比较活动时、关窗后约 850 ms 以及末轮再静置 4 秒的用量。退出时复核阅读和绘制进程。首轮参照需人眼确认内容与跳转目标，不能单凭工具退出码断言内存稳定或已无后台任务。这组含固定等待和外部轮询，不用于打开或查找 P95。

### 方案与报告双窗

首次切窗回归使用 `recent-pair full`，最后一个参数为 `--synthetic-pair`，其余参数和 H 系列隔离样本目录与 `resume-md` 相同。仅在最近文档已开启的中文隔离账户运行，样本使用独立副本。普通版新进程先开空窗，再依次投递方案和报告。在报告的最近列表首次点方案，核对前台确实回到方案的原窗口，稳定后重新检查排序和去重。此用例不操作位置记忆。异常时保留现场。

Use `recent-pair full` with `--synthetic-pair` and the same isolated H fixtures as `resume-md`. With recents enabled, the first click on the Markdown entry from the PDF window must return to the original window and move its entry to the top without duplicates.

仅限前述 H 系列可丢弃测试账户。先确认位置记忆关闭且记录为空，最近文档开启，远图关闭。使用 `pair-md full`，最后一个参数为 `--synthetic-pair`，其余与 `resume-md` 相同。工具先验证 handoff 中两个原样样本，另建副本。通过真实设置开启位置记忆，点击相对链接，检查全角页码、查找和剪贴板。报告前台时改稿，返回方案，关闭报告再开，退出进程再开，核对位置、缩放、页数变化与指定页。成功后仅在仍为两份合成记录时通过界面关掉此轮开启的位置记忆。异常中断时保留现场，不自动清历史。工具内的 40 页报告不会打进产品。

### 慢开取消

仅在上述默认布局的中文隔离桌面，用关窗循环相同的 `cycle-md full` 命令分别把模式换成 `cancel-launch-md`、`cancel-open-md`、`cancel-update-md`、`cancel-find-md`，每次指定新目录。保留最后的原始 `sample.md` 参数。工具在新目录中串接 6 份已核验的正文用于首开或自动刷新，只在这个新建的 `slow.md` 副本上复用下节的机会锁，延迟首个读请求 5 秒。观察延迟显示的取消按钮，要求完成点击和回看时仍未解除延迟。单一进度文字须可见。释放后再等 3.5 秒，分别复核文件专用窗正常退出、原有空窗仍可用、更新前的旧版仍在。更新组会用系统剪贴板核对旧版命中。最后一组额外核实 415 宽查找条停底、取消不被遮挡、焦点及查询恢复，并将窗口还原到 920。若设备太快而未见取消，保留结果，不能计为已验证。CPU 从点按前起算，含输入和观测开销。

### 可控的本地慢图

在隔离账户运行 `& $tool --isolated-desktop slow-image $newFolder`，传入不存在的本地固定磁盘绝对目录。该工具只在自己新建的 `map.png` 副本上申请 [Level 1 机会锁](https://learn.microsoft.com/windows/win32/api/winioctl/ni-winioctl-fsctl_request_oplock_level_1)。使用仓库自制的座位分布图，最长等待读取 90 秒。看到 `READY` 后只在待测阅读器打开同目录的 `slow.md`，检查 `BREAK` 到 `RELEASE` 时间不少于 5 秒、期间图未出现、释放后图可见。若被其他进程提前触发、锁申请失败、进程退出非零或正文未出现，单列阻塞或失败。

趁等待执行查找 `COAST-511`、复制、调宽与滚动，令图移至上方屏外，保留目标行与邻文。按窗口 DPI 比较回填前后同一行的 Y。用手动翻回验证图已显示。另在 `BERTH-40`、`BERTH-100` 附近检查图表切换与折叠。测试工具与自制图片不进入阅读器。

普通版可用同一个样本执行 `arrivals-md full` 和 `panels-md full`。参数同 `cold-md`，不带额外样本路径。前者自动延迟首图五秒，期间查找、复制和调窗，取回填前、回填后与回顶的整窗。后者在图表源码切换和折叠开合前后记录整窗及控件位置。另从 100% 分别逐级缩到 25%、放到 400%，核对边界按钮禁用，每次点击比例复位。检查画面中的实际比例与图形，比较两次复位和原先 100% 图形的位置。核对匹配行、图表工具栏和折叠标题的文字位置，逐项测量，不能以退出码代替。

### PDF 验证样本

在中文隔离桌面使用 `overlays-pdf full`，只传普通版路径、EXE 和 DLL 摘要、未创建的输出目录。工具独占新建混排字段、蓝色既有外观及静态高亮三份 PDF。逐份核对适宽、查找、放大及退出查找的实窗，缩放前后都通过系统剪贴板读取原文，最后复核原件并正常关窗。

在仓库外创建一个空目录 `$fresh`，运行 `dotnet run --project tests/Glancy.Sample -c Release -- --pdf $fresh`。只在隔离账户中打开样本。生成器使用独占新建，逐份打印大小及 SHA-256。读取失败样本和扫描样本应分别提示提取失败和没有可搜索文字。保护样本另见 [Fixtures](tests/Glancy.Tests/Fixtures/README.md)。

| 样本 | 用途 | 字节 | SHA-256 |
| --- | --- | ---: | --- |
| survey-50.pdf | 50 页文字与每页独立 RGB 图片，首屏可见 Site-001 | 10,445,869 | `1471B2EDA03459D3EA49B8F42DE3A6D0493C93A5C46B42E6607863A265B9037B` |
| survey-500.pdf | 500 页逐页查找、跳转与关窗释放，末页唯一 Site-500 | 1,220,030 | `7016169EEC91C22CDE5B688EFBB5A7A6224E6C081A0951DF02891ECCBE62B837` |

### W3.1 长文阅读

普通版首次打开和换版都会按本次文档判断。达到 192 块，或达到 96 块且至少 65,536 个 UTF-16 单元时使用局部视图。小文档直接排版全文。`dotnet build tools/Glancy.LongRead -c Release` 使用同一策略，单独命名并停用任务栏集成。两者均不编入诊断协议、测量代码或分段开关。验证只在隔离账户中运行。下述观测命令仅限 Diag。

在 `apps/windows` 下使用已有的 .NET 10 Windows Desktop SDK 和依赖缓存。对同目录含 `trail.png` 的本地样本副本运行。

```powershell
dotnet build tools/Glancy.Diag -c Release
.\tools\Glancy.Diag\bin\Release\net10.0-windows\Glancy.Diag.exe --segmented C:\Temp\W31\sample.md
```

只有这个诊断构建识别 `--segmented`。省略参数仍用全文视图。新增自动用例可用 `dotnet test tests/Glancy.Tests -c Release --filter FullyQualifiedName~SegmentTests`。

- 后台解析一次，保存全文、来源和邻文。只为连续区间 `[first, limit)` 建树。正文位置一律用从零开始的全局块号和可读 UTF-16 偏移。只有访问局部根列表时减去 `first`。
- 普通阅读在中心块前后分别预留约四屏和五屏，每侧至少尝试取 6 块，最多 48 块，共不超过 97 块。距局部边界约 1.5 屏时增挂、回收。保留原文档和重叠块，用滚动后的可见字及其视口 Y 校正上方增删。只有对象可测时采用实测块边界。
- 单个文字容器内使用原生选区。跨容器、离屏拖选和全选使用同一对全局文字端点，按已挂载范围显示各局部选区。全选不强行挂齐全文，普通原生拖选只在捕获期间临时保留区间。用只读的 `spot NB-2049` 和 `spot NIGHT-ROW-END` 查看已挂载文字的两端坐标和可见性，`map` 核对实际选区。驱动仍须真实鼠标拖选和独立剪贴板读回。
- 唯一可见的主竖滑块使用全文估算距离。按栏宽、内容和块类型估高，用实际相邻块顶间距修正，换栏宽后失效。拖动期间冻结索引和滑块范围。正文原生滚动仍在局部视口中完成。

**一次同窗取证**。记录进程退出码及输入前后摘要。连续录制窗口，从文首用主滑块到稳定的全局 65%–75%，顺读至区间确实改变且回收计数增加，反滚后观察 1.5 秒。拖到底，回看一屏，再拖到底。两次分别在松手时和 +1.5 秒核对唯一尾句。以真实画面判断停顿、跳读及尾句，不补滚。

复用管道只读观测。`metrics` 的 `offset/scrollable/remain` 是局部量。拖动目标用 `requested/requestedMax`，稳定滑块比例用 `globalOffset/globalMax`。另列 `estimatedOffset`、不含页边距的 `estimatedTotal`、实测间距数 `measured`、目标块 `targetBlock` 和块内高度比例 `fraction`。用 `hit` 取实际全局块、原字偏移和 Y，`char 全局块,偏移` 复查同字。估算比例不能证明命中字。检查 `first/limit/mounted/peak/changes/retired/pinned`、`user/inputMs` 和 `endIntent`。`tailMounted` 只表示挂载了全文末块，`releaseMs/tailAtRelease` 记录最后一次松手，`tailVisible/tailY` 是查询时的末端几何。缺测时保留未判定。

**打开阶段抽查**。在 Diag 启动时直接传入文档，读取当前窗管道的 `opening`。仅统计第一次请求，用从窗口构造开始的累计毫秒表示。依次为开始读取流程 `begin`、PDF 快照到达 `bytes`、模型抵达界面线程 `model`、PDF 准备好目标页 `raster`、开始创建或挂接视图 `build` 和完成挂接 `commit`。重复阶段取最后一次，未到达的阶段不列出。仅供分解内部开销，普通版首屏以外部观测为准。

**只读诊断对照**。在隔离账户复用 `cycle-md full` 命令和同一份 `sample.md`，换成刚构建的 `Glancy.Diag.exe` 及其 EXE、DLL 指纹，另指定新目录。模式改为 `depth-md` 时按长文顺序实测，同时只读抽取全局比例、当前块、回收数和版本。模式改为 `retention-md` 时一次打开保留窗、长文和自动生成的 500 页 PDF，真实查找、复制、跳转和关窗，从保留窗查看对象和缓存是否释放。脚本只读本次同用户、同 PID 的诊断管道。后者包含诊断版主动回收，不能用于普通版时延或内存结论。

**关窗对象检查**。仅用独立的 Diag 和隔离样本。一次启动保留窗、5 MiB Markdown 与 500 页 PDF。通过保留窗管道读 `resources`，可以看到进程内的活动阅读窗、目录监听、图片与解码、PDF 固定快照、等待工作、瓦片、字节和文字层。分别在载入、跳转、关窗和静置时比对。`attachedJobs` 数当前各窗图片表中仍在处理的请求。`imageJobs` 覆盖整个进程的阅读图片请求，包含等待、读取、解码以及脱离窗口后还在收尾的请求。指标不含其他进程或系统缓存。

专查对象持有时在 Diag 命令行加 `--retention`。关窗仅记弱引用，最多保留 64 个窗口样本，每窗最多抽查 16 张图。最后一次关闭 1.6 秒后在后台请求两次托管回收，中间等待终结器。观察保留窗的 `collectedThrough` 追上 `closed` 后再读 `*Alive`，分子为仍可达数，分母为抽样数。未出现的类别没有样本。`survivingReaders` 用关闭时的格式与管道序号标记仍存活的窗口，不记录文件名或查询词。第一组回收后再隔 3.2 秒复查，待 `recheckedThrough` 追上 `closed` 后再次取样，区分终结器异步清理和持续持有。两次结果都保留，各自只说明观察时是否仍持有。此组不能用于正常速度或内存走势判断。普通版无该命令、记录和回收逻辑。

### 可复现的连续阅读样本

在仓库外创建一个空目录，按以下命令传给测试生成器。该工具不随阅读器分发。混合换行和随机种子固定，写入前校验 5,242,948 字节和 SHA-256，拒绝覆盖已有 sample.md。测试改稿另用副本。

```powershell
dotnet run --project tests/Glancy.Sample -c Release -- $fresh
Copy-Item "../../docs/design/samples/图件 样本/北窗席位.png" (Join-Path $fresh "trail.png")
Get-FileHash (Join-Path $fresh "trail.png") -Algorithm SHA256
```

配图为 516 字节，摘要 `9A75BE728BE228D8FAE6E4C89B3ED7385CFF6B5C73DE13B110AD2F83DFF679C4`。另用《排版测试》十列表格末列到 CSV 末尾做实窗双向拖选。模型测试只核对可读文字，系统输入及剪贴板另验。
