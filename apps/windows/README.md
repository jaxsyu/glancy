# Glancy · Windows

Glancy 使用 C#、.NET 10 和 WPF 原生窗口，只读打开本地 Markdown 和 PDF。一文一窗，切换文档时保留原窗的选区和阅读位置。

## Windows 开发中 · Unreleased

- 修复点击最大化可能多出一个系统按钮且窗口没有变化的问题。沿用 Windows 贴靠命中，按下和松开由顶栏同一个按钮处理。
- Fixed a maximize click that could draw an extra system button without resizing the reader. The title button handles the press and release while preserving the native snap hit target.

- 按 Ctrl+F 或返回查找框时，收起已弹出的顶栏提示，避免盖住输入或计数。
- Dismiss an existing toolbar hint when the find box appears so it cannot obscure the query or count.

- `size-md full` 仅限 96 DPI 的专用测试账户。真实拖动正常窗边框，双向核对两种文档新窗尺寸及松手后立即退出重开，最后用拖动恢复 920 × 710。中断时保留实况，核实尺寸后再继续依赖固定窗口的试验。
- `size-md full` requires a dedicated 96-DPI test account. Native drags check shared Markdown and PDF sizing and immediate quit/relaunch, ending at 920 × 710. After interruption keep the evidence and verify bounds before further fixed-layout trials.

- `frame-md full` 在隔离桌面以方案副本点击系统最大化与还原，左右留白各滚一格后返回，比对正文像素和正常窗边界。
- `frame-md full` uses the system maximize and restore buttons on an isolated desktop, then checks both reading margins for equal single-notch travel, exact return and restored bounds.

- 快速键入时先接收排队的按键，再定位最新词，避免在文中逐个跳向中间词。
- Find lets queued input finish before navigating to a match, avoiding jumps to partial queries during fast typing.

- 键盘返回查找时阻止停留在工具栏的指针弹出遮挡提示。主动悬停的按钮提示避开上方查找框。
- A parked pointer no longer triggers a toolbar hint on keyboard return to Find. Hover hints leave room for the search field.

- 引用竖线按整行留出上下圆角，嵌套无序列表改用空心圆，保留原有复制文本和查找位置。
- Quote bars span full lines with inset rounded ends. Nested unordered items use hollow bullets and keep their copy text and search offsets.

- `relocate-md full` 在隔离目录移走方案副本，验证旧版可找可复制，使用系统重新定位对话框后依次重建旧路径、原子替换新路径，确认只跟随新文件并撤销旧命中。
- `relocate-md full` moves a test copy, verifies find and copy on the previous version, then uses the native location picker. Recreating the old path and replacing the new one check watcher ownership and stale hit removal.

- 重复图标复用已冻结的矢量轮廓，每个按钮保留独立描边和 24 DIP 光学框，切换最大化或复制状态时只换轮廓。
- Repeated symbols share frozen vector geometry. Each button retains its own stroke and 24 DIP optical bounds, including when toggling maximize or copy state.

- 隔离桌面初始剪贴板序号为零时，先在查找框键入并全选复制独立标记，外读核对成功再输入实际查找词。工具不直接写剪贴板。
- When the isolated clipboard starts at zero, the trial first types, selects and copies a distinct token in the find field and verifies the external read. The harness never writes the clipboard directly.

- 仅供初始两项均未指定的可丢弃中文隔离账户使用 `handler-md full`。设置中单独选 Notepad、取消切换，移走方案副本后验证交接被拒且命中保留，再重开核对并清除。
- Use `handler-md full` only on a disposable Chinese desktop with both handlers unset. It checks Notepad selection for Markdown, cancellation, rejection after moving the copy, the current match, persistence and clearing.

- 同一则 Markdown 或 HTML 引用的 3 DIP 圆头竖线贯穿段间留白，相邻独立引用之间断开。阅读与预览共用可见区域绘制，不合并原生段落。
- Markdown and HTML quotes share one rounded 3 DIP bar across paragraphs. Separate quotes keep a gap. Reading and preview draw visible bars while preserving native selection boundaries.

- 语言菜单的键盘验证要求同一进程弹出窗内仅目标项持有键盘焦点。另核对前台窗口、焦点冲突、回车后的按钮名称与重开状态。
- The language trial requires a single focused item in the same process’s popup. It also checks the foreground owner, conflicting focus, activation and state on reopen.

- 键盘、文件对话框和排版样本在复制命中前用 Ctrl+Insert 核对查找框无选区，再全选查询做阳性对照，两次复制分别核对系统剪贴板序号及内容。
- Keyboard, picker and layout trials check for an empty find selection with Ctrl+Insert before copying a match. A selected query must then produce another independent clipboard change with the typed text.

- `quotes-md` 和 `colors-md` 分别使用《引用与分隔线》《HTML 颜色》的原样副本。检查回顶、折叠命中、恢复与外部复制，`full` 补 16/630、580 和 360 深色与复位。
- `quotes-md` and `colors-md` exercise the original quotation and HTML color samples, including return to top, disclosure search, restoration and clipboard checks. `full` adds 16/630, dark narrow windows and reset.

- 独立启动计时支持普通冷开和热开所用的可复现 100 KiB 中英样本。保留旧样本的路径和摘要校验，两个系列分别分析。
- The isolated startup timeline can use the same reproducible 100 KiB bilingual sample as regular cold and warm opens. The original file-based baseline remains separately verified and reported.

- `fresh-md` 仅用于全新可丢弃的英文测试账户和无外图的原样《方案》。先核验系统语言与外观、最近文档开、位置关、远图开，再用真实控件改为浅色、简体中文和关闭远图。`full` 立即重开核验。
- Use `fresh-md` only on a new disposable English profile with the verified offline plan. It checks the initial language, theme and privacy choices before selecting Light, Simplified Chinese and remote images off via the UI. `full` verifies the changes after reopening.

- 外部打开菜单和设置会过滤名称或程序标识中带隐藏方向控制符的处理程序，防止误认交接目标。正常多语应用名不受影响。
- The Open With menu and preferences exclude apps with hidden directional controls in their names or identifiers. Ordinary multilingual names remain available.

- 独立启动计时版细分 HWND、首轮外框与正文测量、排列和落点恢复。首个渲染回调后停止记时，仍以外部可读帧和滚动确认实际打开。
- The isolated startup build times native window creation, first shell and document layout, and position restoration. Collection ends on the first rendering callback after commit. The external readable frame and scrolling checks still determine opening time.

- `picker-md` 在隔离桌面从空窗按 Ctrl+O，仅向归属、标题、文件名输入框和焦点全部核实的系统对话框输入自制副本路径。`full` 先验证取消。保留阅读窗口原图，不截图系统目录。
- `picker-md` uses Ctrl+O from Home on the isolated desktop. It checks dialog ownership, title, focused file name field and exact input before submitting a sample path. `full` first tests Cancel. Only the reader is captured.

- 键盘查找先检查输入框无选字，再核对独立剪贴板和命中计数。报告第 42 页同时核对唯一的维护成本和两笔 3,200。
- Keyboard find now checks the query has no selected text before reading the clipboard. Page 42 exercises the unique maintenance label and both occurrences of 3,200.

