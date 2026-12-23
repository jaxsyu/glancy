# Prism 1.30.0

[官方发布](https://github.com/PrismJS/prism/releases/tag/v1.30.0) · [固定源码](https://github.com/PrismJS/prism/tree/76dde18a575831c91491895193f56081ac08b0c5) · [MIT 许可](Prism-LICENSE.txt)

上游开发重心已转向 v2，v1 仅接收安全相关改动。升级时重新审查官方公告、组件依赖、语言别名、分词 hooks 及耗时上限。构建无需下载或运行 npm。应用包内的 GlancySyntax 只包含下列组件和本项目的范围映射函数。

按固定提交的 [components.json](https://github.com/PrismJS/prism/blob/76dde18a575831c91491895193f56081ac08b0c5/components.json) 核对依赖及修改顺序。该文件 SHA-256 为 `fdbfb02831a85a2f233cb8b2254fe8dd283fa780533820ed8ccc888c09982554`。先加载 markup 再由 CSS 和 JavaScript 补充嵌入语法。保留 clike、markup-templating、可选的 regex 以及 Markdown 所用的 YAML。使用官方基础语法，未启用可选的 JS 模板扩展、JS Extras、JSDoc 或浏览器插件。

在本目录将 `prism` 指向已检出的官方仓库。下列命令逐个追加未改动的发行文件，在每个组件后添加一个 LF。随包声明为上游 LICENSE 原文。

```sh
test "$(git -C "$prism" rev-parse HEAD)" = 76dde18a575831c91491895193f56081ac08b0c5 || exit 1
for part in core markup css clike regex javascript c cpp objectivec csharp java kotlin go rust python ruby markup-templating php dart typescript jsx tsx swift bash powershell sql json yaml toml ini docker diff markdown csv
do
    cat "$prism/components/prism-$part.min.js"
    printf '\n'
done > Prism.min.js
cp "$prism/LICENSE" Prism-LICENSE.txt
shasum -a 256 --check SHA256SUMS
```
