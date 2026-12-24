# Mermaid 13.0.0

[官方发行版](https://github.com/mermaid-js/mermaid/releases/tag/mermaid%4013.0.0) · [固定源码](https://github.com/mermaid-js/mermaid/tree/4a8460282dc6802e8c818d04d4be116b79d7d48a) · [按需打包](https://mermaid.js.org/config/packages.html)

使用默认导出 `@mermaid-js/mermaid-base`。在同一实例上用 `registerPlugins` 注册下表中的具名导出，预载 neutral 主题和思维导图的 tree 布局。所有模块都在同一个离线脚本中。JavaScriptCore 在下一次调用前处理注册及预载的微任务，随后使用 `renderSync`。

| npm 包（省略 @mermaid-js/） | 导出 | 声明 |
| --- | --- | --- |
| diagram-flowchart | flowchart | flowchart、graph |
| diagram-sequence | sequence | sequenceDiagram |
| diagram-state | state | stateDiagram、stateDiagram-v2 |
| diagram-class | classDiagram | classDiagram、classDiagram-v2 |
| diagram-er | er | erDiagram |
| diagram-gitgraph | gitGraph | gitGraph |
| diagram-pie | pie | pie |
| diagram-mindmap | mindmap | mindmap |
| diagram-gantt | gantt | gantt |
| diagram-timeline | timeline | timeline |
| diagram-xychart | xychart | xychart、xychart-beta |

这 11 个包的 peerDependencies 均为 core 和 shared。mermaid-base 依赖 core，shared 的 peerDependency 为 core。适配器直接使用 core/limits 的 LimitError。以上 14 包均固定为 13.0.0，MIT 许可相同。随包分发[包名清单、许可及 core 的第三方声明](Mermaid-LICENSE.txt)（Braintree 和 mermaid-ascii）。esbuild 0.25.12 与其平台二进制只用于维护。

[适配器](renderer.js)对 gitGraph、gantt、xychart 沿用插件的解析与布局，补查父边、标签、任务引用、时间范围和分类数。只在已有布局上错开横向提交标签、隐藏重复或过密的日期文字、分列同组柱并将折线放在最上层。甘特日期由独立辅助进程以 UTC 计算。升级时核对以上模型字段以及原生绘制所依赖的 `class`、`data-id`、路径和基线，使用[综合样本](../../../../docs/design/samples/Mermaid%20综合测试.md)复验。

## 复现

只在更新依赖或[适配器](renderer.js)时，在独立临时目录复制两个 JSON 和 renderer.js。核对发布提交、锁文件内的 npm 官方地址、SHA-512、版本、依赖及声明。使用 Node.js ≥ 20，本次用 Node 26、npm 11。在临时目录执行以下命令。

~~~sh
set -e
npm ci --ignore-scripts --no-audit --no-fund --registry=https://registry.npmjs.org
node_modules/.bin/esbuild renderer.js --bundle --minify --target=safari16 --outfile=Mermaid.min.js
{
    printf 'Mermaid 13.0.0 · MIT\n\n'
    for package in node_modules/@mermaid-js/*; do
        cmp "$package/LICENSE" node_modules/@mermaid-js/core/LICENSE
        echo "${package#node_modules/}"
    done
    echo
    cat node_modules/@mermaid-js/core/{LICENSE,THIRD_PARTY_NOTICES}
} > Mermaid-LICENSE.txt
shasum -a 256 Mermaid.min.js Mermaid-LICENSE.txt renderer.js package*.json > SHA256SUMS
~~~

核对差异后更新仓库，重跑 Mermaid 回归及签名检查，清理临时目录。普通构建只校验 SHA-256 并把脚本编入独立签名的 GlancyDiagram。无 DOM、宿主函数或动态插件加载。标准输入逐条传入源码，仅返回静态 SVG 或固定错误码。