- 语言切换试验对比前台窗口和同一进程菜单的辅助功能焦点，名称只记固定语言选项。按 Enter 前仍须验证焦点。
- The language trial compares foreground focus with the same process’s menu items, recording only known language labels. It still requires verified focus before Enter.

- 隔离桌面 `keyboard-md` / `keyboard-pdf` 使用原样方案、报告的副本，检查目录或书签的键盘浏览、页码、中文查找、外读复制与关窗。`full` 增加环绕、缩放、翻页和专注，保留原图。输入 Unicode 不计入输入法组词验证。
- `keyboard-md` and `keyboard-pdf` check outline navigation, page entry, Chinese find, clipboard output and close on verified sample copies. `full` adds wraparound, zoom, paging and focus mode. Unicode keystrokes do not exercise IME composition.

- 用 Tab 移到 Aa 的「恢复默认排版」时，完整显示按钮顶边的焦点框。
- In the Aa panel, the Reset layout button now shows the full focus outline when tabbing to it.

- 语言、打开方式和右键菜单支持 Home 和 End，直接聚焦第一个或最后一个可用选项。
- In the language, app and context menus, Home and End move focus to the first and last available items.

- 启动时直接使用偏好中的主题，只有显示打开文件界面时才加载红山茶图标。
- Startup uses the saved theme directly and loads the camellia on the open screen only when that screen appears.

- 启动时并行读取本机偏好和加载窗口资源。打开文档前仍先确认远程图片开关，损坏的偏好继续默认关闭远图。
- Glancy reads local preferences while loading window resources. It still checks the remote image setting before displaying a document and keeps remote images off when preferences are damaged.

- 在 Aa 或阅读设置中按住预览，再用 Tab 移到其他控件，画面会立即恢复，不必等到松开鼠标。
- Tabbing away from a preview in Aa or Reading settings now restores the view immediately, even with the mouse button held.

- 确认清除记录或打开链接时，等按钮实际显示后把键盘焦点放到「取消」。切回窗口时仍可用 Tab 选择操作。
- Confirmation prompts focus Cancel when the buttons appear. Returning to the window keeps the choices reachable with Tab.

- 同一行里有多处查找命中时，核对原文和首尾位置后复用实际字距，减少滚动时逐字查询排版的开销。
- Dense search matches reuse verified character positions on the same line to reduce layout work during scrolling.

- 带删除线、下划线或上下标的命中只描边，搜索时仍能看出原文的标注。
- Outlined matches preserve strike-throughs, underlines and raised or lowered text.

- Markdown 查找在彩色单元格和深色主题下沿用原字形，命中文字与底色分开绘制。选区覆盖时保留当前项底线。
- Markdown search keeps the original glyph positions and paints contrasting text on each match, including coloured cells and dark mode. The current underline remains visible through selections.

- 超宽表格超出 256 列时，坏图说明只撑开当前行，保留其他行的正常间距。
- In tables wider than 256 columns, missing-image messages expand just the row they belong to.

- 图片等待区按版心和声明尺寸预留空间。文件缺失或网络图片关闭时，原位置分行显示图名与原因，表格不再把说明裁成缩略图大小。
- Image placeholders reserve space for the column and declared dimensions. Missing and disabled images show a separate description and reason, including inside tables.

- 冷启动打开单个本地 Markdown 时，主进程在加载界面资源的同时读取正文。
- When opening one local Markdown document, the primary process starts reading while the interface loads.

- 横向查找会为表格两端的渐隐让出空间，近乎满栏的命中优先保全首尾。
- Horizontal search leaves space for table fades and keeps both ends of a nearly full-width hit in view.

- 任务清单的完成与未完成方框同大、随字号缩放，读屏可辨状态，原文与复制内容保持不变。
- Task boxes now share one size at each zoom level and expose completion to screen readers while preserving copied text.

- 外部改稿替换了查找词、仍能辨认原段落时，保留正在读的行在窗口中的高度。旧命中不再可复制。
- When an external edit replaces the search term in an identifiable paragraph, the reading line keeps its position and the retired match cannot be copied.

- 宽表只在还可横滚的一侧淡出，提示被截断的列。固定首列时保留分隔线，高对比度下不淡化文字。
- Wide tables fade at edges with more columns to reveal. A pinned column keeps its divider. High contrast keeps the text fully opaque.

- 新窗口在创建界面时并行读取所请求的 Markdown。提交正文前仍检查文件身份、换版和取消状态。
- New windows read the requested Markdown while the interface is being created. They still check file identity, revisions and cancellation before displaying the text.

- 向已运行的阅读器再投递文档时，发送进程会先完成交接。只有实际接收窗口的一端加载应用外观和阅读组件。
- A second launch can hand off documents before starting the WPF application. The process that owns the windows loads the reader and its appearance.

- 长文打开时只排版阅读位置附近的连续内容。查找、目录、滚动条和复制仍覆盖全文，短文保留原来的原生视图。
- Long Markdown files lay out a continuous range around the reading position. Search, outline, scrollbar and copying still span the complete document. Short files keep their native full view.

- 阅读偏好中，浅色和跟随系统色块的选中边框不再被面板裁切。
- The outer theme swatches now show their full selection outlines in reading preferences.

- 正文中的原生拖选也能用 Esc 取消，光标回到正文后可在同一段中重新选择。
- Escape clears native text selections, so another drag can select a smaller passage within the previous range.

- 全选长文时不再把光标放到屏外临时排版的末端。复制仍包含完整正文。
- Selecting all in a long document no longer sends the caret to the temporary layout boundary. Copy still includes the complete text.

- 不同实例保存偏好时只合并各自改动。退出或重试保存阅读宽度时，会保留其他实例已经关闭的远程图片设置。
- Saving or retrying layout changes preserves the remote image choice saved by another instance, including on exit.

- 设置窗口会就地显示偏好读写问题。自动加载远图的更改立即开始保存，写入失败可直接重试。读取失败时保留原文件并说明更改仅在本次使用时有效。
- Settings now shows preference errors where you made the change. Remote image choices start saving immediately. Retry a failed write directly, or keep working for this session if the previous file can’t be read.

- 已有偏好缺少版本、远图开关或存在重复字段时，保留文件并暂停自动加载远程图片，避免意外联网。全新安装的默认选项不变。
- Glancy keeps incomplete or ambiguous preferences intact and pauses remote images when a stored version or image choice is missing or a setting repeats. New installations keep the usual default.

- 关闭窗口时主动解除正文排版和选择控件的关联，避免少量仍存活的窗口对象继续保留长文与图片。
- Closing a reader detaches its text layout and selection controls so a lingering window reference does not retain the full document and its pictures.

- 阅读器声明支持 Windows 长路径。在本机已启用相应策略时，支持长路径的系统接口可以直接使用该能力。资源管理器和外部应用仍可能限制路径长度，Glancy 不改系统策略。
- The reader opts into long paths on Windows where the system policy allows them. Explorer and external apps may still limit path lengths. Glancy leaves system policy unchanged.

