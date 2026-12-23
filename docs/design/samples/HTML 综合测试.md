## 6. HTML 渲染

下面是常见行内 HTML 测试：这是 <span style="color: #2563eb;">蓝色 span</span>、<mark>高亮 mark</mark>、H<sub>2</sub>O、x<sup>2</sup> 和 <kbd>Cmd</kbd> + <kbd>S</kbd>。

下面是块级 HTML：

<div style="border: 1px solid #9ca3af; border-radius: 8px; padding: 16px; margin: 12px 0;">
  <h3>HTML 容器测试</h3>
  <p>如果 HTML 白名单渲染生效，这段内容应显示在带边框的容器内。</p>
  <p><strong>粗体</strong>、<em>斜体</em> 和 <span>普通 span</span> 应正常显示。</p>
</div>

详情折叠测试：

<details>
  <summary>点击展开 HTML details</summary>
  <p>这是 details 内部的内容。展开和收起应正常工作。</p>
</details>

HTML 表格测试：

<table>
  <thead>
    <tr><th>列 A</th><th>列 B</th></tr>
  </thead>
  <tbody>
    <tr><td>内容 A1</td><td>内容 B1</td></tr>
    <tr><td>内容 A2</td><td>内容 B2</td></tr>
  </tbody>
</table>

<h1 align="center">Glancy</h1>

<p align="center">
  <img src="./assets/logo.png" width="120" alt="Glancy Logo">
</p>

<p align="center">
  <a href="https://example.com">
    <img src="./assets/badge.png" alt="项目主页">
  </a>
  <img src="./assets/version.png" alt="版本">
</p>

<p align="center">
  <a href="#安装说明">安装说明</a> ·
  <a href="./说明.md">使用文档</a>
</p>

## 安装说明

<details>
<summary>查看安装说明</summary>

这里包含 **Markdown 粗体**、列表和代码。

- 第一步
- 第二步

```bash
echo "Glancy"
```

</details>

<details open>
  <summary>版本说明</summary>
  <p>初始展开。按空格或回车切换。</p>
</details>

## 行内与块级排版

中文🙂 <b>粗体 <i>Italic</i></b>、<u>下划线</u>、<s>旧版</s>、<del>删除</del>、<small>小字</small>、<code>cmd + K</code>，与 **强调**、$E=mc^2$、[安装说明](#安装说明) 混排。<br>这里另起一行。

<span style="background-color:#e0f2fe; font-style:italic; font-weight:700; text-decoration:underline">浅蓝底与强调</span>，<X-note title='A &amp; B'>可读 &amp; 完整</X-note>。

<center>居中的题注</center>
<p style="text-align:right">右对齐的落款</p>
<blockquote>一个引用段落</blockquote>
<ol><li>打开文档</li><li>查找关键字</li></ol>
<ul><li>浅色</li><li>深色</li></ul>
<hr>

<pre><code>    if (x &lt; 10) {
        print("&lt;b&gt;保留标签&lt;/b&gt;")
    }
    0123456789 0123456789 0123456789 0123456789 0123456789 0123456789 0123456789 0123456789 0123456789 HTML-PRE-END</code></pre>

## 宽表与混排

<table>
<thead><tr><th>序号</th><th align="center">图标</th><th>名称</th><th>说明</th><th align="right">校验标记</th></tr></thead>
<tbody>
<tr><td>01</td><td><img src="./assets/logo.png" width="32" alt="图标"></td><td><a href="#安装说明">安装说明</a></td><td><strong>横向滚动至最末一列，缩窄后仍可查找</strong></td><td>HTML-COLUMN-END</td></tr>
</tbody>
<tfoot><tr><td>02</td><td>尾行</td><td><em>备注</em></td><td>保留制表符与行序</td><td>42</td></tr></tfoot>
</table>

行内示例 `<img src="./assets/logo.png">`，下方示例应离线着色。

```html
<div><strong>围栏源码</strong><img src="./assets/logo.png"></div>
```

```mermaid
flowchart LR
  A[阅读] --> B[查找] --> C[复制]
```

## 兼容性回退

<article><p>可读的第一段</p><p>可读的第二段</p></article>

<video>只读的影片说明</video>

<table><tr><td colspan="2">合并单元格保留源码</td></tr></table>

<div><img src="./assets/logo.png"><script>禁止执行()</script></div>

<p><b>错误嵌套</p></b>

<div>未闭合容器

## 后续正常标题

正文仍应可读，**加粗**仍应生效。
