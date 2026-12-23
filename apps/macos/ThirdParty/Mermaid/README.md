# Mermaid 13.0.0

使用 [官方正式版](https://github.com/mermaid-js/mermaid/releases/tag/mermaid%4013.0.0)（源码提交 4a8460282dc6802e8c818d04d4be116b79d7d48a）。npm 的 @mermaid-js/mermaid-base、diagram-flowchart、diagram-sequence 及其 core、shared 均固定为 13.0.0。五包 LICENSE 相同，随附一份和 core 的 THIRD_PARTY_NOTICES（Braintree、mermaid-ascii）。[许可全文](Mermaid-LICENSE.txt)也随应用分发。

仅更新依赖或修改 [适配器](renderer.js) 时，在临时目录复制本目录的两个 JSON 和 renderer.js。审核发布、源码、锁文件中的 npm 地址和 SHA-512，确认五包版本、许可和第三方声明，运行以下命令。打包工具 esbuild 0.25.12 仅供维护。

~~~sh
npm ci --ignore-scripts --no-audit --no-fund
node_modules/.bin/esbuild renderer.js --bundle --minify --target=safari16 --outfile=Mermaid.min.js
shasum -a 256 node_modules/@mermaid-js/*/LICENSE
cat node_modules/@mermaid-js/core/{LICENSE,THIRD_PARTY_NOTICES} > Mermaid-LICENSE.txt
shasum -a 256 Mermaid.min.js Mermaid-LICENSE.txt renderer.js package*.json > SHA256SUMS
~~~

对照审核产物和校验文件后更新仓库，重跑 Mermaid 回归及签名检查。普通构建只校验 SHA-256 并将单文件脚本编入独立签名的 GlancyDiagram，不安装 npm 包。仅预注册两类图，不向 JavaScriptCore 注册宿主函数。输入通过标准输入逐条传入，返回静态 SVG 或固定错误码。