- 窄窗目录打开时，再点“查找”会回到原查询。关闭设置时，先前控件已不可见的 PDF 窗口也可以立即用键盘翻页。
- Choosing Find while a narrow outline is open returns to the existing query. When the previous control is no longer visible, dismissing settings returns keyboard navigation to the PDF.

- 按 F11 进入专注后会短暂提示退出键。指针移动或键盘聚焦时，右上角的退出按钮会显现。高对比度下保持清晰。
- Entering focus mode briefly shows the exit shortcut. The exit button brightens with pointer movement or keyboard focus and stays clear in high contrast.

- 打开标题栏浮层或窄窗目录时，查找框暂时让开。关闭浮层后保留原查询、插入点和选区。进入专注会收起临时目录，宽窗目录偏好保持不变。
- The Find bar steps aside for toolbar panels and the compact outline. Dismissing them preserves the query, caret and selection. Focus mode dismisses the temporary outline without changing the wide-window preference.

- 目录跟随阅读位置滚动时，只标记最新章节，避免跳转后上一节仍显示蓝色标记。
- When the outline scrolls to follow a jump, only the current section keeps the blue marker.

- 辅助技术可识别确认对话框及其问题标题。
- Confirmation dialogs expose their question and dialog role to assistive technology.

- 清除确认期间若其他窗口更新了记录，保留新内容并提示重新确认。
- If another window updates the records during confirmation, Glancy preserves the changes and asks you to confirm again.

- 隐私、链接与附件确认在发起窗口内跟随语言和主题。取消优先获焦，清除位置和关闭记忆分别说明后果，外部目标可选中复制。
- Privacy, link and attachment prompts follow the window language and appearance. Cancel receives focus first. Clearing and disabling positions have distinct explanations. Destinations are selectable.

- 图片较慢且占位覆盖当前阅读行时，优先从图下可见正文找回位置，减少回填时的跳动。
- When a slow image occupies the reading line, the reader can hold the visible text below it in place as the picture loads.

- 打开两份同名文档时，顶栏和读屏会补充足以区分它们的文件夹名。窄窗优先保留路径中的区别和扩展名。关掉另一份后恢复为文件名。
- When two documents have the same name, the title bar and screen reader include the distinguishing folders. Narrow windows give priority to the distinguishing text and extension. Closing the other copy restores the plain file name.

- 长文独立候选从文首或文末查找及跳转时，若目标靠近已排版范围边缘，先补足上下文，避免同一句停在不同高度。
- In the long-reading candidate, searches and heading jumps now prepare enough text around a target near the edge of the rendered range to keep its position consistent from either direction.

- 在代码复制按钮、公式或折叠按钮上使用 Shift+F10，菜单现在贴近焦点显示。
- Shift+F10 now opens the menu beside the focused code copy button, formula or disclosure control.

- 预览启动期间切换明暗时，已创建的文字、背景和表格也同步跟随宿主。
- Markdown preview refreshes the existing text, paper and tables if its host changes colors during launch.

- 当前用户安装器提供开始菜单和打开方式，默认不接管文件关联。可选 Markdown 预览避开已有处理程序，卸载保留用户偏好与阅读记录。
- The per-user installer adds a Start menu shortcut and Open With entries. It preserves default apps, existing preview handlers and reading data on removal.

- 提供独立的 Markdown 预览组件，复用阅读排版、表格、折叠与数学公式。支持深浅色和滚动，长文提示预览范围，图片保留说明。
- A separate Markdown preview reuses reader typography, tables, disclosures and math. It supports scrolling and light or dark themes, labels partial previews and shows image alternatives.

- 宽代码横滚时沿用独立阅读区的主题底色，放宽窗口恢复正文后仍保留圆角。
- Wide code now follows theme changes in its own scrolling area and keeps its rounded frame after widening.

- 同时从应用和任务栏移除不同文档时保留两次选择。其他安装持有的旧记录不能重新发布到任务栏。
- Keep both removals when Glancy and Windows drop different entries at once. A second installation can no longer republish a stale list.

- 关闭最近文档或清空后立刻打开新稿，也会先核对 Windows 清空旧分类的结果。
- When hiding recents or opening a new document just after a clear, check that Windows removed the previous category.

- 最近文档同步到 Glancy 任务栏跳转列表，遵守系统隐私。单条移除只影响应用内列表及其自建分类。两处清空还会请求 Windows 清除 Glancy 的最近与常用项。保留固定项、系统全局历史、其他应用和阅读位置。
- Sync recent documents to Glancy’s Jump List where Windows permits. Removing one affects only Glancy and its custom category. Both Clear actions also clear the app’s automatic destinations, keeping pins, global history, other apps and reading positions.

- 短表格的文字在行内垂直居中，缩放时仍与表头、行线和选区对齐。
- Center short table cells vertically so text stays aligned with borders and selections when zooming.

- 交接时核对两端实际持有的匿名内存、账户、会话及安装路径。退出期间等待原进程保存完记录，仅在请求发出前重选。
- Handoffs validate both private sections, accounts, sessions and installation paths. A relaunch waits for a retiring reader to finish saving and never resends an issued batch.

- 从宽代码复制按钮按 Home / End 可直达长文首尾，保留先前的局部选择。
- Home and End on the code copy button navigate the full document even after a selection in wide code.

- 普通版多次启动通过当前账号、当前会话的临时共享内存交接本地路径。每批独立确认并限时，关闭后释放，不需要诊断管道或磁盘中转文件。
- Repeat launches pass local paths in temporary shared memory scoped to this user and session. Each batch expires and has its own acknowledgment. No diagnostic channel or staging file is needed.

- 长文滚动条在抵达代码、图表和公式之前，按实际标题栏和预留高度估算位置。
- Long documents account for code headers and reserved diagram and equation heights before those blocks enter the viewport.

- 调整宽窗或展开目录时，代码栏跟随居中文字列。复制按钮上可翻页，菜单键指向当前代码块。
- Code headers track the centered column on wide-window and outline changes. Page keys work on Copy, and the menu key targets that block.

- 代码块采用圆角底板，块头显示语言和整段复制按钮。横移时按钮仍可用，只为屏幕内的块头创建控件。
- Code blocks have a rounded background, a language label and a Copy button that stays in place during horizontal scrolling. Only visible headers create controls.

- 按 Esc 回到正文时去掉包住整个视口的虚线框，图表和行内公式保留自身的键盘焦点标记。
- Returning to the text with Esc no longer outlines the whole viewport. Charts and inline equations retain their own keyboard focus indicators.

- 从源码切回图表后直接 Ctrl+C 复制所选片段。聚焦画布或使用图表复制按钮可取整段源码。
- Ctrl+C immediately after switching back to a diagram copies the selected excerpt. Focus the canvas or use its Copy button for the full source.

- 跨段选区覆盖图表和公式，切回图形保留源码选文。右键点行内公式两侧均可复制对应源码。
- Cross-block selections include rendered diagrams and math. Source selections survive a change of view, and either side of an inline formula offers its source menu.

- 宽公式滚出屏幕、切换源码或更新其他段落后，回到原有横向位置。
- Wide equations keep their horizontal position when scrolled out of view, switched to source and back, or left unchanged during a reload.

