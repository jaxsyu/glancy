# Glancy

Glancy 是一款免费、开源的桌面只读阅读器，专注于快速打开和阅读 Markdown 与 PDF 文件。macOS 版已完成原生技术验证，进入工程开发阶段。当前分支已修复外部保存后丢失 Markdown 查找命中，以及缩窄窗口后看不到表格或代码命中的问题。

开发依据见[架构设计](docs/Glancy_架构设计.md)。[首轮改造复测](docs/macos-search-continuity.md)记录了自动化检查和普通窗口验证结果，已知限制见[技术债清单](docs/TECH_DEBT.md)。

## 构建和运行

在 Mac 上安装 Apple Command Line Tools。已实测 Swift 5.8.1、macOS 13.3 SDK 和 Apple Silicon。第一次构建需要 Git 访问 GitHub，运行和后续构建可离线进行。

```sh
cd apps/macos
./Scripts/build.sh
.build/release/Checks
./Scripts/fixtures.sh
open -a "$PWD/out/Glancy.app" "$PWD/fixtures/sample.md" "$PWD/fixtures/sample.pdf"
```

构建脚本直接用 clang 和 swiftc 编译固定版本的 Swift Markdown 与 swift-cmark，生成本机架构的 Release 应用并进行本地签名。应用位于 `apps/macos/out/Glancy.app`。也可通过 Finder 的“打开方式”选择 Glancy，或按 ⌘O 选取文件。无需改动系统默认阅读器。

运行窗口或性能测试前，在 `apps/macos` 执行 `./Scripts/build.sh --bench`。测试脚本使用相同优化级别的 `out/GlancyBench.app`。普通 Release 不包含探针。生成样本后，可运行 `/usr/bin/python3 -B Scripts/followup.py continuity --out out/continuity` 检查查找连续性，重复运行时请指定新的输出目录。

- 按 ⌘F 查找，⌘G 或 ⇧⌘G 前后跳转，⌘C 复制。宽表格和代码可在块内横向滚动。
- 在 PDF 页码框输入数字并回车跳页，使用放大镜按钮缩放。带表单或打开动作的 PDF 会被拒绝。批注仅验证了无动作的静态高亮。
- 只加载 UTF-8 Markdown 和本地相对路径位图，不执行脚本。文件更新后自动刷新，读取失败时保留上一版。

## 工程

- `apps/macos/Sources/ReaderCore` 负责 Markdown 模型、查找、复制、位置恢复和文件监听。
- `apps/macos/Sources/Glancy` 包含 AppKit 窗口、TextKit 2、PDFKit 和按需启用的实测探针。
- `apps/macos/Tests` 包含 ReaderCore 核心检查和 PDF 保护检查。
- `apps/macos/Scripts` 提供构建、样本生成、实机测试和统计脚本。
- `docs/` 保存技术方案、结论、原始数据和部分窗口截图。

## macOS 技术验证归档

| 阶段 | 任务与范围 | 实测结论 | 测试证据 |
| --- | --- | --- | --- |
| 首轮 | [验证方案](docs/Glancy_macOS_PoC.md) | [首轮报告](docs/macos-poc-results.md) | [首轮数据](docs/data/macos/) |
| 补测 | [补测任务](docs/Glancy_macOS_PoC_Followup.md) | [补充报告](docs/macos-poc-followup.md) | [操作记录与数据](docs/data/macos-followup/) |
| 收尾 | [整理任务](docs/Glancy_macOS_PoC_Closeout.md) | [收尾报告与当前复测命令](docs/macos-poc-closeout.md) | [收尾数据](docs/data/macos-closeout/) |

各阶段报告保留当时的构建标识和结论。当前复测从收尾报告开始。`Scripts/fixtures.sh` 生成长短文档，`Scripts/followup_fixtures.py` 生成交互及 PDF 保护样本，均在 `apps/macos` 下运行。

改稿仅针对临时副本。生成样本、构建产物及依赖缓存保留在本地。提交证据前检查日志路径、电源信息与截图元数据。公开归档已移除本机路径、电池设备标识和截图颜色配置中的显示器序列号，原始像素数据保持不变。
