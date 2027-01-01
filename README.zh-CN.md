<p align="center">
  <img src="./apps/macos/Resources/Glancy-White.png" alt="" width="128" height="128">
</p>

<h1 align="center">Glancy</h1>

[English](README.md) · 简体中文

[GitHub Actions](https://github.com/jaxsyu/glancy/actions/workflows/ci.yml)

免费、开源的桌面 Markdown 与 PDF 只读阅读器。macOS 已完成原生技术验证、查找连续性和独立阅读会话改造，v1.0 开发中，尚未发布。

Glancy 自有代码采用 [MIT 许可证](LICENSE)。[第三方组件、字体与素材](#许可与第三方声明)沿用各自的许可。品牌 Logo 和角色形象的授权范围另行确定。

已收到维护者提供的 Mac 内部测试包？请看[安装、更新、卸载与问题反馈指南](docs/macos-install.md)。

[需求版本](docs/prd/README.md) · [架构设计](docs/Glancy_架构设计.md) · [视觉与交互设计](docs/design/README.md) · [变更记录](CHANGELOG.zh-CN.md) · [技术债](docs/TECH_DEBT.md) · [开发规范](AGENTS.md)

## 构建和阅读

安装 Apple Command Line Tools 或 Xcode。正式构建入口为 `Scripts/build.sh`，使用 `xcrun` 选定的 clang、swiftc 和 macOS SDK，编译本机架构，部署目标取自 Info.plist（13.0）。最低支持系统仍待实机验证。以下命令从仓库根目录开始，后续示例均在 `apps/macos` 执行。

默认跟随系统选择。复现阶段 D 的 Apple Silicon 基线时，在装有对应 CLT 的终端执行 `export DEVELOPER_DIR=/Library/Developer/CommandLineTools`（Swift 5.8.1、SDK 13.3），构建、检查和测量沿用同一设置。用 `unset DEVELOPER_DIR` 恢复默认。对比工具链时仍应隔离测试发送器、构建和输出。Xcode 26.3 对照见 [MD-16](docs/TECH_DEBT.md#md-16--markdown-首次滚动的高度修正与停顿)。

首次构建从 GitHub 获取 Swift Markdown、swift-cmark（均为 0.3.0）及 [SwiftMath 1.8.1](apps/macos/ThirdParty/SwiftMath/README.md)。之后只要 `.build` 下三份源码齐全就可以离线构建。每次核对固定提交和工作树，发现本地改动、未跟踪或忽略的文件会停止。请先检查提示的依赖目录，有需要时将它移出后重新构建。无需清空整个 `.build` 或 `out`。

```sh
cd apps/macos
./Scripts/build.sh                 # 日常增量构建普通 Release
.build/release/Checks
./Scripts/fixtures.sh
./Scripts/build.sh --bench
# 需要可见桌面，仅通过隔离发送器打开样本
/usr/bin/python3 -B Scripts/followup.py recent
```

**测试隔离**　日常账户上的工程样本只通过 BenchOpen 送入隔离的 GlancyBench。普通版仅可空启动核对已有历史。需要用样本验证普通版、双击、拖放、⌘O、外部应用或 Dock 登记时，改用独立测试账户。临时普通版、换路径、删文件、重装和仅禁止发送端加入最近项目都不能隔离接收端的记录。下文手工步骤也适用。

**干净构建和隔离检查**可独立执行，无需启动应用或生成样本。

```sh
./Scripts/build.sh --clean          # 重编普通版及全部依赖、辅助程序，重建模块缓存
.build/release/Checks
./Scripts/build.sh --bench          # 生成独立 GlancyBench，也可加 --clean
./Scripts/check_release.sh
cat .build/release/Glancy.build-info
cat .build/release/GlancyBench.build-info
```

日常构建按工具链、SDK、目标、编译参数、脚本、依赖和辅助程序源码核对缓存，并校验缓存文件的 SHA-256。匹配时复用 C 对象、Markdown 模块与三个辅助程序。ReaderCore、Checks 和所选宿主每次重编。静态库及应用包在空目录重建，ad hoc 签名和深度验证通过后再替换对应的 `out/Glancy.app` 或 `out/GlancyBench.app`。两种构建串行执行，互不覆盖应用。各自的 `.build-info` 在包外记录构建输入和签名后二进制摘要，包含本机路径，仅供本地核对。

准备分发候选时，使用 [`./Scripts/build.sh --archive` 单独归档普通版与调试符号](#本地候选归档与离线诊断)。日常构建无需归档。

**版本维护与追溯**　普通版与 GlancyBench 共用 [Info.plist](apps/macos/Info.plist) 中的两个字符串。日常构建和干净构建均不会改写它们。

- `CFBundleShortVersionString` 为三段点分数字。Beta 等预发布标识写在分发说明中，两个版本字段都只保留数字格式。
- `CFBundleVersion` 为不带前导零的正整数。每次对外分发新构建前，核对上次分发记录，在源 plist 中显式递增并提交。跨版本、跨预发布阶段都不重置。脚本校验格式，全局递增由分发前人工核对。
- 版本调整后依次执行 `./Scripts/build.sh`、`./Scripts/build.sh --bench` 和 `./Scripts/check_release.sh`。仅改版本或切换提交不会单独使依赖与辅助程序缓存失效。检查会比对源文件、两个应用包和各自记录的版本号与构建号，并核对产品名及签名后的可执行文件摘要。旧记录缺字段时需重建对应应用。
- 查看上方两份 `.build-info` 的 `Product`、`CFBundleShortVersionString`、`CFBundleVersion` 和 `Git commit`。提交号取自构建开始时的 HEAD，无法确认时记作 `unknown`，不包含工作区未提交的改动。追溯分发构建时应使用干净工作区并留存对应记录。

构建时校验仓库内的 [Prism 1.30.0 与 MIT 许可](apps/macos/ThirdParty/Prism/README.md)和 [Mermaid 13.0.0 与第三方声明](apps/macos/ThirdParty/Mermaid/README.md)。固定脚本分别编入 GlancySyntax 和 GlancyDiagram，使用系统 JavaScriptCore，日常构建及运行均无需 Node.js。公式排版由 GlancyMath 提供，脚本核对提交及 SHA-256，仅随包提供 Latin Modern Math、对应排版数据和声明。已有完整样本可跳过生成。在 Finder 选“打开方式”即可直接阅读，无需更改默认程序。空启动时可按回车或点「打开文件」。也可按 ⌘O 或将多个文件拖入空窗口或阅读窗口。

- 通过「Glancy → 设置…」或 ⌘, 打开设置，空窗口也可使用。Tab、⇧Tab 按顺序移动焦点，页签上用左右键切换分区。Esc 逐层退出，关闭后回到原窗口。「关于」可选中版本号与构建号并按 ⌘C 复制，也可查看随附的开源声明。项目与反馈链接经确认后交给浏览器。手动检查更新暂不可用。
- **界面语言**默认跟随 macOS 为 Glancy 匹配的语言，无匹配时用英文。按 ⌘, 打开「Glancy → 设置… → 通用 → 语言」（Settings… → General → Language），选择「简体中文」「English」或「跟随系统」。菜单和已打开的窗口立即切换，无需重启。原文、文件名、路径和书签不变。
- 在「设置 → 通用」、Aa 或「Glancy → 主题」中选择「跟随系统」（默认）、「浅色」或「深色」。所有窗口共用主题，重启后保留。切换时 PDF 页面和图片保持原色，清除阅读记录不会重置主题。
- 在「设置 → 阅读」、Aa 或「排版」菜单调整所有 Markdown 窗口的正文字体、默认字号（12–32 pt）、行距和正文宽度上限（420–900 pt）。Aa 中拖动滑杆或输入整数后按回车，输入错误时按 Esc 撤销。窗口较窄时另列当前可用宽度。临时字号标为「本窗口暂用」。「恢复默认排版」恢复苹方 + SF Pro、17 pt、标准行高 1.7 倍和 750 pt 上限，保留主题、阅读记录和 PDF 缩放。新安装使用同一组默认值，升级保留已保存的设置。菜单仍可选 630 pt。
- 在访达选中本地 `.md` 或 `.markdown` 按空格即可[快速查看](docs/macos-install.md#在访达快速查看-markdown)。沿用默认排版，跟随系统浅深外观，按需显示高亮、图表、公式和本地图片。扩展以只读权限加载文中相对路径引用的图片，包括兄弟目录中的资源。与阅读器一样，优先加载当前可见和附近的公网 HTTPS 图片。即使第一张远程图片离首屏很远，打开预览时也可提前加载。图片不可读时原位说明原因。超过 2 MiB、32,768 个换行或排版预算时保留开头完整内容块并提示，首块过长时提供有界源码。链接不跳转，不启动阅读窗、不登记最近文档或位置。PDF 继续由系统预览。
- 在「文件 → 打开最近使用」重开 Markdown 或 PDF。最近主动打开的排在最前，同名文件附带目录。菜单最多显示 10 项，AppKit 返回的限制更低时取更低值。点击已打开的文件会回到原窗口。本机菜单在同一账户跨升级保留，仅点击并确认本地原件已缺失时静默移除该项。另向 macOS 登记成功打开的文档。本地签名变更后，首次成功打开时补登记可用的本机旧项。Dock 右键菜单能否显示、显示多少项及退出后的呈现由系统决定。应用不另建书架或完整最近阅读列表。
- 「设置 → 隐私 → 记录最近打开的文档」默认开启。关闭后停止新增。「打开最近使用 → 从 Glancy 列表移除」只移除指定条目，保留原件、阅读位置和 Dock 记录。列表读写或清除失败时可从菜单或隐私页重试。要清除全部条目，可用「清除最近文档」或子菜单底部的「清除菜单」移除。清除同时作用于 Glancy 本机列表和系统为 Glancy 维护的列表，保留开关、阅读位置和原件。系统或其他应用独立维护的记录不受此开关控制。
- 「设置 → 隐私 → 记住阅读位置」默认关闭，已有开关和记录保留。关闭时不取钥，不跨会话保存或恢复。开启后从下一次滚动、翻页或定位开始记忆。再次打开同一路径时，Markdown 尽量回到原段落和行，PDF 恢复页码、页内位置和缩放模式。启动时不会自动重开文档。查找词和选区不会保存。
- 如果隐私页提示无法保存或恢复，仍可继续阅读。请勿通过关闭记忆或清除记录排障。「重试」会优先重做失败的操作，包括开启、清除或关闭并清除。看到「清除未完成」时，请先确认仍要清除，重试不会再次询问。没有待重做操作时，「重试」检查本机存储，记忆已开启时再静默取钥。
- 如果提示「未找到原密钥」，Glancy 会保留旧记录，暂停保存和恢复，不另建密钥。请检查钥匙串。原密钥重新可用后，点「重试」并重开文档即可尝试恢复位置。Glancy 无法找回已丢失的密钥。
- 如果提示「未获准读取钥匙串中的阅读位置密钥」，可点「请求访问…」并确认，由 macOS 决定是否提示授权。只请求读取已有密钥。取消不影响旧记录。成功后，重开文档可恢复原位置，继续阅读可保存新位置。如仅允许一次，下次启动可能需要再次授权。开发版重新构建后也可能需要重新授权。
- 在「设置 → 隐私」或「Glancy」菜单关闭「记住阅读位置」会清空本地记录并停止保存。已有记录时先确认「关闭并清除」。清除失败时旧记录可能仍在本机，本次运行暂停恢复与保存，可在隐私页重试。「清除阅读位置…」经确认后清空位置记录，保留开关和最近文档。清除后直接关窗或退出不会写回原位置。
- ⇧⌘O 显示或隐藏目录／书签。用 ↑ ↓ 浏览，← → 折叠或展开，回车跳转。Esc 返回正文。「显示当前章节」只滚动侧栏。悬停底色跟随指针所在行，和当前章节标记相互独立。
- 跳到 Markdown 文末的短章节时，正文自然滚到底部，目录仍标出所选章节。收放目录或图表加载完成后，按可用空间对齐所选标题。开始滚动正文后，标记随阅读位置更新。
- 宽窗默认记住主动选择的展开状态。关闭「设置 → 通用 → 记住目录展开状态」后，新窗口从收起状态开始。拖动分隔条或用 Tab 聚焦后按 ← → 调宽，按住 Shift 每次调 10 pt。Home／End 到最小／最大，双击或回车复位。窄窗临时展开，点外侧只收起浮层。
- ⌘L 聚焦 PDF 页码框，接受全角数字。Tab 或 ⇧Tab 切换控件，Esc 逐层退出。回到正文后，↑、↓ 按行滚动，Page Up 和 Page Down 按屏滚动。⌘W 关闭当前窗口。
- 文档窗口最窄 360 pt。文件名保留扩展名，长名称从中间省略，点按可展开文档位置，分行选择和复制文件名与实际目录。目录名不随界面语言变化。第一行按钮复制带扩展名的名称，第二行按钮复制含文件名的绝对路径。⌘C 优先复制选区，未选中时复制完整路径。对应行短暂显示勾号表示复制成功。悬停文字查看完整路径，按 Esc 返回。文件名隐藏时用「更多 → 显示完整路径」。「更多」可打开文件、调整阅读偏好、还原字号、切换专注、回到开头、打开设置或直达关于页。PDF 使用放大、缩小及适合宽度。窄窗口额外收纳隐藏的文档位置和外部应用操作。Markdown 放大、缩小可点 Aa 或使用「显示」菜单。查找时仍可从「显示 → 阅读偏好…」打开 Aa。浮层内按 Tab 或 ⇧Tab 切换控件。关闭浮层后可在原查找框继续输入。没有展开查找时，用鼠标收起文件名或 Aa 浮层即可继续阅读，用键盘收起则回到可用的来源按钮。
- 「显示 → 专注阅读」临时收起当前窗口的工具栏和侧栏。将指针移到顶部可见退出按钮。Esc 先关闭浮层或查找，再退出专注。⌃⌘F 仍控制系统全屏。专注状态不写入偏好。
- 点放大镜或按 ⌘F 展开查找，重复按 ⌘F 选中上次查询。PDF 窄窗保留首行翻页，查找移至第二行。⌘G、⇧⌘G 前后跳转，查找框内也可按回车、⇧回车。⌘C 优先复制焦点内的选区。查找框没有选区时复制当前有效命中的原文，保留大小写。组词时由输入法处理回车与 Esc。
- 用 ⌘+、⌘− 或双指捏合缩放当前窗口。Markdown 快捷键每次调整 1 pt，⌘0 恢复当前全局字号，关窗后不保留临时值。PDF 使用 PDFKit 原生捏合，⌘0 恢复适合宽度，重开仍遵循阅读位置记忆设置。
- Markdown 和 HTML 表格按内容调整列宽，长文本自动换行，单元格内可用 `<br>` 分行。复制仍保留分列。放不下的宽表和长代码可在块内横滚。宽表有足够空间时固定首列。点击代码右上角的「复制」可保留整块代码的缩进和换行。UTF-8 Markdown 不执行脚本。保存后自动刷新，读取失败保留上一版。
- 给 Markdown 围栏标注语言即可离线高亮。[支持的 30 组语言](docs/prd/v1.0.md#42-markdown-阅读)及常用别名忽略大小写，例如 `ts`、`py`、`sh`、`objc`、`C++`、`C#`。只给阅读区域附近的代码着色。无标记、未知语言、`text`、超过 16 KiB 或单行超过 512 个 UTF-8 字节的代码保留等宽源码。分词过慢或过于复杂时也可完整阅读、查找和复制。行内代码保持原样。
- [HTML 综合测试](docs/design/samples/HTML%20综合测试.md) 包含常用行内样式、边框容器、表格、居中多图和图片链接。点击详情摘要或用 Tab 聚焦后按空格、回车切换。查找可临时展开。右键「查看 HTML 源码」「复制 HTML 源码」保留原文，普通复制取可见文字。仅支持[有限样式](docs/design/02-markdown.md)，复杂表格、危险及损坏结构显示源码，不播放音视频。
- [常用数学公式](docs/design/samples/数学公式综合测试.md)自动离线排版。行内用 `$…$` 或 `\(…\)`。独立段落用 `$$…$$`、`\[…\]` 或反引号、波浪线的 `math` 围栏。右键行内公式查看或复制源码，正文聚焦后可按 Tab 选择公式、回车查看。块级公式在悬停或聚焦时显示「源码」「复制」，长式可在块内横滚。查找原文会临时展开源码。普通复制保留数学定界符，专用复制只取内部 TeX，围栏沿用代码复制方式。表格、标题及无法排版的内容保留源码。具体语法和限制见 [M02](docs/prd/v1.0.md#42-markdown-阅读)。
- 标为 `mermaid` 的围栏（忽略大小写）在 macOS 上自动离线显示[11 类图表](docs/design/samples/Mermaid%20综合测试.md)，包括流程图、时序图、状态图、类图、实体关系图、Git 分支图、饼图、思维导图、甘特图、时间线和 XY 图（柱状、折线及混合系列）。左上角切换图表和源码，右上角可缩放、复制完整源码和在独立窗口中打开。点击百分比恢复 100% 并居中，拖动或用触控板平移。图窗支持 ⌘+、⌘−、⌘0、⌘W 和全屏。查找图中原文时临时切换到源码。图内不读取文件、不联网、不执行动作。其他类型、外部资源、无效或过于复杂的图表会显示原因并保留源码，点「图表」可重试。
- Markdown 可选文字上显示工字形，链接显示指向手形，留白和操作按钮显示箭头。图表可平移时显示张开手形，拖动时握拳。
- 点 Markdown 窗口左上角的目录或文内标题链接可跳到对应章节。相同锚点按顺序追加 `-1`、`-2`。点击本地 Markdown、PDF 相对链接可打开当前目录、子目录、父目录或兄弟目录中的文件，支持多级路径。已打开时回到原窗口，保留位置、查找和选区。有标题锚点时跳到指定标题。用 `[查看报告](./资料/报告.pdf#page=42)` 可打开或切回 PDF 的第 42 页。页码从 1 开始，文件名中的 `#` 写成 `%23`。缺少权限时才提供「选择文件…」，请选择链接所指的文件。
- 正文、HTML 和表格中的普通本地附件链接会交给系统默认应用。例如无后缀的 [MIT 许可](LICENSE) 可用文本编辑打开。支持 UTF-8 纯文本、常见非脚本源码和配置（如 Swift、YAML、JSON）、属性列表、简单 RTF（以上最多 4 MiB）及常用位图（最多 32 MiB）。HTML、Office 容器等附件只提供「在访达中显示」。没有可用应用或打开失败时也可定位。附件不会改变 Glancy 的外部打开偏好。
- 点击网页链接会显示实际网址，确认后交给默认浏览器。首次点外部打开图标或箭头可从菜单选择应用，成功交接原件后，同格式窗口的主按钮会显示该应用图标，点按即可直接打开。箭头和「文件 → 用其他应用打开…」可随时另选，应用失效也会重新列出选项。Markdown 与 PDF 分别记忆，在「设置 → 通用」可更改或选回「未指定」。设置操作不打开文件，不会修改系统关联。
- PDF 用页码框两侧的箭头翻页，或输入页码后回车。输入无效时提示范围并保留原位置。左上角目录列出内嵌书签，只能跳到本文件内的目标。无书签时按钮置灰，悬停可查看原因。
- PDF 初始默认「适合宽度」，可在「设置 → 阅读」改为「适合页面」。只影响没有有效记录的新开 PDF，已有记录优先恢复。从 Aa 或「显示 → 阅读偏好…」选择「适合页面」可看到当前整页。放大或缩小进入手动模式，也可以点 Aa 中的百分比固定当前比例。各窗口独立缩放，调整窗口大小时保留手动比例，刷新时保留模式。
- PDF 可查找文本层，按 Esc 取消查找并回到正文。选中文字后用 ⌘C 复制纯文本。文档禁止复制时可继续阅读，查找和复制不可用。扫描封面不影响后续文字查找，纯扫描件可翻页、缩放，不做 OCR。
- 需要密码、损坏或暂不支持的 PDF 会提示原因，可重试或使用「文件 → 用其他应用打开…」。仅指定首页的文档和部分简单文本表单可只读显示，包括常用中文、中英混排和已有简单静态外观的单行字段。字段值可查找并按权限复制。不会执行动作或填写表单。不能可靠还原的表单仍会说明原因并提供外部打开入口。静态批注仅验证了无动作高亮。
- 首次打开空 Markdown 可等待写入。首次读取较慢时可取消并关闭该窗口。文件缺失、没有权限、编码或 PDF 读取失败时可按提示重试、重新选择或交给其他应用。批量打开时，不支持的项目在独立窗口列出。
- 更新未完成、失败或取消时仍可阅读和查找旧版。收起提示后点「旧版」可重新展开。原件移走时可用「重新定位…」选择同格式文件，读取成功才切换标题和监听。也可恢复原文件后点「重试」。Markdown 持续为空时，点「查看空版本」才会切换。缺图、解码失败和临时网络错误可在图片原位重试。
- Markdown 正文、表格和安全 HTML 片段中的 `<img>` 支持 PNG、JPEG、WebP 和 GIF 首帧。系统允许时，自动显示本地普通图片，包括父目录、绝对路径、本地 `file://` 和符号链接指向的图片。没有权限时可点「选择原图…」，仅授权当前窗口中的同一文件。文档链接仅在主动点击时解析，不接受绝对路径、文件 URL 或通过符号链接越界。
- 「设置 → 隐私 → 自动加载远程图片」默认开启，阅读器和访达预览共用此开关。如需阻止请求，请在打开或预览前关闭。即使尚未滚到图片，图片提供方也可能获知你的 IP 地址和访问时间。图片是文档自动访问远程资源的唯一例外。公网图片沿用 macOS 网络和代理设置，仅尝试 HTTPS，`//` 和 HTTP 图片也使用 HTTPS。不降级到明文，逐跳检查并拒绝可识别的内网目标。代理映射和 DNS 变化会限制对实际源站的判断，详见 [NET-01](docs/TECH_DEBT.md#net-01--urlsession-的实际对端只能事后核对)。关闭后取消未完成请求，已显示的图片留在当前页面，重开开关可补载。关闭预览或切换文件会取消原预览的请求。离线仍可阅读正文。

## 许可与第三方声明

在 macOS「设置 → 关于 → 开源声明」可离线阅读、选中和复制以下全文。构建时从仓库根目录原样复制 [LICENSE](LICENSE)，与第三方声明分别存放在 `Contents/Resources/`。在 `apps/macos` 执行 `./Scripts/check_release.sh`，逐字节核对来源、普通版与 Bench。

| 来源与版本 | 许可与范围 | 随包声明 |
| --- | --- | --- |
| [Glancy](LICENSE) | 自有代码，MIT | `Glancy-LICENSE.txt` |
| [Swift Markdown 0.3.0](https://github.com/swiftlang/swift-markdown/tree/e4f95e2dc23097a1a9a1dfdfe3fe3ee44de77378) | Apache 2.0、Runtime Library Exception 及上游通知 | `LICENSE.txt`、`NOTICE.txt` |
| [swift-cmark 0.3.0](https://github.com/swiftlang/swift-cmark/blob/f218e5d7691f78b55bfa39b367763f4612486c35/COPYING) | 保留各子来源的 BSD、MIT 等条款 | `COPYING` |
| [Prism 1.30.0](apps/macos/ThirdParty/Prism/README.md) | 固定组件，MIT | `Prism-LICENSE.txt` |
| [Mermaid 13.0.0](apps/macos/ThirdParty/Mermaid/README.md) | 11 个图表模块、core、mermaid-base、shared，MIT，含 Braintree 和 mermaid-ascii 声明 | `Mermaid-LICENSE.txt` |
| [SwiftMath 1.8.1 与 Latin Modern Math 1.959](apps/macos/ThirdParty/SwiftMath/README.md) | SwiftMath、MathChat 的 MIT 声明和字体的 GUST Font License | `SwiftMath-LICENSE.txt` |

[设计原型图标](docs/design/prototype/THIRD-PARTY-NOTICES.txt)含 Lucide（ISC）和源自 Feather 的图标（MIT）。[测试样本](docs/design/README.md)使用自制或可再分发素材，外部素材按各自来源许可。原型、图标声明与测试样本均不进入应用包。

## 测试

### 本地分级验证

以下命令在 `apps/macos` 运行。先确定本次要回答的问题，再选最小有效范围。时间为整次任务的前台占用目标，包含必要的其他组，不设硬超时。

| 层级 | 适用时机 | 选组原则 |
| --- | --- | --- |
| L1 日常，0–90 秒 | 修改中、诊断单个问题 | 先离线，必要时一个复现加一个反例。滚动预设跑一次首读回顶复读，拖窗预设在一个窗口比较边距和跨换行点 |
| L2 候选，3–5 分钟 | 准备交付一组修改 | 按影响选择原复现和相邻边界。滚动预设覆盖预排、附件、定位取消、往返与换向，拖窗预设覆盖贴底、异宽、两种折返和临界点。按风险另补混排、查找、释放或性能组 |
| L3 完整验收 | 合并前、阶段收尾、重大改造、发布 | 使用下方原有入口与[验收清单](docs/design/05-acceptance.md)补齐相应范围，维持标准冷热启动轮数、压力与失败边界、真人和 CI 要求 |

单类附件改动先测本类回填、失效和一份短混排。共用挂载或正文测量变化再补其他受影响类型。交换布局管理器须检查选区、查找和释放。只改统计工具时优先用同一份录制比较新旧判定，事件或采样语义有变再做对应窗口校准。

**只读计划和离线检查**不打开应用。脚本单测使用合成记录和临时目录，不依赖本机有第十轮归档。

```sh
/usr/bin/python3 -B -m unittest discover -s Tests/Checks -p 'test_*.py'
/usr/bin/python3 -B Scripts/scroll.py --list
/usr/bin/python3 -B Scripts/scroll.py --case nav-narrow --case delayed-target-cancel --plan
/usr/bin/python3 -B Scripts/followup.py live-resize --level L2 --plan
/usr/bin/python3 -B Scripts/followup.py live-resize --case partial-split --case partial-late --plan
/usr/bin/python3 -B Scripts/followup.py live-resize --case release-tail --plan
```

`--case` 接受精确名称，多次指定按原组顺序执行，空名、重复、未知或冲突选项直接报错。`--list` 含可选项，`--plan` 只列本次选择，秒数为粗估。`--level` 只选择当前组。省略选择器与 `--level L3` 都保留原默认行为，`scroll.py` 默认 24 项，加 `--controls` 共 32 项，`followup.py live-resize` 默认 6 项。单个纯文对照用 `--case control-plain`。两抓恢复可加选 `partial-late`，在松手后用程序追加一次宽度变化，再实际抓边恢复原宽。其他 `followup.py` 组继续按原组名调用。

**历史复核**使用本地已有记录。以下归档示例需保留第十轮数据，也可用 `--archive` 指定有 `SHA256SUMS` 的同格式目录。工具仅解析校验过的数据，不运行归档脚本。

```sh
/usr/bin/python3 -B Scripts/resize_replay.py --list mainK quickK
/usr/bin/python3 -B Scripts/resize_replay.py --case P04:lower:hold --case P04:lower:split mainK quickK
/usr/bin/python3 -B Scripts/resize_replay.py framesK
/usr/bin/python3 -B Scripts/resize_replay.py --local live-resize-selected
/usr/bin/python3 -B Scripts/resize_replay.py --archive out/tests/d11-16/round11 --case directReread live-resize-selected revised-live-resize-selected
```

`directReread` 在受控等高表格中另查松手后首次上滑。按同会话的视口起止偏移和输入分段，核对拖前、上滑、回读的可见表格和首次出现顺序。另列首滚前交接（`handoff`）与区间覆盖（`interval`）。比较最后一次有效绘制和输入前的视口起点，按同一行的窗口位置扣除重排和文末限位。首滚早于松手时，不把已滚动的后续画面当作起点。缺交接证据不能判整体通过，仍报告区间内缺口。`shortReread` 只比较已经走过的区间。缺相位、溢出、跳转、跨屏或中途反向均不能判通过。滑块残差按每步结束时的滑块比例和视口高度扣除实际位移，仅作诊断。窗口收到首滚相对调窗结束回调入口和退出的时间由 Bench 详细记录给出，旧记录缺少边界时留空。可见记录不能代替上屏画面。上面最后一条需第十一轮归档，首版通过、修订版报缺口，合计预期退出 1。单测使用合成记录。

`--local` 支持 `live-resize`、`live-resize-selected` 及各自的 `.failed`。用 `--list` 查看录制时的名称，筛选保留所有同名试次。复核目标字符绘制覆盖，按记录类型补算折返与恢复误差。切列前后分别显示绘制宽度、文档高度和滑块读数。独立画面只报告采样时可辨的滑块起止与正文墨点，不能据此断定正文闪动。未选中的同组历史失败仍报告。执行复核返回 0 表示所选复算通过且所读组无失败标记，1 表示复算或历史失败，2 表示缺证、损坏或选择错误。预览不判定。历史数据不能验证新构建。

**窗口实测**按需从下列示例选一条。实际运行需要既有 GlancyBench、样本和可见桌面。`--plan` 可在执行前预览同一命令。

```sh
/usr/bin/python3 -B Scripts/scroll.py --level L1
/usr/bin/python3 -B Scripts/scroll.py --case first-tables --case first-diagrams
GLANCY_BENCH_DRAG=1 /usr/bin/python3 -B Scripts/followup.py window-size
GLANCY_BENCH_DRAG=1 /usr/bin/python3 -B Scripts/followup.py live-resize --case wrap-boundary
GLANCY_BENCH_DRAG=1 /usr/bin/python3 -B Scripts/followup.py live-resize --level L2
```

`release-tail` 在自制混排长文中点击目录末项，拖窄至自然收栏。核对前文测量用尽同步预算后标题仍在原位，松手前后距底均在一屏内，滑块回退小于 1 个百分点。只比较末次实时绘制与松手后首滚前的系统读数，不滚动正文。

`wrap-boundary` 在自制纯文中后段先只移动边距，再以 2 pt 步进跨过根据实际列宽和滚动槽算出的换行点 6 pt，恢复后立即短程折返。两次拖动共用一个窗口，核对同一行、总高度、渲染覆盖和位移。用拖前画面中的站点编号逐张核对合成图，记录缺测、歧义和纵坐标。单独记录本窗口可辨的滑块与墨点，未识别到滑块时保留空值。不会跳目录、读到底或回顶。

正文实拖用例在绘制时核对文档原点、裁剪范围、滑块读数与长度。仅上述小幅跨界用例另外要求拖动期间滑块位置读数极差小于 1 个百分点。实拖、可见排版、键盘焦点、系统输入和合成画面各自依赖前台，禁止用隐藏窗口替代。启动和独立生命周期测量仍需真实开关应用。新旧版本、参考应用或重复试次只在有明确比较目的时安排。

**定向结果**写入 `out/tests/scroll-selected/` 或 `out/tests/live-resize-selected/`，适用于单选、多选、L1 和 L2，与原完整组分开。同一目录按[结果与清理](#结果与清理)分别保留最新成功和失败。`validation.json` 记录已选、未选、各项结果及计时，保留原 `raw.jsonl` 格式。墙钟包含准备和收尾，前台流程按请求前台启动至进程退出累计，含启动等待，不等同于精确焦点时间。完整往返按同窗两次完整端到端滚动计，短折返单列在用例中。

```sh
/usr/bin/python3 -B Scripts/validation.py scroll-selected live-resize-selected
/usr/bin/python3 -B Scripts/followup.py live-resize --case wrap-boundary --reuse
```

汇总只读指定组最近完成的记录，按组显示历史状态，任一失败、阻塞或缺少有效分级记录返回非零。跨组执行另须保留本批次每条命令的退出码，避免用旧结果填补未执行项。

`--reuse` 仅供定向功能复核。使用前核对同机、显示环境、字号、列宽、侧栏和操作条件等价。脚本再校验结果清单、两份完整应用包、脚本、样本、用例顺序、系统与工具链等指纹。包指纹与可执行文件哈希口径不同。只接受该定向组最近一次完全匹配的成功记录，无匹配返回非零，不自动启动或覆盖结果。采集方式变化、偶发问题和要求同期的性能测量均须重新实测。

### 应用包结构与异地检查

普通版和 Bench 都从 `Contents/MacOS/Glancy` 启动，身份和版本由 `Contents/Info.plist` 声明。宿主从当前应用包的 `Contents/Helpers/` 启动三个独立进程。GlancySyntax 用内置 Prism 返回着色范围，GlancyDiagram 用内置 Mermaid 生成图表，GlancyMath 用 SwiftMath 排版公式并读取 `Contents/Resources/mathFonts.bundle/` 中的 Latin Modern Math 字体和排版数据。构建时先签辅助程序，放入 `en.lproj` 与 `zh-Hans.lproj` 的 `Localizable.strings` 和[项目许可与六份第三方声明](#许可与第三方声明)后再签整包。

单包静态检查使用 macOS 系统 Python 和 Apple 开发工具，不启动待检程序。在 `apps/macos` 执行以下命令，路径可替换为已移动或改名的包。离开仓库时只需将 `check_bundle.py` 和 `build_version.py` 放在同一目录，使用检查脚本和目标包的实际路径。

```sh
/usr/bin/python3 -B Scripts/check_bundle.py out/Glancy.app
/usr/bin/python3 -B Scripts/check_bundle.py --bench out/GlancyBench.app
```

默认检查普通版，`--bench` 检查独立身份、无文档注册及测试探针。两种模式都核对目录与文件清单、执行权限、版本、ad hoc 签名及嵌套代码。当前目标架构为 arm64，macOS 13.0 仅为部署目标，普通版七个、Bench 四个可执行文件的部署目标须与包声明一致。普通版另核对 `Contents/PlugIns/GlancyPreview.appex` 的版本、签名、入口、权限、双语资源和仅限 Markdown 的注册，以及两个私有 XPC 的身份、沙盒权限、签名和渲染服务的字体。Bench 不得包含扩展。动态库仅允许系统 Framework 和 `/usr/lib/` 路径，若有 RPATH 仅允许 `/usr/lib/swift`。SDK 版本随工具链选择。仓库内继续用 `./Scripts/check_release.sh` 复用两次单包检查，并对照源码、静态库、两份构建记录及双包资源与辅助程序。

以下命令只用于本地可信构建。第一条从中文和空格路径下的改名普通版副本直接验证三个辅助程序。第二条需要本轮 Bench、已生成的样本和可见桌面，串行打开两个隔离测试窗口，记录保存在 `out/tests/relocation/`。

```sh
/usr/bin/python3 -B Scripts/check_relocation.py
/usr/bin/python3 -B Scripts/check_relocation.py --windows
```

专用异地工作区只接受 `改名 阅读器.app`，其余工作区仍只接受 `GlancyBench.app`。第一窗核对实际进程路径、正文、高亮、图表及行内与独立公式绘制。第二窗只在临时副本中撤掉辅助程序执行权限，验签后核对源码回退。运行前后比对包内容与权限。以上检查限于本机移动和改名的副本。普通版下载与安装的实测范围见[内部 ZIP 封装与回验](#内部-zip-封装与回验)。

### 本地候选归档与离线诊断

从干净的已提交源码运行 `./Scripts/build.sh --archive`。沿用当前工具链、arm64、macOS 13.0、Swift `-O -whole-module-optimization` 和 C `-O3`。归档只复用校验过的依赖源码，在独立临时目录重建模块和对象。Swift 与 C 加入 `-gline-tables-only`，由 Swift 链接驱动自动生成 dSYM，随后用 `strip -S` 清理可执行文件的调试信息，再由内向外签名。

归档过程中用同一批已签名的辅助程序组装普通版和临时 Bench，执行 Checks、双包检查和离线符号化。不可同时指定 `--bench`。成功后一次性移入 `out/archives/Glancy-<版本>-<构建号>-<UTC 时间>/`，命令末行给出路径。同名目标会阻止写入。日常缓存、两个日常应用和既有归档保持不变。命令不会升级版本或对外发布。构建 10 起的只读例外可能触发归档路径误报，见 [DIST-01](docs/TECH_DEBT.md#dist-01--复核安装与升级后的系统行为)。

每份归档保留 `Glancy.app`、`Glancy.build-info` 和 `Glancy`、`GlancySyntax`、`GlancyDiagram`、`GlancyMath`、`GlancyPreview`、`GlancyPreviewEngine`、`GlancyPreviewWebImages` 各自的 `.dSYM`。记录含版本、构建号、Git 提交、工具链、SDK、架构、部署目标、七个 UUID 及签名后 SHA-256。按实际分发的构建私下备份整份目录，保留对应源码。符号和记录可能含本机路径，禁止随应用分发、提交或公开上传。日常测试清理不会删除归档。

先按版本和构建号筛选，再核对出错栈帧所属映像的名称、架构和 UUID。同一版本重新编译也可能产生不同 UUID。以下命令在 `apps/macos` 执行，将 `archive` 换成对应的完整目录。辅助程序改用相应的 `name` 和 `Helpers` 路径。

```sh
ls -d out/archives/Glancy-0.1.0-1-*
archive='替换为所选归档目录'
/usr/bin/python3 -B Scripts/check_archive.py "$archive"
name=Glancy
image="$archive/Glancy.app/Contents/MacOS/$name"
dwarf="$archive/$name.dSYM/Contents/Resources/DWARF/$name"
xcrun dwarfdump --uuid "$image" "$dwarf"
```

检查脚本会重新验签、比对记录并用真实代码地址抽查函数与行号，无需启动应用。UUID 不符时停止，找回对应归档。离线分析时只选 Glancy 自有映像的栈帧。将同一映像的实际加载基址和帧指令地址分别填入 `load`、`pc`，或按 `.ips` 的 `imageIndex` 对应到 `usedImages`，将帧的 `imageOffset` 转为十六进制填入 `offset`。两种方法任选一种。

```sh
xcrun atos -arch arm64 -o "$dwarf" -l "$load" "$pc"
xcrun atos -arch arm64 -o "$dwarf" --offset "$offset"
```

对照记录中的提交检查源码。优化、内联和函数序言可能让部分地址落在相邻行或没有行号，应结合上下栈帧判断。主进程 `Glancy` 意外退出通常会关闭全部窗口。若阅读窗口仍可用，只有代码失去高亮、图表或公式显示源码，分别关注 `GlancySyntax`、`GlancyDiagram`、`GlancyMath`。不支持的语法、输入限制或超时也可能触发正常回退，单凭源码显示无法认定进程崩溃。

**自愿反馈**只需提供应用版本（含构建号）、macOS 版本、现象和复现步骤。可用自制最小样本。Glancy 沿用系统崩溃报告机制，不自动采集或上传。无需公开原始报告。若愿意补充定位信息，可私下提供脱敏的进程名、异常类型和相关映像的架构、UUID 与少量帧偏移。去掉个人路径、用户名、文件名、正文、网址、阅读历史、设备标识及其他无关信息。

### 内部 ZIP 封装与回验

在 `apps/macos` 执行，明确指定一份已有的可信私有归档。先提交封装脚本及其检查脚本的改动，以便准确记录来源。

```sh
archive='out/archives/替换为目标归档目录名'
/usr/bin/python3 -B Scripts/package_zip.py "$archive"
dist='替换为上一条命令末行的目录'
(cd "$dist" && /usr/bin/shasum -a 256 -c ./*.zip.sha256)
```

入口只读验证归档，使用系统 `zip -X` 从其中的已签名 `Glancy.app` 封装，保留目录和权限，省去本地账户编号等附加字段。不重编、不重签、不选取日常应用。源应用带隔离属性时停止。脚本先逐条核对 ZIP，再用 `ditto --qtn` 在含中文和空格的临时目录解压，复查普通版身份、嵌套签名、路径、权限和文件摘要。全程不启动应用。

成功后在 `out/dist/internal-Glancy-<版本>-macOS-<架构>-build<构建号>/` 一次性保存 ZIP、`.zip.sha256` 和内部核验记录 `verification.txt`。同名目录不会被覆盖。记录中分别列出归档源码提交、封装入口最近修改提交和封装时的 HEAD。ZIP 与校验文件可一同移到其他目录，在该目录执行 `/usr/bin/shasum -a 256 -c ./*.zip.sha256`。

脚本只做本地静态回验。内部试用只提供普通版 ZIP 与对应的校验文件。私有归档、调试符号、`verification.txt` 和 Bench 不随包提供。

**早期内部包实测范围**　Apple 芯片 Mac 上的 macOS 15.6.1 隔离客机用 Safari 经本机虚拟网络 HTTP 下载，确认隔离属性随系统解压传到应用。首装、0.1.0（1）原位更新至（2）及同包重装都可能需要用户针对 Glancy 单独确认。已放行的同一副本可再次启动，联网首启后曾断网重开并阅读本地样本。请保留系统安全设置与隔离属性。

这两份包均早于 `6b86955`，未包含缺钥保护。客机未实测在系统钥匙串提示中拒绝或仅允许一次。上述结果不覆盖当前主线、公开 HTTPS 下载、离线首次放行、最低支持系统、Intel Mac 或正式分发签名。下次分发不同构建时，构建号须大于 2。待复核项见 [DIST-01](docs/TECH_DEBT.md#dist-01--复核安装与升级后的系统行为)。

### 完整入口与专项检查

窗口测试需要可见的 macOS 桌面。使用独立签名的同优化级别 GlancyBench，普通 Release 不编入测试探针。所有 GlancyBench 构建都只用内存模拟最近文档，图片使用隔离的地址解析和 URLProtocol，不请求真实网站。窗口脚本统一通过 BenchOpen 指定 GlancyBench，冷启动用进程参数模拟简中优先，禁止应用替换或加入系统最近项目。每组使用独立临时目录、位置库和 32 字节随机测试密钥，组内跨进程共用，结束后清理。先准备上述样本。`history-input`、`links`、`navigation`、`remote-images`、`slow-images`、`theme`、`typography`、`elements`、`attachments`、`decorations`、`syntax`、`mermaid`、`math`、`html`、`preferences`、`panel`、`workflow`、`recent`、`settings`、`localization`、`keyboard`、`find` 和 `sidebar` 会在前台打开 GlancyBench，验证键盘焦点期间请勿切换应用或桌面。PDF 检查生成的辅助样本随临时目录自动清理。

```sh
./Scripts/build.sh --bench
/usr/bin/python3 -B Tests/Checks/test_outputs.py
/usr/bin/python3 -B Scripts/check_history.py
/usr/bin/python3 -B Scripts/check_pdf.py
./Scripts/check_release.sh
/usr/bin/python3 -B Scripts/bench.py functional
/usr/bin/python3 -B Scripts/followup.py files
/usr/bin/python3 -B Scripts/followup.py feedback
/usr/bin/python3 -B Scripts/followup.py navigation
/usr/bin/python3 -B Scripts/followup.py links
/usr/bin/python3 -B Scripts/followup.py images
/usr/bin/python3 -B Scripts/followup.py remote-images
/usr/bin/python3 -B Scripts/followup.py slow-images
/usr/bin/python3 -B Scripts/followup.py anchors
/usr/bin/python3 -B Scripts/followup.py continuity
/usr/bin/python3 -B Scripts/followup.py find
/usr/bin/python3 -B Scripts/followup.py session
/usr/bin/python3 -B Scripts/followup.py saves
/usr/bin/python3 -B Scripts/followup.py pdf
/usr/bin/python3 -B Scripts/followup.py pdf-anchors
/usr/bin/python3 -B Scripts/followup.py history
/usr/bin/python3 -B Scripts/followup.py history-input
/usr/bin/python3 -B Scripts/followup.py theme
/usr/bin/python3 -B Scripts/followup.py typography
/usr/bin/python3 -B Scripts/scroll.py --controls
/usr/bin/python3 -B Scripts/mixed_scroll.py
# 仅在空闲的主屏桌面执行。会用系统鼠标事件拖动前台 GlancyBench 窗口。
GLANCY_BENCH_DRAG=1 /usr/bin/python3 -B Scripts/followup.py live-resize
/usr/bin/python3 -B Scripts/followup.py elements
/usr/bin/python3 -B Scripts/followup.py tables
/usr/bin/python3 -B Scripts/followup.py attachments
/usr/bin/python3 -B Scripts/followup.py decorations
/usr/bin/python3 -B Scripts/followup.py syntax
/usr/bin/python3 -B Scripts/followup.py mermaid
/usr/bin/python3 -B Scripts/followup.py math
/usr/bin/python3 -B Scripts/followup.py html
/usr/bin/python3 -B Scripts/bench.py md-startup --rounds 30
/usr/bin/python3 -B Scripts/followup.py preferences
/usr/bin/python3 -B Scripts/followup.py panel
/usr/bin/python3 -B Scripts/followup.py workflow
/usr/bin/python3 -B Scripts/followup.py recent
/usr/bin/python3 -B Scripts/followup.py settings
/usr/bin/python3 -B Scripts/followup.py localization
/usr/bin/python3 -B Scripts/followup.py keyboard
/usr/bin/python3 -B Scripts/followup.py sidebar
/usr/bin/python3 -B Scripts/followup.py pointer
/usr/bin/python3 -B Scripts/followup.py history-startup
```

`functional` 在独立只读目录验证两种格式的查找、复制、重新读取和关闭，另查 Markdown 阅读位置和 PDF 缩放跳页。对比前后的目录清单、文件大小、修改时间和 SHA-256。T03 改稿使用另一套可写临时副本。`files` 验证空文件、权限和编码异常、文件移走、监听恢复、重试、取消和迟到回调。

`saves` 检查连续保存只提交末稿，并在文首查找 Alpha 时连续原子替换或原地写入三次。延后交付已准备的结果，检查刷新全过程的提示条出现次数、布局占用峰值和换版前后的同一行窗口坐标，避免把命中底色变化误判为位移。另测持续写入时保留旧文、取消入口和查找焦点。

`feedback` 在 360 pt 查找窗口跟踪 Markdown 同一行与 PDF 同一页内点，核对展开、折叠、恢复时相对窗口和阅读区的坐标。另测缺图重试、系统面板取消、不可读目标、迟到结果、重新定位及换绑后的多窗口焦点。对设计样本「报告.pdf」第 42 页，另在正常保存、失败和恢复后直接采样「维护成本」所在的窗口画面，分别检查底色、底线、查找焦点和 ⌘C。

`check_history.py` 使用内存密钥和 `out/tests/` 下的独立临时数据库，检查默认关闭且零取钥、旧开关与记录兼容、双格式重开、记录字段与落盘字节、写入合并、清除代次、损坏、写入失败和取钥失败后不重复请求。默认不读写钥匙串条目，无需桌面。

已构建 GlancyBench 后，可运行 `/usr/bin/python3 -B Scripts/check_history.py --bench --keychain`。两个 ad hoc 测试程序共用随机签名标识，代码哈希不同。测试只在临时目录的专用钥匙串内创建随机服务，验证同版跨进程恢复 Markdown 段落和 PDF 第 42 页、重建或锁定时静默失败、解锁后主动重试及原版再次恢复。结束时删除测试项并核对清理结果，临时钥匙串随目录清理。无需启动应用或更改系统钥匙串搜索列表。

`pdf` 组用自制样本验证页码边界、无效输入、三级书签与页内位置、外部目标拦截、换版和查找连续性。混排样本覆盖横竖页、不同纸张尺寸及 90°、270° 旋转，检查三种缩放模式、窄窗、刷新与多窗口隔离。还会检查关闭释放、扫描图像、静态高亮与主动内容保护。

`pdf-anchors` 组在第 42 页测量图片中心相对正文视口的位置，混排样本用红色方块标记同一页内位置。三次刷新依次使用原子替换、原地写入、原子替换。页面和布局不变时，横纵坐标与首次保存前各相差不超过 1 pt。另测旋转与纸张尺寸变化、页尾滚动受限、刷新期间查找和滚动，以及读取失败后恢复。

T05 还覆盖纯扫描件、扫描封面后有文本、不可用的字符映射、复制受限、需要密码、截断文件和未知格式。权限样本由 Core Graphics 在测试临时目录生成。窗口组用独立剪贴板核对纯文本复制和拒绝复制时的原内容，验证重试、取消外部打开及其他窗口的查找状态。无桌面时可用 `Scripts/check_pdf.py` 检查解析、文本层和保护策略。

`images` 用真实的临时文件、权限位和 Bench 专用拒读条件，分别验证自动加载、授权复核和窗口隔离。`remote-images` 用四张不同色条复现第 5 节的六条引用，核对动态 URL、签名参数、逐跳检查、错误恢复、滚动加载、双窗取消、关窗和重启。隔离测试用自制色卡模拟直连、系统代理和域名映射，检查非公网地址与不安全跳转仍被拒绝。真实公网传输和普通版窗口显示分别验收。

`slow-images` 组在前台打开 GlancyBench，在打开图片文件后、读取字节前暂停至少 5 秒。等待期间检查目标首行的窗口采样、滚动、查找、替代文字复制、目录和调窗。放行后核对同一行的位置（误差不超过 1 pt）、正文与表格实际绘制、重复引用读取次数。另测可见图片优先、换图连存、取消刷新及关窗重开。首屏计时独立于图片完成，普通版不编入读取控制。

`anchors` 组在 580 pt 窗口中分别原地写入和原子替换临时副本。每次刷新后测量标题与正文视口上缘的距离，与首次保存前相比误差须在 1 pt 内。同时验证长段落、图片加载、删除段落和章节，以及刷新期间的滚动、跳转与选区。

`navigation` 组用系统打开事件和独立粘贴板验证空启动、直接打开、混合拖放、同名文档、加载中重复打开与窗口隔离。手动复核时，可从 Finder 将 Markdown、PDF 和不支持的文件一起拖到正文，再用 ⌘O 选择同一组文件。确认有效文档各有一个窗口，重复打开保留位置，提示中列出失败项。

`links` 组用架构设计和 PRD 的隔离副本验证跨目录往返、复用与重开。另用临时方案和报告验证权限选择、链接边界、第 42 页窗口复用、刷新及异常恢复。网页使用确认对话框，文档应用选择使用原生菜单。GlancyBench 在交给系统前截获请求，核对目标并模拟启动失败，不访问网页或启动其他应用。跨会话部分由 `history` 组覆盖。

`history` 组验证 T04、T06，包括关窗重开、退出重启、使用原生菜单开关和清除、写锁失败提示、旧窗口迟到写入、被动更新和用户操作优先。检查实际数据库、测试样本及回环地址是否收到远程图片或脚本请求。

`history-input` 组从隐私页主动开启，用本地 AppKit 事件检查滚轮、触控板、滚动条、键盘、目录、页码、查找和 ⌘Q。合成事件没有系统手势绑定，惯性续滚位移通过 AppKit 响应链送达，实际硬件另验。注入密钥拒绝、锁定和数据库读写锁，模拟用户取消、系统拒绝与允许，核对静默和主动请求次数、同进程与跨进程恢复及原件不变。该组不接触系统钥匙串。隐私页各状态截图和《阅读位置测试.md》在 `out/tests/history-input/`。配合 `fixtures/sample.pdf` 第 42 页复验。

`test_localization.py` 离线核对两表、调用键、格式参数、启动语言匹配和进程内切换。`localization` 组在同一临时偏好域内从跟随系统切到英文再切回，核对即时切换及三次启动的实际控件、窗口、键盘焦点、查找、折叠标题、图表、PDF 页码与缩放、隐私和文件重试。旧版 A/B 归档不含语言资源，A/B/C 均不含预览扩展。保留当时的校验记录，历史包按原提交的检查脚本核对。

`theme` 组用 GlancyBench 的临时偏好键验证三种主题、空窗口和文档窗口、重启恢复、查找与选区、图片色卡、PDF 页内位置及历史清除隔离。脚本不改变系统设置。手动复核时，在 macOS「外观」中切换浅色与深色，确认仅「跟随系统」随之变化，完成后恢复系统原设置。

`typography` 组复制[设计样本](docs/design/README.md)，在真实窗口中测量 920、580、360 pt 可用阅读区的正文列与前两段基线。组内验证重排时的锚点、查找、选区复制、焦点和清除记录隔离，浅深色窗口截图与数据保存在 `out/tests/typography/`。

`window-size` 在空闲主屏用系统鼠标事件拖右边与底边，核对跨格式开窗、原窗复用、查找与页码、系统缩放与全屏往返、关窗顺序和松手立即 ⌘Q 后重开。需要已有事件权限，切换应用即停止拖动。仅此组启用隔离尺寸记录，跨进程共用同一临时键，退出测试时清理。其他自动化组仍用默认或显式测试尺寸。离线限幅检查见 `Tests/Checks/test_window_size.py`。

`live-resize` 组需要主屏可用宽度至少 1188 pt、能放下 710 pt 高的窗口，以及已有的系统事件发送权限。测试不请求授权。运行期间请勿操作鼠标或切换应用。发送器核对前台进程、窗口编号与边缘命中后拖动左右两边，反向、停住再松手。只抓取该 Bench 窗口，先取合成画面再读取布局。

根据每张图的实际宽度和静止时的笔画位置，核对标题、正文与行尾、代码与底色、链接与下划线、表格两边、引用线、任务框、分隔线和代码块。横向诊断时，`area` 是正文视图在窗口中的起点，`origin` 是文本容器的局部起点。两者相加后才能与附件、装饰和命中的窗口坐标比较。仅窗口和正文同时处于 `inLiveResize` 的采样计入拖动，另验松手位置。单独重放一次，不截图，记录居中和换行的同步耗时。

纵向检查使用自制长文。拖窗前的定位手势使用一致的窗口内滚动事件类型。先确认经过模拟手指和惯性阶段抵达末屏，分两次拖窄、拉宽，核对两次抓边之间的位置，逐帧跟踪文字标记，再对无链接正文分上中下三区检查空白和末行。另开多表文档，读至中后段，按住边缘拖窄再拉回不同列宽。松手后直接用窗口内滚动事件回顶复读，带模拟惯性。核对接管、重新估高、滑块和末行。

中途折返另开新窗口，分别按住往返和分两次拖动。在约七成处恢复原列宽，立即向上移动十次，每次 125 pt，不到顶就向下读至末行。逐笔核对位移，并检查总高度、选区、临时排版释放及滑块回退。需要单独观察画面停顿时，可同时设置 `GLANCY_SCROLL_DETAIL=1` 和 `GLANCY_SCROLL_COMPOSITES=1`。此时 Bench 在 `readUp`、`readDown` 期间额外抽样本窗口正文区域的像素变化，仅记录数量和时间。此项有采样开销，不能用来推断屏幕帧率。未能完成拖动会报错。记录见 `out/tests/live-resize/`，普通版仍须按[验收清单](docs/design/05-acceptance.md)实测。

`elements` 组使用同一对样本副本检查重名标题、只读任务状态、表格首列固定条件、横移后查找、代码整块复制与反馈、图片和跨块复制。对比命中前后基线，验证用户主动滚离与改稿后的查找定位。920 和 580 pt 窗口的同场景浅深对照保存在 `out/tests/elements/`。

`tables` 组使用[表格综合测试](docs/design/samples/表格综合测试.md)、[架构设计 §2.3](docs/Glancy_架构设计.md)和排版样本副本。测量两列、混合列、宽表与图文行，逐格校验字符和对齐，检查跨行查找、拖选复制、固定列、换版、重挂载及图片回填。窗口截图和原始计时保存在 `out/tests/tables/`。另用 100 张短表、单张 300 行长表和纯文字测量滚动、调窗、调字号与释放，标准启动计时仍用 `md-startup`。

`attachments` 组用完整排版样本副本、临时位置库和组内随机密钥，先按新默认 17 pt、750 pt 检查表格、代码、图表与离屏重挂载，再用指定的 16 pt、630 pt 重放原有慢滚、快速往返、静置、关窗重开和全屏切换。先采集测试窗口实际画面，再核对两张表、交接流程图及三种源码块的正文笔画、挂载范围与视图层级。滚动阶段不查找、不主动同步附件或强制重绘。截图和计数保存在 `out/tests/attachments/`。

`decorations` 组在前台打开隔离的 GlancyBench。先采集窗口像素，再核对引用和分隔线的视图、位置、宽度与连续性，覆盖缓存滚动、调窗、全屏、折叠、公式、选区、改稿与关窗。短列表覆盖任务框、列表标记、行内装饰、链接下划线、查找与选区的缓存往返。检查 [HTML 综合测试](docs/design/samples/HTML%20综合测试.md) 和[颜色样本](docs/design/samples/HTML%20颜色.md)的浅深色、模拟增强对比度与查找层级。300 组密集引用的滚动、调窗各计时 24 次。截图和逐次数据见 `out/tests/decorations/`。

`syntax` 组在 GlancyBench 前台窗口核验实际 UTF-16 着色范围、源码和排版属性，覆盖 30 组语言及别名、混合语法、超限、查找和选区、横向定位、改稿、重新挂载与关窗。可直接打开 `out/tests/syntax/语法高亮.md` 实机复核，浅深色和交互截图在同一目录。改稿请使用另存的副本，避免改变结果校验清单。该组与 `elements`、`attachments`、`typography`、`preferences`、`find` 均使用 BenchOpen、隔离样本和临时密钥。

`mermaid` 组将[综合样本](docs/design/samples/Mermaid%20综合测试.md)复制到 `out/tests/mermaid/`，逐类核对 23 张图的窗口显示与源码，验证关系、日期、数据坐标和图例配色。另生成《Mermaid 边界测试.md》，保留 D11.7 的超宽和超高图、混排及回退用例。实窗截图与 `raw.jsonl` 保存在同目录。另用排版和架构文档副本核对跨块复制、图表刷新、失效、进程重启及关窗。混排冷开分别记录首屏可读、辅助请求及返回、解码、首绘与探针等待。单独启动签名辅助程序五次，分别记录初始化和每类首次、重复请求耗时与 RSS。捏合、平移和增强对比度由探针模拟，仍需实机检查。

`math` 组将[综合样本](docs/design/samples/数学公式综合测试.md)复制到 `out/tests/math/`，截图和逐次记录在同目录。在隔离测试账户用普通版打开 `数学公式综合测试.md`。用临时副本验证外部保存。窗口组检查正式四式、中文和矩阵、键盘和指针操作、源码、查找、复制、窄窗、调字号、重挂载和失效回调。隔离辅助程序另测异常输入、输出边界和分数线像素。首屏清晰、首次绘制与命令回执各自计时，滚动、调窗和调字号耗时不代表显示器帧率。

`html` 组用 BenchOpen、临时偏好、位置库与临时密钥打开综合样本副本。验证原生排版、折叠、右键源码、图片开关、异步回填、链接确认、查找及滚动恢复。使用自制 PNG 和隔离网络，改稿只写临时副本。真实窗口截图及逐次数据保留在 `out/tests/html/`。增强对比度用窗口外观模拟。密集样本 300 组，滚动、调窗、折叠和缩放各记 24 次，命令耗时不代表屏幕帧率。隔离测试账户可用普通版手动打开上面的综合样本。

`scroll.py` 在前台 GlancyBench 里打开[架构设计](docs/Glancy_架构设计.md)和 [Mermaid 综合测试](docs/design/samples/Mermaid%20综合测试.md)的临时副本。实点目录行，核对收起、重新展开时的目标位置和可见标记。架构副本静置 3 秒再跳到末章的场景连续收放三轮，每步核对标题、目录行并保存排版进度。检查末章图表能否完整显示，分别延迟前图和目标图，比较原地等待与主动滚走。另起进程测立即阅读、静置 3 秒、往返、快速滑动、惯性、反向和拖动滑块。省略 `--controls` 可跳过纯文字、去表、去图、密集表格与图表、100 KiB 标准样本、四倍长文和周期混排对照。单跑 `--case control-periodic` 可核对重复代码块与短段落首读时的滑块变化和底部末行。

`mixed_scroll.py` 用自制的港口记录、图片和本地模拟网络检查混排首滚。首屏可读后立即投递输入，先读到底再回读，随后在文首、中段、跳转后及连续三轮收放目录后重新滚动。另测快滑与模拟惯性、宽窗同列宽、窄窗浮层、普通调窗和长图内部的位置。断言首读的高度变化、滑块占比与倒退幅度、稳定后的全程高度、位置和图片回填。图表首次挂载、重挂及目录开合后应跳过隐藏源码测宽。首次切换至宽行源码时检查宽度与完整复制。另用观测台样本对比后半篇图表与块级公式在首读、复读时的高度。两幅图片依次加载时还会检查中途补偿，防止最终位置相同掩盖短暂回跳。输出在 `out/tests/mixed-scroll/raw.jsonl`。

真实触控板诊断由测试驱动控制。先用 `/usr/bin/python3 -B Scripts/trackpad.py check` 在自制样本上检查首绘、图片和停止保存，再用 `/usr/bin/python3 -B Tests/Checks/test_trackpad.py` 核对离线分析。常规试验选择 `architecture` 或 `compat --package <完整包目录>`，每次使用新的 `--trial` 编号。应用只打开隔离副本。等待试读者确认后驱动输入 `start`。阅读窗口中感觉停顿时按 M。驱动输入 `save` 停止、保存并退出，遇到系统弹窗输入 `cancel` 弃样。准备 15 分钟、阅读 4 分钟超时也弃样。归档在 `out/tests/trackpad/`，不覆盖同名记录。

P04 目录回顶复读专项在 `apps/macos` 运行 `/usr/bin/python3 -B Scripts/trackpad.py p04 --trial 1`。需要本机第七轮的 P04 验收副本，哈希不符时拒绝打开。输入 `start` 后不调窗，正文读到底，再展开目录点第一项，回到文首收栏，立即向下读。卡顿时按 M，结束后回终端输入 `save`。保留首遍和复读的直接、惯性输入及标记前后读数，两次阅读在同一窗口完成。

真实模式关闭窗口截图和模拟命令。时间为相对毫秒，`inputs` 依次记录原生时间、窗口收到、处理返回、主线程 CPU 增量、直接和惯性阶段、精确滚动标志、横纵增量和正文区域标志。AppKit 响应式滚动可能只向窗口交付少量事件。另用仅限当前 PID 的只读滚轮通道记录 `quartz`，依次为事件时间、主线程观察时间、直接和惯性阶段、连续标志、横纵增量。两层阶段编码不同，不能合并计数。通道不可用时标记 `observing` 为假，不申请额外授权。

`viewport` 依次记录时间、纵坐标、绘制视图和视口高度、滑块占比与位置、主线程累计 CPU、正文宽度和目录状态。P04 另附滚动范围原点和高度、已有排版范围起止偏移、选中标题的块序号和是否持有测量对象。缺少偏移或标题记为 −1。`blocks` 记录已有布局中的附件偏移、类型、位置区间和矩形纵坐标与高度。进入视口为 1，下方为 2，上方为 −1，移除为 0。`spans` 最后一列标明是否主线程。`pictureRequested` 仅表示 TextKit 请求位图。M 标记按按键事件时间回看 1.5 秒并保留后 0.3 秒，抬键补记时带 `markOnRelease`。核对隔离位置库已关闭记忆后才保存。事件间隔、观察延迟与调用耗时均不能换算成屏幕帧率。

`scroll.py` 记录在 `out/tests/scroll/raw.jsonl`。比较时先核对 `input` 的文档与构建哈希。`trace.frames` 依次为相对毫秒、视口纵坐标、正文高度、视口高度、滑块占比、滑块位置、输入阶段、事件纵向增量、指针所在区域和主线程累计 CPU 毫秒。阶段 0 为非输入采样，1/2/4 为开始、移动和抬手，11/12/13 为模拟惯性。区域 1 为表格、2 为画布、0 为其他。`spans` 按结束时刻、耗时和附加值记录，读取、解析和样式耗时在第三列。嵌套耗时不能相加。

离线分析额外保留按 M 前 3.5 秒的滑动轨迹（`approach`），按方向变化或超过 200 ms 的停顿分段，用视口首尾位置核对方向，分别列出已可见和新进入的附件、总高度修正。微小动作在分段摘要中滤去，原始事件保留。先检查回滑前经过的内容。

首滚还会用 854 × 700 pt 的窗口立即阅读[表格综合测试](docs/design/samples/表格综合测试.md)，检查首次测高、滑块回退和往返稳定性。另以 32 pt 的步长连续读完 23 张图表，核对最后三分之一的总高度。保留原来的 125 pt 步长作快速对照。两种步长只影响应用内模拟输入。

需要对齐具体内容时给自动化进程设置 `GLANCY_SCROLL_DETAIL=1`。返回的 `stages` 使用相同单调时钟，依次记录相对结束时间、耗时、逻辑偏移和数值，未知偏移用 −1 表示。图表辅助进程按串行顺序记录起止，若发生取消或复用，应先核对请求数，不能按序号直接配对。用 `GLANCY_SCROLL_MARGIN=1` 把模拟事件落在左边距，真实指针不移动。真实触控板模式不启用这两项。

连续事件在应用内按约 16.7 ms 的目标间距投递，主线程繁忙时不补发。惯性移动直接交给命中视图。事件间隔、同步处理耗时和位移均不能推算屏幕帧率。真实触控板与弹性滚动按[普通版清单](docs/design/05-acceptance.md)另验。

仅启用滚动探针时，GlancyBench 用 `Scroll` 标记每段输入。用 `originNS` 加相对时间对齐开机时钟，`maxHz` 是屏幕上限。`provider` 第三列的 1–4 依次代表表格、代码、图表、公式。`panelInit`、`panelReuse`、`chartBind`、`chartSourceWidth` 和 `symbols` 区分图表面板创建、复用、绑定、源码测宽与可见图标加载。采集首滚时，先核对隔离 Bench 的路径、标识和 PID，在空进程收到 xctrace 开录通知后再打开首篇文档。单独保留无采样对照。

**首屏与长文回归。** 在同一构建、系统和电源条件下串行运行。固定样本、简中优先、后台请求、初始阅读窗 860 × 710 pt、记住阅读位置关闭。按实际进程和画面记录复核环境。每组输出在 `out/tests/<组名>/`，可直接离线复算启动数据。

```sh
/usr/bin/python3 -B Scripts/bench.py startup
/usr/bin/python3 -B Scripts/bench.py functional
/usr/bin/python3 -B Scripts/bench.py idle
/usr/bin/python3 -B Scripts/bench.py stability --rounds 20
/usr/bin/python3 -B Scripts/startup_timing.py out/tests/startup/raw.jsonl
```

`startup` 依次测 100 KiB Markdown 进程冷开、保留主窗热开另一文件、约 10 MiB 50 页文字 PDF 冷开。每组 30 次，升序第 29 项为 P95。目标分别为 500、150、800 ms。`md-startup` 仅含前两组，试跑其他次数不报 P95。保留首轮与慢样本，分别按两个总耗时找出第 29 项，展示该次的分段。

- `sent` 在 Python 启动 BenchOpen 之前，兼容原 `ms`。到 `request` 包括发送工具启动、路径和输入校验、参数及工作区准备。
- `request` 用同一单调时钟在调用 `NSWorkspace.open` 前采集。到 `received` 包括系统投递、冷开进程启动和应用接单前工作。接收后到 `observed` 包括准备、显示、轮询及截图采样。原始时间戳为纳秒，先逐次相减，再换算为毫秒统计。旧日志只报告已有边界，缺失或混配新字段报错。
- `request → observed` 更接近 PRD §6。仍须验证文首或第一页、可滚动和窗口正文区对比度。探针检查间隔约 12 ms，另有主线程调度和截窗开销。结果是 Bench 检出的可读时间上界，不代表 Finder 输入时刻或普通 Release 成绩。普通版在独立测试账户另做外部观测，见[验收清单](docs/design/05-acceptance.md)。

`functional` 在临时副本连续保存两个不同的可见标记，核对最后一稿的标记、截图、版本、原段和查找焦点。`idle` 静置 2 秒再采 5 秒，CPU 按一个核心计。主进程 `peakFootprint` 是物理峰值，`peakBytes` 是峰值 RSS，`rss` 是采样时 RSS。另在功能组首次打开、空闲与末轮静置读数后按子进程路径核对 `helperRSS`，只代表该时刻仍在运行的辅助程序，不计入主进程读数。

`stability` 保留一个 Markdown 主窗，两种长文各做 20 轮。按 `sinceCloseMs` 对比关窗后约 350 ms 的物理占用，末轮再等 3 秒单列。与会话组一样，关闭 Markdown 时另用弱引用观察正文 `NSTextLayoutManager`，不逐块遍历，不含 PDFKit 内部布局。弱引用存活不单独证明泄漏，退出码也不能证明已完全释放。

`find` 组使用《方案.md》副本，在 580 pt 窗口查找「维护成本」，检查第二处在插入、改写、删除后的位置、计数、焦点和复制。复开后将引用首行滚出视口，复核换版前后的清单位置。另测临时目录逐层退出、表格末列、行内代码、查询取消，以及浅底、深底和彩色纸面的三页自制 PDF。⌘C 通过菜单和查找框编辑器写入独立测试剪贴板，Esc 后检查方向键阅读和 ⌘W 关窗。配合 `continuity`、`slow-images`、`pdf` 和 `session` 检查重排、图片回填、权限和失效回调。

`keyboard` 组使用原生键盘事件、字段编辑器和独立剪贴板检查命令、焦点、组词、查找命中和临时缩放。另检查工具栏断点的命中区域、查找前后的同一行位置、输入和选区，并模拟降低透明度和增强对比度。滚动和调整窗口记录同步布局与绘制调用耗时，未测显示器帧率。捏合测试向 Markdown 阅读器输入分段增量。真实触控板、输入法候选窗及系统打开面板需另行实测。浅深色查找与选区对照保存在 `out/tests/keyboard/`。

`preferences` 组用隔离的本地偏好键和设计样本副本验证字体、字号、行距与宽度的代表性组合。测量同一窗口切换外观前后的坐标、连续调整的锚点和长文重排耗时，检查双窗同步、临时字号、重开、重置、清除记录及主动滚离。正文、表格和代码的命中与选区对照保存在 `out/tests/preferences/`。

`settings` 组在临时偏好键和独立数据库里验证四个分区、Aa 同步、外部应用失效、重启与 PDF 缩放优先级。用数据库写锁复现清除失败，核对取消、重试和被动重排不写回，再验证慢图片回填时的焦点、查找与阅读位置。外部应用及浏览器交接在探针内拦截。

`/usr/bin/python3 -B Scripts/check_preview.py` 在临时宿主中使用已构建的普通版私有 XPC，离线核对预览类型、图表、公式、高亮与读取边界。`--render` 另用自制样本在独立视图验证切换、关闭、滚动、折叠、缩放和浅深色。修改渲染服务生命周期时加 `--idle`，用约 25 秒验证连接存续、空闲退出与首次重启输出。验收访达时退出主程序，只在隔离的访达窗口对两种后缀按空格，切换并关闭。核对进程属于实际安装的扩展，PDF 仍用系统预览。不要回车、双击或点击「打开」。单看注册记录、命令行结果或系统纯文本不足以证明扩展生效。

`/usr/bin/python3 -B Scripts/check_recent.py` 在临时目录离线核对私有目录、快照替换、空列表和失效判断。它还用内存中的系统列表和偏好模拟首次迁入、乱序完成、单项移除、清空、读写失败、重启、重试和快速退出。另用同标识、不同 ad hoc 签名的两个测试程序核对指纹，模拟首次写入时旧项被系统移除。普通版实机升级还须核对首次成功打开文档后的 Dock，不能只查空启动。

`recent` 只用自制样本、临时偏好键、临时位置库及测试密钥。测试发送器 `BenchOpen.swift` 通过 NSWorkspace 指定 GlancyBench，关闭加入系统最近项目和应用替换。覆盖 11 个混合文件、同名目录、菜单重开与单项移除、双语失败提示、延迟读取与重定位、开关和清除。文件选择器测试直接传入选择或取消结果。重启核对开关，内存列表随进程结束。菜单与浅深色隐私页截图见 `out/tests/recent/`。

日常账户只可脱敏对照已有自然历史。用样本验证真实系统列表和 Dock 登记须在隔离的 macOS 测试账户执行。将普通版图标保留在测试 Dock，用自制文件分别在有阅读窗口、关完窗口仍运行、⌘Q 退出后右键观察。记录可见性、条数、顺序和点击结果。核对复用窗口、无多余空窗、冷开原件、重启保留及清除效果。自动化窗口测试不能代替这三项验收。

`sidebar` 采集快速划过、滚动、自动跟随、调宽与切窗后的行底色，核对分隔条的命中区和提示。`pointer` 在测试窗口内派发事件，记录实际命中视图与 AppKit 指针，覆盖正文、链接、表格、图片、代码、HTML、公式及两个图表窗口。另测指针静止时的滚动和附件重挂载。工作流测试还对比鼠标和键盘打开、关闭浮层后的焦点环像素。这些测试不控制系统鼠标，最终显示需用普通版实机复核。

`workflow` 使用临时样本和隔离剪贴板，核对原始目录、完整路径、分行复制、键盘操作、查找焦点、窄窗、全屏和释放。还在原生菜单跟踪期间发送方向键、回车与 Esc，检查分格式偏好、重新启动、设置同步和迟到回调。应用列表与图标来自本机，测试选择两个不同的 Markdown 应用和一个 PDF 应用，探针拦截交接。自制样本窗口截图保存在 `out/tests/workflow/`。

`/usr/bin/python3 -B Scripts/check_attachments.py` 在本机通过 Launch Services 核对类型和身份，不发送文件。`links` 组用隔离的变更记录和许可副本检查点击与拦截。

F04 的交接测试独立于菜单测试。D11.3 中，Codex 用临时 GlancyBench 将候选限定为自制接收器，通过 NSWorkspace 分别交接只读的 Markdown 和 PDF 样本。接收器核对了原文件 URL，样本目录清单、内容哈希、修改时间和查找阅读状态均未变化。

D11.3、D11.4 的[普通版实机验收](docs/design/05-acceptance.md)由 Yu 完成。Codex 的隔离自动测试中，`workflow` 通过 75/75，`recent` 通过 34/34。Dock 结论来自 Yu 的实机反馈。

`panel` 组从工具栏和显示菜单打开 Aa，检查宽度输入、分层退出、短窗滚动、双窗同步、表格选区和第 42 页的缩放。用方案副本复测 MD-07，分别在焦点回到查找框和宽度输入报错时保存，比较命中、输入内容及「核对清单」的纵坐标。关窗后检查浮层释放。

`history-startup` 使用同一 GlancyBench 构建比较默认关闭、开启无记录、开启有记录三种状态下的 Markdown 冷开、热开及 PDF 冷开。热开另留一个 Markdown 窗口。预先初始化测试目录，使用组内临时密钥，每种状态每组 30 次。计时从调用 BenchOpen 到目标正文清晰可滚动，不包含真实钥匙串耗时。目标为 Markdown 文首或“锚点段落 3-6”，PDF 第 1 或 42 页。截图采样要求目标位置正确、正文文字区域对比度达标且可以滚动。

`session` 组控制读取和查找回调顺序，验证刷新、关窗重开和资源释放。会话和 PDF 缩放的关窗检查都通过应用内入口打开第二个窗口。用 `/usr/bin/python3 -B Scripts/followup.py session-events` 对两组场景复测系统打开路径。两种会话入口及系统 PDF 缩放场景都保留静置 3 秒的零残留断言，失败再等 30 秒记录，原判不变。已知失败见 [MEM-02](docs/TECH_DEBT.md)。[技术验证总结](docs/reports/macos-validation.md)包含启动、长文、空闲与统计命令。[查找连续性复测](docs/reports/macos-search-continuity.md)包含普通窗口操作和会话复测。改稿仅用临时副本。

## 持续集成

单人开发期间由本地 Codex 按改动范围定向验证。暂停 main 推送自动 CI，推送后核对远端提交一致即可。重大架构、依赖及构建变更按需手动运行。公开测试版及正式稳定版发布前必须确认待发布提交的必要 CI 检查通过。阶段 E 重新评估自动触发策略。

[GitHub Actions](.github/workflows/ci.yml) 在面向 main 的 PR 自动触发或手动运行时，在 macOS 15 Apple Silicon 上执行构建和测试。同一 PR 的新提交会取消旧运行。汇总检查 **Glancy CI** 在 Ubuntu 上读取 macOS 任务结果，仅当该任务成功时通过。

- 从仓库根目录运行 `/usr/bin/python3 -B .github/check_repo.py` 检查关键文件、Markdown 行内链接的本地路径与标题锚点、Shell 和 Python 语法。所有运行还执行上面的 `test_outputs.py`。
- 仅改根目录或 docs 下 Markdown 的 PR 跳过编译。其他运行按上文干净构建普通 Release、执行 Checks、隔离阅读位置与最近文档检查、离线 Markdown 预览与 PDF 保护检查、增量构建 GlancyBench，再检查静态库、包资源、本地签名和探针隔离。无需生成桌面样本或访问系统钥匙串。
- 仅缓存构建脚本固定版本的依赖源码，不上传应用或采样数据。窗口交互与性能验收在本地单独进行。Codex 原生审查独立于 CI，遵循[审查规则](AGENTS.md#code-review-rules)。

## 结果与清理

驱动从系统用户临时目录创建私有的 `glancy-bench-*` 工作区，核验应用副本的签名、内容、Bundle ID、启动路径与 PID。临时文档、资源、通信、位置库和随机密钥随工作区清理。应用无需访问仓库来读取测试文件。

`bench.py` 和 `followup.py` 由驱动在 `out/tests/` 下按组归档，测试与清理共用文件锁。每次先写入 `.<组名>.pending/`，结束后校验文件并生成哈希清单。

- 成功后才替换 `<组名>/` 中的上次成功结果，主记录为 `raw.jsonl`。
- 失败时保留上次成功结果。非空证据写入 `<组名>.failed/`，只保留最近一份，重试成功后仍可排查。初始化失败且没有非空文件时自动清理临时目录。
- 不在运行目录存放个人文件。遇到清单不符、符号链接，或异常中断遗留的 `.pending`、`.previous` 目录，先人工核对并移走需要保留的内容。

```sh
/usr/bin/python3 -B Scripts/clean.py
/usr/bin/python3 -B Scripts/clean.py --group functional --apply
# 只清理指定组的失败证据，保留成功结果。先预览，确认后加 --apply
/usr/bin/python3 -B Scripts/clean.py --group continuity --include-failed
```

默认预览各组可清理文件占用，省略 `--group` 并加 `--apply` 可清理全部已识别的成功结果。脚本只处理白名单组内清单和校验一致的测试输出，不清理应用、缓存或样本。

## 目录与追踪范围

| 位置 | 内容 |
| --- | --- |
| `apps/macos/Sources/` | ReaderCore 模型、查找、复制、位置恢复和监听，Glancy 原生窗口及阅读视图，Syntax 离线分词、Diagram 离线图表及 Math 公式辅助程序 |
| `apps/macos/ThirdParty/SwiftMath/` | 固定提交、编译输入校验、字体来源及许可说明 |
| `apps/macos/ThirdParty/Mermaid/` | 固定版本的 11 类图表模块、打包脚本、锁文件、校验与许可声明 |
| `apps/macos/ThirdParty/Prism/` | 固定版本的分词组件、来源、校验信息和 MIT 许可 |
| `apps/macos/Scripts/` | 构建、样本生成、测试、统计和清理脚本 |
| `apps/macos/Tests/` | Checks、HistoryChecks、PDFChecks 和 [Baselines](apps/macos/Tests/Baselines/) 精简基准。需要固定公开样本时才建 Tests/Fixtures |
| `apps/macos/fixtures/` | 本地可再生样本，忽略 |
| `apps/macos/.build/` | 依赖、模块缓存和编译中间产物，忽略 |
| `apps/macos/out/` | 最新 Glancy.app、GlancyBench.app 与测试输出，忽略 |
| `docs/` | prd 版本索引与需求、架构、技术债、reports 阶段结论 |

除标明忽略的目录外，正式代码、脚本、测试资源和文档入库。临时协作、外部截图和原始采样放在根目录 `.tmp/`，用完清理。提交前核对路径、设备信息和截图元数据。