- 长段只为近屏公式准备图形，过宽的行内式保留原文。放宽或调小字号后再检查能否排入。
- Long paragraphs prepare nearby equations only. Oversize inline formulas stay literal until a wider column or smaller font can fit them.

- 公式保留跨段和长属性的 HTML 边界，封闭内容里的图片、链接继续保持原文。多矩阵共享行数、格数限制。
- Math preserves HTML boundaries across paragraphs and long attributes. Images and links in unsupported wrappers remain inert. Matrix limits apply across the entire expression.

- 右键或用键盘查看和复制行内公式源码。块级公式可原位切换，长式独立横滚。专用复制只去掉定界符或围栏，保留内部空白。
- Use the context menu or keyboard to inspect inline math. Display equations switch in place and scroll horizontally within their block. Copy source removes only delimiters or fences and preserves whitespace.

- 数学公式在视口附近离线排版。支持行内、独立、两类 math 围栏，分数、积分、矩阵、分段和中文混排。查找原文会临时显示源码，手动查看源码的选择随同一公式保留。
- Nearby equations are typeset offline, including inline and display expressions, math fences, fractions, integrals, matrices, cases and Chinese text. Find reveals the original source temporarily. Manual source choices persist for unchanged equations.

- 识别行内与独立公式并保留原始定界符、换行和缩进，供查找和普通复制使用。价格、代码和链接继续按原文阅读。
- Inline and display formulas retain their delimiters, line breaks and indentation for search and ordinary copy. Prices, code and links keep their original meaning.

- 从图表切回正文全选或拖选后，复制跟随选区。
- Selecting the document after using a chart returns copy focus to the text.

- 从查找框转到固定列链接拖选时，松开后 Ctrl+C 复制这次手选的正文。
- After dragging from a pinned link while Find has focus, Ctrl+C copies the selected document text.

- 焦点在图表上时，Ctrl+C 复制源码，Ctrl+加减和 Ctrl+0 操作本图。图表支持拖动、滚轮与可用的捏合手势，正文缩放独立。
- With focus on a diagram, Ctrl+C copies its source and Ctrl+plus, minus or 0 zooms only that diagram. Drag, wheel and supported pinch gestures work independently of text zoom.

- 图表按栏宽铺开，离屏且失焦后释放图形。改动其他段落时，未变的图表源码保留横向位置。
- Diagrams fill the text column and release offscreen drawings once focus leaves. Unchanged source views keep their horizontal offset after edits elsewhere.

- 系统高对比度下，图表按实际窗口底色选择系列颜色，文字和连线使用系统前景色。
- High-contrast diagrams use the system foreground for labels and connectors, and choose series colors for the actual window background.

- 宽表横滚后，按下和松开鼠标都按固定首列的原文字形判断链接，仍可跨列拖选。
- Link presses and releases on a pinned column use the original glyphs after horizontal scrolling. Dragging still selects across columns.

- 查找滚动时将原先的手选范围随正文一起绘制，防止旧选区盖在别处。等宽代码补充系统表情和符号字体。
- Finding text keeps the manual selection on its original characters as the page scrolls. Monospace code can fall back to system emoji and symbol fonts.

- 标记为 mermaid 的围栏在靠近视口时离线绘成 WPF 矢量图。可查看源码、复制、独立缩放和平移，或在单独窗口全屏阅读。查找临时显示源码。改稿后只跟随能确认身份的原图。
- Fences marked mermaid render offline as WPF vectors near the viewport. Switch to source, copy, pan, zoom or open a separate full-screen window. Search reveals source temporarily. Diagram windows follow only unambiguous revisions.

- 连续空首列的长表只检查可见行和邻行，减小横滚后移动鼠标和查找标记的开销。
- Long tables with blank leading cells restrict pointer checks and highlighting to visible and adjacent rows.

- 在重排和定位完成时重绘查找标记，避免折叠内容附近只有计数，看不到当前命中。
- Refresh search highlights after layout and navigation so the current result stays visible near expandable content.

- 横滚宽表时，固定首列保留原始表头和内容。点击链接按固定后的文字区域判断，列内留白不会触发跳转。
- The pinned column keeps its original header and content while scrolling. Link targets follow the pinned text and exclude cell padding.

- 代码块移出着色缓存或着色失败时恢复当前主题的源码色，防止长文换色后残留旧配色。
- Code falls back to the current theme when highlighting fails or leaves the cache, so long documents do not retain stale colors.

- 代码围栏先显示完整源码，靠近视口时离线着色。支持 30 组语言和别名，XML 使用自己的语法。切换主题复用字符范围，未标记、未知、超限或渲染失败时保留原文。
- Fenced code is readable immediately and gets offline highlighting near the viewport. Thirty language groups include aliases and a separate XML grammar. Theme changes reuse the same ranges. Untagged, unknown, oversized or failed blocks remain plain text.

- HTML 圆角容器和表格固定列在首轮文字排版后绘制，无需先改变窗口大小。
- Draw HTML panels and pinned columns after the initial text layout without waiting for a resize.

- 从查找框打开应用选择或阅读偏好后返回原焦点。点击折叠标题后可直接按空格或回车，正文支持 Shift+F10 和菜单键操作当前内容。
- Restore focus after choosing an app or inspecting reading preferences. A clicked disclosure label accepts Space and Enter. Shift+F10 and the Menu key target the current reading position.

- 修复右键查看 HTML 或复制代码时，菜单分隔线误用菜单项样式导致的闪退。
- Fixed a crash on opening the HTML or code context menu. Its separators now retain their native style.

- 跳出宽表时清除固定首列。固定区不会显示被遮挡链接的地址，键盘菜单也跟随点击位置。
- Leaving a wide table clears its pinned strip. Links behind the strip no longer show misleading hints and the keyboard menu follows the visible cell.

- 超宽表可用空间至少 480 DIP、首列不超过三分之一时，横滚保留首列。查找、选区、链接和图片重试按固定后的实际位置响应。
- Horizontal scrolling keeps the first column visible when at least 480 DIP is available and the column fits in one third of that width. Find, selection, links and image retry use the displayed positions.

- 拖选经过图片时，图片左右分别对应替代文字的开头和结尾，空单元格也有自己的选区边界。
- Dragging across a picture uses its two sides as the edges of its alternate text. Empty cells retain their own selection boundaries.

- 极宽表在最大字号下也会优先折行，轻微移动指针仍能点开表内链接。
- Extremely wide tables wrap at the largest type size. Minor pointer movement no longer cancels a table link click.

- 多行 Markdown 与 HTML 单元格按内容分配列宽，长说明和路径在格内换行。日期与短编号优先保留一行。复制保留原有制表符与显式换行。
- Multiline Markdown and HTML tables allocate space by content, wrap paths and descriptions inside native cells and keep short dates and IDs together. Copy retains tabs and explicit breaks.

- 主动移开查找后，键盘打开的代码和 HTML 菜单使用当前正文插入点，避免复制先前命中处的源码。
- After leaving a search result, keyboard code and HTML actions use the current reading caret to avoid copying the earlier match.

