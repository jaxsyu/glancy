# SwiftMath 与 Latin Modern Math

[SwiftMath 1.8.1](https://github.com/mgriebling/SwiftMath/tree/404bdc709e43d0940e27969db0d98adc6ff39c4b) 的 MathRender 源码按 MIT 许可使用。构建缓存位于 `.build/SwiftMath`。`Scripts/build_math.sh` 校验 Git 提交和 [SHA256SUMS](SHA256SUMS) 列出的所有输入。更新时从已审阅的上游提交重新计算校验清单，并复核资源、声明和异常用例。

直接编译未修改的 MathRender 源文件。辅助程序提供指向所属应用资源的 `Bundle.module`，不编译另一套 MathBundle API。Swift 5.8.1 对上游条件编译的 visionOS 名称有警告，macOS 分支可编译。只复制 `mathFonts.bundle/latinmodern-math.otf` 与同名 plist，不注册或安装字体。

随应用分发的 SwiftMath-LICENSE.txt 合并下方来源说明、上游 LICENSE、mathFonts.bundle/LICENSE（MathChat）和 GUST-FONT-LICENSE.txt。字体保留原始名称和文件内版权声明。

- SwiftMath 1.8.1, Copyright (c) 2023 Computer Inspirations, MIT. https://github.com/mgriebling/SwiftMath
- Latin Modern Math OTF, Copyright 2012–2014 by B. Jackowski, P. Strzelczyk and P. Pianowski (on behalf of TeX users groups). Unmodified font, GUST Font License. Full original distribution and documentation at https://ctan.org/pkg/lm-math and https://mirrors.ctan.org/fonts/lm-math.zip
- LaTeX Project Public License 1.3c or later, https://www.latex-project.org/lppl/lppl-1-3c/
