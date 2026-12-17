# Glancy

Glancy 是一款免费、开源的桌面只读阅读器，专注于快速打开和阅读 Markdown 与 PDF 文件。当前分支仅验证 macOS 原生技术路线。

[验证方案](docs/Glancy_macOS_PoC.md) · [首轮实测](docs/macos-poc-results.md) · [补充验证](docs/macos-poc-followup.md) · [合并前整理与复测](docs/macos-poc-closeout.md)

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

运行窗口或性能测试前，在 `apps/macos` 执行 `./Scripts/build.sh --bench`。测试脚本使用相同优化级别的 `out/GlancyBench.app`。普通 Release 不包含探针。

- 按 ⌘F 查找，⌘G 或 ⇧⌘G 前后跳转，⌘C 复制。宽表格和代码可在块内横向滚动。
- 在 PDF 页码框输入数字并回车跳页，使用放大镜按钮缩放。带表单或打开动作的 PDF 会被拒绝。批注仅验证了无动作的静态高亮。
- 只加载 UTF-8 Markdown 和本地相对路径位图，不执行脚本。文件更新后自动刷新，读取失败时保留上一版。

## 工程

- `apps/macos/Sources/ReaderCore` 负责 Markdown 模型、查找、复制、位置恢复和文件监听。
- `apps/macos/Sources/Glancy` 包含 AppKit 窗口、TextKit 2、PDFKit 和按需启用的实测探针。
- `apps/macos/Tests/Checks` 提供不依赖 XCTest 的核心检查。
- `apps/macos/Scripts` 提供构建、样本生成、实机测试和统计脚本。
- `docs/` 保存技术方案、结论、原始数据和部分窗口截图。

改稿仅针对生成的临时副本。请勿提交个人文档、构建产物或依赖缓存。