- 右键或按 Shift+F10 可查看和复制原始 HTML，保留未解码的实体、属性和原换行。代码块另可整段复制。
- Right-click or press Shift+F10 to inspect and copy original HTML, including entities, attributes and line endings. Code blocks also offer a full-block copy action.

- 详情和容器里的图片、表格与预格式段按内侧实际可用宽度排版，收起时保留末端留白。
- Images, tables and preformatted text fit the space inside panels and details, with trailing padding preserved when collapsed.

- 向上跨屏拖选时，原生选区跟随移动中的指针，避免滚动位置被拖动起点拉回。
- When dragging up across the viewport, the native selection follows the moving end so the original anchor does not pull the page back.

- 大段折叠正文共用一个不可见占位，减少长文滚动的控件数量。拖动滚动条时，折叠引起的距离变化会等到松手再应用。
- A collapsed run of paragraphs uses one invisible placeholder. Scroll distances stay fixed while the scrollbar is being dragged.

- HTML 的原生行内排版支持强调、高亮、上下标、键名及对齐。带颜色的段落、容器和表格会随主题调整明暗与对比度。
- Native HTML formatting supports emphasis, highlighting, super- and subscripts, key labels and alignment. Colored paragraphs, panels and table cells adapt to theme and contrast changes.

- 长文收起详情后滚动条跳过隐藏正文，下一章节仍可到达。
- The long document scrollbar skips collapsed details and keeps the following section within reach.

- 收起详情后，隐藏的选区不会进入复制与查找框。只改摘要再保存时，仍在查看的命中可继续展开。
- Collapsed selections no longer supply text to Copy or Find. A followed match can reopen its details after a change to the summary.

- 手动收起详情后，即使重新开启远图或刷新了正文，隐藏的首图也不会预载。
- Once you collapse details, the first image inside stays out of prefetch when remote images are re-enabled or the document reloads.

- 点 HTML 摘要或用空格、回车展开详情，读屏可获知展开状态。查找时临时显示命中所在的内容，退出查找保留手动选择，普通复制跳过收起部分。
- Click an HTML summary or use Space or Enter to toggle details. Screen readers can query its state. Search opens hidden matches temporarily, respects manual choices and excludes collapsed text from normal copy.

- 嵌套代码示例与超长标签中的图片和链接保持惰性，即使中间隔有空行。
- Links and images stay inactive inside nested code examples and oversized tags, including across blank lines.

- 可读的 HTML 文字、标题、图文、预格式段和表格参与查找与复制。容器内标题保留在正文，目录只列外部标题。损坏或含主动内容的片段按原样显示，不激活其中的图片和链接。
- Search and copy readable HTML text, headings, illustrations, preformatted sections and tables. Nested headings stay in the body. Broken or active fragments appear as source with their links and images disabled.

- 确认期间普通处理程序被替换时终止交接。位图附件需能读取首帧像素。
- Handoff stops if the confirmed desktop program changes. Bitmap attachments must have a readable first frame.

- 点击相对附件链接后，确认具体应用和原路径才会交接已核验的文本、配置、源码、位图、plist 和简单 RTF。网页、Office、复杂 RTF、疑似含公式的表格、体积超限或无可核验应用时只可确认后在资源管理器选中。脚本、快捷方式与未知格式不交接。
- Activated relative attachment links ask before opening verified text, configuration, source, raster images, property lists or simple RTF in a named app. Markup, Office files, complex RTF, possible spreadsheet formulas, oversized files and missing verified apps offer selection in Explorer only. Scripts, shortcuts and unknown types are refused.

- 跨空行的注释与原始文本闭合后，后续章节、链接仍能正常使用。
- Headings and links after multiline comments and raw text remain available.

- 查找框内也能用 Ctrl+0 恢复 PDF 适宽，取消跳页回到当前查找框。微调宽窗 PDF 顶栏间距。
- Ctrl+0 also restores fit width from Find. Esc from page editing returns to the open search field. Adjusted PDF toolbar spacing in wide windows.

- 注释、CDATA 和原始文本中的结束标签不再提前暴露隐藏图片。首图预读预算用尽时不再发起预读。
- End tags inside comments, CDATA and raw text no longer expose hidden pictures. Speculative downloads stop when their storage budget is full.

- 先识别跨空行的 HTML 容器，再处理其中的链接和图片，避免折叠或不安全的内容提前访问网络。
- HTML wrappers are identified across blank lines before their links or pictures can cause activity, including inside collapsed and unsafe content.

- 远程图片默认开启，可在「设置 → 隐私」跨窗口关闭。图片提供方可能获知 IP 地址和访问时间。视口附近优先，空闲时可提前读取第一张合规正文图片。
- Remote pictures load by default. Turn them off in Settings → Privacy for every window. Hosts may learn your IP address and access time. Pictures near the viewport take priority. The first eligible body picture may load in advance.

- 表格内图片载入或调整字号后重新计算横向范围。同名图片替换后再次请求大图时，尺寸与内容一起更新。图片缺失时保留足够点击空间，替代文字仍能打开原链接，右侧图标可单独重试。
- Image cells now update the horizontal scroll range after loading and text-size changes. A new version of a picture updates its dimensions and pixels together on reload. A missing linked picture reserves space for clickable alt text, with a separate retry control.

- 空选区右键菜单也跟随界面语言，支持菜单键及 Shift+F10。切走窗口会结束按住预览，切回后可继续原来的查找。
- The context menu follows the app language even without a selection. Use the menu key or Shift+F10. Switching windows ends a held preview and lets you resume an active search when you return.

- 本地图片在正文显示后按需载入。支持 PNG、JPEG、WebP 和 GIF 静态首帧。同图复用，可按当前窗口及屏幕分辨率补清晰度。找不到原图时可在原处重试。
- Local PNG, JPEG, WebP and GIF pictures load near the reading position after text appears. Glancy shares first frames, increases detail for larger views or displays, and lets you retry missing images in place.

- 如果链接所指的文件在点击后被替换，打开前会停止并提示重试，避免加载错误版本中的资源。
- Opening a link stops before reading a file replaced after the click, so the replacement cannot start loading resources.

- PDF 长选区复制会在切换窗口或剪贴板已改变时让出。页码输入会阻止迟到的书签或查找打断操作，窄窗顶部的命中会避开查找栏。
- Pending PDF copies yield to window or clipboard changes. Page editing cancels late jumps, selected bookmarks on the same page remain marked, and the search bar moves away from matches near the top.

- 点击文档链接时先检查本地文件和版本，再跳到文内标题、打开或复用另一扇阅读窗。PDF 支持 `#page=42` 这类显式目标，返回来源可切回仍打开的原窗。网页显示实际地址，确认后才交给系统浏览器。
- Follow local headings or open verified Markdown and PDF links in a separate or existing window. Explicit page links such as `#page=42` take precedence over saved positions. Back focuses the original window. Web links show the destination for confirmation.

- Windows 阅读窗口已接入 PDF 连续翻页、Ctrl+G、书签、适宽与适页、文本层查找和复制。保存新版本时先准备目标页，失败保留旧版。受限或无法安全显示的内容会提示原因。
- The Windows reader now offers continuous PDF scrolling, Ctrl+G, bookmarks, fit modes, text search and copying. Reloads prepare the destination page before replacing the visible edition. Unsupported or restricted content shows a reason.

