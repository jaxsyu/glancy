# SwiftMath 与 Latin Modern Math

[SwiftMath 1.8.1](https://github.com/mgriebling/SwiftMath/tree/404bdc709e43d0940e27969db0d98adc6ff39c4b) 的 MathRender 源码按 MIT 许可使用。构建缓存位于 `.build/SwiftMath`。`Scripts/build_math.sh` 校验 Git 提交和 [SHA256SUMS](SHA256SUMS) 列出的所有输入。更新时从已审阅的上游提交重新计算校验清单，并复核资源、声明和异常用例。

直接编译未修改的 MathRender 源文件。辅助程序提供指向所属应用资源的 `Bundle.module`，不编译另一套 MathBundle API。Swift 5.8.1 对上游条件编译的 visionOS 名称有警告，macOS 分支可编译。只复制 `mathFonts.bundle/latinmodern-math.otf` 与同名 plist，不注册或安装字体。

随应用分发的 SwiftMath-LICENSE.txt 合并本说明、上游 LICENSE、mathFonts.bundle/LICENSE（MathChat）和 GUST-FONT-LICENSE.txt，保留三份原文。

Latin Modern Math 1.959 的[发行说明](https://ctan.org/tex-archive/fonts/lm-math)指定 GUST Font License，作品范围见发行包内 doc/MANIFEST-Latin-Modern-Math.txt。Glancy 只取其中的字体，保留原名、原始字节及内嵌版权信息，未附示例与文档。另附的 latinmodern-math.plist 是 SwiftMath 从字体 MATH 表转换的排版数据，原样复制自 SwiftMath。

SwiftMath 与字体原版均附 2006-09-30 preliminary 文本。[CTAN 另列的 GUST 1.0](https://ctan.org/license/gfl)日期为 2009-06-22。两者均引用 LPPL 1.3c 或后续版本。LPPL 第 2 条将部分分发视为修改，第 6 条第 4 项允许提供获取完整原作所需的信息。可从 [GUST 作者站](https://www.gust.org.pl/projects/e-foundry/lm-math/download/latinmodern-math-1959.zip) 或 CTAN 下载 1.959 原发行包及文档。

- SwiftMath 1.8.1, Copyright (c) 2023 Computer Inspirations, MIT. https://github.com/mgriebling/SwiftMath
- Latin Modern Math 1.959 OTF, Copyright 2012–2014 by B. Jackowski, P. Strzelczyk and P. Pianowski (on behalf of TeX users groups). Unmodified font, GUST Font License. https://ctan.org/pkg/lm-math and https://mirrors.ctan.org/fonts/lm-math.zip
- LaTeX Project Public License 1.3c or later, https://www.latex-project.org/lppl/lppl-1-3c/