- 安装目录保留 PDFium 和第三方组件的完整离线声明，可从关于页查看位置。
- The About page identifies the installation folder containing the complete offline PDFium and third-party notices.

- 设置页签用键盘导航时才显示焦点轮廓，调整了阅读页数值控件和关于页的留白。
- Settings tabs show focus outlines for keyboard navigation. Reading controls and About spacing have been refined.

- 宽表与代码使用跟随主题的细圆角横滚条，悬停与拖动时增粗。
- Tables and code use thin, rounded horizontal scrollbars that follow the reader theme and expand on hover or drag.

- 修复连续跨块拖选或打开复制菜单时，宽代码与表格可能意外横滚到起点的问题。
- Keep wide code and tables at their horizontal position when replacing a cross-block selection or opening its copy menu.

- 横滚超长单行代码时，仅为可见范围准备密集英文查找标记。
- Very long left-to-right code lines restrict dense search highlights to the horizontal viewport.

- 原章节消失后按新版可滚动高度恢复阅读比例，即使整份新版只有一个长段落也能回到相近进度。
- When a section disappears, progress follows the new scrollable height, even when the replacement is a single long paragraph.

- 给段落新增标题后，唯一可确认的命中会保留。较晚排版的宽表也会在尺寸就绪时恢复原有横移位置。
- A unique match can survive a new heading. Wide tables that finish layout later can restore their horizontal position when ready.

- 删除整个章节后，避免把它的选区或横移位置误套到其他章节的同文段落或表格。
- Deleting a section no longer transfers its selection or horizontal position to identical content in another section.

- 查找图片替代文字会定位到图片本身。文首命中若被浮层挡住，查找栏会移到下方。
- Finding alternate text brings the image into view. Find moves to the bottom when it would cover a match at the start of the document.

- 查找高亮按可见行绘制。手选部分优先显示选区，同时保留当前命中的下划线。
- Find highlights follow visible lines. A manual selection takes precedence while the current match keeps its underline.

- 原命中消失后，从当前视口继续前后查找。优先保留完整原段，输入法组词时不接管确认和取消键。
- When a match disappears, continue from the current view. Prefer the intact original passage. Leave Enter and Escape to the input method while composing.

- 外部保存后优先回到原字和未变的表格单元格。未改内容保留选区和横移位置，原段找不到时回到原章节或相近进度并提示。
- After a save, return to the same character or unchanged table cell. Preserve selections and horizontal offsets on unchanged content. If the passage disappears, show a brief notice and return to its section or nearby progress.

- Ctrl+F 可用短选文查找全文，F3 或 Enter 前往下一处，配合 Shift 返回上一处。保留原文大小写，当前命中可复制。保存后只保留能确认的当前项，宽表自动揭示命中列。
- Use Ctrl+F to search the entire document with a short selection. F3 or Enter advances, Shift reverses. Copy a match in its original case. Saves retain only recognizable matches. Wide tables reveal the matching column.

- 正文区域也可直接接收拖入的文件，拒绝仅允许移动的投递。宽窗工具间距稍作调整。鼠标打开菜单后可按 Tab 或方向键开始键盘浏览。
- Drop a file directly on the reading surface. Move-only drops are rejected. Wide windows have more space between tools. Press Tab or an arrow to enter a menu opened with the mouse.

- 保存改稿后，键盘浏览继续跟随同一目录项。专注时 Ctrl+B 可直接显示目录。
- Keep the keyboard browsing position in the outline after a save. Ctrl+B also opens the outline in focus mode.

- 从横滚代码或表格的行尾留白向前拖选也能跨块连续复制。
- Dragging backwards from the trailing space of a code or table row now extends the selection across blocks.

- 按 Ctrl+B 浏览文档目录。方向键浏览和折叠章节，回车跳转，定位按钮可找回当前章节。宽窗可拖动调宽，窄窗临时浮层保留原来的展开偏好。
- Press Ctrl+B to browse headings. Use arrows to explore or fold sections and Enter to jump. Locate returns to the current heading. Drag to resize the outline in wide windows. A narrow window uses a temporary overlay.

- 可在工具栏选择本机应用打开文档。交接前重新核对版本，成功后按格式和选择顺序记住应用，在设置中可更改或清除。不会修改 Windows 默认关联。
- Choose a local application in the toolbar. Glancy checks the document version before handoff and remembers successful choices in request order for each format. Change or clear them in Settings without modifying Windows defaults.

- 首次启动跟随系统语言，简体中文以外默认使用英语。切换语言会即时更新窗口、字号提示、状态、错误和无障碍名称，保留文档原文及阅读现场。
- The interface follows the system on first launch, using English when Simplified Chinese is unavailable. Language changes update windows, size feedback, status messages, errors and accessible names while retaining document text and position.

- 新增独立设置窗和通用、阅读、隐私、关于四页。可按住查看正在阅读的文档，清理本机记录或在写入失败后重试。切换页签不会重置清理进度。关于页提供离线许可、真实版本及由用户确认的更新页面入口。
- A single Settings window includes General, Reading, Privacy and About. Hold to preview the current document, manage local records and retry failed writes. Switching tabs preserves pending operations. About includes offline licenses, build information and a confirmation before opening the releases page.

- 跨宽表、代码和正文的选区按实际行高亮，选择与复制共用位置，横向滚动后仍可辨认。
- Selections across tables, code and paragraphs highlight the same text that is copied, including after horizontal scrolling.

- 跨块拖选到宽代码行末留白时保留这一行，空行也可作为端点，宽块内翻页也会滚动正文。
- A drag ending in a wide code line’s trailing space keeps that line. Blank lines are valid endpoints. Page keys scroll the document even inside a wide block.

- 移除最后一项不再触发文件选择，退出数值编辑后可继续按 Esc 关闭 Aa。回到开头也会更新已开启的阅读记忆。
- Removing the last entry keeps the picker closed. Esc leaves a clean field and closes Aa. Returning to the top updates saved positions when enabled.

- 点击文件名可选择原名和目录，分别复制名称与完整路径。打开菜单支持最近文件和单条移除。Aa 可输入字号、调整行距和列宽，按住预览进入面板前的排版和主题。
- Click the title to select the name or folder and copy the name or full path. The Open menu includes recent documents and per-item removal. Aa adjusts type, spacing and column width, with a press-and-hold preview of the original layout and theme.

- 最近文档按主动打开顺序保留最多十项，重新读取不改变顺序。阅读位置默认关闭，开启后只在主动阅读时记录，重开会按原字和邻文恢复。两类数据分别使用 Windows 当前账户保护，无法读取旧记录时暂停写入。
- Up to ten recent documents follow the order of explicit open requests, unaffected by refresh. Optional reading positions follow active navigation and restore the original text using its context. Each list uses separate Windows current-user protection and suspends writes if its previous data is unreadable.

- 表格按实际文字分配列宽，保留列对齐、表头底色、行间分隔和独立横滚。复制仍以制表符分列，显式换行保留在单元格内。
- Tables size their columns from measured text and retain alignment, shaded headers, row separators and local scrolling. Copies keep tabs between cells and explicit line breaks within them.

- 修正部分目录无法启动自动更新的问题，保留对离线占位和重解析路径的保护。
- Corrected an incompatible directory-open option that could prevent watching for saves. Offline placeholders and reparse points remain excluded.

- 阅读窗口共用外观和上次手动拖边后的常规尺寸。最大化、移动、贴靠和换屏不改变该尺寸。Ctrl 与加减号、Ctrl+滚轮或支持的捏合手势只缩放当前窗口的正文，Ctrl+0 回到偏好字号。
- Reader windows share appearance and the last size chosen by dragging a normal window’s edge. Moving, snapping, maximizing or switching displays keeps that size. Ctrl with plus or minus, Ctrl+wheel and supported pinch gestures zoom the active reader only. Ctrl+0 restores the preferred size.

- 在同一账户、登录会话和权限级别再次启动同一程序时，已开的路径会回到原窗口。传递内容仅限文件路径。诊断版与普通版相互隔离。
- Launching the same executable under the same account, session and elevation returns to an existing reader for each open path. Only paths are forwarded. Diagnostic sessions remain separate.

- 命令行、Ctrl+O 和拖放可一次打开多份 Markdown。每份文档有独立窗口。同路径聚焦在读窗口，同名文档在任务栏显示目录，批量失败单独汇总。
- Open several Markdown files from the command line, Ctrl+O or a drop. The reader reuses windows by path, distinguishes identical file names by folder in the taskbar, and lists failed items separately.

- 从文首缩放窗口时保持首段顶距。引用右侧留白，灰阶文字减少彩边。
- Resizing at the start keeps the opening margin. Quotes have a right inset and grayscale text reduces color fringes.

- 外部保存后自动更新，重新激活时复核文件。新版读取失败或暂时写空会保留旧内容，可重试、取消等待或主动查看空版。
- The reader follows saves and replacements, and rechecks on activation. A failed or empty update leaves the current document readable. Retry, cancel a pending load or explicitly open an empty revision.
- 仅从已下载的本地普通文件读取快照。拒绝共享、映射网络卷、设备、特殊流和重解析路径。读取期间允许保存和替换，核对文件身份以免提交过期内容。
- Local snapshots reject shares, mapped network drives, devices, alternate data streams, reparse points and offline placeholders. Files remain replaceable while reading. Snapshots are checked against the file identity.
- Markdown 正文按阅读区宽度居中。默认系统字体 17 DIP、行高 1.79、最大栏宽 704 DIP。浅色、暖白、深色和系统模式同时覆盖正文与主滚动条。两侧留白和横滚块上的普通滚轮都用于上下阅读。
- Markdown uses a centered column up to 704 DIP wide, 17 DIP system text and 1.79 line spacing. The vertical scrollbar follows the reading theme. Scroll from either margin or over wide blocks without moving the pointer back to the text.
- 窄栏保持窗口对应的标题比例，列表续段与正文对齐，任务列表只显示只读勾选框。
- A narrow column keeps the heading scale of the reading area. List continuations align with their text and tasks use a single read-only checkbox.
- 正文、横向滚动的表格和代码之间可双向连续拖选。复制按可读文字保留缩进、制表符和图片替代文字。拖至窗口外继续选择，Esc 可中止。长文排版中只选至已显示的行。
- Drag across text, scrolling tables and code in either direction. Copies preserve indentation, tabs and image descriptions. Drag past the window edge to keep selecting or press Esc to stop. Dragging while a long document is being laid out only selects as far as the displayed lines.
- 空窗和任务栏使用红山茶。文档窗口将文件名、常用操作与系统按钮合为一行，缩窄后保留 Aa。按 F11 专注阅读，Esc 退出，Ctrl+W 关闭。支持一次拖入多份文档，连续小幅滚动和横滚块的水平滚轮。
- A red camellia marks the launcher and taskbar. The caption keeps reading controls on one line, including Aa in narrow windows. Press F11 to focus, Esc to return and Ctrl+W to close. Drop one or more documents to open them. Precision wheel movements accumulate and horizontal wheels scroll wide blocks.
- 空窗打开文档时，阅读窗会留在当前显示器的可用区域，支持非整数倍显示缩放。滚动条与窗口缩放边缘分开。
- Opening a document from the launcher keeps the reader within the current display’s work area, including at fractional display scales. The scrollbar clears the resize border.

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

### 核对发布内容

`dotnet run --project tools/Glancy.PackageCheck -c Release -- $publish src/Glancy.Preview/obj/project.assets.json` 检查从 `src/Glancy.Preview` 发布的完整自包含目录（含普通阅读器和五个预览文件）。工具只读 PE 元数据与文件，不执行被检查程序。它核对两个应用的架构、运行时及依赖，逐文件比对恢复出的 .NET 包，检查 PDFium 构建参数及声明、WebP、Markdig、离线渲染器和内嵌许可，并拒绝额外文件、符号链接和本项目的诊断管道引用。通过时输出相对路径的 SHA-256 清单。SDK 自带的框架文件完整保留；运行时安全更新需要重新构建、检查并分发。

### 资源管理器预览

`dotnet build src/Glancy.Preview -c Release` 生成 x64 预览宿主与原生处理程序。仅构建不会更改 Windows 登记。预览仅接收系统提供的 Markdown 流，PDF 保持系统行为。处理程序运行于系统预览宿主，不加载 CLR，另起一个同权限、随预览关闭的 WPF 子进程，传递只读内存。它不打开文件路径、不请求网络、不写历史或位置。图片使用替代文字，链接不可点击。预览中不运行脚本，Mermaid 以源码显示。

预览读取前 2 MiB 和一字节探测，最多 32768 行，另限制可见文字、块、表格和内联对象。超限保留开头的完整块并提示；首块过长时改为部分原文。需查看余下内容或原图时请直接在阅读器中打开。

在隔离 Windows 桌面运行下列显式测试。宿主只用自制临时文件，检查同步撤销、快速切换、持锁释放、主题交接、尺寸和退出。测试宿主只在前台可见时运行，核对预览左上页边的真实深浅颜色。加 `--observe` 可延长逐屏观察时间。请核对深色文首、360 宽浅色及末节 `PREVIEW-END`。该测试不替代资源管理器的加载与卸载检查。

```powershell
dotnet msbuild src/Glancy/Glancy.csproj -t:BuildPreviewTestHost -p:Configuration=Release
$handler = (Resolve-Path 'src/Glancy.Preview/bin/Release/net10.0-windows/Glancy.PreviewHandler.dll').Path
& .\artifacts\render\Glancy.PreviewHost.exe $handler --observe
```

### 远程图片

HTTP 和协议相对地址只尝试 HTTPS。每次跳转都重查目标及全部解析地址，禁止本机、内网、凭据、Cookie、来源页、降级和持久缓存。所有窗口共用 20 MiB 首图预读保留空间。最多 3 个并发、4 次跳转、每次下载总计 20 秒，大小受单图预算限制。关闭时取消未完成任务并丢弃结果。开启时，若第一条合规引用在表格中，不会跳过它去提前加载下一张。

直连使用已检查的数字地址，保留主机名和系统证书校验。跟随 .NET 系统代理与绕过列表。HTTP(S) 代理需支持匿名数字地址 CONNECT。不提供代理认证，不改系统设置。NET-01 仍需跟踪，代理后的真正源站无法在本机独立证明。无法区分透明代理映射与实际保留网段的配置时，拒绝 198.18.0.0/15 及混合解析。某些网络下只能显示替代文字。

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

`wheel-md full` 仅接受 Diag 与 A0 的 `mix-100k.md`，其余参数同 `cold-md`。在 920 × 710、96 DPI、滚轮三行环境，先核对文首与中心单次下滚，再独立观察左侧留白下滚及反滚。每步记录窗口消息、预览路由、滚动偏移与实际整窗。第一笔未动时即使其后有变化也报错。`pilot` 只测中心。不得与普通版本计时混用。

仅作故障定位时以 `trace-md` 替换 `select-md`，并传入 Diag 的路径与两个摘要。与正式测量互斥。工具通过本次独立 PID 对应的只读诊断接口，在原有截图之后查询焦点、鼠标捕获、端点和已挂载范围，不写入选择或滚动位置。诊断会改变采集时序，不能据此判定普通版体验通过。

### 普通版 R3.1 整窗对照

在隔离账户使用 96 DPI、中文、浅色、默认排版和 920×710 阅读窗，位置记忆关闭，目录收起。下列命令中 `$plan` 为仓库原版 `docs/design/samples/方案.md`。工具会在测试账户中切换主题和目录、覆盖测试剪贴板。成功时回到浅色、单栏。启动和键鼠输入均来自独立程序，普通包不含截屏代码。

```powershell
& $tool --isolated-desktop views-md full $exe $exeSha256 $dllSha256 $newFolder $plan
```

`pilot` 只取 01–09 的空窗、宽浅、窄深、Aa、更多、设置四页。完整模式还检查设置暂隐、路径、目录、选区、按住看原样、切到暖白后的首次 Ctrl+C 与翻页。22–37 继续检查跟随系统、暖白正文、360 收纳、查找「维护成本」时开关路径浮层、Aa 和设置，分别复制文件名、完整路径以及返回后的单字，最后检查末列查找在 920→460→360→920 的可见性。逐张对照实窗、命令和当时的设置状态。剪贴板验证要求产生新内容且字面完全相同。测量失焦时的取消另用独立场景。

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

`marks-md full` 仅用于隔离普通版，参数与 `chapters-md` 相同，无需外部样本。对比两处同词的删除线和字色，鼠标跨两词选择后核对首次复制，再查找 2592 处单字。逐向滚动观察实际帧和消息响应，退出查找后比对文首正文。须在中文浅色、默认排版、96 DPI、920 × 710 下运行。

连续改稿采用普通版。`chapters-md full` 的参数与 `boundary-md` 相同，查第三节后退出查找，观察两节前插、同大小同时间替换、短暂写空、移除重建和逐级删除原段与原节。查看 Tide-03-17、邻文 Revision 1→2→3→3→2→2→3 及最后两张的回退提示。`matches-md full` 其余参数同 `views-md`，仅改写独立副本，核对第二处、第三处、仅总数、无匹配，以及末列改稿、缩窗、滚离后至少 1.6 秒的位置，连续采样正文并记录最大采样间隔。无当前命中时检查剪贴板不变。`pilot` 分别到同时间替换和无匹配为止。

同一隔离桌面分别用 `readonly-md full`、`readonly-pdf full` 和普通版，参数同下方 `boundary-md`。需本地 NTFS，在各自新输出目录创建随机子目录和自制文件。仅对该子目录临时拒绝当前身份写入，先实证不能建文件、原文件不能写，再用真实系统输入查找、外部读回、放大、F5、关闭。PDF 重读后先看未跳转的第三张原图并验证 Ctrl+C 不会复制旧项，再按 Enter 激活新命中、核对外读。检查全部原图中的位置、比例和反馈，哈希、文件与目录修改时间及目录项须不变。工具在 finally 撤回自身临时规则并检查权限已还原，验证可原子替换后移除样本。`pilot` 只做查找复制和关闭。不接受外部样本，不调整账户或其他目录权限。

在与整窗对照相同的隔离环境执行 `& $tool --isolated-desktop boundary-md full $exe $exeSha256 $dllSha256 $newFolder`。工具生成 191 块的 UTF-8 文档并查找 Coast-0096。在同一窗口原子替换为 192 块，再替换为无效编码及空文件，最后恢复 191 块。检查原段与焦点是否保留、下一行是否依次显示 Revision-1、2、2、2、3，失效时仍能复制原命中，末次查找新版并跳至两端。`pilot` 只测两次正常换版。

### 连续保存与前插

`views-md` 在正常场景结束后再从无效 UTF-8 的两字节 Markdown 冷开，核实明确报错、打开文件入口、空窗红山茶原图和副本原字节。

**架构表**。`architecture-md full` 的最后一项为仓库内 `docs/Glancy_架构设计.md` 的绝对路径。使用固定摘要核验此分支的 80,051 字节输入，仅打开自制副本。在浅色 920×710、默认 17/704 和 16/630 两档查看 §2.3，人工核对长路径与最后一行左右列同时可见，逐项外读剪贴板，保留复位图。`pilot` 只查默认排版。

**预览失焦**。与下述界面语言使用同一前置条件和《方案》样本。`hold-md pilot` 检查两种预览的空格、回车、Esc 与释放。`hold-md full` 加入按住鼠标同时用 Tab 移开焦点，在松开前核对纸色、焦点与整窗。

**界面语言**。仅在可丢弃的隔离账户使用普通版，先确认语言为简体中文、浅色、关闭远程图片、默认排版和 920×710。在 Bench 中用 `language-md full` 和《方案》原件的合成副本验证四页设置、Aa、360 和 920 宽菜单、退出重开与切回中文，`pilot` 不重启。失败时保留首错及已有画面，语言可能停留在英文。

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

### 可控的本地慢图

在隔离账户运行 `& $tool --isolated-desktop slow-image $newFolder`，传入不存在的本地固定磁盘绝对目录。该工具只在自己新建的 `map.png` 副本上申请 [Level 1 机会锁](https://learn.microsoft.com/windows/win32/api/winioctl/ni-winioctl-fsctl_request_oplock_level_1)。使用仓库自制的座位分布图，最长等待读取 90 秒。看到 `READY` 后只在待测阅读器打开同目录的 `slow.md`，检查 `BREAK` 到 `RELEASE` 时间不少于 5 秒、期间图未出现、释放后图可见。若被其他进程提前触发、锁申请失败、进程退出非零或正文未出现，单列阻塞或失败。

趁等待执行查找 `COAST-511`、复制、调宽与滚动，令图移至上方屏外，保留目标行与邻文。按窗口 DPI 比较回填前后同一行的 Y。用手动翻回验证图已显示。另在 `BERTH-40`、`BERTH-100` 附近检查图表切换与折叠。测试工具与自制图片不进入阅读器。

### PDF 验证样本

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
